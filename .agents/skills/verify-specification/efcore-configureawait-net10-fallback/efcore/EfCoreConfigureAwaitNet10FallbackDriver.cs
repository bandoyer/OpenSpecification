// Self-checking EF Core SQL Server driver for #215:
// 1. Zero SynchronizationContext capture and zero deadlocks across all async paths in
//    RepositoryBase<T>, ContextFactoryRepositoryBase<TEntity, TContext> (all 27 public methods
//    including CreateDbContextAsync, query/save, AsAsyncEnumerable, and await using DisposeAsync
//    each verified yielding independently), DbSetExtensions, and PagedQuery.
// 2. #if NET10_0 guard on PagedQuery.CountDistinctAsync fallback: preserved on net10.0, compiled
//    away and never invoked on net11.0 (proven via real SQL Server positional-record Distinct()
//    queries, an observing IAsyncQueryProvider, assembly inspection, and failure paths).
// 3. Non-breaking v12.0.0 surface check (faulted-Task guard semantics preserved).
using System.Collections;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Query;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

const string Catalog = "VerifySpecificationEfCoreConfigureAwaitNet10FallbackEFCore";

var server = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER");
if (string.IsNullOrEmpty(server))
{
    Console.Error.WriteLine("SPECIFICATION_TEST_SQL_SERVER is unset; verify run sets it.");
    return 2;
}

var sqlRecorder = new SqlRecorder();
var options = new DbContextOptionsBuilder<ConfigureAwaitContext>()
    .UseSqlServer(new SqlConnectionStringBuilder(server) { InitialCatalog = Catalog }.ToString())
    .AddInterceptors(sqlRecorder)
    .Options;

await using (var setupDb = new ConfigureAwaitContext(options))
{
    await setupDb.Database.EnsureDeletedAsync();
    await setupDb.Database.EnsureCreatedAsync();
}

var failures = 0;

void Check(string label, bool condition, string detail = "")
{
    if (condition)
    {
        Console.WriteLine($"PASS {label}");
    }
    else
    {
        failures++;
        Console.WriteLine($"FAIL {label}: {detail}");
    }
}

async Task<(int AlphaId, int BetaId, int FirstStoreId)> ResetSeedAsync()
{
    await using var db = new ConfigureAwaitContext(options);
    await db.Stores.ExecuteDeleteAsync();
    await db.Companies.ExecuteDeleteAsync();
    await db.Countries.ExecuteDeleteAsync();

    var country = new Country { Name = "US" };
    var alpha = new Company
    {
        Name = "Alpha",
        Country = country,
        Stores =
        [
            new Store { Name = "S1", City = "NYC" },
            new Store { Name = "S2", City = "NYC" },
            new Store { Name = "S3", City = null },
            new Store { Name = "S4", City = null },
            new Store { Name = "S5", City = "LA" },
        ],
    };
    var beta = new Company
    {
        Name = "Beta",
        Country = country,
        Stores =
        [
            new Store { Name = "S6", City = "NYC" },
            new Store { Name = "S7", City = null },
            new Store { Name = "S8", City = null },
        ],
    };

    db.Companies.AddRange(alpha, beta);
    await db.SaveChangesAsync();

    var firstStoreId = await db.Stores.OrderBy(s => s.Id).Select(s => s.Id).FirstAsync();
    return (alpha.Id, beta.Id, firstStoreId);
}

static (T Value, int PostCount) RunOnPumpingSingleThreadSyncContext<T>(Func<Task<T>> operation)
{
    using var syncCtx = new PumpingSingleThreadSyncContext();
    var previous = SynchronizationContext.Current;
    SynchronizationContext.SetSynchronizationContext(syncCtx);
    try
    {
        var task = operation();
        var value = syncCtx.RunUntilCompleted(task);
        return (value, syncCtx.PostCount);
    }
    finally
    {
        SynchronizationContext.SetSynchronizationContext(previous);
    }
}

static SyncRunResult<T> RunOnBlockingSyncContext<T>(Func<Task<T>> operation)
{
    var ctx = new BlockingSingleThreadSyncContext();
    var previous = SynchronizationContext.Current;
    SynchronizationContext.SetSynchronizationContext(ctx);
    try
    {
        Task<T> task;
        using (YieldHelper.ArmGate(out var release))
        {
            task = operation();
            release();
        }

        var signaled = WaitHandle.WaitAny(
            [((IAsyncResult)task).AsyncWaitHandle, ctx.PostedSignal.WaitHandle],
            TimeSpan.FromSeconds(10));

        if (signaled == 1 || ctx.PostCount > 0 || ctx.SendCount > 0)
        {
            return new SyncRunResult<T>(false, true, default, null, ctx.PostCount, ctx.SendCount, ctx.Summary);
        }

        if (signaled == WaitHandle.WaitTimeout)
        {
            return new SyncRunResult<T>(false, true, default, new TimeoutException("Timed out waiting for async operation."), ctx.PostCount, ctx.SendCount, ctx.Summary);
        }

        try
        {
            var value = task.GetAwaiter().GetResult();
            return new SyncRunResult<T>(true, false, value, null, ctx.PostCount, ctx.SendCount, ctx.Summary);
        }
        catch (Exception ex)
        {
            return new SyncRunResult<T>(true, false, default, ex, ctx.PostCount, ctx.SendCount, ctx.Summary);
        }
    }
    finally
    {
        SynchronizationContext.SetSynchronizationContext(previous);
        ctx.PostedSignal.Dispose();
    }
}

static SyncRunResult<List<T>> RunStreamOnBlockingSyncContext<T>(
    Func<IAsyncEnumerable<T>> streamFactory,
    int? breakAfter = null,
    CancellationToken cancellationToken = default,
    Action? onItem = null,
    TimeSpan? timeout = null)
{
    var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(10);
    var ctx = new BlockingSingleThreadSyncContext();
    var previous = SynchronizationContext.Current;
    SynchronizationContext.SetSynchronizationContext(ctx);
    var items = new List<T>();
    Exception? error = null;
    var moveNextStuck = false;
    var disposeDeadlocked = false;
    var disposeTimedOut = false;
    try
    {
        var enumerator = streamFactory().GetAsyncEnumerator(cancellationToken);
        try
        {
            while (true)
            {
                Task<bool> moveTask;
                using (YieldHelper.ArmGate(out var releaseMove))
                {
                    moveTask = enumerator.MoveNextAsync().AsTask();
                    releaseMove();
                }

                var signaled = WaitHandle.WaitAny(
                    [((IAsyncResult)moveTask).AsyncWaitHandle, ctx.PostedSignal.WaitHandle],
                    effectiveTimeout);

                if (signaled == 1 || ctx.PostCount > 0 || ctx.SendCount > 0)
                {
                    moveNextStuck = true;
                    return new SyncRunResult<List<T>>(false, true, items, null, ctx.PostCount, ctx.SendCount, ctx.Summary);
                }

                if (signaled == WaitHandle.WaitTimeout)
                {
                    moveNextStuck = true;
                    return new SyncRunResult<List<T>>(false, true, items, new TimeoutException("Timed out in MoveNextAsync."), ctx.PostCount, ctx.SendCount, ctx.Summary);
                }

                bool moved;
                try
                {
                    moved = moveTask.GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    error = ex;
                    break;
                }

                if (!moved)
                {
                    break;
                }

                items.Add(enumerator.Current);
                onItem?.Invoke();
                if (breakAfter.HasValue && items.Count >= breakAfter.Value)
                {
                    break;
                }
            }
        }
        finally
        {
            if (!moveNextStuck)
            {
                Task disposeTask;
                using (YieldHelper.ArmGate(out var releaseDispose))
                {
                    disposeTask = enumerator.DisposeAsync().AsTask();
                    releaseDispose();
                }

                var disposeSignaled = WaitHandle.WaitAny(
                    [((IAsyncResult)disposeTask).AsyncWaitHandle, ctx.PostedSignal.WaitHandle],
                    effectiveTimeout);

                if (disposeSignaled == 1 || ctx.PostCount > 0 || ctx.SendCount > 0)
                {
                    disposeDeadlocked = true;
                }
                else if (disposeSignaled == WaitHandle.WaitTimeout)
                {
                    disposeTimedOut = true;
                    error ??= new TimeoutException("Timed out in DisposeAsync.");
                }
                else
                {
                    try
                    {
                        disposeTask.GetAwaiter().GetResult();
                    }
                    catch (Exception ex)
                    {
                        error ??= ex;
                    }
                }
            }
        }

        if (disposeDeadlocked || disposeTimedOut || ctx.PostCount > 0 || ctx.SendCount > 0)
        {
            return new SyncRunResult<List<T>>(false, true, items, error, ctx.PostCount, ctx.SendCount, ctx.Summary);
        }

        return new SyncRunResult<List<T>>(true, false, items, error, ctx.PostCount, ctx.SendCount, ctx.Summary);
    }
    finally
    {
        SynchronizationContext.SetSynchronizationContext(previous);
        ctx.PostedSignal.Dispose();
    }
}

static Specification<Store> StoreByNameSpec(string name)
    => Specification.For<Store>(q => q.Where(s => s.Name == name));

static Specification<Store, string> StoreNameByNameSpec(string name)
    => Specification.For<Store, string>(q => q.Where(s => s.Name == name).Select(s => s.Name));

static Specification<Store> OrderedStoresSpec()
    => Specification.For<Store>(q => q.OrderBy(s => s.Name));

static Specification<Store, string> OrderedStoreNamesSpec()
    => Specification.For<Store, string>(q => q.OrderBy(s => s.Name).Select(s => s.Name));

static Specification<Store> StoresWithPostProcessingSpec()
    => Specification.For<Store>(q => q.OrderBy(s => s.Name).PostProcessingAction(xs => xs.Take(2)));

static Specification<Store, string> StoreNamesWithPostProcessingSpec()
    => Specification.For<Store, string>(q => q.OrderBy(s => s.Name).Select(s => s.Name).PostProcessingAction(xs => xs.Select(n => $"PP:{n}")));

static Specification<Store, CityCompanyRecord> DistinctPositionalSelectSpec()
{
    var spec = new Specification<Store, CityCompanyRecord>();
    spec.Query.Distinct().Select(s => new CityCompanyRecord(s.City, s.CompanyId));
    return spec;
}

static Specification<Company, CityCompanyRecord> DistinctPositionalSelectManySpec()
{
    var spec = new Specification<Company, CityCompanyRecord>();
    spec.Query.Distinct().SelectMany(c => c.Stores.Select(s => new CityCompanyRecord(s.City, c.Id)));
    return spec;
}

static Specification<Store, BucketSummaryRecord> DistinctPositionalGroupBySpec()
{
    var spec = new Specification<Store, BucketSummaryRecord>();
    spec.Query
        .GroupBy(s => new { s.City, s.CompanyId })
        .Select(g => new BucketSummaryRecord(g.Count(), g.Count() > 1 ? "multi" : "single"))
        .Distinct();
    return spec;
}

try
{
    // =========================================================================
    // 1. RepositoryBase<T>: all async reads, writes, bulk ops, SaveChanges, PagedList
    // =========================================================================
    {
        var (alphaId, _, firstStoreId) = await ResetSeedAsync();
        await using var db = new ConfigureAwaitContext(options);
        var repo = new ScopedRepository<Store>(db);

        var rGetById = RunOnBlockingSyncContext(() => { db.ChangeTracker.Clear(); return repo.GetByIdAsync(firstStoreId); });
        Check("repo-getbyid", rGetById.Succeeded && rGetById.Value?.Id == firstStoreId, rGetById.Describe());

        var rFirst = RunOnBlockingSyncContext(() => repo.FirstOrDefaultAsync(StoreByNameSpec("S1")));
        Check("repo-first-entity", rFirst.Succeeded && rFirst.Value?.Name == "S1", rFirst.Describe());

        var rFirstProj = RunOnBlockingSyncContext(() => repo.FirstOrDefaultAsync(StoreNameByNameSpec("S1")));
        Check("repo-first-proj", rFirstProj.Succeeded && rFirstProj.Value == "S1", rFirstProj.Describe());

        var rSingle = RunOnBlockingSyncContext(() => repo.SingleOrDefaultAsync(StoreByNameSpec("S2")));
        Check("repo-single-entity", rSingle.Succeeded && rSingle.Value?.Name == "S2", rSingle.Describe());

        var rSingleProj = RunOnBlockingSyncContext(() => repo.SingleOrDefaultAsync(StoreNameByNameSpec("S2")));
        Check("repo-single-proj", rSingleProj.Succeeded && rSingleProj.Value == "S2", rSingleProj.Describe());

        var rListAll = RunOnBlockingSyncContext(() => repo.ListAsync());
        Check("repo-list-all", rListAll.Succeeded && rListAll.Value?.Count == 8, rListAll.Describe());

        var rListSpec = RunOnBlockingSyncContext(() => repo.ListAsync(StoresWithPostProcessingSpec()));
        Check("repo-list-entity-post", rListSpec.Succeeded && rListSpec.Value?.Count == 2, rListSpec.Describe());

        var rListProj = RunOnBlockingSyncContext(() => repo.ListAsync(StoreNamesWithPostProcessingSpec()));
        Check("repo-list-proj-post", rListProj.Succeeded && rListProj.Value?.Count == 8 && rListProj.Value[0] == "PP:S1", rListProj.Describe());

        var rCountAll = RunOnBlockingSyncContext(() => repo.CountAsync());
        Check("repo-count-all", rCountAll.Succeeded && rCountAll.Value == 8, rCountAll.Describe());

        var rCountSpec = RunOnBlockingSyncContext(() => repo.CountAsync(StoreByNameSpec("S1")));
        Check("repo-count-entity", rCountSpec.Succeeded && rCountSpec.Value == 1, rCountSpec.Describe());

        var rCountProj = RunOnBlockingSyncContext(() => repo.CountAsync(DistinctPositionalSelectSpec()));
        Check("repo-count-proj-distinct", rCountProj.Succeeded && rCountProj.Value == 5, rCountProj.Describe());

        var rAnyAll = RunOnBlockingSyncContext(() => repo.AnyAsync());
        Check("repo-any-all", rAnyAll.Succeeded && rAnyAll.Value, rAnyAll.Describe());

        var rAnySpec = RunOnBlockingSyncContext(() => repo.AnyAsync(StoreByNameSpec("S1")));
        Check("repo-any-entity", rAnySpec.Succeeded && rAnySpec.Value, rAnySpec.Describe());

        var rAnyProj = RunOnBlockingSyncContext(() => repo.AnyAsync(DistinctPositionalSelectSpec()));
        Check("repo-any-proj", rAnyProj.Succeeded && rAnyProj.Value, rAnyProj.Describe());

        var rPaged = RunOnBlockingSyncContext(() => repo.PagedListAsync(OrderedStoresSpec(), new PagingFilter { Page = 1, PageSize = 3 }));
        Check("repo-paged-entity", rPaged.Succeeded && rPaged.Value?.Pagination.TotalItems == 8 && rPaged.Value.Items.Count == 3, rPaged.Describe());

        var rPagedProj = RunOnBlockingSyncContext(() => repo.PagedListAsync(DistinctPositionalSelectSpec(), new PagingFilter { Page = 1, PageSize = 2 }));
        Check("repo-paged-proj-distinct", rPagedProj.Succeeded && rPagedProj.Value?.Pagination.TotalItems == 5 && rPagedProj.Value.Items.Count == 2, rPagedProj.Describe());

        var rDeleteSpec = RunOnBlockingSyncContext(() => repo.DeleteRangeAsync(StoreByNameSpec("S8")));
        Check("repo-delete-range-spec", rDeleteSpec.Succeeded && rDeleteSpec.Value == 1, rDeleteSpec.Describe());

        // Also test RepositoryBase.DeleteRangeAsync(spec)'s SECOND await (SaveChangesAsync) independently when ToListAsync is sync.
        await using (var syncQueryDb = new ConfigureAwaitContext(options))
        {
            var syncToListYieldSaveRepo = new SyncQueryYieldSaveRepository(syncQueryDb, [new Store { Id = 999, Name = "S7", CompanyId = alphaId }]);
            var rDeleteSpecSecondAwait = RunOnBlockingSyncContext(() => syncToListYieldSaveRepo.DeleteRangeAsync(StoreByNameSpec("S7")));
            Check("repo-delete-range-spec-second-await", rDeleteSpecSecondAwait.Succeeded && rDeleteSpecSecondAwait.Value == 1 && syncToListYieldSaveRepo.SaveEnteredOnCapturedSyncContext, $"{rDeleteSpecSecondAwait.Describe()}, saveOnCtx={syncToListYieldSaveRepo.SaveEnteredOnCapturedSyncContext}");
        }

        var rExecUpdate = RunOnBlockingSyncContext(() => repo.ExecuteUpdateAsync(StoreByNameSpec("S6"), s => s.SetProperty(x => x.City, "PHX")));
        Check("repo-execute-update", rExecUpdate.Succeeded && rExecUpdate.Value == 1, rExecUpdate.Describe());

        var rExecDelete = RunOnBlockingSyncContext(() => repo.ExecuteDeleteAsync(StoreByNameSpec("S6")));
        Check("repo-execute-delete", rExecDelete.Succeeded && rExecDelete.Value == 1, rExecDelete.Describe());

        // Deferred AutoSaveChanges == false stages without calling SaveChangesAsync or capturing SynchronizationContext.
        var deferredRepo = new DeferredScopedRepository<Store>(db);
        var deferredEntity = new Store { Name = "Deferred1", City = "PDX", CompanyId = alphaId };
        var rDeferredAdd = RunOnBlockingSyncContext(() => deferredRepo.AddAsync(deferredEntity));
        Check("repo-deferred-add", rDeferredAdd.Succeeded && db.Entry(deferredEntity).State == EntityState.Added, rDeferredAdd.Describe());
        db.Entry(deferredEntity).State = EntityState.Detached;

        // Isolate OpenSpecification's own awaits in SaveChangesAsync and all 7 change-tracked write methods
        // using a DbContext whose SaveChangesAsync yields on ThreadPool without EF Core's upstream
        // StateManager.SaveChangesAsync .ConfigureAwait(acceptAllChangesOnSuccess: true) capture.
        await using (var yieldingSaveDb = new YieldingSaveContext(options))
        {
            var yieldingSaveRepo = new ScopedRepository<Store>(yieldingSaveDb);
            var y1 = new Store { Id = 501, Name = "Y1", City = "BOS", CompanyId = alphaId };
            var yRange = new[]
            {
                new Store { Id = 502, Name = "Y2", City = "CHI", CompanyId = alphaId },
                new Store { Id = 503, Name = "Y3", City = "SEA", CompanyId = alphaId },
            };
            var rYAdd = RunOnBlockingSyncContext(() => yieldingSaveRepo.AddAsync(y1));
            var rYAddRange = RunOnBlockingSyncContext(() => yieldingSaveRepo.AddRangeAsync(yRange));
            var rYUpdate = RunOnBlockingSyncContext(() => yieldingSaveRepo.UpdateAsync(y1));
            var rYUpdateRange = RunOnBlockingSyncContext(() => yieldingSaveRepo.UpdateRangeAsync(yRange));
            var rYDelete = RunOnBlockingSyncContext(() => yieldingSaveRepo.DeleteAsync(y1));
            var rYDeleteRange = RunOnBlockingSyncContext(() => yieldingSaveRepo.DeleteRangeAsync(yRange));
            var rYSave = RunOnBlockingSyncContext(() => yieldingSaveRepo.SaveChangesAsync());
            Check("repo-yielding-save-all-writes",
                rYAdd.Succeeded && rYAddRange.Succeeded && rYUpdate.Succeeded && rYUpdateRange.Succeeded
                && rYDelete.Succeeded && rYDeleteRange.Succeeded && rYSave.Succeeded && yieldingSaveDb.SaveCallCount == 7,
                $"calls={yieldingSaveDb.SaveCallCount}, add={rYAdd.Describe()}, save={rYSave.Describe()}");
        }

        // Real SQL Server writes under a pumping single-threaded SynchronizationContext:
        // verify OpenSpecification adds 0 SynchronizationContext hops beyond EF Core's own SaveChangesAsync baseline.
        int baselinePosts;
        {
            db.Stores.Add(new Store { Name = "BaselineProbe", City = "NYC", CompanyId = alphaId });
            baselinePosts = RunOnPumpingSingleThreadSyncContext(() => db.SaveChangesAsync()).PostCount;
        }

        var added = new Store { Name = "Added1", City = "BOS", CompanyId = alphaId };
        var pAdd = RunOnPumpingSingleThreadSyncContext(() => repo.AddAsync(added));
        Check("repo-sql-add-zero-extra-hops", pAdd.PostCount == baselinePosts && added.Id > 0, $"posts={pAdd.PostCount}, baseline={baselinePosts}, id={added.Id}");

        var addedRange = new[]
        {
            new Store { Name = "Added2", City = "CHI", CompanyId = alphaId },
            new Store { Name = "Added3", City = "SEA", CompanyId = alphaId },
        };
        var pAddRange = RunOnPumpingSingleThreadSyncContext(() => repo.AddRangeAsync(addedRange));
        Check("repo-sql-add-range-zero-extra-hops", pAddRange.PostCount == baselinePosts && addedRange.All(s => s.Id > 0), $"posts={pAddRange.PostCount}, baseline={baselinePosts}");

        added.City = "MIA";
        var pUpdate = RunOnPumpingSingleThreadSyncContext(() => repo.UpdateAsync(added));
        Check("repo-sql-update-zero-extra-hops", pUpdate.PostCount == baselinePosts && pUpdate.Value == 1, $"posts={pUpdate.PostCount}, baseline={baselinePosts}, value={pUpdate.Value}");

        addedRange[0].City = "DEN";
        addedRange[1].City = "AUS";
        var pUpdateRange = RunOnPumpingSingleThreadSyncContext(() => repo.UpdateRangeAsync(addedRange));
        Check("repo-sql-update-range-zero-extra-hops", pUpdateRange.PostCount == baselinePosts && pUpdateRange.Value == 2, $"posts={pUpdateRange.PostCount}, baseline={baselinePosts}, value={pUpdateRange.Value}");

        var pDelete = RunOnPumpingSingleThreadSyncContext(() => repo.DeleteAsync(added));
        Check("repo-sql-delete-zero-extra-hops", pDelete.PostCount == baselinePosts && pDelete.Value == 1, $"posts={pDelete.PostCount}, baseline={baselinePosts}");

        var pDeleteRange = RunOnPumpingSingleThreadSyncContext(() => repo.DeleteRangeAsync(addedRange));
        Check("repo-sql-delete-range-zero-extra-hops", pDeleteRange.PostCount == baselinePosts && pDeleteRange.Value == 2, $"posts={pDeleteRange.PostCount}, baseline={baselinePosts}");

        var rDeferredStage = RunOnBlockingSyncContext(() => deferredRepo.AddAsync(deferredEntity));
        var pDeferredSave = RunOnPumpingSingleThreadSyncContext(() => deferredRepo.SaveChangesAsync());
        Check("repo-sql-savechanges-zero-extra-hops", rDeferredStage.Succeeded && pDeferredSave.PostCount == baselinePosts && pDeferredSave.Value == 1 && deferredEntity.Id > 0, $"posts={pDeferredSave.PostCount}, baseline={baselinePosts}, value={pDeferredSave.Value}");
    }

    // =========================================================================
    // 2. DbSetExtensions: all 16 async overloads
    // =========================================================================
    {
        await ResetSeedAsync();
        await using var db = new ConfigureAwaitContext(options);

        var rToList = RunOnBlockingSyncContext(() => db.Stores.ToListAsync(StoresWithPostProcessingSpec()));
        Check("dbset-tolist-entity", rToList.Succeeded && rToList.Value?.Count == 2, rToList.Describe());

        var rToListProj = RunOnBlockingSyncContext(() => db.Stores.ToListAsync(StoreNamesWithPostProcessingSpec()));
        Check("dbset-tolist-proj", rToListProj.Succeeded && rToListProj.Value?.Count == 8 && rToListProj.Value[0] == "PP:S1", rToListProj.Describe());

        var rToEnum = RunOnBlockingSyncContext(() => db.Stores.ToEnumerableAsync(StoresWithPostProcessingSpec()));
        Check("dbset-toenumerable-entity", rToEnum.Succeeded && rToEnum.Value?.Count() == 2, rToEnum.Describe());

        var rToEnumProj = RunOnBlockingSyncContext(() => db.Stores.ToEnumerableAsync(StoreNamesWithPostProcessingSpec()));
        Check("dbset-toenumerable-proj", rToEnumProj.Succeeded && rToEnumProj.Value?.Count() == 8, rToEnumProj.Describe());

        var rFirst = RunOnBlockingSyncContext(() => db.Stores.FirstOrDefaultAsync(StoreByNameSpec("S1")));
        Check("dbset-first-entity", rFirst.Succeeded && rFirst.Value?.Name == "S1", rFirst.Describe());

        var rFirstProj = RunOnBlockingSyncContext(() => db.Stores.FirstOrDefaultAsync(StoreNameByNameSpec("S1")));
        Check("dbset-first-proj", rFirstProj.Succeeded && rFirstProj.Value == "S1", rFirstProj.Describe());

        var rSingle = RunOnBlockingSyncContext(() => db.Stores.SingleOrDefaultAsync(StoreByNameSpec("S2")));
        Check("dbset-single-entity", rSingle.Succeeded && rSingle.Value?.Name == "S2", rSingle.Describe());

        var rSingleProj = RunOnBlockingSyncContext(() => db.Stores.SingleOrDefaultAsync(StoreNameByNameSpec("S2")));
        Check("dbset-single-proj", rSingleProj.Succeeded && rSingleProj.Value == "S2", rSingleProj.Describe());

        var rCount = RunOnBlockingSyncContext(() => db.Stores.CountAsync(StoreByNameSpec("S1")));
        Check("dbset-count-entity", rCount.Succeeded && rCount.Value == 1, rCount.Describe());

        var rCountProj = RunOnBlockingSyncContext(() => db.Stores.CountAsync(DistinctPositionalSelectSpec()));
        Check("dbset-count-proj-distinct", rCountProj.Succeeded && rCountProj.Value == 5, rCountProj.Describe());

        var rAny = RunOnBlockingSyncContext(() => db.Stores.AnyAsync(StoreByNameSpec("S1")));
        Check("dbset-any-entity", rAny.Succeeded && rAny.Value, rAny.Describe());

        var rAnyProj = RunOnBlockingSyncContext(() => db.Stores.AnyAsync(DistinctPositionalSelectSpec()));
        Check("dbset-any-proj", rAnyProj.Succeeded && rAnyProj.Value, rAnyProj.Describe());

        var rPaged4 = RunOnBlockingSyncContext(() => db.Stores.ToPagedListAsync(OrderedStoresSpec(), new PagingFilter { Page = 1, PageSize = 3 }));
        Check("dbset-paged-entity-default", rPaged4.Succeeded && rPaged4.Value?.Pagination.TotalItems == 8 && rPaged4.Value.Items.Count == 3, rPaged4.Describe());

        var rPaged5 = RunOnBlockingSyncContext(() => db.Stores.ToPagedListAsync(OrderedStoresSpec(), new PagingFilter { Page = 2, PageSize = 3 }, PaginationSettings.Default));
        Check("dbset-paged-entity-settings", rPaged5.Succeeded && rPaged5.Value?.Items.Count == 3, rPaged5.Describe());

        var rPagedProj4 = RunOnBlockingSyncContext(() => db.Stores.ToPagedListAsync(DistinctPositionalSelectSpec(), new PagingFilter { Page = 1, PageSize = 2 }));
        Check("dbset-paged-proj-default", rPagedProj4.Succeeded && rPagedProj4.Value?.Pagination.TotalItems == 5 && rPagedProj4.Value.Items.Count == 2, rPagedProj4.Describe());

        var rPagedProj5 = RunOnBlockingSyncContext(() => db.Stores.ToPagedListAsync(DistinctPositionalSelectSpec(), new PagingFilter { Page = 2, PageSize = 2 }, PaginationSettings.Default));
        Check("dbset-paged-proj-settings", rPagedProj5.Succeeded && rPagedProj5.Value?.Items.Count == 2, rPagedProj5.Describe());

        var rExecUpdate = RunOnBlockingSyncContext(() => db.Stores.ExecuteUpdateAsync(StoreByNameSpec("S8"), s => s.SetProperty(x => x.City, "ATL")));
        Check("dbset-execute-update", rExecUpdate.Succeeded && rExecUpdate.Value == 1, rExecUpdate.Describe());

        var rExecDelete = RunOnBlockingSyncContext(() => db.Stores.ExecuteDeleteAsync(StoreByNameSpec("S8")));
        Check("dbset-execute-delete", rExecDelete.Succeeded && rExecDelete.Value == 1, rExecDelete.Describe());
    }

    // =========================================================================
    // 3. ContextFactoryRepositoryBase: Phase 1 (yielding CreateDbContextAsync) &
    //    Phase 2 (sync CreateDbContextAsync -> yielding SQL query/save) across all 27 public methods
    // =========================================================================
    foreach (var yieldCreate in new[] { true, false })
    {
        var phase = yieldCreate ? "factory-phase1-yield-create" : "factory-phase2-sync-create-yield-io";
        var (alphaId, _, firstStoreId) = await ResetSeedAsync();
        var factory = new TrackingAsyncDisposeContextFactory(options, yieldOnCreate: yieldCreate, yieldOnDispose: true);
        var repo = new StoreFactoryRepository(factory);

        void AssertMethod<T>(string name, SyncRunResult<T> result, bool extraCondition)
        {
            var allDisposed = factory.Made.All(c => c.IsDisposed);
            var ok = result.Succeeded && extraCondition && allDisposed;
            Check($"{phase}-{name}", ok, $"{result.Describe()}, made={factory.Made.Count}, allDisposed={allDisposed}");
            factory.Made.Clear();
        }

        AssertMethod("getbyid", RunOnBlockingSyncContext(() => repo.GetByIdAsync(firstStoreId)), true);
        AssertMethod("first-entity", RunOnBlockingSyncContext(() => repo.FirstOrDefaultAsync(StoreByNameSpec("S1"))), true);
        AssertMethod("first-proj", RunOnBlockingSyncContext(() => repo.FirstOrDefaultAsync(StoreNameByNameSpec("S1"))), true);
        AssertMethod("single-entity", RunOnBlockingSyncContext(() => repo.SingleOrDefaultAsync(StoreByNameSpec("S2"))), true);
        AssertMethod("single-proj", RunOnBlockingSyncContext(() => repo.SingleOrDefaultAsync(StoreNameByNameSpec("S2"))), true);

        var rListAll = RunOnBlockingSyncContext(() => repo.ListAsync());
        AssertMethod("list-all", rListAll, rListAll.Value?.Count == 8);

        var rListSpec = RunOnBlockingSyncContext(() => repo.ListAsync(StoresWithPostProcessingSpec()));
        AssertMethod("list-entity-post", rListSpec, rListSpec.Value?.Count == 2);

        var rListProj = RunOnBlockingSyncContext(() => repo.ListAsync(StoreNamesWithPostProcessingSpec()));
        AssertMethod("list-proj-post", rListProj, rListProj.Value?.Count == 8 && rListProj.Value[0] == "PP:S1");

        var rCountAll = RunOnBlockingSyncContext(() => repo.CountAsync());
        AssertMethod("count-all", rCountAll, rCountAll.Value == 8);

        var rCountSpec = RunOnBlockingSyncContext(() => repo.CountAsync(StoreByNameSpec("S1")));
        AssertMethod("count-entity", rCountSpec, rCountSpec.Value == 1);

        var rCountProj = RunOnBlockingSyncContext(() => repo.CountAsync(DistinctPositionalSelectSpec()));
        AssertMethod("count-proj-distinct", rCountProj, rCountProj.Value == 5);

        var rAnyAll = RunOnBlockingSyncContext(() => repo.AnyAsync());
        AssertMethod("any-all", rAnyAll, rAnyAll.Value);

        var rAnySpec = RunOnBlockingSyncContext(() => repo.AnyAsync(StoreByNameSpec("S1")));
        AssertMethod("any-entity", rAnySpec, rAnySpec.Value);

        var rAnyProj = RunOnBlockingSyncContext(() => repo.AnyAsync(DistinctPositionalSelectSpec()));
        AssertMethod("any-proj", rAnyProj, rAnyProj.Value);

        var rPaged = RunOnBlockingSyncContext(() => repo.PagedListAsync(OrderedStoresSpec(), new PagingFilter { Page = 1, PageSize = 3 }));
        AssertMethod("paged-entity", rPaged, rPaged.Value?.Pagination.TotalItems == 8 && rPaged.Value.Items.Count == 3);

        var rPagedProj = RunOnBlockingSyncContext(() => repo.PagedListAsync(DistinctPositionalSelectSpec(), new PagingFilter { Page = 1, PageSize = 2 }));
        AssertMethod("paged-proj-distinct", rPagedProj, rPagedProj.Value?.Pagination.TotalItems == 5 && rPagedProj.Value.Items.Count == 2);

        var rStreamEntityFull = RunStreamOnBlockingSyncContext(() => repo.AsAsyncEnumerable(OrderedStoresSpec()));
        AssertMethod("stream-entity-full", rStreamEntityFull, rStreamEntityFull.Value?.Count == 8);

        var rStreamEntityBreak = RunStreamOnBlockingSyncContext(() => repo.AsAsyncEnumerable(OrderedStoresSpec()), breakAfter: 2);
        AssertMethod("stream-entity-break", rStreamEntityBreak, rStreamEntityBreak.Value?.Count == 2);

        var rStreamProjFull = RunStreamOnBlockingSyncContext(() => repo.AsAsyncEnumerable(OrderedStoreNamesSpec()));
        AssertMethod("stream-proj-full", rStreamProjFull, rStreamProjFull.Value?.Count == 8);

        var rStreamProjBreak = RunStreamOnBlockingSyncContext(() => repo.AsAsyncEnumerable(OrderedStoreNamesSpec()), breakAfter: 1);
        AssertMethod("stream-proj-break", rStreamProjBreak, rStreamProjBreak.Value?.Count == 1);

        using var canceledStreamCts = new CancellationTokenSource();
        canceledStreamCts.Cancel();
        var rStreamCancel = RunStreamOnBlockingSyncContext(() => repo.AsAsyncEnumerable(OrderedStoresSpec()), cancellationToken: canceledStreamCts.Token);
        Check($"{phase}-stream-precanceled", rStreamCancel.Completed && !rStreamCancel.Deadlocked && rStreamCancel.PostCount == 0 && rStreamCancel.Error is OperationCanceledException && factory.Made.Count == 0, $"{rStreamCancel.Describe()}, made={factory.Made.Count}");
        factory.Made.Clear();

        void CheckLiveStreamCancel<T>(string label, Func<IAsyncEnumerable<T>> stream)
        {
            using var liveCts = new CancellationTokenSource();
            var res = RunStreamOnBlockingSyncContext(stream, cancellationToken: liveCts.Token, onItem: liveCts.Cancel);
            var ok = res.Completed && !res.Deadlocked && res.PostCount == 0 && res.SendCount == 0
                && res.Error is OperationCanceledException && res.Value?.Count == 1
                && factory.Made.Count == 1 && factory.Made[0].IsDisposed;
            Check($"{phase}-stream-live-cancel-{label}", ok, $"{res.Describe()}, count={res.Value?.Count}, made={factory.Made.Count}, disposed={factory.Made.Count(c => c.IsDisposed)}");
            factory.Made.Clear();
        }

        CheckLiveStreamCancel("entity", () => repo.AsAsyncEnumerable(OrderedStoresSpec()));
        CheckLiveStreamCancel("proj", () => repo.AsAsyncEnumerable(OrderedStoreNamesSpec()));

        var rDeleteSpec = RunOnBlockingSyncContext(() => repo.DeleteRangeAsync(StoreByNameSpec("S8")));
        AssertMethod("delete-range-spec", rDeleteSpec, rDeleteSpec.Value == 1);

        var rExecUpdate = RunOnBlockingSyncContext(() => repo.ExecuteUpdateAsync(StoreByNameSpec("S7"), s => s.SetProperty(x => x.City, "PHX")));
        AssertMethod("execute-update", rExecUpdate, rExecUpdate.Value == 1);

        var rExecDelete = RunOnBlockingSyncContext(() => repo.ExecuteDeleteAsync(StoreByNameSpec("S7")));
        AssertMethod("execute-delete", rExecDelete, rExecDelete.Value == 1);

        if (yieldCreate)
        {
            var added = new Store { Name = "FAdded1", City = "BOS", CompanyId = alphaId };
            var rAdd = RunOnBlockingSyncContext(() => repo.AddAsync(added));
            AssertMethod("add", rAdd, rAdd.Value?.Id > 0);

            var addedRange = new[]
            {
                new Store { Name = "FAdded2", City = "CHI", CompanyId = alphaId },
                new Store { Name = "FAdded3", City = "SEA", CompanyId = alphaId },
            };
            var rAddRange = RunOnBlockingSyncContext(() => repo.AddRangeAsync(addedRange));
            AssertMethod("add-range", rAddRange, addedRange.All(s => s.Id > 0));

            added.City = "MIA";
            var rUpdate = RunOnBlockingSyncContext(() => repo.UpdateAsync(added));
            AssertMethod("update", rUpdate, rUpdate.Value == 1);

            addedRange[0].City = "DEN";
            addedRange[1].City = "AUS";
            var rUpdateRange = RunOnBlockingSyncContext(() => repo.UpdateRangeAsync(addedRange));
            AssertMethod("update-range", rUpdateRange, rUpdateRange.Value == 2);

            var rDelete = RunOnBlockingSyncContext(() => repo.DeleteAsync(added));
            AssertMethod("delete", rDelete, rDelete.Value == 1);

            var rDeleteRange = RunOnBlockingSyncContext(() => repo.DeleteRangeAsync(addedRange));
            AssertMethod("delete-range-entities", rDeleteRange, rDeleteRange.Value == 2);
        }
        else
        {
            var yieldSaveRepo = new YieldingSaveFactoryRepository(factory, [new Store { Id = 607, Name = "FY7", CompanyId = alphaId }]);
            AssertMethod("add-yield-save", RunOnBlockingSyncContext(() => yieldSaveRepo.AddAsync(new Store { Id = 601, Name = "FY1", CompanyId = alphaId })), true);
            AssertMethod("add-range-yield-save", RunOnBlockingSyncContext(() => yieldSaveRepo.AddRangeAsync([new Store { Id = 602, Name = "FY2", CompanyId = alphaId }])), true);
            AssertMethod("update-yield-save", RunOnBlockingSyncContext(() => yieldSaveRepo.UpdateAsync(new Store { Id = 603, Name = "FY3", CompanyId = alphaId })), true);
            AssertMethod("update-range-yield-save", RunOnBlockingSyncContext(() => yieldSaveRepo.UpdateRangeAsync([new Store { Id = 604, Name = "FY4", CompanyId = alphaId }])), true);
            AssertMethod("delete-yield-save", RunOnBlockingSyncContext(() => yieldSaveRepo.DeleteAsync(new Store { Id = 605, Name = "FY5", CompanyId = alphaId })), true);
            AssertMethod("delete-range-entities-yield-save", RunOnBlockingSyncContext(() => yieldSaveRepo.DeleteRangeAsync([new Store { Id = 606, Name = "FY6", CompanyId = alphaId }])), true);
            AssertMethod("delete-range-spec-yield-save", RunOnBlockingSyncContext(() => yieldSaveRepo.DeleteRangeAsync(OrderedStoresSpec())), true);
            Check($"{phase}-yield-save-entered-on-ctx", yieldSaveRepo.SaveEnteredOnCapturedSyncContextCount == 7, $"count={yieldSaveRepo.SaveEnteredOnCapturedSyncContextCount}");
        }

        // Failure path: SingleOrDefaultAsync with multiple matches must throw InvalidOperationException and dispose with 0 SyncContext posts.
        var rSingleFail = RunOnBlockingSyncContext(() => repo.SingleOrDefaultAsync(OrderedStoresSpec()));
        Check($"{phase}-single-multi-throws-disposes",
            rSingleFail.Completed && !rSingleFail.Deadlocked && rSingleFail.PostCount == 0 && rSingleFail.Error is InvalidOperationException && factory.Made.Count == 1 && factory.Made[0].IsDisposed,
            $"{rSingleFail.Describe()}, made={factory.Made.Count}");
        factory.Made.Clear();
    }

    // =========================================================================
    // 4. ContextFactoryRepositoryBase: Phase 3 (sync CreateDbContextAsync + sync query/save -> yielding DisposeAsync)
    //    Proves EVERY ONE of the 26 await using disposals has .ConfigureAwait(false) because
    //    WasEnteredOnCapturedSyncContext == true confirms SynchronizationContext.Current was STILL installed!
    // =========================================================================
    {
        var seededStore = new Store { Id = 42, Name = "CachedStore", City = "NYC", CompanyId = 1 };
        var queryStores = new[]
        {
            new Store { Id = 43, Name = "CachedStore", City = "NYC", CompanyId = 1 },
            new Store { Id = 44, Name = "SecondStore", City = "LA", CompanyId = 1 },
        };
        var factory = new TrackingAsyncDisposeContextFactory(options, yieldOnCreate: false, yieldOnDispose: true, preAttachEntity: seededStore);
        var syncRepo = new SyncQueryAndSaveFactoryRepository(factory, queryStores);

        void AssertPhase3<T>(string name, SyncRunResult<T> result, bool expectSuccess = true)
        {
            var made = factory.Made.SingleOrDefault();
            var enteredOnCtx = made?.WasEnteredOnCapturedSyncContext == true;
            var disposed = made?.IsDisposed == true;
            var outcomeOk = expectSuccess ? result.Succeeded : (result.Completed && !result.Deadlocked && result.PostCount == 0 && result.Error is not null);
            Check($"factory-phase3-dispose-{name}", outcomeOk && enteredOnCtx && disposed,
                $"{result.Describe()}, made={factory.Made.Count}, enteredOnCtx={enteredOnCtx}, disposed={disposed}");
            factory.Made.Clear();
        }

        AssertPhase3("getbyid", RunOnBlockingSyncContext(() => syncRepo.GetByIdAsync(42)));
        AssertPhase3("first-entity", RunOnBlockingSyncContext(() => syncRepo.FirstOrDefaultAsync(StoreByNameSpec("CachedStore"))));
        AssertPhase3("first-proj", RunOnBlockingSyncContext(() => syncRepo.FirstOrDefaultAsync(StoreNameByNameSpec("CachedStore"))));
        AssertPhase3("single-entity", RunOnBlockingSyncContext(() => syncRepo.SingleOrDefaultAsync(StoreByNameSpec("CachedStore"))));
        AssertPhase3("single-proj", RunOnBlockingSyncContext(() => syncRepo.SingleOrDefaultAsync(StoreNameByNameSpec("CachedStore"))));
        AssertPhase3("list-entity", RunOnBlockingSyncContext(() => syncRepo.ListAsync(OrderedStoresSpec())));
        AssertPhase3("list-proj", RunOnBlockingSyncContext(() => syncRepo.ListAsync(OrderedStoreNamesSpec())));
        AssertPhase3("count-entity", RunOnBlockingSyncContext(() => syncRepo.CountAsync(OrderedStoresSpec())));
        AssertPhase3("count-proj", RunOnBlockingSyncContext(() => syncRepo.CountAsync(OrderedStoreNamesSpec())));
        AssertPhase3("any-entity", RunOnBlockingSyncContext(() => syncRepo.AnyAsync(OrderedStoresSpec())));
        AssertPhase3("any-proj", RunOnBlockingSyncContext(() => syncRepo.AnyAsync(OrderedStoreNamesSpec())));
        AssertPhase3("paged-entity", RunOnBlockingSyncContext(() => syncRepo.PagedListAsync(OrderedStoresSpec(), new PagingFilter { Page = 1, PageSize = 2 })));
        AssertPhase3("paged-proj", RunOnBlockingSyncContext(() => syncRepo.PagedListAsync(OrderedStoreNamesSpec(), new PagingFilter { Page = 1, PageSize = 2 })));
        AssertPhase3("stream-entity-full", RunStreamOnBlockingSyncContext(() => syncRepo.AsAsyncEnumerable(OrderedStoresSpec())));
        AssertPhase3("stream-entity-break", RunStreamOnBlockingSyncContext(() => syncRepo.AsAsyncEnumerable(OrderedStoresSpec()), breakAfter: 1));
        AssertPhase3("stream-proj-full", RunStreamOnBlockingSyncContext(() => syncRepo.AsAsyncEnumerable(OrderedStoreNamesSpec())));
        AssertPhase3("stream-proj-break", RunStreamOnBlockingSyncContext(() => syncRepo.AsAsyncEnumerable(OrderedStoreNamesSpec()), breakAfter: 1));

        void AssertPhase3LiveCancel<T>(string name, Func<IAsyncEnumerable<T>> stream)
        {
            using var liveCts = new CancellationTokenSource();
            var res = RunStreamOnBlockingSyncContext(stream, cancellationToken: liveCts.Token, onItem: liveCts.Cancel);
            var made = factory.Made.SingleOrDefault();
            Check($"factory-phase3-dispose-stream-live-cancel-{name}",
                res.Completed && !res.Deadlocked && res.PostCount == 0 && res.SendCount == 0
                && res.Value?.Count == 1 && res.Error is OperationCanceledException
                && made?.WasEnteredOnCapturedSyncContext == true && made.IsDisposed,
                $"{res.Describe()}, count={res.Value?.Count}, made={factory.Made.Count}, enteredOnCtx={made?.WasEnteredOnCapturedSyncContext}, disposed={made?.IsDisposed}");
            factory.Made.Clear();
        }

        AssertPhase3LiveCancel("entity", () => syncRepo.AsAsyncEnumerable(OrderedStoresSpec()));
        AssertPhase3LiveCancel("proj", () => syncRepo.AsAsyncEnumerable(OrderedStoreNamesSpec()));

        // Verify the stream harness fails on a hanging DisposeAsync rather than reporting completion.
        {
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async IAsyncEnumerable<Store> HangingDisposeStream()
            {
                try
                {
                    await foreach (var s in syncRepo.AsAsyncEnumerable(OrderedStoresSpec()).ConfigureAwait(false))
                    {
                        yield return s;
                    }
                }
                finally
                {
                    await release.Task.ConfigureAwait(false);
                }
            }

            try
            {
                var timed = RunStreamOnBlockingSyncContext(HangingDisposeStream, breakAfter: 1, timeout: TimeSpan.FromMilliseconds(200));
                Check("stream-harness-detects-dispose-timeout",
                    !timed.Completed && timed.Deadlocked && timed.Error is TimeoutException,
                    timed.Describe());
            }
            finally
            {
                release.SetResult();
                factory.Made.Clear();
            }
        }
        AssertPhase3("add", RunOnBlockingSyncContext(() => syncRepo.AddAsync(new Store { Id = 100, Name = "X", CompanyId = 1 })));
        AssertPhase3("add-range", RunOnBlockingSyncContext(() => syncRepo.AddRangeAsync([new Store { Id = 101, Name = "Y", CompanyId = 1 }])));
        AssertPhase3("update", RunOnBlockingSyncContext(() => syncRepo.UpdateAsync(new Store { Id = 102, Name = "Z", CompanyId = 1 })));
        AssertPhase3("update-range", RunOnBlockingSyncContext(() => syncRepo.UpdateRangeAsync([new Store { Id = 103, Name = "W", CompanyId = 1 }])));
        AssertPhase3("delete", RunOnBlockingSyncContext(() => syncRepo.DeleteAsync(new Store { Id = 104, Name = "D", CompanyId = 1 })));
        AssertPhase3("delete-range-entities", RunOnBlockingSyncContext(() => syncRepo.DeleteRangeAsync([new Store { Id = 105, Name = "DE", CompanyId = 1 }])));
        AssertPhase3("delete-range-spec", RunOnBlockingSyncContext(() => syncRepo.DeleteRangeAsync(OrderedStoresSpec())));
        AssertPhase3("execute-delete", RunOnBlockingSyncContext(() => syncRepo.ExecuteDeleteAsync(OrderedStoresSpec())));
        AssertPhase3("execute-update", RunOnBlockingSyncContext(() => syncRepo.ExecuteUpdateAsync(OrderedStoresSpec(), s => s.SetProperty(x => x.City, "OK"))));

        // Parameterless ListAsync(), CountAsync(), AnyAsync(): cancel token right after sync CreateDbContextAsync
        // so EF Core fails synchronously inside await using and triggers yielding DisposeAsync() while still on BlockingSingleThreadSyncContext.
        void AssertCancelDispose<T>(string name, Func<StoreFactoryRepository, CancellationToken, Task<T>> call)
        {
            using var localCts = new CancellationTokenSource();
            var f = new TrackingAsyncDisposeContextFactory(options, yieldOnCreate: false, yieldOnDispose: true, onSyncCreate: () => localCts.Cancel());
            var r = new StoreFactoryRepository(f);
            var res = RunOnBlockingSyncContext(() => call(r, localCts.Token));
            var made = f.Made.SingleOrDefault();
            Check($"factory-phase3-dispose-{name}",
                res.Completed && !res.Deadlocked && res.PostCount == 0 && res.Error is OperationCanceledException && made?.WasEnteredOnCapturedSyncContext == true && made.IsDisposed,
                $"{res.Describe()}, made={f.Made.Count}, enteredOnCtx={made?.WasEnteredOnCapturedSyncContext}, disposed={made?.IsDisposed}");
        }

        AssertCancelDispose("list-all", (r, ct) => r.ListAsync(ct));
        AssertCancelDispose("count-all", (r, ct) => r.CountAsync(ct));
        AssertCancelDispose("any-all", (r, ct) => r.AnyAsync(ct));

        // Exception mid-query inside AsAsyncEnumerableCore disposes DbContext with 0 SyncContext posts while entered on BlockingSingleThreadSyncContext.
        {
            var throwingFactory = new TrackingAsyncDisposeContextFactory(options, yieldOnCreate: false, yieldOnDispose: true);
            var throwingRepo = new ThrowingApplySpecFactoryRepository(throwingFactory);
            var rStreamThrow = RunStreamOnBlockingSyncContext(() => throwingRepo.AsAsyncEnumerable(OrderedStoresSpec()));
            var made = throwingFactory.Made.SingleOrDefault();
            Check("factory-phase3-dispose-stream-exception",
                rStreamThrow.Completed && !rStreamThrow.Deadlocked && rStreamThrow.PostCount == 0 && rStreamThrow.Error is InvalidOperationException && made?.WasEnteredOnCapturedSyncContext == true && made.IsDisposed,
                $"{rStreamThrow.Describe()}, made={throwingFactory.Made.Count}, enteredOnCtx={made?.WasEnteredOnCapturedSyncContext}, disposed={made?.IsDisposed}");
        }
    }

    // =========================================================================
    // 5. PagedQuery: isolated count await, isolated page await, and net10.0 CountDistinctAsync fallback await
    // =========================================================================
    {
        await using var db = new ConfigureAwaitContext(options);

        // 5a. Count yields asynchronously, page completes synchronously -> tests `await countTask.ConfigureAwait(false)`
        var yieldCountProvider = new ConfigurableAsyncQueryProvider(
            [new Store { Id = 1, Name = "S1", City = "NYC", CompanyId = 1 }],
            yieldOnCount: true,
            yieldOnToList: false);
        var yieldCountRepo = new ProviderOverrideRepository<Store>(db, yieldCountProvider);
        var rYieldCount = RunOnBlockingSyncContext(() => yieldCountRepo.PagedListAsync(OrderedStoresSpec(), new PagingFilter { Page = 1, PageSize = 2 }));
        Check("pagedquery-yield-count-await", rYieldCount.Succeeded && rYieldCount.Value?.Pagination.TotalItems == 1 && rYieldCount.Value.Items.Count == 1, rYieldCount.Describe());

        // 5b. Count completes synchronously, page yields asynchronously -> tests `await pageQuery.ApplyPage(...).ToListAsync(...).ConfigureAwait(false)`
        var yieldPageProvider = new ConfigurableAsyncQueryProvider(
            [new Store { Id = 1, Name = "S1", City = "NYC", CompanyId = 1 }],
            yieldOnCount: false,
            yieldOnToList: true);
        var yieldPageRepo = new ProviderOverrideRepository<Store>(db, yieldPageProvider);
        var rYieldPage = RunOnBlockingSyncContext(() => yieldPageRepo.PagedListAsync(OrderedStoresSpec(), new PagingFilter { Page = 1, PageSize = 2 }));
        Check("pagedquery-yield-page-await",
            rYieldPage.Succeeded && rYieldPage.Value?.Pagination.TotalItems == 1 && rYieldPage.Value.Items.Count == 1 && yieldPageProvider.ToListEnteredOnCapturedSyncContext,
            $"{rYieldPage.Describe()}, toListOnCtx={yieldPageProvider.ToListEnteredOnCapturedSyncContext}");

#if NET10_0
        // 5c. On net10.0: Distinct().CountAsync() yields asynchronously and succeeds -> tests first await in CountDistinctAsync
        var yieldDistinctProvider = new ConfigurableAsyncQueryProvider(
            [new Store { Id = 1, Name = "S1", City = "NYC", CompanyId = 1 }],
            yieldOnCount: true,
            yieldOnToList: false);
        var yieldDistinctRepo = new ProviderOverrideRepository<Store>(db, yieldDistinctProvider);
        var rYieldDistinct = RunOnBlockingSyncContext(() => yieldDistinctRepo.CountAsync(DistinctPositionalSelectSpec()));
        Check("pagedquery-net10-yield-distinct-count-await", rYieldDistinct.Succeeded && rYieldDistinct.Value == 1, rYieldDistinct.Describe());

        // 5d. On net10.0: Distinct().CountAsync() throws exact InvalidOperationException synchronously,
        //     GroupBy(x => x).CountAsync() yields asynchronously -> tests fallback await in CountDistinctAsync!
        var yieldFallbackProvider = new ConfigurableAsyncQueryProvider(
            [new Store { Id = 1, Name = "S1", City = "NYC", CompanyId = 1 }],
            throwOnDistinctCount: true,
            yieldOnGroupByCount: true,
            fallbackCountResult: 5);
        var yieldFallbackRepo = new ProviderOverrideRepository<Store>(db, yieldFallbackProvider);
        var rYieldFallback = RunOnBlockingSyncContext(() => yieldFallbackRepo.CountAsync(DistinctPositionalSelectSpec()));
        Check("pagedquery-net10-yield-fallback-count-await",
            rYieldFallback.Succeeded && rYieldFallback.Value == 5 && yieldFallbackProvider.GroupByFallbackEnteredOnCapturedSyncContext && yieldFallbackProvider.GroupByFallbackCount == 1,
            $"{rYieldFallback.Describe()}, fallbackOnCtx={yieldFallbackProvider.GroupByFallbackEnteredOnCapturedSyncContext}, fallbackCount={yieldFallbackProvider.GroupByFallbackCount}");
#endif
    }

    // =========================================================================
    // 6. #if NET10_0 guard on PagedQuery.CountDistinctAsync fallback
    // =========================================================================
    {
        await ResetSeedAsync();
        await using var db = new ConfigureAwaitContext(options);
        var storeRepo = new ScopedRepository<Store>(db);
        var companyRepo = new ScopedRepository<Company>(db);
        var storeFactoryRepo = new StoreFactoryRepository(new TrackingAsyncDisposeContextFactory(options, false, false));

        // 6a. Real SQL Server positional-record Distinct() queries succeed on BOTH net10.0 and net11.0
        var selCount = await storeRepo.CountAsync(DistinctPositionalSelectSpec());
        var selPage = await storeRepo.PagedListAsync(DistinctPositionalSelectSpec(), new PagingFilter { Page = 1, PageSize = 2 });
        var smPage = await companyRepo.PagedListAsync(DistinctPositionalSelectManySpec(), new PagingFilter { Page = 1, PageSize = 2 });
        var gbPage = await storeRepo.PagedListAsync(DistinctPositionalGroupBySpec(), new PagingFilter { Page = 1, PageSize = 1 });
        var factorySelPage = await storeFactoryRepo.PagedListAsync(DistinctPositionalSelectSpec(), new PagingFilter { Page = 1, PageSize = 2 });
        var dbSetSelPage = await db.Stores.ToPagedListAsync(DistinctPositionalSelectSpec(), new PagingFilter { Page = 2, PageSize = 2 });

        Check("positional-distinct-sql-real",
            selCount == 5
            && selPage.Pagination.TotalItems == 5 && selPage.Items.Count == 2
            && smPage.Pagination.TotalItems == 5 && smPage.Items.Count == 2
            && gbPage.Pagination.TotalItems == 2 && gbPage.Items.Count == 1
            && factorySelPage.Pagination.TotalItems == 5
            && dbSetSelPage.Pagination.TotalItems == 5 && dbSetSelPage.Items.Count == 2,
            $"selCount={selCount}, selTotal={selPage.Pagination.TotalItems}, smTotal={smPage.Pagination.TotalItems}, gbTotal={gbPage.Pagination.TotalItems}");

        // 6b. Observing IAsyncQueryProvider: net10.0 retries via GroupBy(x => x).CountAsync(); net11.0 propagates immediately with 0 fallbacks!
        var simulatedMessage = "Simulated Distinct().CountAsync() translation failure";
        async Task CheckFallbackBehavior(string label, Func<ConfigurableAsyncQueryProvider, Task<int>> invoke)
        {
            var provider = new ConfigurableAsyncQueryProvider(
                [new Store { Id = 1, Name = "S1", City = "NYC", CompanyId = 1 }],
                throwOnDistinctCount: true,
                distinctCountErrorMessage: simulatedMessage,
                fallbackCountResult: 42);

            Exception? caught = null;
            int? count = null;
            try
            {
                count = await invoke(provider);
            }
            catch (Exception ex)
            {
                caught = ex;
            }

#if NET10_0
            Check($"net10-fallback-runs-{label}",
                caught is null && count == 42 && provider.ExecuteCount == 2 && provider.DistinctCountAttempts == 1 && provider.GroupByFallbackCount == 1,
                $"caught={caught?.GetType().Name}, count={count}, exec={provider.ExecuteCount}, distinct={provider.DistinctCountAttempts}, fallback={provider.GroupByFallbackCount}");
#else
            Check($"net11-no-fallback-{label}",
                caught is not null && caught.GetType() == typeof(InvalidOperationException) && caught.Message == simulatedMessage && provider.ExecuteCount == 1 && provider.DistinctCountAttempts == 1 && provider.GroupByFallbackCount == 0,
                $"caught={caught?.GetType().Name}({caught?.Message}), count={count}, exec={provider.ExecuteCount}, distinct={provider.DistinctCountAttempts}, fallback={provider.GroupByFallbackCount}");
#endif
        }

        await CheckFallbackBehavior("repo-select-count", p => new ProviderOverrideRepository<Store>(db, p).CountAsync(DistinctPositionalSelectSpec()));
        await CheckFallbackBehavior("repo-select-paged", async p => (await new ProviderOverrideRepository<Store>(db, p).PagedListAsync(DistinctPositionalSelectSpec(), new PagingFilter { Page = 1, PageSize = 2 })).Pagination.TotalItems);
        await CheckFallbackBehavior("repo-selectmany-count", p => new ProviderOverrideRepository<Company>(db, p).CountAsync(DistinctPositionalSelectManySpec()));
        await CheckFallbackBehavior("repo-groupby-count", p => new ProviderOverrideRepository<Store>(db, p).CountAsync(DistinctPositionalGroupBySpec()));
        await CheckFallbackBehavior("factory-select-count", p => new ProviderOverrideFactoryRepository<Store>(new TrackingAsyncDisposeContextFactory(options, false, false), p).CountAsync(DistinctPositionalSelectSpec()));
        await CheckFallbackBehavior("factory-select-paged", async p => (await new ProviderOverrideFactoryRepository<Store>(new TrackingAsyncDisposeContextFactory(options, false, false), p).PagedListAsync(DistinctPositionalSelectSpec(), new PagingFilter { Page = 1, PageSize = 2 })).Pagination.TotalItems);

        // 6c. Assembly inspection: ParameterizedConstructorFinder and ContainsParameterizedConstructor exist ONLY on net10.0
        var efAsm = typeof(RepositoryBase<>).Assembly;
        var finderType = efAsm.GetType("OpenSpecification.EntityFrameworkCore.PagedQuery+ParameterizedConstructorFinder");
        var pagedQueryType = efAsm.GetType("OpenSpecification.EntityFrameworkCore.PagedQuery");
        var helperMethod = pagedQueryType?.GetMethod("ContainsParameterizedConstructor", BindingFlags.Static | BindingFlags.NonPublic);
#if NET10_0
        Check("assembly-net10-has-fallback", finderType is not null && helperMethod is not null, $"finder={finderType}, helper={helperMethod}");
#else
        Check("assembly-net11-compiled-out-fallback", pagedQueryType is not null && finderType is null && helperMethod is null, $"pagedQuery={pagedQueryType}, finder={finderType}, helper={helperMethod}");
#endif

        // 6d. Real SQL Server failure paths (0 SQL commands)
        var untranslatableSpec = new Specification<Store, CityCompanyRecord>();
        untranslatableSpec.Query
            .Where(s => QueryHelpers.UntranslatablePredicate(s.City))
            .Distinct()
            .Select(s => new CityCompanyRecord(s.City, s.CompanyId));

        sqlRecorder.Clear();
        Exception? untranslatableEx = null;
        try
        {
            await storeRepo.PagedListAsync(untranslatableSpec, new PagingFilter { Page = 1, PageSize = 2 });
        }
        catch (Exception ex)
        {
            untranslatableEx = ex;
        }
        Check("failure-untranslatable-positional-distinct",
            untranslatableEx is not null
            && untranslatableEx.GetType() == typeof(InvalidOperationException)
            && !untranslatableEx.Message.Contains("GroupBy", StringComparison.OrdinalIgnoreCase)
            && sqlRecorder.TotalCommands == 0,
            $"ex={untranslatableEx?.GetType().Name}: {untranslatableEx?.Message}, sql={sqlRecorder.TotalCommands}");

        var disposedDb = new ConfigureAwaitContext(options);
        var disposedRepo = new ScopedRepository<Store>(disposedDb);
        await disposedDb.DisposeAsync();
        sqlRecorder.Clear();
        Exception? disposedEx = null;
        try
        {
            await disposedRepo.PagedListAsync(DistinctPositionalSelectSpec(), new PagingFilter { Page = 1, PageSize = 2 });
        }
        catch (Exception ex)
        {
            disposedEx = ex;
        }
        Check("failure-disposed-dbcontext",
            disposedEx is ObjectDisposedException && sqlRecorder.TotalCommands == 0,
            $"ex={disposedEx?.GetType().Name}, sql={sqlRecorder.TotalCommands}");

        var skipSpec = new Specification<Store, CityCompanyRecord>();
        skipSpec.Query.Select(s => new CityCompanyRecord(s.City, s.CompanyId)).Distinct().Skip(1);
        sqlRecorder.Clear();
        Exception? skipEx = null;
        try
        {
            await storeRepo.PagedListAsync(skipSpec, new PagingFilter { Page = 1, PageSize = 2 });
        }
        catch (Exception ex)
        {
            skipEx = ex;
        }
        Check("failure-skip-positional-distinct",
            skipEx is ArgumentException ae && ae.ParamName == "specification" && sqlRecorder.TotalCommands == 0,
            $"ex={skipEx?.GetType().Name}({(skipEx as ArgumentException)?.ParamName}), sql={sqlRecorder.TotalCommands}");
    }

    // =========================================================================
    // 7. Non-breaking v12.0.0 async guard semantics (null spec returns faulted Task, does not throw synchronously)
    // =========================================================================
    {
        await using var db = new ConfigureAwaitContext(options);
        var repo = new ScopedRepository<Store>(db);
        var factoryRepo = new StoreFactoryRepository(new TrackingAsyncDisposeContextFactory(options, false, false));

        var t1 = repo.FirstOrDefaultAsync((ISpecification<Store>)null!);
        var t2 = factoryRepo.FirstOrDefaultAsync((ISpecification<Store>)null!);
        var t3 = db.Stores.FirstOrDefaultAsync((ISpecification<Store>)null!);
        Check("nonbreaking-faulted-task-guards",
            t1.IsFaulted && t1.Exception?.InnerException is ArgumentNullException
            && t2.IsFaulted && t2.Exception?.InnerException is ArgumentNullException
            && t3.IsFaulted && t3.Exception?.InnerException is ArgumentNullException,
            $"t1={t1.Status}, t2={t2.Status}, t3={t3.Status}");
    }
}
finally
{
    SqlConnection.ClearAllPools();
    await using var cleanupDb = new ConfigureAwaitContext(options);
    await cleanupDb.Database.EnsureDeletedAsync();
}

if (failures > 0)
{
    Console.WriteLine($"FAILED ({failures} checks failed)");
    return 1;
}

Console.WriteLine("ALL CHECKS PASSED");
return 0;

sealed record CityCompanyRecord(string? City, int CompanyId);
sealed record BucketSummaryRecord(int Count, string SizeBucket);

sealed class Country
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public List<Company> Companies { get; set; } = [];
}

sealed class Company
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int CountryId { get; set; }
    public Country Country { get; set; } = null!;
    public List<Store> Stores { get; set; } = [];
}

sealed class Store
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? City { get; set; }
    public int CompanyId { get; set; }
    public Company Company { get; set; } = null!;
}

class ConfigureAwaitContext(DbContextOptions<ConfigureAwaitContext> options) : DbContext(options)
{
    public DbSet<Country> Countries => Set<Country>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Store> Stores => Set<Store>();
}

sealed class YieldingSaveContext(DbContextOptions<ConfigureAwaitContext> options)
    : ConfigureAwaitContext(options)
{
    public int SaveCallCount { get; private set; }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveCallCount++;
        await YieldHelper.YieldToThreadPoolAsync().ConfigureAwait(false);
        return 1;
    }
}

sealed class YieldingSaveFactoryRepository(IDbContextFactory<ConfigureAwaitContext> factory, Store[] syncQueryItems)
    : ContextFactoryRepositoryBase<Store, ConfigureAwaitContext>(factory)
{
    private readonly ConfigurableAsyncQueryProvider _provider = new(syncQueryItems, yieldOnCount: false, yieldOnToList: false);
    public int SaveEnteredOnCapturedSyncContextCount { get; private set; }

    protected override IQueryable<Store> ApplySpecification(ISpecification<Store> specification, ConfigureAwaitContext dbContext, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
        => SpecificationEvaluator.GetQuery(new ConfigurableQueryable<Store>(_provider, syncQueryItems.AsQueryable().Expression), specification, stage);

    protected override async Task<int> SaveChangesAsync(ConfigureAwaitContext dbContext, CancellationToken cancellationToken = default)
    {
        if (SynchronizationContext.Current is BlockingSingleThreadSyncContext)
        {
            SaveEnteredOnCapturedSyncContextCount++;
        }

        await YieldHelper.YieldToThreadPoolAsync().ConfigureAwait(false);
        return 1;
    }
}

sealed class PumpingSingleThreadSyncContext : SynchronizationContext, IDisposable
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
    private int _postCount;
    public int PostCount => Volatile.Read(ref _postCount);

    public override void Post(SendOrPostCallback d, object? state)
    {
        Interlocked.Increment(ref _postCount);
        _queue.Add((d, state));
    }

    public T RunUntilCompleted<T>(Task<T> task)
    {
        task.ContinueWith(_ => _queue.CompleteAdding(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        foreach (var (callback, state) in _queue.GetConsumingEnumerable())
        {
            callback(state);
        }

        return task.GetAwaiter().GetResult();
    }

    public void Dispose() => _queue.Dispose();
}

sealed class AsyncDisposeContext(DbContextOptions<ConfigureAwaitContext> options, bool yieldOnDispose)
    : ConfigureAwaitContext(options)
{
    public bool IsDisposed { get; private set; }
    public bool WasEnteredOnCapturedSyncContext { get; private set; }

    public override async ValueTask DisposeAsync()
    {
        WasEnteredOnCapturedSyncContext = SynchronizationContext.Current is BlockingSingleThreadSyncContext;
        if (yieldOnDispose)
        {
            await YieldHelper.YieldToThreadPoolAsync().ConfigureAwait(false);
        }

        await base.DisposeAsync().ConfigureAwait(false);
        IsDisposed = true;
    }
}

static class QueryHelpers
{
    public static bool UntranslatablePredicate(string? value) => value?.Length > 0;
}

static class YieldHelper
{
    private static readonly AsyncLocal<GateState?> Current = new();

    public static IDisposable ArmGate(out Action release)
    {
        var previous = Current.Value;
        var state = new GateState();
        Current.Value = state;
        release = state.Release;
        return new Scope(previous, state);
    }

    public static Task YieldToThreadPoolAsync()
    {
        var state = Current.Value;
        if (state is not null && state.TryGetPendingTask(out var gatedTask))
        {
            return gatedTask;
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ThreadPool.UnsafeQueueUserWorkItem(_ => tcs.SetResult(), null);
        return tcs.Task;
    }

    private sealed class GateState
    {
        private readonly TaskCompletionSource _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _released;

        public bool TryGetPendingTask(out Task task)
        {
            if (Volatile.Read(ref _released) == 0)
            {
                task = _tcs.Task;
                return true;
            }

            task = Task.CompletedTask;
            return false;
        }

        public void Release()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                _tcs.TrySetResult();
            }
        }
    }

    private sealed class Scope(GateState? previous, GateState state) : IDisposable
    {
        public void Dispose()
        {
            state.Release();
            Current.Value = previous;
        }
    }
}

sealed class TrackingAsyncDisposeContextFactory(
    DbContextOptions<ConfigureAwaitContext> options,
    bool yieldOnCreate,
    bool yieldOnDispose,
    Store? preAttachEntity = null,
    Action? onSyncCreate = null) : IDbContextFactory<ConfigureAwaitContext>
{
    public List<AsyncDisposeContext> Made { get; } = [];

    public ConfigureAwaitContext CreateDbContext()
        => throw new InvalidOperationException("Synchronous CreateDbContext must not be called.");

    public Task<ConfigureAwaitContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!yieldOnCreate)
        {
            var ctx = CreateInstance();
            onSyncCreate?.Invoke();
            return Task.FromResult<ConfigureAwaitContext>(ctx);
        }

        return CreateAsync(cancellationToken);
    }

    private async Task<ConfigureAwaitContext> CreateAsync(CancellationToken cancellationToken)
    {
        await YieldHelper.YieldToThreadPoolAsync().ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return CreateInstance();
    }

    private AsyncDisposeContext CreateInstance()
    {
        var ctx = new AsyncDisposeContext(options, yieldOnDispose);
        if (preAttachEntity is not null)
        {
            ctx.Attach(new Store { Id = preAttachEntity.Id, Name = preAttachEntity.Name, City = preAttachEntity.City, CompanyId = preAttachEntity.CompanyId });
        }

        Made.Add(ctx);
        return ctx;
    }
}

sealed class ScopedRepository<T>(ConfigureAwaitContext db) : RepositoryBase<T>(db) where T : class;

sealed class DeferredScopedRepository<T>(ConfigureAwaitContext db) : RepositoryBase<T>(db) where T : class
{
    protected override bool AutoSaveChanges => false;
}

sealed class StoreFactoryRepository(IDbContextFactory<ConfigureAwaitContext> factory)
    : ContextFactoryRepositoryBase<Store, ConfigureAwaitContext>(factory);

sealed class SyncQueryYieldSaveRepository(ConfigureAwaitContext db, Store[] items) : RepositoryBase<Store>(db)
{
    private readonly ConfigurableAsyncQueryProvider _provider = new(items, yieldOnCount: false, yieldOnToList: false);
    public bool SaveEnteredOnCapturedSyncContext { get; private set; }

    protected override IQueryable<Store> ApplySpecification(ISpecification<Store> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
        => new ConfigurableQueryable<Store>(_provider, items.AsQueryable().Expression);

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveEnteredOnCapturedSyncContext = SynchronizationContext.Current is BlockingSingleThreadSyncContext;
        await YieldHelper.YieldToThreadPoolAsync().ConfigureAwait(false);
        return 1;
    }
}

sealed class SyncQueryAndSaveFactoryRepository(IDbContextFactory<ConfigureAwaitContext> factory, Store[] items)
    : ContextFactoryRepositoryBase<Store, ConfigureAwaitContext>(factory)
{
    private readonly ConfigurableAsyncQueryProvider _provider = new(items, yieldOnCount: false, yieldOnToList: false);

    protected override IQueryable<Store> ApplySpecification(ISpecification<Store> specification, ConfigureAwaitContext dbContext, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
        => SpecificationEvaluator.GetQuery(new ConfigurableQueryable<Store>(_provider, items.AsQueryable().Expression), specification, stage);

    protected override IQueryable<TResult> ApplySpecification<TResult>(ISpecification<Store, TResult> specification, ConfigureAwaitContext dbContext)
        => SpecificationEvaluator.GetQuery(new ConfigurableQueryable<Store>(_provider, items.AsQueryable().Expression), specification);

    protected override Task<int> SaveChangesAsync(ConfigureAwaitContext dbContext, CancellationToken cancellationToken = default)
        => Task.FromResult(1);
}

sealed class ThrowingApplySpecFactoryRepository(IDbContextFactory<ConfigureAwaitContext> factory)
    : ContextFactoryRepositoryBase<Store, ConfigureAwaitContext>(factory)
{
    protected override IQueryable<Store> ApplySpecification(ISpecification<Store> specification, ConfigureAwaitContext dbContext, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
        => throw new InvalidOperationException("Boom inside ApplySpecification");
}

sealed class ProviderOverrideRepository<T>(ConfigureAwaitContext db, ConfigurableAsyncQueryProvider provider)
    : RepositoryBase<T>(db) where T : class
{
    protected override IQueryable<T> ApplySpecification(ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
        => SpecificationEvaluator.GetQuery(new ConfigurableQueryable<T>(provider, provider.SourceExpressionFor<T>()), specification, stage);

    protected override IQueryable<TResult> ApplySpecification<TResult>(ISpecification<T, TResult> specification)
        => SpecificationEvaluator.GetQuery(new ConfigurableQueryable<T>(provider, provider.SourceExpressionFor<T>()), specification);
}

sealed class ProviderOverrideFactoryRepository<T>(IDbContextFactory<ConfigureAwaitContext> factory, ConfigurableAsyncQueryProvider provider)
    : ContextFactoryRepositoryBase<T, ConfigureAwaitContext>(factory) where T : class
{
    protected override IQueryable<T> ApplySpecification(ISpecification<T> specification, ConfigureAwaitContext dbContext, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
        => SpecificationEvaluator.GetQuery(new ConfigurableQueryable<T>(provider, provider.SourceExpressionFor<T>()), specification, stage);

    protected override IQueryable<TResult> ApplySpecification<TResult>(ISpecification<T, TResult> specification, ConfigureAwaitContext dbContext)
        => SpecificationEvaluator.GetQuery(new ConfigurableQueryable<T>(provider, provider.SourceExpressionFor<T>()), specification);
}

sealed class ConfigurableAsyncQueryProvider(
    Store[] stores,
    bool yieldOnCount = false,
    bool yieldOnToList = false,
    bool throwOnDistinctCount = false,
    bool yieldOnGroupByCount = false,
    string distinctCountErrorMessage = "Simulated Distinct().CountAsync() translation failure",
    int fallbackCountResult = 1) : IAsyncQueryProvider
{
    private readonly Company[] _companies = [new Company { Id = 1, Name = "Alpha", Stores = [.. stores] }];

    public int ExecuteCount { get; private set; }
    public int DistinctCountAttempts { get; private set; }
    public int GroupByFallbackCount { get; private set; }
    public bool ToListEnteredOnCapturedSyncContext { get; private set; }
    public bool GroupByFallbackEnteredOnCapturedSyncContext { get; private set; }

    public Expression SourceExpressionFor<T>()
        => typeof(T) == typeof(Store)
            ? stores.AsQueryable().Expression
            : _companies.AsQueryable().Expression;

    public IQueryable CreateQuery(Expression expression)
    {
        var elemType = expression.Type.GetGenericArguments()[0];
        return (IQueryable)Activator.CreateInstance(typeof(ConfigurableQueryable<>).MakeGenericType(elemType), this, expression)!;
    }

    public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
        => new ConfigurableQueryable<TElement>(this, expression);

    public object? Execute(Expression expression) => stores.AsQueryable().Provider.Execute(expression);
    public TResult Execute<TResult>(Expression expression) => stores.AsQueryable().Provider.Execute<TResult>(expression);

    public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
    {
        ExecuteCount++;

        if (expression is MethodCallExpression outerCall)
        {
            if (outerCall.Method.Name is "ExecuteDelete" or "ExecuteUpdate")
            {
                return (TResult)(object)Task.FromResult(1);
            }

            if (outerCall.Method.Name == "Count")
            {
                if (outerCall.Arguments.Count > 0 && outerCall.Arguments[0] is MethodCallExpression inner)
                {
                    if (inner.Method.Name == "Distinct")
                    {
                        DistinctCountAttempts++;
                        if (throwOnDistinctCount)
                        {
                            throw new InvalidOperationException(distinctCountErrorMessage);
                        }
                    }
                    else if (inner.Method.Name == "GroupBy" && throwOnDistinctCount)
                    {
                        GroupByFallbackCount++;
                        GroupByFallbackEnteredOnCapturedSyncContext = SynchronizationContext.Current is BlockingSingleThreadSyncContext;
                        if (yieldOnGroupByCount)
                        {
                            return (TResult)(object)ReturnAfterYieldAsync(fallbackCountResult);
                        }

                        return (TResult)(object)Task.FromResult(fallbackCountResult);
                    }
                }

                var countVal = stores.Length;
                return yieldOnCount
                    ? (TResult)(object)ReturnAfterYieldAsync(countVal)
                    : (TResult)(object)Task.FromResult(countVal);
            }

            if (outerCall.Method.Name == "Any")
            {
                return (TResult)(object)Task.FromResult(stores.Length > 0);
            }
        }

        // FirstOrDefault / SingleOrDefault etc.: evaluate against in-memory enumerable synchronously.
        var taskResultType = typeof(TResult).GetGenericArguments()[0];
        var syncValue = stores.AsQueryable().Provider.Execute(expression);
        var fromResult = typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(taskResultType);
        return (TResult)fromResult.Invoke(null, [syncValue])!;
    }

    public IEnumerator<TElement> ExecuteEnumerable<TElement>(Expression expression)
        => stores.AsQueryable().Provider.CreateQuery<TElement>(expression).GetEnumerator();

    public IAsyncEnumerator<TElement> CreateEnumerator<TElement>(Expression expression, CancellationToken cancellationToken)
    {
        ToListEnteredOnCapturedSyncContext = SynchronizationContext.Current is BlockingSingleThreadSyncContext;
        var data = stores.AsQueryable().Provider.CreateQuery<TElement>(expression).ToList();
        return new ConfigurableAsyncEnumerator<TElement>(data, yieldOnToList, cancellationToken);
    }

    private static async Task<int> ReturnAfterYieldAsync(int value)
    {
        await YieldHelper.YieldToThreadPoolAsync().ConfigureAwait(false);
        return value;
    }
}

sealed class ConfigurableQueryable<T>(ConfigurableAsyncQueryProvider provider, Expression expression)
    : IOrderedQueryable<T>, IAsyncEnumerable<T>
{
    public Type ElementType => typeof(T);
    public Expression Expression => expression;
    public IQueryProvider Provider => provider;

    public IEnumerator<T> GetEnumerator() => provider.ExecuteEnumerable<T>(expression);
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        => provider.CreateEnumerator<T>(expression, cancellationToken);
}

sealed class ConfigurableAsyncEnumerator<T>(List<T> items, bool yieldOnMoveNext, CancellationToken cancellationToken) : IAsyncEnumerator<T>
{
    private int _index = -1;

    public T Current => items[_index];

    public ValueTask<bool> MoveNextAsync()
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!yieldOnMoveNext)
        {
            _index++;
            return ValueTask.FromResult(_index < items.Count);
        }

        return MoveNextCoreAsync();
    }

    private async ValueTask<bool> MoveNextCoreAsync()
    {
        await YieldHelper.YieldToThreadPoolAsync().ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        _index++;
        return _index < items.Count;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

sealed class BlockingSingleThreadSyncContext : SynchronizationContext
{
    private int _postCount;
    private int _sendCount;
    private readonly ConcurrentQueue<string> _traces = new();

    public ManualResetEventSlim PostedSignal { get; } = new(false);
    public int PostCount => Volatile.Read(ref _postCount);
    public int SendCount => Volatile.Read(ref _sendCount);
    public string Summary => $"posts={PostCount}, sends={SendCount}" + (_traces.TryPeek(out var t) ? $", first={t}" : "");

    public override void Post(SendOrPostCallback d, object? state)
    {
        Interlocked.Increment(ref _postCount);
        var frames = Environment.StackTrace
            .Split('\n')
            .Skip(1)
            .Take(4)
            .Select(f => f.Trim());
        _traces.Enqueue(string.Join(" | ", frames));
        PostedSignal.Set();
    }

    public override void Send(SendOrPostCallback d, object? state)
    {
        Interlocked.Increment(ref _sendCount);
        PostedSignal.Set();
        throw new InvalidOperationException("Unexpected SynchronizationContext.Send");
    }
}

sealed record SyncRunResult<T>(
    bool Completed,
    bool Deadlocked,
    T? Value,
    Exception? Error,
    int PostCount,
    int SendCount,
    string SyncSummary)
{
    public bool Succeeded => Completed && !Deadlocked && Error is null && PostCount == 0 && SendCount == 0;

    public string Describe()
        => $"completed={Completed}, deadlocked={Deadlocked}, error={Error?.GetType().Name}({Error?.Message}), {SyncSummary}";
}

sealed class SqlRecorder : DbCommandInterceptor
{
    public List<string> Commands { get; } = [];
    public int TotalCommands => Commands.Count;
    public void Clear() => Commands.Clear();

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Commands.Add(command.CommandText);
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Commands.Add(command.CommandText);
        return base.ScalarExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Commands.Add(command.CommandText);
        return base.NonQueryExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }
}
