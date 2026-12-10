using System.Collections;
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Threading;
using Microsoft.EntityFrameworkCore.Query;
using OpenSpecification.Paging;

namespace Tests.Repositories;

[Collection("SharedCollection")]
public class Repository_ConfigureAwaitTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly TestFactory _factory = factory;

    [Fact]
    public async Task RepositoryBase_AllAsyncMethods_DoNotCaptureSynchronizationContextOrDeadlock()
    {
        var (alphaId, firstStoreId) = await SeedStoresAsync();
        var repo = new Repository<Store>(DbContext);

        AssertNoCapture(RunOnBlockingSyncContext(() => { DbContext.ChangeTracker.Clear(); return repo.GetByIdAsync(firstStoreId); }))
            .Value!.Id.Should().Be(firstStoreId);
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.FirstOrDefaultAsync(StoreByNameSpec("S1"))))
            .Value!.Name.Should().Be("S1");
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.FirstOrDefaultAsync(StoreNameByNameSpec("S1"))))
            .Value.Should().Be("S1");
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.SingleOrDefaultAsync(StoreByNameSpec("S2"))))
            .Value!.Name.Should().Be("S2");
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.SingleOrDefaultAsync(StoreNameByNameSpec("S2"))))
            .Value.Should().Be("S2");
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.ListAsync()))
            .Value.Should().HaveCount(8);
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.ListAsync(StoresWithPostProcessingSpec())))
            .Value.Should().HaveCount(2);
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.ListAsync(StoreNamesWithPostProcessingSpec())))
            .Value!.First().Should().Be("PP:S1");
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.CountAsync()))
            .Value.Should().Be(8);
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.CountAsync(StoreByNameSpec("S1"))))
            .Value.Should().Be(1);
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.CountAsync(DistinctPositionalSelectSpec())))
            .Value.Should().Be(5);
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.AnyAsync()))
            .Value.Should().BeTrue();
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.AnyAsync(StoreByNameSpec("S1"))))
            .Value.Should().BeTrue();
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.AnyAsync(DistinctPositionalSelectSpec())))
            .Value.Should().BeTrue();

        var paged = AssertNoCapture(RunOnBlockingSyncContext(() => repo.PagedListAsync(OrderedStoresSpec(), new PagingFilter { Page = 1, PageSize = 3 }))).Value!;
        paged.Pagination.TotalItems.Should().Be(8);
        paged.Items.Should().HaveCount(3);

        var pagedProj = AssertNoCapture(RunOnBlockingSyncContext(() => repo.PagedListAsync(DistinctPositionalSelectSpec(), new PagingFilter { Page = 1, PageSize = 2 }))).Value!;
        pagedProj.Pagination.TotalItems.Should().Be(5);
        pagedProj.Items.Should().HaveCount(2);

        // Real SQL Server DeleteRangeAsync(spec), ExecuteUpdateAsync, ExecuteDeleteAsync, and AutoSaveChanges == false
        // complete on a deadlocking BlockingSingleThreadSyncContext with 0 Post callbacks (DeleteRangeAsync(spec)'s
        // ToListAsync().ConfigureAwait(false) moves off SynchronizationContext before calling SaveChangesAsync).
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.DeleteRangeAsync(StoreByNameSpec("S8")))).Value.Should().Be(1);
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.ExecuteUpdateAsync(StoreByNameSpec("S6"), s => s.SetProperty(x => x.City, "PHX")))).Value.Should().Be(1);
        AssertNoCapture(RunOnBlockingSyncContext(() => repo.ExecuteDeleteAsync(StoreByNameSpec("S6")))).Value.Should().Be(1);

        // Isolate DeleteRangeAsync(spec)'s second await (SaveChangesAsync) when ToListAsync completes synchronously.
        await using var syncQueryDb = new TestDbContext(_factory.DbContextOptions);
        var syncQueryYieldSaveRepo = new SyncQueryYieldSaveRepository(syncQueryDb, [new Store { Id = 999, Name = "S7", CompanyId = alphaId }]);
        AssertNoCapture(RunOnBlockingSyncContext(() => syncQueryYieldSaveRepo.DeleteRangeAsync(StoreByNameSpec("S7")))).Value.Should().Be(1);
        syncQueryYieldSaveRepo.SaveEnteredOnCapturedSyncContext.Should().BeTrue();

        // Deferred AutoSaveChanges == false stages without calling SaveChangesAsync or capturing SynchronizationContext.
        var deferredRepo = new DeferredStoreRepository(DbContext);
        var deferredStore = new Store { Name = "Deferred1", City = "PDX", CompanyId = alphaId };
        AssertNoCapture(RunOnBlockingSyncContext(() => deferredRepo.AddAsync(deferredStore)));
        DbContext.Entry(deferredStore).State.Should().Be(EntityState.Added);
        DbContext.Entry(deferredStore).State = EntityState.Detached;

        // Isolate OpenSpecification's own awaits in SaveChangesAsync and all 7 change-tracked write methods
        // (AddAsync, AddRangeAsync, UpdateAsync, UpdateRangeAsync, DeleteAsync, DeleteRangeAsync(entities), SaveChangesAsync)
        // using a DbContext whose SaveChangesAsync yields on ThreadPool without EF Core's upstream StateManager
        // .ConfigureAwait(acceptAllChangesOnSuccess: true) capture.
        await using var yieldingSaveDb = new YieldingSaveTestDbContext(_factory.DbContextOptions);
        var yieldingSaveRepo = new Repository<Store>(yieldingSaveDb);
        var s1 = new Store { Id = 501, Name = "Y1", City = "BOS", CompanyId = alphaId };
        var sRange = new[]
        {
            new Store { Id = 502, Name = "Y2", City = "CHI", CompanyId = alphaId },
            new Store { Id = 503, Name = "Y3", City = "SEA", CompanyId = alphaId },
        };
        AssertNoCapture(RunOnBlockingSyncContext(() => yieldingSaveRepo.AddAsync(s1)));
        AssertNoCapture(RunOnBlockingSyncContext(() => yieldingSaveRepo.AddRangeAsync(sRange)));
        AssertNoCapture(RunOnBlockingSyncContext(() => yieldingSaveRepo.UpdateAsync(s1))).Value.Should().Be(1);
        AssertNoCapture(RunOnBlockingSyncContext(() => yieldingSaveRepo.UpdateRangeAsync(sRange))).Value.Should().Be(1);
        AssertNoCapture(RunOnBlockingSyncContext(() => yieldingSaveRepo.DeleteAsync(s1))).Value.Should().Be(1);
        AssertNoCapture(RunOnBlockingSyncContext(() => yieldingSaveRepo.DeleteRangeAsync(sRange))).Value.Should().Be(1);
        AssertNoCapture(RunOnBlockingSyncContext(() => yieldingSaveRepo.SaveChangesAsync())).Value.Should().Be(1);
        yieldingSaveDb.SaveCallCount.Should().Be(7);

        // Real SQL Server writes under a pumping single-threaded SynchronizationContext:
        // verify OpenSpecification adds 0 SynchronizationContext hops beyond EF Core's own SaveChangesAsync baseline.
        int baselinePosts;
        {
            var probeStore = new Store { Name = "BaselineProbe", City = "NYC", CompanyId = alphaId };
            DbContext.Stores.Add(probeStore);
            baselinePosts = RunOnPumpingSingleThreadSyncContext(() => DbContext.SaveChangesAsync()).PostCount;
        }

        var added = new Store { Name = "Added1", City = "BOS", CompanyId = alphaId };
        var pAdd = RunOnPumpingSingleThreadSyncContext(() => repo.AddAsync(added));
        pAdd.PostCount.Should().Be(baselinePosts);
        added.Id.Should().BeGreaterThan(0);

        var addedRange = new[]
        {
            new Store { Name = "Added2", City = "CHI", CompanyId = alphaId },
            new Store { Name = "Added3", City = "SEA", CompanyId = alphaId },
        };
        RunOnPumpingSingleThreadSyncContext(() => repo.AddRangeAsync(addedRange)).PostCount.Should().Be(baselinePosts);
        addedRange.Should().OnlyContain(s => s.Id > 0);

        added.City = "MIA";
        var pUpdate = RunOnPumpingSingleThreadSyncContext(() => repo.UpdateAsync(added));
        pUpdate.PostCount.Should().Be(baselinePosts);
        pUpdate.Value.Should().Be(1);

        addedRange[0].City = "DEN";
        addedRange[1].City = "AUS";
        var pUpdateRange = RunOnPumpingSingleThreadSyncContext(() => repo.UpdateRangeAsync(addedRange));
        pUpdateRange.PostCount.Should().Be(baselinePosts);
        pUpdateRange.Value.Should().Be(2);

        RunOnPumpingSingleThreadSyncContext(() => repo.DeleteAsync(added)).PostCount.Should().Be(baselinePosts);
        RunOnPumpingSingleThreadSyncContext(() => repo.DeleteRangeAsync(addedRange)).PostCount.Should().Be(baselinePosts);

        AssertNoCapture(RunOnBlockingSyncContext(() => deferredRepo.AddAsync(deferredStore)));
        var pDeferredSave = RunOnPumpingSingleThreadSyncContext(() => deferredRepo.SaveChangesAsync());
        pDeferredSave.PostCount.Should().Be(baselinePosts);
        pDeferredSave.Value.Should().Be(1);
        deferredStore.Id.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task DbSetExtensions_AllAsyncMethods_DoNotCaptureSynchronizationContextOrDeadlock()
    {
        await SeedStoresAsync();

        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.ToListAsync(StoresWithPostProcessingSpec())))
            .Value.Should().HaveCount(2);
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.ToListAsync(StoreNamesWithPostProcessingSpec())))
            .Value!.First().Should().Be("PP:S1");
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.ToEnumerableAsync(StoresWithPostProcessingSpec())))
            .Value.Should().HaveCount(2);
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.ToEnumerableAsync(StoreNamesWithPostProcessingSpec())))
            .Value.Should().HaveCount(8);
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.FirstOrDefaultAsync(StoreByNameSpec("S1"))))
            .Value!.Name.Should().Be("S1");
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.FirstOrDefaultAsync(StoreNameByNameSpec("S1"))))
            .Value.Should().Be("S1");
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.SingleOrDefaultAsync(StoreByNameSpec("S2"))))
            .Value!.Name.Should().Be("S2");
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.SingleOrDefaultAsync(StoreNameByNameSpec("S2"))))
            .Value.Should().Be("S2");
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.CountAsync(StoreByNameSpec("S1"))))
            .Value.Should().Be(1);
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.CountAsync(DistinctPositionalSelectSpec())))
            .Value.Should().Be(5);
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.AnyAsync(StoreByNameSpec("S1"))))
            .Value.Should().BeTrue();
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.AnyAsync(DistinctPositionalSelectSpec())))
            .Value.Should().BeTrue();
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.ToPagedListAsync(OrderedStoresSpec(), new PagingFilter { Page = 1, PageSize = 3 })))
            .Value!.Items.Should().HaveCount(3);
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.ToPagedListAsync(OrderedStoresSpec(), new PagingFilter { Page = 2, PageSize = 3 }, PaginationSettings.Default)))
            .Value!.Items.Should().HaveCount(3);
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.ToPagedListAsync(DistinctPositionalSelectSpec(), new PagingFilter { Page = 1, PageSize = 2 })))
            .Value!.Pagination.TotalItems.Should().Be(5);
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.ToPagedListAsync(DistinctPositionalSelectSpec(), new PagingFilter { Page = 2, PageSize = 2 }, PaginationSettings.Default)))
            .Value!.Items.Should().HaveCount(2);
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.ExecuteUpdateAsync(StoreByNameSpec("S8"), s => s.SetProperty(x => x.City, "ATL"))))
            .Value.Should().Be(1);
        AssertNoCapture(RunOnBlockingSyncContext(() => DbContext.Stores.ExecuteDeleteAsync(StoreByNameSpec("S8"))))
            .Value.Should().Be(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ContextFactoryRepository_AllPublicMethods_DoNotCaptureSynchronizationContextOrDeadlock(bool yieldOnCreate)
    {
        var (alphaId, firstStoreId) = await SeedStoresAsync();
        var contextFactory = new AsyncDisposeContextFactory(_factory.DbContextOptions, yieldOnCreate, yieldOnDispose: true);
        var repo = new StoreFactoryRepository(contextFactory);

        T AssertDisposed<T>(SyncRunResult<T> result)
        {
            AssertNoCapture(result);
            contextFactory.Made.Should().OnlyContain(c => c.IsDisposed);
            contextFactory.Made.Clear();
            return result.Value!;
        }

        AssertDisposed(RunOnBlockingSyncContext(() => repo.GetByIdAsync(firstStoreId)))!.Id.Should().Be(firstStoreId);
        AssertDisposed(RunOnBlockingSyncContext(() => repo.FirstOrDefaultAsync(StoreByNameSpec("S1"))))!.Name.Should().Be("S1");
        AssertDisposed(RunOnBlockingSyncContext(() => repo.FirstOrDefaultAsync(StoreNameByNameSpec("S1")))).Should().Be("S1");
        AssertDisposed(RunOnBlockingSyncContext(() => repo.SingleOrDefaultAsync(StoreByNameSpec("S2"))))!.Name.Should().Be("S2");
        AssertDisposed(RunOnBlockingSyncContext(() => repo.SingleOrDefaultAsync(StoreNameByNameSpec("S2")))).Should().Be("S2");
        AssertDisposed(RunOnBlockingSyncContext(() => repo.ListAsync())).Should().HaveCount(8);
        AssertDisposed(RunOnBlockingSyncContext(() => repo.ListAsync(StoresWithPostProcessingSpec()))).Should().HaveCount(2);
        AssertDisposed(RunOnBlockingSyncContext(() => repo.ListAsync(StoreNamesWithPostProcessingSpec())))[0].Should().Be("PP:S1");
        AssertDisposed(RunOnBlockingSyncContext(() => repo.CountAsync())).Should().Be(8);
        AssertDisposed(RunOnBlockingSyncContext(() => repo.CountAsync(StoreByNameSpec("S1")))).Should().Be(1);
        AssertDisposed(RunOnBlockingSyncContext(() => repo.CountAsync(DistinctPositionalSelectSpec()))).Should().Be(5);
        AssertDisposed(RunOnBlockingSyncContext(() => repo.AnyAsync())).Should().BeTrue();
        AssertDisposed(RunOnBlockingSyncContext(() => repo.AnyAsync(StoreByNameSpec("S1")))).Should().BeTrue();
        AssertDisposed(RunOnBlockingSyncContext(() => repo.AnyAsync(DistinctPositionalSelectSpec()))).Should().BeTrue();
        AssertDisposed(RunOnBlockingSyncContext(() => repo.PagedListAsync(OrderedStoresSpec(), new PagingFilter { Page = 1, PageSize = 3 }))).Items.Should().HaveCount(3);
        AssertDisposed(RunOnBlockingSyncContext(() => repo.PagedListAsync(DistinctPositionalSelectSpec(), new PagingFilter { Page = 1, PageSize = 2 }))).Pagination.TotalItems.Should().Be(5);

        AssertDisposed(RunStreamOnBlockingSyncContext(() => repo.AsAsyncEnumerable(OrderedStoresSpec()))).Should().HaveCount(8);
        AssertDisposed(RunStreamOnBlockingSyncContext(() => repo.AsAsyncEnumerable(OrderedStoresSpec()), breakAfter: 2)).Should().HaveCount(2);
        AssertDisposed(RunStreamOnBlockingSyncContext(() => repo.AsAsyncEnumerable(OrderedStoreNamesSpec()))).Should().HaveCount(8);
        AssertDisposed(RunStreamOnBlockingSyncContext(() => repo.AsAsyncEnumerable(OrderedStoreNamesSpec()), breakAfter: 1)).Should().HaveCount(1);

        using (var canceledCts = new CancellationTokenSource())
        {
            canceledCts.Cancel();
            var cancelRes = RunStreamOnBlockingSyncContext(() => repo.AsAsyncEnumerable(OrderedStoresSpec()), cancellationToken: canceledCts.Token);
            cancelRes.Completed.Should().BeTrue(cancelRes.Describe());
            cancelRes.Deadlocked.Should().BeFalse(cancelRes.Describe());
            cancelRes.PostCount.Should().Be(0, cancelRes.Describe());
            cancelRes.Error.Should().BeAssignableTo<OperationCanceledException>();
            contextFactory.Made.Should().BeEmpty();
            contextFactory.Made.Clear();
        }

        // Live cancellation after the first item verifies cancellation-path disposal on a created DbContext.
        void AssertLiveStreamCancel<T>(string label, Func<IAsyncEnumerable<T>> stream)
        {
            using var liveCts = new CancellationTokenSource();
            var res = RunStreamOnBlockingSyncContext(stream, cancellationToken: liveCts.Token, onItem: liveCts.Cancel);
            res.Completed.Should().BeTrue($"{label}: {res.Describe()}");
            res.Deadlocked.Should().BeFalse($"{label}: {res.Describe()}");
            res.PostCount.Should().Be(0, $"{label}: {res.Describe()}");
            res.SendCount.Should().Be(0, $"{label}: {res.Describe()}");
            res.Value.Should().ContainSingle(label);
            res.Error.Should().BeAssignableTo<OperationCanceledException>(label);
            contextFactory.Made.Should().ContainSingle(label).Which.IsDisposed.Should().BeTrue(label);
            contextFactory.Made.Clear();
        }

        AssertLiveStreamCancel("AsAsyncEnumerable(entity, live-cancel)", () => repo.AsAsyncEnumerable(OrderedStoresSpec()));
        AssertLiveStreamCancel("AsAsyncEnumerable(proj, live-cancel)", () => repo.AsAsyncEnumerable(OrderedStoreNamesSpec()));

        AssertDisposed(RunOnBlockingSyncContext(() => repo.DeleteRangeAsync(StoreByNameSpec("S8")))).Should().Be(1);
        AssertDisposed(RunOnBlockingSyncContext(() => repo.ExecuteUpdateAsync(StoreByNameSpec("S7"), s => s.SetProperty(x => x.City, "PHX")))).Should().Be(1);
        AssertDisposed(RunOnBlockingSyncContext(() => repo.ExecuteDeleteAsync(StoreByNameSpec("S7")))).Should().Be(1);

        if (yieldOnCreate)
        {
            // When CreateDbContextAsync yields, ConfigureAwait(false) leaves SynchronizationContext before SaveChangesAsync,
            // so even real SQL Server change-tracked writes complete on BlockingSingleThreadSyncContext with 0 Posts.
            var added = new Store { Name = "FAdded1", City = "BOS", CompanyId = alphaId };
            AssertDisposed(RunOnBlockingSyncContext(() => repo.AddAsync(added))).Id.Should().BeGreaterThan(0);

            var addedRange = new[]
            {
                new Store { Name = "FAdded2", City = "CHI", CompanyId = alphaId },
                new Store { Name = "FAdded3", City = "SEA", CompanyId = alphaId },
            };
            AssertDisposed(RunOnBlockingSyncContext(() => repo.AddRangeAsync(addedRange)));
            addedRange.Should().OnlyContain(s => s.Id > 0);

            added.City = "MIA";
            AssertDisposed(RunOnBlockingSyncContext(() => repo.UpdateAsync(added))).Should().Be(1);

            addedRange[0].City = "DEN";
            addedRange[1].City = "AUS";
            AssertDisposed(RunOnBlockingSyncContext(() => repo.UpdateRangeAsync(addedRange))).Should().Be(2);

            AssertDisposed(RunOnBlockingSyncContext(() => repo.DeleteAsync(added))).Should().Be(1);
            AssertDisposed(RunOnBlockingSyncContext(() => repo.DeleteRangeAsync(addedRange))).Should().Be(2);
        }
        else
        {
            // When CreateDbContextAsync completes synchronously, isolate ContextFactoryRepositoryBase's own
            // `await SaveChangesAsync(dbContext, ct).ConfigureAwait(false)` across all 7 change-tracked write
            // methods (including DeleteRangeAsync(spec) with synchronous ToListAsync) using a yielding SaveChangesAsync hook.
            var yieldSaveRepo = new YieldingSaveFactoryRepository(contextFactory, [new Store { Id = 607, Name = "FY7", CompanyId = alphaId }]);
            AssertDisposed(RunOnBlockingSyncContext(() => yieldSaveRepo.AddAsync(new Store { Id = 601, Name = "FY1", CompanyId = alphaId })));
            AssertDisposed(RunOnBlockingSyncContext(() => yieldSaveRepo.AddRangeAsync([new Store { Id = 602, Name = "FY2", CompanyId = alphaId }])));
            AssertDisposed(RunOnBlockingSyncContext(() => yieldSaveRepo.UpdateAsync(new Store { Id = 603, Name = "FY3", CompanyId = alphaId }))).Should().Be(1);
            AssertDisposed(RunOnBlockingSyncContext(() => yieldSaveRepo.UpdateRangeAsync([new Store { Id = 604, Name = "FY4", CompanyId = alphaId }]))).Should().Be(1);
            AssertDisposed(RunOnBlockingSyncContext(() => yieldSaveRepo.DeleteAsync(new Store { Id = 605, Name = "FY5", CompanyId = alphaId }))).Should().Be(1);
            AssertDisposed(RunOnBlockingSyncContext(() => yieldSaveRepo.DeleteRangeAsync([new Store { Id = 606, Name = "FY6", CompanyId = alphaId }]))).Should().Be(1);
            AssertDisposed(RunOnBlockingSyncContext(() => yieldSaveRepo.DeleteRangeAsync(OrderedStoresSpec()))).Should().Be(1);
            yieldSaveRepo.SaveEnteredOnCapturedSyncContextCount.Should().Be(7);
        }

        var singleFail = RunOnBlockingSyncContext(() => repo.SingleOrDefaultAsync(OrderedStoresSpec()));
        singleFail.Completed.Should().BeTrue(singleFail.Describe());
        singleFail.Deadlocked.Should().BeFalse(singleFail.Describe());
        singleFail.PostCount.Should().Be(0, singleFail.Describe());
        singleFail.Error.Should().BeOfType<InvalidOperationException>();
        contextFactory.Made.Should().ContainSingle().Which.IsDisposed.Should().BeTrue();
    }

    [Fact]
    public void ContextFactoryRepository_AllAwaitUsingDisposals_DoNotCaptureSynchronizationContextOrDeadlock()
    {
        var cachedStore = new Store { Id = 42, Name = "CachedStore", City = "NYC", CompanyId = 1 };
        var queryStores = new[]
        {
            new Store { Id = 43, Name = "CachedStore", City = "NYC", CompanyId = 1 },
            new Store { Id = 44, Name = "SecondStore", City = "LA", CompanyId = 1 },
        };
        var contextFactory = new AsyncDisposeContextFactory(_factory.DbContextOptions, yieldOnCreate: false, yieldOnDispose: true, preAttachEntity: cachedStore);
        var syncRepo = new SyncQueryAndSaveFactoryRepository(contextFactory, queryStores);

        void AssertDisposeNoCapture<T>(SyncRunResult<T> result, string label)
        {
            AssertNoCapture(result, label);
            var made = contextFactory.Made.Should().ContainSingle(label).Subject;
            made.WasEnteredOnCapturedSyncContext.Should().BeTrue($"{label} must reach DisposeAsync while BlockingSingleThreadSyncContext is still active");
            made.IsDisposed.Should().BeTrue(label);
            contextFactory.Made.Clear();
        }

        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.GetByIdAsync(42)), "GetByIdAsync");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.FirstOrDefaultAsync(StoreByNameSpec("CachedStore"))), "FirstOrDefaultAsync(entity)");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.FirstOrDefaultAsync(StoreNameByNameSpec("CachedStore"))), "FirstOrDefaultAsync(proj)");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.SingleOrDefaultAsync(StoreByNameSpec("CachedStore"))), "SingleOrDefaultAsync(entity)");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.SingleOrDefaultAsync(StoreNameByNameSpec("CachedStore"))), "SingleOrDefaultAsync(proj)");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.ListAsync(OrderedStoresSpec())), "ListAsync(entity)");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.ListAsync(OrderedStoreNamesSpec())), "ListAsync(proj)");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.CountAsync(OrderedStoresSpec())), "CountAsync(entity)");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.CountAsync(OrderedStoreNamesSpec())), "CountAsync(proj)");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.AnyAsync(OrderedStoresSpec())), "AnyAsync(entity)");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.AnyAsync(OrderedStoreNamesSpec())), "AnyAsync(proj)");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.PagedListAsync(OrderedStoresSpec(), new PagingFilter { Page = 1, PageSize = 2 })), "PagedListAsync(entity)");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.PagedListAsync(OrderedStoreNamesSpec(), new PagingFilter { Page = 1, PageSize = 2 })), "PagedListAsync(proj)");
        AssertDisposeNoCapture(RunStreamOnBlockingSyncContext(() => syncRepo.AsAsyncEnumerable(OrderedStoresSpec())), "AsAsyncEnumerable(entity, full)");
        AssertDisposeNoCapture(RunStreamOnBlockingSyncContext(() => syncRepo.AsAsyncEnumerable(OrderedStoresSpec()), breakAfter: 1), "AsAsyncEnumerable(entity, break)");
        AssertDisposeNoCapture(RunStreamOnBlockingSyncContext(() => syncRepo.AsAsyncEnumerable(OrderedStoreNamesSpec())), "AsAsyncEnumerable(proj, full)");
        AssertDisposeNoCapture(RunStreamOnBlockingSyncContext(() => syncRepo.AsAsyncEnumerable(OrderedStoreNamesSpec()), breakAfter: 1), "AsAsyncEnumerable(proj, break)");

        void AssertPhase3LiveCancel<T>(string label, Func<IAsyncEnumerable<T>> stream)
        {
            using var liveCts = new CancellationTokenSource();
            var res = RunStreamOnBlockingSyncContext(stream, cancellationToken: liveCts.Token, onItem: liveCts.Cancel);
            res.Completed.Should().BeTrue($"{label}: {res.Describe()}");
            res.Deadlocked.Should().BeFalse($"{label}: {res.Describe()}");
            res.PostCount.Should().Be(0, $"{label}: {res.Describe()}");
            res.SendCount.Should().Be(0, $"{label}: {res.Describe()}");
            res.Value.Should().ContainSingle(label);
            res.Error.Should().BeAssignableTo<OperationCanceledException>(label);
            var made = contextFactory.Made.Should().ContainSingle(label).Subject;
            made.WasEnteredOnCapturedSyncContext.Should().BeTrue(label);
            made.IsDisposed.Should().BeTrue(label);
            contextFactory.Made.Clear();
        }

        AssertPhase3LiveCancel("AsAsyncEnumerable(entity, live-cancel)", () => syncRepo.AsAsyncEnumerable(OrderedStoresSpec()));
        AssertPhase3LiveCancel("AsAsyncEnumerable(proj, live-cancel)", () => syncRepo.AsAsyncEnumerable(OrderedStoreNamesSpec()));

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
                timed.Completed.Should().BeFalse(timed.Describe());
                timed.Deadlocked.Should().BeTrue(timed.Describe());
                timed.Error.Should().BeOfType<TimeoutException>();
            }
            finally
            {
                release.SetResult();
                contextFactory.Made.Clear();
            }
        }
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.AddAsync(new Store { Id = 100, Name = "X", CompanyId = 1 })), "AddAsync");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.AddRangeAsync([new Store { Id = 101, Name = "Y", CompanyId = 1 }])), "AddRangeAsync");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.UpdateAsync(new Store { Id = 102, Name = "Z", CompanyId = 1 })), "UpdateAsync");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.UpdateRangeAsync([new Store { Id = 103, Name = "W", CompanyId = 1 }])), "UpdateRangeAsync");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.DeleteAsync(new Store { Id = 104, Name = "D", CompanyId = 1 })), "DeleteAsync");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.DeleteRangeAsync([new Store { Id = 105, Name = "DE", CompanyId = 1 }])), "DeleteRangeAsync(entities)");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.DeleteRangeAsync(OrderedStoresSpec())), "DeleteRangeAsync(spec)");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.ExecuteDeleteAsync(OrderedStoresSpec())), "ExecuteDeleteAsync");
        AssertDisposeNoCapture(RunOnBlockingSyncContext(() => syncRepo.ExecuteUpdateAsync(OrderedStoresSpec(), s => s.SetProperty(x => x.City, "OK"))), "ExecuteUpdateAsync");

        void AssertCancelDispose<T>(string label, Func<StoreFactoryRepository, CancellationToken, Task<T>> call)
        {
            using var cts = new CancellationTokenSource();
            var f = new AsyncDisposeContextFactory(_factory.DbContextOptions, yieldOnCreate: false, yieldOnDispose: true, onSyncCreate: () => cts.Cancel());
            var r = new StoreFactoryRepository(f);
            var res = RunOnBlockingSyncContext(() => call(r, cts.Token));
            res.Completed.Should().BeTrue($"{label}: {res.Describe()}");
            res.Deadlocked.Should().BeFalse($"{label}: {res.Describe()}");
            res.PostCount.Should().Be(0, $"{label}: {res.Describe()}");
            res.Error.Should().BeAssignableTo<OperationCanceledException>(label);
            var made = f.Made.Should().ContainSingle(label).Subject;
            made.WasEnteredOnCapturedSyncContext.Should().BeTrue(label);
            made.IsDisposed.Should().BeTrue(label);
        }

        AssertCancelDispose("ListAsync()", (r, ct) => r.ListAsync(ct));
        AssertCancelDispose("CountAsync()", (r, ct) => r.CountAsync(ct));
        AssertCancelDispose("AnyAsync()", (r, ct) => r.AnyAsync(ct));

        // Exception mid-query inside AsAsyncEnumerableCore disposes without capturing SynchronizationContext.
        var throwFactory = new AsyncDisposeContextFactory(_factory.DbContextOptions, yieldOnCreate: false, yieldOnDispose: true);
        var throwRepo = new ThrowingApplySpecFactoryRepository(throwFactory);
        var streamFail = RunStreamOnBlockingSyncContext(() => throwRepo.AsAsyncEnumerable(OrderedStoresSpec()));
        streamFail.Completed.Should().BeTrue(streamFail.Describe());
        streamFail.Deadlocked.Should().BeFalse(streamFail.Describe());
        streamFail.PostCount.Should().Be(0, streamFail.Describe());
        streamFail.Error.Should().BeOfType<InvalidOperationException>();
        var throwMade = throwFactory.Made.Should().ContainSingle().Subject;
        throwMade.WasEnteredOnCapturedSyncContext.Should().BeTrue();
        throwMade.IsDisposed.Should().BeTrue();
    }

    [Fact]
    public void PagedQuery_CountPageAndNet10FallbackAwaits_DoNotCaptureSynchronizationContextOrDeadlock()
    {
        var items = new[] { new Store { Id = 1, Name = "S1", City = "NYC", CompanyId = 1 } };

        // 1. Yield on countTask only
        var yieldCountProvider = new ConfigurableAsyncQueryProvider(items, yieldOnCount: true, yieldOnToList: false);
        var yieldCountRepo = new ProviderOverrideRepository(DbContext, yieldCountProvider);
        var rCount = AssertNoCapture(RunOnBlockingSyncContext(() => yieldCountRepo.PagedListAsync(OrderedStoresSpec(), new PagingFilter { Page = 1, PageSize = 2 })));
        rCount.Value!.Pagination.TotalItems.Should().Be(1);

        // 2. Sync countTask, yield on page ToListAsync only
        var yieldPageProvider = new ConfigurableAsyncQueryProvider(items, yieldOnCount: false, yieldOnToList: true);
        var yieldPageRepo = new ProviderOverrideRepository(DbContext, yieldPageProvider);
        var rPage = AssertNoCapture(RunOnBlockingSyncContext(() => yieldPageRepo.PagedListAsync(OrderedStoresSpec(), new PagingFilter { Page = 1, PageSize = 2 })));
        rPage.Value!.Items.Should().HaveCount(1);
        yieldPageProvider.ToListEnteredOnCapturedSyncContext.Should().BeTrue();

#if NET10_0
        // 3. net10.0: yield on primary Distinct().CountAsync()
        var yieldDistinctProvider = new ConfigurableAsyncQueryProvider(items, yieldOnCount: true);
        var yieldDistinctRepo = new ProviderOverrideRepository(DbContext, yieldDistinctProvider);
        AssertNoCapture(RunOnBlockingSyncContext(() => yieldDistinctRepo.CountAsync(DistinctPositionalSelectSpec())))
            .Value.Should().Be(1);

        // 4. net10.0: sync throw on Distinct().CountAsync(), yield on GroupBy(x => x).CountAsync() fallback
        var yieldFallbackProvider = new ConfigurableAsyncQueryProvider(items, throwOnDistinctCount: true, yieldOnGroupByCount: true, fallbackCountResult: 5);
        var yieldFallbackRepo = new ProviderOverrideRepository(DbContext, yieldFallbackProvider);
        AssertNoCapture(RunOnBlockingSyncContext(() => yieldFallbackRepo.CountAsync(DistinctPositionalSelectSpec())))
            .Value.Should().Be(5);
        yieldFallbackProvider.GroupByFallbackEnteredOnCapturedSyncContext.Should().BeTrue();
#endif
    }

    [Fact]
    public void AsyncNullGuards_StillReturnFaultedTasks_WithoutThrowingSynchronously()
    {
        var repo = new Repository<Store>(DbContext);
        var factoryRepo = new StoreFactoryRepository(new AsyncDisposeContextFactory(_factory.DbContextOptions, false, false));

        var t1 = repo.FirstOrDefaultAsync((ISpecification<Store>)null!);
        var t2 = factoryRepo.FirstOrDefaultAsync((ISpecification<Store>)null!);
        var t3 = DbContext.Stores.FirstOrDefaultAsync((ISpecification<Store>)null!);

        t1.IsFaulted.Should().BeTrue();
        t1.Exception!.InnerException.Should().BeOfType<ArgumentNullException>();
        t2.IsFaulted.Should().BeTrue();
        t2.Exception!.InnerException.Should().BeOfType<ArgumentNullException>();
        t3.IsFaulted.Should().BeTrue();
        t3.Exception!.InnerException.Should().BeOfType<ArgumentNullException>();
    }

    private async Task<(int AlphaId, int FirstStoreId)> SeedStoresAsync()
    {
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

        await SeedRangeAsync([alpha, beta]);
        var firstStoreId = await DbContext.Stores.OrderBy(s => s.Id).Select(s => s.Id).FirstAsync();
        return (alpha.Id, firstStoreId);
    }

    private static SyncRunResult<T> AssertNoCapture<T>(SyncRunResult<T> result, string because = "")
    {
        var detail = string.IsNullOrEmpty(because) ? result.Describe() : $"{because}: {result.Describe()}";
        result.Completed.Should().BeTrue(detail);
        result.Deadlocked.Should().BeFalse(detail);
        result.Error.Should().BeNull(detail);
        result.PostCount.Should().Be(0, detail);
        result.SendCount.Should().Be(0, detail);
        return result;
    }

    private static (T Value, int PostCount) RunOnPumpingSingleThreadSyncContext<T>(Func<Task<T>> operation)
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

    private static SyncRunResult<T> RunOnBlockingSyncContext<T>(Func<Task<T>> operation)
    {
        var ctx = new BlockingSingleThreadSyncContext();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(ctx);
        try
        {
            Task<T> task;
            using (YieldGate.Arm(out var release))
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
                return new SyncRunResult<T>(true, false, task.GetAwaiter().GetResult(), null, ctx.PostCount, ctx.SendCount, ctx.Summary);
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

    private static SyncRunResult<List<T>> RunStreamOnBlockingSyncContext<T>(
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
                    using (YieldGate.Arm(out var releaseMove))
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
                    using (YieldGate.Arm(out var releaseDispose))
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

    private static Specification<Store> StoreByNameSpec(string name)
        => Specification.For<Store>(q => q.Where(s => s.Name == name));

    private static Specification<Store, string> StoreNameByNameSpec(string name)
        => Specification.For<Store, string>(q => q.Where(s => s.Name == name).Select(s => s.Name!));

    private static Specification<Store> OrderedStoresSpec()
        => Specification.For<Store>(q => q.OrderBy(s => s.Name));

    private static Specification<Store, string> OrderedStoreNamesSpec()
        => Specification.For<Store, string>(q => q.OrderBy(s => s.Name).Select(s => s.Name!));

    private static Specification<Store> StoresWithPostProcessingSpec()
        => Specification.For<Store>(q => q.OrderBy(s => s.Name).PostProcessingAction(xs => xs.Take(2)));

    private static Specification<Store, string> StoreNamesWithPostProcessingSpec()
        => Specification.For<Store, string>(q => q.OrderBy(s => s.Name).Select(s => s.Name!).PostProcessingAction(xs => xs.Select(n => $"PP:{n}")));

    private static Specification<Store, CityCompanyRecord> DistinctPositionalSelectSpec()
    {
        var spec = new Specification<Store, CityCompanyRecord>();
        spec.Query.Distinct().Select(s => new CityCompanyRecord(s.City, s.CompanyId));
        return spec;
    }

    private sealed record CityCompanyRecord(string? City, int CompanyId);

    private static Task YieldToThreadPoolAsync() => YieldGate.WaitAsync();

    private static class YieldGate
    {
        private static readonly AsyncLocal<GateState?> Current = new();

        public static IDisposable Arm(out Action release)
        {
            var previous = Current.Value;
            var state = new GateState();
            Current.Value = state;
            release = state.Release;
            return new Scope(previous, state);
        }

        public static Task WaitAsync()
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

    private sealed class YieldingSaveTestDbContext(DbContextOptions options) : TestDbContext(options)
    {
        public int SaveCallCount { get; private set; }

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveCallCount++;
            await YieldToThreadPoolAsync().ConfigureAwait(false);
            return 1;
        }
    }

    private sealed class YieldingSaveFactoryRepository(IDbContextFactory<TestDbContext> dbContextFactory, Store[] syncQueryItems)
        : ContextFactoryRepositoryBase<Store, TestDbContext>(dbContextFactory)
    {
        private readonly ConfigurableAsyncQueryProvider _provider = new(syncQueryItems);
        public int SaveEnteredOnCapturedSyncContextCount { get; private set; }

        protected override IQueryable<Store> ApplySpecification(ISpecification<Store> specification, TestDbContext dbContext, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
            => SpecificationEvaluator.GetQuery(new ConfigurableQueryable<Store>(_provider, syncQueryItems.AsQueryable().Expression), specification, stage);

        protected override async Task<int> SaveChangesAsync(TestDbContext dbContext, CancellationToken cancellationToken = default)
        {
            if (SynchronizationContext.Current is BlockingSingleThreadSyncContext)
            {
                SaveEnteredOnCapturedSyncContextCount++;
            }

            await YieldToThreadPoolAsync().ConfigureAwait(false);
            return 1;
        }
    }

    private sealed class PumpingSingleThreadSyncContext : SynchronizationContext, IDisposable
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

    private sealed class AsyncDisposeTestDbContext(DbContextOptions options, bool yieldOnDispose) : TestDbContext(options)
    {
        public bool IsDisposed { get; private set; }
        public bool WasEnteredOnCapturedSyncContext { get; private set; }

        public override async ValueTask DisposeAsync()
        {
            WasEnteredOnCapturedSyncContext = SynchronizationContext.Current is BlockingSingleThreadSyncContext;
            if (yieldOnDispose)
            {
                await YieldToThreadPoolAsync().ConfigureAwait(false);
            }

            await base.DisposeAsync().ConfigureAwait(false);
            IsDisposed = true;
        }
    }

    private sealed class AsyncDisposeContextFactory(
        DbContextOptions options,
        bool yieldOnCreate,
        bool yieldOnDispose,
        Store? preAttachEntity = null,
        Action? onSyncCreate = null) : IDbContextFactory<TestDbContext>
    {
        public List<AsyncDisposeTestDbContext> Made { get; } = [];

        public TestDbContext CreateDbContext()
            => throw new InvalidOperationException("Synchronous CreateDbContext must not be called.");

        public Task<TestDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!yieldOnCreate)
            {
                var ctx = CreateInstance();
                onSyncCreate?.Invoke();
                return Task.FromResult<TestDbContext>(ctx);
            }

            return CreateAsync(cancellationToken);
        }

        private async Task<TestDbContext> CreateAsync(CancellationToken cancellationToken)
        {
            await YieldToThreadPoolAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return CreateInstance();
        }

        private AsyncDisposeTestDbContext CreateInstance()
        {
            var ctx = new AsyncDisposeTestDbContext(options, yieldOnDispose);
            if (preAttachEntity is not null)
            {
                ctx.Attach(new Store { Id = preAttachEntity.Id, Name = preAttachEntity.Name, City = preAttachEntity.City, CompanyId = preAttachEntity.CompanyId });
            }

            Made.Add(ctx);
            return ctx;
        }
    }

    private sealed class DeferredStoreRepository(TestDbContext dbContext) : RepositoryBase<Store>(dbContext)
    {
        protected override bool AutoSaveChanges => false;
    }

    private sealed class StoreFactoryRepository(IDbContextFactory<TestDbContext> dbContextFactory)
        : ContextFactoryRepositoryBase<Store, TestDbContext>(dbContextFactory);

    private sealed class SyncQueryYieldSaveRepository(TestDbContext dbContext, Store[] items) : RepositoryBase<Store>(dbContext)
    {
        private readonly ConfigurableAsyncQueryProvider _provider = new(items);
        public bool SaveEnteredOnCapturedSyncContext { get; private set; }

        protected override IQueryable<Store> ApplySpecification(ISpecification<Store> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
            => new ConfigurableQueryable<Store>(_provider, items.AsQueryable().Expression);

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveEnteredOnCapturedSyncContext = SynchronizationContext.Current is BlockingSingleThreadSyncContext;
            await YieldToThreadPoolAsync().ConfigureAwait(false);
            return 1;
        }
    }

    private sealed class SyncQueryAndSaveFactoryRepository(IDbContextFactory<TestDbContext> dbContextFactory, Store[] items)
        : ContextFactoryRepositoryBase<Store, TestDbContext>(dbContextFactory)
    {
        private readonly ConfigurableAsyncQueryProvider _provider = new(items);

        protected override IQueryable<Store> ApplySpecification(ISpecification<Store> specification, TestDbContext dbContext, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
            => SpecificationEvaluator.GetQuery(new ConfigurableQueryable<Store>(_provider, items.AsQueryable().Expression), specification, stage);

        protected override IQueryable<TResult> ApplySpecification<TResult>(ISpecification<Store, TResult> specification, TestDbContext dbContext)
            => SpecificationEvaluator.GetQuery(new ConfigurableQueryable<Store>(_provider, items.AsQueryable().Expression), specification);

        protected override Task<int> SaveChangesAsync(TestDbContext dbContext, CancellationToken cancellationToken = default)
            => Task.FromResult(1);
    }

    private sealed class ThrowingApplySpecFactoryRepository(IDbContextFactory<TestDbContext> dbContextFactory)
        : ContextFactoryRepositoryBase<Store, TestDbContext>(dbContextFactory)
    {
        protected override IQueryable<Store> ApplySpecification(ISpecification<Store> specification, TestDbContext dbContext, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
            => throw new InvalidOperationException("Boom inside ApplySpecification");
    }

    private sealed class ProviderOverrideRepository(TestDbContext dbContext, ConfigurableAsyncQueryProvider provider)
        : RepositoryBase<Store>(dbContext)
    {
        protected override IQueryable<Store> ApplySpecification(ISpecification<Store> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
            => SpecificationEvaluator.GetQuery(new ConfigurableQueryable<Store>(provider, provider.SourceExpression), specification, stage);

        protected override IQueryable<TResult> ApplySpecification<TResult>(ISpecification<Store, TResult> specification)
            => SpecificationEvaluator.GetQuery(new ConfigurableQueryable<Store>(provider, provider.SourceExpression), specification);
    }

    private sealed class ConfigurableAsyncQueryProvider(
        Store[] stores,
        bool yieldOnCount = false,
        bool yieldOnToList = false,
        bool throwOnDistinctCount = false,
        bool yieldOnGroupByCount = false,
        int fallbackCountResult = 1) : IAsyncQueryProvider
    {
        public Expression SourceExpression => stores.AsQueryable().Expression;
        public bool ToListEnteredOnCapturedSyncContext { get; private set; }
        public bool GroupByFallbackEnteredOnCapturedSyncContext { get; private set; }

        public IQueryable CreateQuery(Expression expression)
        {
            var elementType = expression.Type.GetGenericArguments()[0];
            return (IQueryable)Activator.CreateInstance(typeof(ConfigurableQueryable<>).MakeGenericType(elementType), this, expression)!;
        }

        public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
            => new ConfigurableQueryable<TElement>(this, expression);

        public object? Execute(Expression expression) => stores.AsQueryable().Provider.Execute(expression);
        public TResult Execute<TResult>(Expression expression) => stores.AsQueryable().Provider.Execute<TResult>(expression);

        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
        {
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
                        if (inner.Method.Name == "Distinct" && throwOnDistinctCount)
                        {
                            throw new InvalidOperationException("Simulated Distinct().CountAsync() failure");
                        }

                        if (inner.Method.Name == "GroupBy" && throwOnDistinctCount)
                        {
                            GroupByFallbackEnteredOnCapturedSyncContext = SynchronizationContext.Current is BlockingSingleThreadSyncContext;
                            return yieldOnGroupByCount
                                ? (TResult)(object)ReturnAfterYieldAsync(fallbackCountResult)
                                : (TResult)(object)Task.FromResult(fallbackCountResult);
                        }
                    }

                    return yieldOnCount
                        ? (TResult)(object)ReturnAfterYieldAsync(stores.Length)
                        : (TResult)(object)Task.FromResult(stores.Length);
                }

                if (outerCall.Method.Name == "Any")
                {
                    return (TResult)(object)Task.FromResult(stores.Length > 0);
                }
            }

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
            await YieldToThreadPoolAsync().ConfigureAwait(false);
            return value;
        }
    }

    private sealed class ConfigurableQueryable<T>(ConfigurableAsyncQueryProvider provider, Expression expression)
        : IOrderedQueryable<T>, IAsyncEnumerable<T>
    {
        public Type ElementType => typeof(T);
        public Expression Expression => expression;
        public IQueryProvider Provider => provider;
        public IEnumerator<T> GetEnumerator() => provider.ExecuteEnumerable<T>(expression);
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) => provider.CreateEnumerator<T>(expression, cancellationToken);
    }

    private sealed class ConfigurableAsyncEnumerator<T>(List<T> items, bool yieldOnMoveNext, CancellationToken cancellationToken) : IAsyncEnumerator<T>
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
            await YieldToThreadPoolAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            _index++;
            return _index < items.Count;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class BlockingSingleThreadSyncContext : SynchronizationContext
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
                .Take(25)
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

    private sealed record SyncRunResult<T>(
        bool Completed,
        bool Deadlocked,
        T? Value,
        Exception? Error,
        int PostCount,
        int SendCount,
        string SyncSummary)
    {
        public string Describe()
            => $"completed={Completed}, deadlocked={Deadlocked}, error={Error?.GetType().Name}({Error?.Message}), {SyncSummary}";
    }
}
