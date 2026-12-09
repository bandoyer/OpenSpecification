// Self-checking EF Core SQL Server driver for #214:
// 1. DeleteRangeAsync(ISpecification<T>) overrides AsNoTracking() / AsNoTrackingWithIdentityResolution() / default NoTracking via .AsTracking()
//    on both RepositoryBase<T> and ContextFactoryRepositoryBase<TEntity, TContext> (tracked entities and Include shared principals).
// 2. Atomic null / null-element validation for AddAsync, DeleteAsync, AddRangeAsync, and DeleteRangeAsync(IEnumerable<T>) across both
//    repositories (0 ChangeTracker mutations, 0 factory DbContext instances, preserved collection identity and single-pass deferred sequences).
// 3. Pre-mutation / pre-short-circuit / pre-factory CancellationToken checks across all 9 write methods on both repositories (AutoSaveChanges
//    true/false, empty factory ranges, and guard-before-cancel precedence).
// 4. Upfront ArgumentNullException guards with accurate ParamName on RepositoryBase ctors/ListAsync, ContextFactoryRepositoryBase protected
//    SaveChangesAsync/ApplySpecification, DbSetExtensions.WithSpecification, SearchExtension, ParameterReplacerVisitor, and SpecificationEvaluator(evaluators).
// 5. Actionable specification-naming InvalidCastException in IncludeEvaluator while preserving exact InvalidCastException type and v12.0.0 non-breaking guardrails.
using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

const string Catalog = "VerifySpecificationEfCoreRepoHardeningEFCore";

var server = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER");
if (string.IsNullOrEmpty(server))
{
    Console.Error.WriteLine("SPECIFICATION_TEST_SQL_SERVER is unset; verify run sets it.");
    return 2;
}

var sqlRecorder = new SqlRecorder();
var options = new DbContextOptionsBuilder<HardeningContext>()
    .UseSqlServer(new SqlConnectionStringBuilder(server) { InitialCatalog = Catalog }.ToString())
    .AddInterceptors(sqlRecorder)
    .Options;

await using (var setupDb = new HardeningContext(options))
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

async Task ResetSeedAsync()
{
    await using var db = new HardeningContext(options);
    await db.Stores.ExecuteDeleteAsync();
    await db.Companies.ExecuteDeleteAsync();
    await db.Countries.ExecuteDeleteAsync();

    var country = new Country { Name = "North" };
    db.Countries.Add(country);
    await db.SaveChangesAsync();

    var company = new Company { Name = "Acme", CountryId = country.Id };
    db.Companies.Add(company);
    await db.SaveChangesAsync();

    db.Stores.AddRange(
        new Store { Name = "Store-A", CompanyId = company.Id },
        new Store { Name = "Store-B", CompanyId = company.Id });
    await db.SaveChangesAsync();
}

static async Task<Exception?> CaptureAsync(Func<Task> action)
{
    try
    {
        await action();
        return null;
    }
    catch (Exception ex)
    {
        return ex;
    }
}

static Exception? Capture(Action action)
{
    try
    {
        action();
        return null;
    }
    catch (Exception ex)
    {
        return ex;
    }
}

static bool IsArgNull(Exception? ex, string paramName)
    => ex is ArgumentNullException ane && ane.ParamName == paramName;

static string DescribeEx(Exception? ex)
    => ex is null ? "<none>" : $"{ex.GetType().Name}({(ex is ArgumentException ae ? ae.ParamName : "")}): {ex.Message.Replace('\n', ' ').Replace('\r', ' ')}";

try
{
    // 1. DeleteRangeAsync(spec) tracking override (.AsTracking()) on both repositories
    {
        await ResetSeedAsync();
        await using (var db = new HardeningContext(options))
        {
            var repo = new ScopedRepository<Country>(db);
            var tracked = await db.Countries.SingleAsync();
            await db.Stores.ExecuteDeleteAsync();
            await db.Companies.ExecuteDeleteAsync();

            var noTrackSpec = new Specification<Country>();
            noTrackSpec.Query.Where(c => c.Id == tracked.Id).AsNoTracking();
            var deleted = await repo.DeleteRangeAsync(noTrackSpec);
            Check("delete-spec-asnotracking-tracked-repo", deleted == 1 && await CountCountriesAsync(options) == 0, $"deleted={deleted}");
        }

        await ResetSeedAsync();
        await using (var db = new HardeningContext(options))
        {
            var repo = new ScopedRepository<Country>(db);
            var tracked = await db.Countries.SingleAsync();
            await db.Stores.ExecuteDeleteAsync();
            await db.Companies.ExecuteDeleteAsync();

            var idResSpec = new Specification<Country>();
            idResSpec.Query.Where(c => c.Id == tracked.Id).AsNoTrackingWithIdentityResolution();
            var deleted = await repo.DeleteRangeAsync(idResSpec);
            Check("delete-spec-asnotracking-idres-tracked-repo", deleted == 1 && await CountCountriesAsync(options) == 0, $"deleted={deleted}");
        }

        await ResetSeedAsync();
        await using (var db = new HardeningContext(options))
        {
            var repo = new ScopedRepository<Store>(db);
            var spec = new Specification<Store>();
            spec.Query.Include(s => s.Company).AsNoTracking();
            var deleted = await repo.DeleteRangeAsync(spec);
            Check("delete-spec-asnotracking-include-dup-repo",
                deleted == 2 && await CountStoresAsync(options) == 0 && await CountCompaniesAsync(options) == 1,
                $"deleted={deleted}");
        }

        await ResetSeedAsync();
        {
            var factory = new RecordingFactory(options);
            var repo = new FactoryRepository<Store>(factory);
            var spec = new Specification<Store>();
            spec.Query.Include(s => s.Company).AsNoTracking();
            var deleted = await repo.DeleteRangeAsync(spec);
            Check("delete-spec-asnotracking-include-dup-factory",
                deleted == 2 && await CountStoresAsync(options) == 0 && await CountCompaniesAsync(options) == 1
                && factory.Made.Count == 1 && factory.Made[0].IsDisposed,
                $"deleted={deleted}, made={factory.Made.Count}");
        }

        await ResetSeedAsync();
        await using (var db = new HardeningContext(options))
        {
            db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
            var repo = new ScopedRepository<Store>(db);
            var spec = new Specification<Store>();
            spec.Query.Include(s => s.Company);
            var deleted = await repo.DeleteRangeAsync(spec);
            Check("delete-spec-default-notracking-context", deleted == 2 && await CountStoresAsync(options) == 0, $"deleted={deleted}");
        }
    }

    // 2. Atomic null and null-element validation with 0 ChangeTracker mutations and 0 factory contexts
    {
        await ResetSeedAsync();
        await using var db = new HardeningContext(options);
        var repo = new ScopedRepository<Country>(db);
        var factory = new RecordingFactory(options);
        var factoryRepo = new FactoryRepository<Country>(factory);
        sqlRecorder.Reset();

        var rAdd = await CaptureAsync(() => repo.AddAsync(null!));
        var rDel = await CaptureAsync(() => repo.DeleteAsync(null!));
        var fAdd = await CaptureAsync(() => factoryRepo.AddAsync(null!));
        var fDel = await CaptureAsync(() => factoryRepo.DeleteAsync(null!));
        Check("null-add-delete-single",
            IsArgNull(rAdd, "entity") && IsArgNull(rDel, "entity") && IsArgNull(fAdd, "entity") && IsArgNull(fDel, "entity")
            && !db.ChangeTracker.Entries().Any() && factory.AsyncCalls == 0 && factory.Made.Count == 0 && sqlRecorder.TotalCommands == 0,
            $"rAdd={DescribeEx(rAdd)}, rDel={DescribeEx(rDel)}, fAdd={DescribeEx(fAdd)}, fDel={DescribeEx(fDel)}, fAsync={factory.AsyncCalls}");

        var rAddArr = await CaptureAsync(() => repo.AddRangeAsync([new Country { Name = "P1" }, null!]));
        var rAddSet = await CaptureAsync(() => repo.AddRangeAsync(new HashSet<Country> { new() { Name = "P2" }, null! }));
        var rAddDef = await CaptureAsync(() => repo.AddRangeAsync(DeferredWithNull(new Country { Name = "P3" })));
        var fAddArr = await CaptureAsync(() => factoryRepo.AddRangeAsync([new Country { Name = "FP1" }, null!]));
        var fAddSet = await CaptureAsync(() => factoryRepo.AddRangeAsync(new HashSet<Country> { new() { Name = "FP2" }, null! }));
        var fAddDef = await CaptureAsync(() => factoryRepo.AddRangeAsync(DeferredWithNull(new Country { Name = "FP3" })));
        Check("null-element-addrange-atomic",
            IsArgNull(rAddArr, "entities") && IsArgNull(rAddSet, "entities") && IsArgNull(rAddDef, "entities")
            && IsArgNull(fAddArr, "entities") && IsArgNull(fAddSet, "entities") && IsArgNull(fAddDef, "entities")
            && !db.ChangeTracker.Entries().Any() && factory.AsyncCalls == 0 && factory.Made.Count == 0 && sqlRecorder.TotalCommands == 0,
            $"entries={db.ChangeTracker.Entries().Count()}, fAsync={factory.AsyncCalls}");

        var tracked = await db.Countries.SingleAsync();
        sqlRecorder.Reset();
        var rDelArr = await CaptureAsync(() => repo.DeleteRangeAsync([tracked, null!]));
        var rDelSet = await CaptureAsync(() => repo.DeleteRangeAsync(new HashSet<Country> { tracked, null! }));
        var rDelDef = await CaptureAsync(() => repo.DeleteRangeAsync(DeferredWithNull(tracked)));
        var fDelArr = await CaptureAsync(() => factoryRepo.DeleteRangeAsync([new Country { Id = tracked.Id, Name = "X" }, null!]));
        var fDelSet = await CaptureAsync(() => factoryRepo.DeleteRangeAsync(new HashSet<Country> { new() { Id = tracked.Id, Name = "X" }, null! }));
        var fDelDef = await CaptureAsync(() => factoryRepo.DeleteRangeAsync(DeferredWithNull(new Country { Id = tracked.Id, Name = "X" })));
        Check("null-element-deleterange-atomic",
            IsArgNull(rDelArr, "entities") && IsArgNull(rDelSet, "entities") && IsArgNull(rDelDef, "entities")
            && IsArgNull(fDelArr, "entities") && IsArgNull(fDelSet, "entities") && IsArgNull(fDelDef, "entities")
            && db.Entry(tracked).State == EntityState.Unchanged && factory.AsyncCalls == 0 && factory.Made.Count == 0 && sqlRecorder.TotalCommands == 0,
            $"state={db.Entry(tracked).State}, fAsync={factory.AsyncCalls}");

        var arr = new[] { new Country { Name = "Arr" } };
        var set = new HashSet<Country> { new() { Name = "Set" } };
        var rArrRes = await repo.AddRangeAsync(arr);
        var rSetRes = await repo.AddRangeAsync(set);
        var fArrIn = new[] { new Country { Name = "FArr" } };
        var fSetIn = new HashSet<Country> { new() { Name = "FSet" } };
        var fArrRes = await factoryRepo.AddRangeAsync(fArrIn);
        var fSetRes = await factoryRepo.AddRangeAsync(fSetIn);
        Check("addrange-collection-identity",
            ReferenceEquals(rArrRes, arr) && ReferenceEquals(rSetRes, set)
            && ReferenceEquals(fArrRes, fArrIn) && ReferenceEquals(fSetRes, fSetIn),
            "AddRangeAsync did not preserve collection reference identity");

        // Non-ICollection IReadOnlyList<T> views are snapshotted (v12.0.0 parity).
        await ResetSeedAsync();
        await using var snapDb = new HardeningContext(options);
        var snapRepo = new ScopedRepository<Country>(snapDb);
        var buffer = new List<Country> { new() { Name = "Selected" } };
        var view = new ReadOnlyListView<Country>(buffer);
        var savedView = await snapRepo.AddRangeAsync(view);
        var keepEntity = new Country { Name = "Keep" };
        buffer[0] = keepEntity;
        snapDb.Countries.Add(keepEntity);
        await snapDb.SaveChangesAsync();
        var selectedEntity = await snapDb.Countries.SingleAsync(c => c.Name == "Selected");
        buffer[0] = selectedEntity;

        var pausedFactory = new PausedFactory(options);
        var pausedRepo = new FactoryRepository<Country>(pausedFactory);
        var deleteTask = pausedRepo.DeleteRangeAsync(view);
        await pausedFactory.CreationRequested.Task;
        buffer[0] = keepEntity;
        pausedFactory.AllowCreation.SetResult();
        await deleteTask;

        await using var verifySnap = new HardeningContext(options);
        var survivors = await verifySnap.Countries.AsNoTracking().OrderBy(c => c.Name).Select(c => c.Name).ToListAsync();
        Check("readonlylist-view-snapshot",
            !ReferenceEquals(savedView, view)
            && savedView.Single().Name == "Selected"
            && survivors.SequenceEqual(["Keep", "North"]),
            $"saved={savedView.Single().Name}, survivors=[{string.Join(",", survivors)}]");

        // Covariant IReadOnlyList<SpecialCountry> paired with IEnumerable<Country> or ICollection<Country>:
        // ValidateEntityRange / MaterializeAndValidate must enumerate IEnumerable<Country>, never index IReadOnlyList<SpecialCountry>.
        await ResetSeedAsync();
        await using var covDb = new HardeningContext(options);
        var covSelected = new Country { Name = "Selected" };
        var covKeep = new SpecialCountry { Name = "Keep" };
        covDb.Countries.Add(covSelected);
        covDb.SpecialCountries.Add(covKeep);
        await covDb.SaveChangesAsync();
        covDb.ChangeTracker.Clear();

        var covRepo = new ScopedRepository<Country>(covDb);
        var covDeleted = await covRepo.DeleteRangeAsync(new CountrySelection([covSelected], covKeep));

        covDb.ChangeTracker.Clear();
        sqlRecorder.Reset();
        var covFactory = new RecordingFactory(options);
        var covFactoryRepo = new FactoryRepository<Country>(covFactory);
        var dualNull = new DualCollection([new Country { Name = "PartialDual" }, null!], covKeep);
        var rDualEx = await CaptureAsync(() => covRepo.AddRangeAsync(dualNull));
        var fDualEx = await CaptureAsync(() => covFactoryRepo.AddRangeAsync(dualNull));
        var dualSqlCommands = sqlRecorder.TotalCommands;

        await using var verifyCov = new HardeningContext(options);
        var covSurvivors = await verifyCov.Countries.AsNoTracking().OrderBy(c => c.Name).Select(c => c.Name).ToListAsync();
        Check("covariant-readonlylist-enumerates-target-t",
            covDeleted == 1
            && covSurvivors.SequenceEqual(["Keep", "North"])
            && IsArgNull(rDualEx, "entities") && IsArgNull(fDualEx, "entities")
            && !covDb.ChangeTracker.Entries().Any() && covFactory.AsyncCalls == 0 && dualSqlCommands == 0,
            $"deleted={covDeleted}, survivors=[{string.Join(",", covSurvivors)}], rDual={DescribeEx(rDualEx)}, fDual={DescribeEx(fDualEx)}, entries={covDb.ChangeTracker.Entries().Count()}, fAsync={covFactory.AsyncCalls}, sql={dualSqlCommands}");
    }

    // 3. CancellationToken checks across all 9 write methods on both repositories (AutoSave true/false, empty ranges, precedence)
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        foreach (var autoSave in new[] { true, false })
        {
            await ResetSeedAsync();
            await using var db = new HardeningContext(options);
            var existingId = (await db.Countries.SingleAsync()).Id;
            db.ChangeTracker.Clear();

            var repo = new ScopedRepository<Country>(db, autoSaveChanges: autoSave);
            var issues = new List<string>();
            var writes = new (string Label, Func<Task> Call)[]
            {
                ("AddAsync", () => repo.AddAsync(new Country { Name = "C" }, cts.Token)),
                ("AddRangeAsync", () => repo.AddRangeAsync([new Country { Name = "C" }], cts.Token)),
                ("UpdateAsync", () => repo.UpdateAsync(new Country { Id = existingId, Name = "C" }, cts.Token)),
                ("UpdateRangeAsync", () => repo.UpdateRangeAsync([new Country { Id = existingId, Name = "C" }], cts.Token)),
                ("DeleteAsync", () => repo.DeleteAsync(new Country { Id = existingId, Name = "North" }, cts.Token)),
                ("DeleteRangeAsync(entities)", () => repo.DeleteRangeAsync([new Country { Id = existingId, Name = "North" }], cts.Token)),
                ("DeleteRangeAsync(spec)", () => repo.DeleteRangeAsync(NameSpec("North"), cts.Token)),
                ("ExecuteDeleteAsync", () => repo.ExecuteDeleteAsync(NameSpec("North"), cts.Token)),
                ("ExecuteUpdateAsync", () => repo.ExecuteUpdateAsync(NameSpec("North"), s => s.SetProperty(c => c.Name, "X"), cts.Token)),
            };

            foreach (var (label, call) in writes)
            {
                db.ChangeTracker.Clear();
                sqlRecorder.Reset();
                var savesBefore = repo.SaveCalls;
                var applyBefore = repo.ApplyCalls;
                var ex = await CaptureAsync(call);
                if (ex is not OperationCanceledException || db.ChangeTracker.Entries().Any() || repo.SaveCalls != savesBefore || sqlRecorder.TotalCommands != 0 || repo.ApplyCalls != applyBefore)
                {
                    issues.Add($"{label}:{DescribeEx(ex)}");
                }
            }

            Check(autoSave ? "cancel-repo-autosave-true" : "cancel-repo-autosave-false",
                issues.Count == 0, string.Join("; ", issues));
        }

        await ResetSeedAsync();
        await using (var db = new HardeningContext(options))
        {
            var existingId = (await db.Countries.SingleAsync()).Id;
            var factory = new RecordingFactory(options);
            var factoryRepo = new FactoryRepository<Country>(factory);
            sqlRecorder.Reset();

            var emptyEx = new[]
            {
                await CaptureAsync(() => factoryRepo.AddRangeAsync(Array.Empty<Country>(), cts.Token)),
                await CaptureAsync(() => factoryRepo.AddRangeAsync(EmptyDeferred<Country>(), cts.Token)),
                await CaptureAsync(() => factoryRepo.UpdateRangeAsync(Array.Empty<Country>(), cts.Token)),
                await CaptureAsync(() => factoryRepo.UpdateRangeAsync(EmptyDeferred<Country>(), cts.Token)),
                await CaptureAsync(() => factoryRepo.DeleteRangeAsync(Array.Empty<Country>(), cts.Token)),
                await CaptureAsync(() => factoryRepo.DeleteRangeAsync(EmptyDeferred<Country>(), cts.Token)),
            };
            Check("cancel-factory-empty-ranges",
                emptyEx.All(e => e is OperationCanceledException) && factory.AsyncCalls == 0 && sqlRecorder.TotalCommands == 0,
                $"calls={factory.AsyncCalls}");

            var factoryWrites = new Func<Task>[]
            {
                () => factoryRepo.AddAsync(new Country { Name = "C" }, cts.Token),
                () => factoryRepo.AddRangeAsync([new Country { Name = "C" }], cts.Token),
                () => factoryRepo.UpdateAsync(new Country { Id = existingId, Name = "C" }, cts.Token),
                () => factoryRepo.UpdateRangeAsync([new Country { Id = existingId, Name = "C" }], cts.Token),
                () => factoryRepo.DeleteAsync(new Country { Id = existingId, Name = "North" }, cts.Token),
                () => factoryRepo.DeleteRangeAsync([new Country { Id = existingId, Name = "North" }], cts.Token),
                () => factoryRepo.DeleteRangeAsync(NameSpec("North"), cts.Token),
                () => factoryRepo.ExecuteDeleteAsync(NameSpec("North"), cts.Token),
                () => factoryRepo.ExecuteUpdateAsync(NameSpec("North"), s => s.SetProperty(c => c.Name, "X"), cts.Token),
            };
            var writeEx = new List<Exception?>();
            foreach (var call in factoryWrites) writeEx.Add(await CaptureAsync(call));
            Check("cancel-factory-all-writes-pre-factory",
                writeEx.All(e => e is OperationCanceledException) && factory.AsyncCalls == 0 && factory.Made.Count == 0 && sqlRecorder.TotalCommands == 0,
                $"calls={factory.AsyncCalls}, made={factory.Made.Count}");

            var repo = new ScopedRepository<Country>(db);
            var precOk = IsArgNull(await CaptureAsync(() => repo.AddAsync(null!, cts.Token)), "entity")
                && IsArgNull(await CaptureAsync(() => repo.UpdateAsync(null!, cts.Token)), "entity")
                && IsArgNull(await CaptureAsync(() => repo.DeleteAsync(null!, cts.Token)), "entity")
                && IsArgNull(await CaptureAsync(() => repo.AddRangeAsync([new Country { Name = "A" }, null!], cts.Token)), "entities")
                && IsArgNull(await CaptureAsync(() => repo.DeleteRangeAsync([new Country { Name = "A" }, null!], cts.Token)), "entities")
                && IsArgNull(await CaptureAsync(() => factoryRepo.AddAsync(null!, cts.Token)), "entity")
                && IsArgNull(await CaptureAsync(() => factoryRepo.DeleteAsync(null!, cts.Token)), "entity")
                && IsArgNull(await CaptureAsync(() => factoryRepo.AddRangeAsync([new Country { Name = "A" }, null!], cts.Token)), "entities")
                && IsArgNull(await CaptureAsync(() => factoryRepo.DeleteRangeAsync([new Country { Name = "A" }, null!], cts.Token)), "entities")
                && IsArgNull(await CaptureAsync(() => factoryRepo.ExecuteUpdateAsync(NameSpec("North"), null!, cts.Token)), "setPropertyCalls")
                && factory.AsyncCalls == 0;
            Check("guard-precedence-before-cancel", precOk, $"fAsync={factory.AsyncCalls}");
        }
    }

    // 4. Missing ArgumentNullException guards across EF Core public/protected APIs
    {
        await using var db = new HardeningContext(options);
        var repo = new ScopedRepository<Country>(db);
        var factory = new RecordingFactory(options);
        var factoryRepo = new FactoryRepository<Country>(factory);
        var spec = NameSpec("North");
        var projSpec = NameProjSpec("North");

        Check("null-guard-repo-ctors-and-list",
            IsArgNull(Capture(() => _ = new ScopedRepository<Country>(null!)), "dbContext")
            && IsArgNull(Capture(() => _ = new ScopedRepository<Country>(null!, SpecificationEvaluator.Default)), "dbContext")
            && IsArgNull(Capture(() => _ = new ScopedRepository<Country>(db, null!)), "specificationEvaluator")
            && IsArgNull(await CaptureAsync(() => repo.ListAsync((ISpecification<Country>)null!)), "specification")
            && repo.ApplyCalls == 0,
            $"applyCalls={repo.ApplyCalls}");

        Check("null-guard-factory-protected-members",
            IsArgNull(await CaptureAsync(() => factoryRepo.ExposeSaveChangesAsync(null!)), "dbContext")
            && IsArgNull(Capture(() => _ = factoryRepo.ExposeApplyEntity(spec, null!)), "dbContext")
            && IsArgNull(Capture(() => _ = factoryRepo.ExposeApplyProjection(projSpec, null!)), "dbContext"));

        var spy = new SpyEvaluator();
        Check("null-guard-dbset-withspecification",
            IsArgNull(Capture(() => _ = ((IQueryable<Country>)null!).WithSpecification(spec)), "source")
            && IsArgNull(Capture(() => _ = ((IQueryable<Country>)null!).WithSpecification(projSpec)), "source")
            && IsArgNull(Capture(() => _ = ((IQueryable<Country>)null!).WithSpecification(spec, spy)), "source")
            && IsArgNull(Capture(() => _ = db.Countries.WithSpecification((ISpecification<Country>)null!, spy)), "specification")
            && IsArgNull(Capture(() => _ = ((IQueryable<Country>)null!).WithSpecification(projSpec, spy)), "source")
            && IsArgNull(Capture(() => _ = db.Countries.WithSpecification((ISpecification<Country, string>)null!, spy)), "specification")
            && spy.Calls == 0,
            $"spyCalls={spy.Calls}");

        var searchInfo = new SearchExpressionInfo<Country>(c => c.Name, "%a%");
        var param = Expression.Parameter(typeof(Country), "c");
        var replacement = Expression.Parameter(typeof(Country), "x");
        Check("null-guard-search-extension-and-visitor",
            IsArgNull(Capture(() => _ = ((IQueryable<Country>)null!).ApplySingleLike(searchInfo)), "source")
            && IsArgNull(Capture(() => _ = db.Countries.ApplySingleLike(null!)), "searchExpression")
            && IsArgNull(Capture(() => _ = ((IQueryable<Country>)null!).ApplyLikesAsOrGroup(ReadOnlySpan<SearchExpressionInfo<Country>>.Empty)), "source")
            && IsArgNull(Capture(() => _ = ((IQueryable<Country>)null!).ApplyLikesAsOrGroup((IEnumerable<SearchExpressionInfo<Country>>)Array.Empty<SearchExpressionInfo<Country>>())), "source")
            && IsArgNull(Capture(() => _ = db.Countries.ApplyLikesAsOrGroup((IEnumerable<SearchExpressionInfo<Country>>)null!)), "searchExpressions")
            && IsArgNull(Capture(() => _ = db.Countries.ApplyLikesAsOrGroup(new SearchExpressionInfo<Country>[] { searchInfo, null! }.AsSpan())), "searchExpressions")
            && IsArgNull(Capture(() => _ = db.Countries.ApplyLikesAsOrGroup((IEnumerable<SearchExpressionInfo<Country>>)new SearchExpressionInfo<Country>[] { searchInfo, null! })), "searchExpressions")
            && IsArgNull(Capture(() => _ = new ParameterReplacerVisitor(null!, replacement)), "oldParameter")
            && IsArgNull(Capture(() => _ = new ParameterReplacerVisitor(param, null!)), "newExpression"));

        Check("null-guard-specification-evaluator-ctor",
            IsArgNull(Capture(() => _ = new SpecificationEvaluator(null!)), "evaluators")
            && IsArgNull(Capture(() => _ = new SpecificationEvaluator([WhereEvaluator.Instance, null!])), "evaluators"));
    }

    // 5. IncludeEvaluator actionable InvalidCastException naming the specification
    {
        await using var db = new HardeningContext(options);
        static bool IsActionableInvalidCast(Exception? ex, string specName, string stepToken)
            => ex is not null && ex.GetType() == typeof(InvalidCastException)
                && ex.Message.Contains($"Specification '{specName}'", StringComparison.Ordinal)
                && ex.Message.Contains(stepToken, StringComparison.Ordinal);

        var ex1 = Capture(() => _ = IncludeEvaluator.Instance.GetQuery(db.Stores, new OrphanThenIncludeSpec()));
        var ex2 = Capture(() => _ = IncludeEvaluator.Instance.GetQuery(db.Stores, new OrphanThenIncludeAfterEnumSpec()));
        var ex3 = Capture(() => _ = IncludeEvaluator.Instance.GetQuery(db.Stores, new MismatchedIncludeSpec()));
        var ex4 = Capture(() => _ = IncludeEvaluator.Instance.GetQuery(db.Stores, new CustomMalformedIncludeSpec()));

        Check("include-evaluator-actionable-invalidcast",
            IsActionableInvalidCast(ex1, nameof(OrphanThenIncludeSpec), "ThenInclude")
            && IsActionableInvalidCast(ex2, nameof(OrphanThenIncludeAfterEnumSpec), "ThenIncludeAfterEnumerable")
            && IsActionableInvalidCast(ex3, nameof(MismatchedIncludeSpec), "ThenIncludeAfterEnumerable")
            && IsActionableInvalidCast(ex4, nameof(CustomMalformedIncludeSpec), "ThenInclude"),
            $"ex1={DescribeEx(ex1)}, ex2={DescribeEx(ex2)}, ex3={DescribeEx(ex3)}, ex4={DescribeEx(ex4)}");
    }

    // 6. Non-breaking v12.0.0 guardrails preserved
    {
        await ResetSeedAsync();
        var baseType = typeof(RepositoryBase<>);
        var dbProp = baseType.GetProperty("DbContext", BindingFlags.Instance | BindingFlags.NonPublic);
        var evalProp = baseType.GetProperty("SpecificationEvaluator", BindingFlags.Instance | BindingFlags.NonPublic);
        var settersPreserved = dbProp?.SetMethod is { IsFamily: true } && evalProp?.SetMethod is { IsFamily: true };

        await using var db = new HardeningContext(options);
        var repo = new ScopedRepository<Country>(db, autoSaveChanges: true);
        _ = await repo.AddRangeAsync(Array.Empty<Country>());
        _ = await repo.UpdateRangeAsync(Array.Empty<Country>());
        _ = await repo.DeleteRangeAsync(Array.Empty<Country>());
        var emptyRangesSaved = repo.SaveCalls == 3;

        await db.Countries.AddAsync(new Country { Name = "Second" });
        await db.SaveChangesAsync();
        var allCountries = await db.Countries.OrderBy(c => c.Id).ToListAsync();
        allCountries[0].Name = "North-Modified";
        var detectingRepo = new PreSaveInspectingRepository(db);
        var updated = await detectingRepo.UpdateRangeAsync(allCountries);
        var detectPassPreserved = updated == 1 && detectingRepo.SawModifiedBeforeBaseSave;

        Check("nonbreaking-v12-guardrails",
            settersPreserved && emptyRangesSaved && detectPassPreserved,
            $"setters={settersPreserved}, emptySaves={repo.SaveCalls}, detectBeforeSave={detectPassPreserved}");
    }
}
finally
{
    SqlConnection.ClearAllPools();
    await using var cleanupDb = new HardeningContext(options);
    await cleanupDb.Database.EnsureDeletedAsync();
}

if (failures > 0)
{
    Console.WriteLine($"FAILED ({failures} checks failed)");
    return 1;
}

Console.WriteLine("ALL CHECKS PASSED");
return 0;

static async Task<int> CountCountriesAsync(DbContextOptions<HardeningContext> options)
{
    await using var db = new HardeningContext(options);
    return await db.Countries.CountAsync();
}

static async Task<int> CountCompaniesAsync(DbContextOptions<HardeningContext> options)
{
    await using var db = new HardeningContext(options);
    return await db.Companies.CountAsync();
}

static async Task<int> CountStoresAsync(DbContextOptions<HardeningContext> options)
{
    await using var db = new HardeningContext(options);
    return await db.Stores.CountAsync();
}

static Specification<Country> NameSpec(string name)
{
    var s = new Specification<Country>();
    s.Query.Where(c => c.Name == name);
    return s;
}

static Specification<Country, string> NameProjSpec(string name)
{
    var s = new Specification<Country, string>();
    s.Query.Where(c => c.Name == name).Select(c => c.Name);
    return s;
}

static IEnumerable<T> DeferredWithNull<T>(T first) where T : class
{
    yield return first;
    yield return null!;
}

static IEnumerable<T> EmptyDeferred<T>()
{
    yield break;
}

public class Country
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class SpecialCountry : Country { }

public sealed class Company
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int CountryId { get; set; }
    public Country Country { get; set; } = null!;
    public List<Store> Stores { get; set; } = [];
}

public sealed class Store
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int CompanyId { get; set; }
    public Company Company { get; set; } = null!;
}

public sealed class HardeningContext(DbContextOptions<HardeningContext> options) : DbContext(options)
{
    public bool IsDisposed { get; private set; }
    public DbSet<Country> Countries => Set<Country>();
    public DbSet<SpecialCountry> SpecialCountries => Set<SpecialCountry>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Store> Stores => Set<Store>();

    public override void Dispose()
    {
        IsDisposed = true;
        base.Dispose();
    }

    public override ValueTask DisposeAsync()
    {
        IsDisposed = true;
        return base.DisposeAsync();
    }
}

public sealed class ScopedRepository<T> : RepositoryBase<T> where T : class
{
    private readonly bool _autoSave;
    public int SaveCalls { get; private set; }
    public int ApplyCalls { get; private set; }

    public ScopedRepository(DbContext dbContext, bool autoSaveChanges = true) : base(dbContext) => _autoSave = autoSaveChanges;
    public ScopedRepository(DbContext dbContext, ISpecificationEvaluator evaluator) : base(dbContext, evaluator) => _autoSave = true;

    protected override bool AutoSaveChanges => _autoSave;

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveCalls++;
        return base.SaveChangesAsync(cancellationToken);
    }

    protected override IQueryable<T> ApplySpecification(ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
    {
        ApplyCalls++;
        return base.ApplySpecification(specification, stage);
    }
}

public sealed class PreSaveInspectingRepository(HardeningContext dbContext) : RepositoryBase<Country>(dbContext)
{
    public bool SawModifiedBeforeBaseSave { get; private set; }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var prev = DbContext.ChangeTracker.AutoDetectChangesEnabled;
        DbContext.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            SawModifiedBeforeBaseSave = DbContext.ChangeTracker.Entries<Country>().Any(e => e.State == EntityState.Modified);
        }
        finally
        {
            DbContext.ChangeTracker.AutoDetectChangesEnabled = prev;
        }
        return base.SaveChangesAsync(cancellationToken);
    }
}

public sealed class FactoryRepository<T>(IDbContextFactory<HardeningContext> factory)
    : ContextFactoryRepositoryBase<T, HardeningContext>(factory) where T : class
{
    public Task<int> ExposeSaveChangesAsync(HardeningContext dbContext, CancellationToken ct = default)
        => SaveChangesAsync(dbContext, ct);

    public IQueryable<T> ExposeApplyEntity(ISpecification<T> spec, HardeningContext dbContext)
        => ApplySpecification(spec, dbContext);

    public IQueryable<TResult> ExposeApplyProjection<TResult>(ISpecification<T, TResult> spec, HardeningContext dbContext)
        => ApplySpecification(spec, dbContext);
}

public sealed class RecordingFactory(DbContextOptions<HardeningContext> options) : IDbContextFactory<HardeningContext>
{
    public int AsyncCalls { get; private set; }
    public List<HardeningContext> Made { get; } = [];

    public HardeningContext CreateDbContext() => throw new InvalidOperationException("Sync factory should not be called.");

    public async Task<HardeningContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
    {
        AsyncCalls++;
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        var ctx = new HardeningContext(options);
        Made.Add(ctx);
        return ctx;
    }
}

public sealed class ReadOnlyListView<T>(List<T> inner) : IReadOnlyList<T>
{
    public int Count => inner.Count;
    public T this[int index] => inner[index];
    public IEnumerator<T> GetEnumerator() => inner.GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class CountrySelection(Country[] enumerableItems, SpecialCountry indexedItem)
    : IEnumerable<Country>, IReadOnlyList<SpecialCountry>
{
    public int Count => 1;
    public SpecialCountry this[int index] => index == 0 ? indexedItem : throw new ArgumentOutOfRangeException(nameof(index));
    IEnumerator<Country> IEnumerable<Country>.GetEnumerator() => ((IEnumerable<Country>)enumerableItems).GetEnumerator();
    IEnumerator<SpecialCountry> IEnumerable<SpecialCountry>.GetEnumerator() { yield return indexedItem; }
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => ((IEnumerable<Country>)this).GetEnumerator();
}

public sealed class DualCollection(Country[] enumerableItems, SpecialCountry indexedItem)
    : ICollection<Country>, IReadOnlyList<SpecialCountry>
{
    public int Count => enumerableItems.Length;
    public bool IsReadOnly => true;
    public SpecialCountry this[int index] => index == 0 ? indexedItem : throw new ArgumentOutOfRangeException(nameof(index));
    public IEnumerator<Country> GetEnumerator() => ((IEnumerable<Country>)enumerableItems).GetEnumerator();
    IEnumerator<SpecialCountry> IEnumerable<SpecialCountry>.GetEnumerator() { yield return indexedItem; }
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    public void Add(Country item) => throw new NotSupportedException();
    public void Clear() => throw new NotSupportedException();
    public bool Contains(Country item) => Array.IndexOf(enumerableItems, item) >= 0;
    public void CopyTo(Country[] array, int arrayIndex) => enumerableItems.CopyTo(array, arrayIndex);
    public bool Remove(Country item) => throw new NotSupportedException();
}

public sealed class PausedFactory(DbContextOptions<HardeningContext> options) : IDbContextFactory<HardeningContext>
{
    public TaskCompletionSource CreationRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource AllowCreation { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public HardeningContext CreateDbContext() => new(options);

    public async Task<HardeningContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
    {
        CreationRequested.SetResult();
        await AllowCreation.Task;
        cancellationToken.ThrowIfCancellationRequested();
        return new HardeningContext(options);
    }
}

public sealed class SpyEvaluator : ISpecificationEvaluator
{
    public int Calls { get; private set; }

    public IQueryable<TResult> GetQuery<T, TResult>(IQueryable<T> inputQuery, ISpecification<T, TResult> specification) where T : class
    {
        Calls++;
        return SpecificationEvaluator.Default.GetQuery(inputQuery, specification);
    }

    public IQueryable<T> GetQuery<T>(IQueryable<T> inputQuery, ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full) where T : class
    {
        Calls++;
        return SpecificationEvaluator.Default.GetQuery(inputQuery, specification, stage);
    }
}

public sealed class OrphanThenIncludeSpec : Specification<Store>, ISpecification<Store>
{
    IEnumerable<IncludeExpressionInfo<Store>> ISpecification<Store>.IncludeExpressions { get; } =
    [
        IncludeExpressionInfo<Store>.ThenInclude((Company c) => c.Country),
    ];
}

public sealed class OrphanThenIncludeAfterEnumSpec : Specification<Store>, ISpecification<Store>
{
    IEnumerable<IncludeExpressionInfo<Store>> ISpecification<Store>.IncludeExpressions { get; } =
    [
        IncludeExpressionInfo<Store>.ThenIncludeAfterEnumerable((Store s) => s.Company),
    ];
}

public sealed class MismatchedIncludeSpec : Specification<Store>, ISpecification<Store>
{
    IEnumerable<IncludeExpressionInfo<Store>> ISpecification<Store>.IncludeExpressions { get; } =
    [
        IncludeExpressionInfo<Store>.Include(s => s.Company),
        IncludeExpressionInfo<Store>.ThenIncludeAfterEnumerable((Country c) => c.Name),
    ];
}

public sealed class CustomMalformedIncludeSpec : ISpecification<Store>
{
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Store>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Store>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<Store>> IncludeExpressions { get; } =
    [
        IncludeExpressionInfo<Store>.ThenInclude((Company c) => c.Country),
    ];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Store>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public Func<IEnumerable<Store>, IEnumerable<Store>>? PostProcessingAction => null;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public bool IsDistinct => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public IEnumerable<Store> Evaluate(IEnumerable<Store> entities) => entities;
    public bool IsSatisfiedBy(Store entity) => true;
    public PagedResult<Store> EvaluatePaged(IEnumerable<Store> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<Store> EvaluatePaged(IEnumerable<Store> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

public sealed class SqlRecorder : DbCommandInterceptor
{
    public int TotalCommands { get; private set; }
    public void Reset() => TotalCommands = 0;

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    { TotalCommands++; return base.ReaderExecuting(command, eventData, result); }
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    { TotalCommands++; return base.ReaderExecutingAsync(command, eventData, result, cancellationToken); }
    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    { TotalCommands++; return base.NonQueryExecuting(command, eventData, result); }
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    { TotalCommands++; return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken); }
    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    { TotalCommands++; return base.ScalarExecuting(command, eventData, result); }
    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    { TotalCommands++; return base.ScalarExecutingAsync(command, eventData, result, cancellationToken); }
}
