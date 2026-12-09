// Self-checking EF Core driver for #181: ContextFactoryRepositoryBase<TEntity, TContext> rename, async
// CreateDbContextAsync(CancellationToken) propagation across all 27 public methods (26 factory call sites) with
// pre-canceled failure paths, protected get-only DbContextFactory and SpecificationEvaluator access + constructor null
// guards, empty/null/deferred AddRangeAsync and DeleteRangeAsync handling, and ApplySpecification<TResult> null guards
// on both ContextFactoryRepositoryBase<TEntity, TContext> and RepositoryBase<T>.
using System.Data.Common;
using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

const string Catalog = "VerifySpecificationContextFactoryCleanupEFCore";

var server = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER");
if (string.IsNullOrEmpty(server))
{
    Console.Error.WriteLine("SPECIFICATION_TEST_SQL_SERVER is unset; verify run sets it.");
    return 2;
}

var sqlRecorder = new SqlRecorder();
var options = new DbContextOptionsBuilder<CleanupContext>()
    .UseSqlServer(new SqlConnectionStringBuilder(server) { InitialCatalog = Catalog }.ToString())
    .AddInterceptors(sqlRecorder)
    .Options;

await using (var db = new CleanupContext(options))
{
    await db.Database.EnsureDeletedAsync();
    await db.Database.EnsureCreatedAsync();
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
    await using var db = new CleanupContext(options);
    await db.Countries.ExecuteDeleteAsync();
    db.Countries.AddRange(
        new Country { Name = "Alpha" },
        new Country { Name = "Beta" },
        new Country { Name = "Gamma" });
    await db.SaveChangesAsync();
}

try
{
    await ResetSeedAsync();

    // 1. All 27 public methods invoke CreateDbContextAsync(token) with 0 sync CreateDbContext() calls.
    var alphaId = await GetCountryIdAsync(options, "Alpha");
    var asyncFactoryCases = new (string Label, Func<AuditingCountryRepository, CancellationToken, Task> Action)[]
    {
        ("async-get-by-id", async (r, ct) =>
        {
            var found = await r.GetByIdAsync(alphaId, ct);
            if (found?.Name != "Alpha") throw new InvalidOperationException($"Expected Alpha, got {found?.Name ?? "<null>"}");
        }),
        ("async-first-entity", async (r, ct) =>
        {
            var found = await r.FirstOrDefaultAsync(NameIs("Alpha"), ct);
            if (found?.Name != "Alpha") throw new InvalidOperationException($"Expected Alpha, got {found?.Name ?? "<null>"}");
        }),
        ("async-first-projected", async (r, ct) =>
        {
            var found = await r.FirstOrDefaultAsync(NameProjection("Alpha"), ct);
            if (found != "Alpha") throw new InvalidOperationException($"Expected Alpha, got {found ?? "<null>"}");
        }),
        ("async-single-entity", async (r, ct) =>
        {
            var found = await r.SingleOrDefaultAsync(NameIs("Alpha"), ct);
            if (found?.Name != "Alpha") throw new InvalidOperationException($"Expected Alpha, got {found?.Name ?? "<null>"}");
        }),
        ("async-single-projected", async (r, ct) =>
        {
            var found = await r.SingleOrDefaultAsync(NameProjection("Alpha"), ct);
            if (found != "Alpha") throw new InvalidOperationException($"Expected Alpha, got {found ?? "<null>"}");
        }),
        ("async-list-all", async (r, ct) =>
        {
            var all = await r.ListAsync(ct);
            if (all.Count != 3) throw new InvalidOperationException($"Expected 3, got {all.Count}");
        }),
        ("async-list-entity", async (r, ct) =>
        {
            var list = await r.ListAsync(NameIs("Alpha"), ct);
            if (list.Count != 1) throw new InvalidOperationException($"Expected 1, got {list.Count}");
        }),
        ("async-list-projected", async (r, ct) =>
        {
            var list = await r.ListAsync(NameProjection("Alpha"), ct);
            if (list.Count != 1 || list[0] != "Alpha") throw new InvalidOperationException($"Unexpected projection list count={list.Count}");
        }),
        ("async-count-entity", async (r, ct) =>
        {
            var count = await r.CountAsync(NameIs("Alpha"), ct);
            if (count != 1) throw new InvalidOperationException($"Expected 1, got {count}");
        }),
        ("async-count-all", async (r, ct) =>
        {
            var count = await r.CountAsync(ct);
            if (count != 3) throw new InvalidOperationException($"Expected 3, got {count}");
        }),
        ("async-any-entity", async (r, ct) =>
        {
            if (!await r.AnyAsync(NameIs("Alpha"), ct)) throw new InvalidOperationException("Expected true");
        }),
        ("async-any-all", async (r, ct) =>
        {
            if (!await r.AnyAsync(ct)) throw new InvalidOperationException("Expected true");
        }),
        ("async-count-projected", async (r, ct) =>
        {
            var count = await r.CountAsync(NameProjection("Alpha"), ct);
            if (count != 1) throw new InvalidOperationException($"Expected 1, got {count}");
        }),
        ("async-any-projected", async (r, ct) =>
        {
            if (!await r.AnyAsync(NameProjection("Alpha"), ct)) throw new InvalidOperationException("Expected true");
        }),
        ("async-paged-entity", async (r, ct) =>
        {
            var page = await r.PagedListAsync(OrderedCountries(), new PagingFilter { Page = 1, PageSize = 2 }, ct);
            if (page.Items.Count != 2 || page.Pagination.TotalItems != 3) throw new InvalidOperationException("Unexpected paged entity result");
        }),
        ("async-paged-projected", async (r, ct) =>
        {
            var page = await r.PagedListAsync(OrderedCountryNames(), new PagingFilter { Page = 1, PageSize = 2 }, ct);
            if (page.Items.Count != 2 || page.Pagination.TotalItems != 3) throw new InvalidOperationException("Unexpected paged projection result");
        }),
        ("async-stream-entity", async (r, ct) =>
        {
            var names = new List<string>();
            await foreach (var item in r.AsAsyncEnumerable(OrderedCountries()).WithCancellation(ct))
            {
                names.Add(item.Name);
            }
            if (names.Count != 3) throw new InvalidOperationException($"Expected 3 streamed entities, got {names.Count}");
        }),
        ("async-stream-projected", async (r, ct) =>
        {
            var names = new List<string>();
            await foreach (var name in r.AsAsyncEnumerable(OrderedCountryNames()).WithCancellation(ct))
            {
                names.Add(name);
            }
            if (names.Count != 3) throw new InvalidOperationException($"Expected 3 streamed names, got {names.Count}");
        }),
        ("async-add", async (r, ct) =>
        {
            var added = await r.AddAsync(new Country { Name = "Delta" }, ct);
            if (added.Id <= 0) throw new InvalidOperationException("Expected generated Id");
        }),
        ("async-add-range", async (r, ct) =>
        {
            var added = (await r.AddRangeAsync([new Country { Name = "Epsilon" }, new Country { Name = "Zeta" }], ct)).ToList();
            if (added.Count != 2 || added.Any(c => c.Id <= 0)) throw new InvalidOperationException("Expected 2 added rows");
        }),
        ("async-update", async (r, ct) =>
        {
            var id = await GetCountryIdAsync(options, "Delta");
            var rows = await r.UpdateAsync(new Country { Id = id, Name = "Delta-Updated" }, ct);
            if (rows != 1) throw new InvalidOperationException($"Expected 1 updated row, got {rows}");
        }),
        ("async-update-range", async (r, ct) =>
        {
            var id = await GetCountryIdAsync(options, "Epsilon");
            var rows = await r.UpdateRangeAsync([new Country { Id = id, Name = "Epsilon-Updated" }], ct);
            if (rows != 1) throw new InvalidOperationException($"Expected 1 updated row, got {rows}");
        }),
        ("async-delete", async (r, ct) =>
        {
            var id = await GetCountryIdAsync(options, "Delta-Updated");
            var rows = await r.DeleteAsync(new Country { Id = id, Name = "Delta-Updated" }, ct);
            if (rows != 1) throw new InvalidOperationException($"Expected 1 deleted row, got {rows}");
        }),
        ("async-delete-range-entities", async (r, ct) =>
        {
            var id = await GetCountryIdAsync(options, "Epsilon-Updated");
            var rows = await r.DeleteRangeAsync([new Country { Id = id, Name = "Epsilon-Updated" }], ct);
            if (rows != 1) throw new InvalidOperationException($"Expected 1 deleted row, got {rows}");
        }),
        ("async-delete-range-spec", async (r, ct) =>
        {
            var rows = await r.DeleteRangeAsync(NameIs("Zeta"), ct);
            if (rows != 1) throw new InvalidOperationException($"Expected 1 deleted row, got {rows}");
        }),
        ("async-execute-update", async (r, ct) =>
        {
            var rows = await r.ExecuteUpdateAsync(NameIs("Gamma"), s => s.SetProperty(c => c.Name, "Gamma-Bulk"), ct);
            if (rows != 1) throw new InvalidOperationException($"Expected 1 bulk updated row, got {rows}");
        }),
        ("async-execute-delete", async (r, ct) =>
        {
            var rows = await r.ExecuteDeleteAsync(NameIs("Gamma-Bulk"), ct);
            if (rows != 1) throw new InvalidOperationException($"Expected 1 bulk deleted row, got {rows}");
        }),
    };

    foreach (var (label, action) in asyncFactoryCases)
    {
        using var cts = new CancellationTokenSource();
        var factory = new AsyncRecordingContextFactory(options);
        var repo = new AuditingCountryRepository(factory);
        await action(repo, cts.Token);

        var ok = factory.SyncCallCount == 0
            && factory.AsyncCallCount == 1
            && factory.Tokens.Count == 1
            && factory.Tokens[0] == cts.Token
            && factory.Made.Count == 1
            && factory.Made[0].IsDisposed;
        Check(label, ok, $"sync={factory.SyncCallCount}, async={factory.AsyncCallCount}, tokenMatch={factory.Tokens.FirstOrDefault() == cts.Token}, made={factory.Made.Count}, disposed={factory.Made.Count(x => x.IsDisposed)}");
    }

    await ResetSeedAsync();
    alphaId = await GetCountryIdAsync(options, "Alpha");

    // 2. Pre-canceled token cancels inside CreateDbContextAsync with 0 SQL and 0 leaked contexts.
    var cancelCases = new (string Label, Func<AuditingCountryRepository, CancellationToken, Task> Action)[]
    {
        ("cancel-get-by-id", (r, ct) => r.GetByIdAsync(alphaId, ct)),
        ("cancel-first-entity", (r, ct) => r.FirstOrDefaultAsync(NameIs("Alpha"), ct)),
        ("cancel-first-projected", (r, ct) => r.FirstOrDefaultAsync(NameProjection("Alpha"), ct)),
        ("cancel-single-entity", (r, ct) => r.SingleOrDefaultAsync(NameIs("Alpha"), ct)),
        ("cancel-single-projected", (r, ct) => r.SingleOrDefaultAsync(NameProjection("Alpha"), ct)),
        ("cancel-list-all", (r, ct) => r.ListAsync(ct)),
        ("cancel-list-entity", (r, ct) => r.ListAsync(NameIs("Alpha"), ct)),
        ("cancel-list-projected", (r, ct) => r.ListAsync(NameProjection("Alpha"), ct)),
        ("cancel-count-entity", (r, ct) => r.CountAsync(NameIs("Alpha"), ct)),
        ("cancel-count-all", (r, ct) => r.CountAsync(ct)),
        ("cancel-any-entity", (r, ct) => r.AnyAsync(NameIs("Alpha"), ct)),
        ("cancel-any-all", (r, ct) => r.AnyAsync(ct)),
        ("cancel-count-projected", (r, ct) => r.CountAsync(NameProjection("Alpha"), ct)),
        ("cancel-any-projected", (r, ct) => r.AnyAsync(NameProjection("Alpha"), ct)),
        ("cancel-paged-entity", (r, ct) => r.PagedListAsync(OrderedCountries(), new PagingFilter { Page = 1, PageSize = 2 }, ct)),
        ("cancel-paged-projected", (r, ct) => r.PagedListAsync(OrderedCountryNames(), new PagingFilter { Page = 1, PageSize = 2 }, ct)),
        ("cancel-stream-entity", async (r, ct) =>
        {
            await foreach (var _ in r.AsAsyncEnumerable(OrderedCountries()).WithCancellation(ct)) { }
        }),
        ("cancel-stream-projected", async (r, ct) =>
        {
            await foreach (var _ in r.AsAsyncEnumerable(OrderedCountryNames()).WithCancellation(ct)) { }
        }),
        ("cancel-add", (r, ct) => r.AddAsync(new Country { Name = "Never" }, ct)),
        ("cancel-add-range", (r, ct) => r.AddRangeAsync([new Country { Name = "Never" }], ct)),
        ("cancel-update", (r, ct) => r.UpdateAsync(new Country { Id = alphaId, Name = "Never" }, ct)),
        ("cancel-update-range", (r, ct) => r.UpdateRangeAsync([new Country { Id = alphaId, Name = "Never" }], ct)),
        ("cancel-delete", (r, ct) => r.DeleteAsync(new Country { Id = alphaId, Name = "Alpha" }, ct)),
        ("cancel-delete-range-entities", (r, ct) => r.DeleteRangeAsync([new Country { Id = alphaId, Name = "Alpha" }], ct)),
        ("cancel-delete-range-spec", (r, ct) => r.DeleteRangeAsync(NameIs("Alpha"), ct)),
        ("cancel-execute-update", (r, ct) => r.ExecuteUpdateAsync(NameIs("Alpha"), s => s.SetProperty(c => c.Name, "Never"), ct)),
        ("cancel-execute-delete", (r, ct) => r.ExecuteDeleteAsync(NameIs("Alpha"), ct)),
    };

    foreach (var (label, action) in cancelCases)
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var factory = new AsyncRecordingContextFactory(options);
        var repo = new AuditingCountryRepository(factory);
        sqlRecorder.Reset();

        Exception? caught = null;
        try
        {
            await action(repo, cts.Token);
        }
        catch (Exception ex)
        {
            caught = ex;
        }

        var isWriteCancel = label is "cancel-add"
            or "cancel-add-range"
            or "cancel-update"
            or "cancel-update-range"
            or "cancel-delete"
            or "cancel-delete-range-entities"
            or "cancel-delete-range-spec"
            or "cancel-execute-update"
            or "cancel-execute-delete";
        var expectedAsyncCalls = isWriteCancel ? 0 : 1;
        var ok = caught is OperationCanceledException
            && factory.SyncCallCount == 0
            && factory.AsyncCallCount == expectedAsyncCalls
            && (expectedAsyncCalls == 0 || factory.Tokens[0] == cts.Token)
            && factory.Made.Count == 0
            && sqlRecorder.TotalCommands == 0
            && repo.SavedOn.Count == 0;
        Check(label, ok, $"ex={caught?.GetType().Name ?? "<none>"}, sync={factory.SyncCallCount}, async={factory.AsyncCallCount}, made={factory.Made.Count}, sql={sqlRecorder.TotalCommands}");
    }

    // 2b. Mid-creation cancellation inside CreateDbContextAsync for DeleteRangeAsync(spec, ct).
    {
        using var cts = new CancellationTokenSource();
        var factory = new AsyncRecordingContextFactory(options, onCreateAsync: () => cts.Cancel());
        var repo = new AuditingCountryRepository(factory);
        sqlRecorder.Reset();

        Exception? caught = null;
        try
        {
            await repo.DeleteRangeAsync(NameIs("Alpha"), cts.Token);
        }
        catch (Exception ex)
        {
            caught = ex;
        }

        var ok = caught is OperationCanceledException
            && factory.SyncCallCount == 0
            && factory.AsyncCallCount == 1
            && factory.Tokens.Count == 1
            && factory.Tokens[0] == cts.Token
            && factory.Made.Count == 0
            && sqlRecorder.TotalCommands == 0
            && repo.SavedOn.Count == 0;
        Check("cancel-mid-creation-delete-range-spec", ok, $"ex={caught?.GetType().Name ?? "<none>"}, sync={factory.SyncCallCount}, async={factory.AsyncCallCount}, made={factory.Made.Count}, sql={sqlRecorder.TotalCommands}");
    }

    // 3. Protected get-only DbContextFactory and SpecificationEvaluator properties & constructor null checks.
    {
        var baseType = typeof(ContextFactoryRepositoryBase<,>);
        var factoryProp = baseType.GetProperty("DbContextFactory", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        var evalProp = baseType.GetProperty("SpecificationEvaluator", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        Check("protected-property-modifiers",
            factoryProp is not null && factoryProp.GetMethod is { IsFamily: true } && factoryProp.SetMethod is null
            && evalProp is not null && evalProp.GetMethod is { IsFamily: true } && evalProp.SetMethod is null,
            $"factoryProp={factoryProp}, evalProp={evalProp}");

        var factory = new AsyncRecordingContextFactory(options);
        var customEvaluator = new SpySpecificationEvaluator(SpecificationEvaluator.Default);
        var defaultRepo = new CustomDerivedRepository(factory);
        var customRepo = new CustomDerivedRepository(factory, customEvaluator);

        Check("protected-property-values",
            ReferenceEquals(defaultRepo.ExposedFactory, factory)
            && ReferenceEquals(defaultRepo.ExposedEvaluator, SpecificationEvaluator.Default)
            && ReferenceEquals(customRepo.ExposedFactory, factory)
            && ReferenceEquals(customRepo.ExposedEvaluator, customEvaluator),
            "Protected property instances did not match constructor arguments");

        using var cts = new CancellationTokenSource();
        var customCount = await customRepo.CountMatchingCustomAsync(NameIs("Alpha"), cts.Token);
        Check("protected-custom-subclass-query",
            customCount == 1 && customEvaluator.EntityCalls == 1 && factory.AsyncCallCount == 1 && factory.Made.Count == 1 && factory.Made[0].IsDisposed,
            $"count={customCount}, evalCalls={customEvaluator.EntityCalls}, async={factory.AsyncCallCount}");

        var changed = await customRepo.WriteMatchingCustomAsync(NameIs("Alpha"), cts.Token);
        await using (var confirmation = new CleanupContext(options))
        {
            var persisted = await confirmation.Countries.CountAsync(c => c.Name == "Alpha-Custom");
            Check("protected-custom-subclass-write",
                changed == 1 && persisted == 1
                && customEvaluator.EntityCalls == 2 && factory.AsyncCallCount == 2
                && factory.Made.Count == 2 && factory.Made.All(c => c.IsDisposed),
                $"changed={changed}, persisted={persisted}, evalCalls={customEvaluator.EntityCalls}, async={factory.AsyncCallCount}, disposed={factory.Made.Count(c => c.IsDisposed)}");
        }

        ArgumentNullException? nullFactory1 = null;
        try { _ = new CustomDerivedRepository(null!); } catch (ArgumentNullException ex) { nullFactory1 = ex; }
        ArgumentNullException? nullFactory2 = null;
        try { _ = new CustomDerivedRepository(null!, customEvaluator); } catch (ArgumentNullException ex) { nullFactory2 = ex; }
        ArgumentNullException? nullEvaluator = null;
        var unusedFactory = new AsyncRecordingContextFactory(options);
        try { _ = new CustomDerivedRepository(unusedFactory, null!); } catch (ArgumentNullException ex) { nullEvaluator = ex; }

        Check("ctor-null-guards",
            nullFactory1?.ParamName == "dbContextFactory"
            && nullFactory2?.ParamName == "dbContextFactory"
            && nullEvaluator?.ParamName == "specificationEvaluator"
            && unusedFactory.SyncCallCount == 0
            && unusedFactory.AsyncCallCount == 0,
            $"p1={nullFactory1?.ParamName}, p2={nullFactory2?.ParamName}, p3={nullEvaluator?.ParamName}");
    }

    // 4. Empty-range short-circuit and null/single-pass handling for AddRangeAsync and DeleteRangeAsync.
    {
        var factory = new AsyncRecordingContextFactory(options);
        var repo = new AuditingCountryRepository(factory);
        sqlRecorder.Reset();

        var emptyArray = Array.Empty<Country>();
        var addArrayResult = await repo.AddRangeAsync(emptyArray);
        Check("empty-add-range-array",
            ReferenceEquals(addArrayResult, emptyArray) && factory.AsyncCallCount == 0 && factory.SyncCallCount == 0 && sqlRecorder.TotalCommands == 0 && repo.SavedOn.Count == 0,
            $"sameRef={ReferenceEquals(addArrayResult, emptyArray)}, async={factory.AsyncCallCount}, sql={sqlRecorder.TotalCommands}");

        var emptyDeferredAdd = new SinglePassEnumerable<Country>();
        var addDeferredResult = await repo.AddRangeAsync(emptyDeferredAdd);
        Check("empty-add-range-deferred",
            !addDeferredResult.Any() && !addDeferredResult.Any() && emptyDeferredAdd.Enumerations == 1 && factory.AsyncCallCount == 0 && sqlRecorder.TotalCommands == 0 && repo.SavedOn.Count == 0,
            $"enums={emptyDeferredAdd.Enumerations}, async={factory.AsyncCallCount}, sql={sqlRecorder.TotalCommands}");

        var delArrayResult = await repo.DeleteRangeAsync(Array.Empty<Country>());
        Check("empty-delete-range-array",
            delArrayResult == 0 && factory.AsyncCallCount == 0 && factory.SyncCallCount == 0 && sqlRecorder.TotalCommands == 0 && repo.SavedOn.Count == 0,
            $"result={delArrayResult}, async={factory.AsyncCallCount}, sql={sqlRecorder.TotalCommands}");

        var emptyDeferredDelete = new SinglePassEnumerable<Country>();
        var delDeferredResult = await repo.DeleteRangeAsync(emptyDeferredDelete);
        Check("empty-delete-range-deferred",
            delDeferredResult == 0 && emptyDeferredDelete.Enumerations == 1 && factory.AsyncCallCount == 0 && sqlRecorder.TotalCommands == 0 && repo.SavedOn.Count == 0,
            $"result={delDeferredResult}, enums={emptyDeferredDelete.Enumerations}, async={factory.AsyncCallCount}, sql={sqlRecorder.TotalCommands}");

        ArgumentNullException? addNull = null;
        try { _ = await repo.AddRangeAsync(null!); } catch (ArgumentNullException ex) { addNull = ex; }
        ArgumentNullException? delNull = null;
        try { _ = await repo.DeleteRangeAsync((IEnumerable<Country>)null!); } catch (ArgumentNullException ex) { delNull = ex; }
        Check("null-range-guards",
            addNull?.ParamName == "entities" && delNull?.ParamName == "entities" && factory.AsyncCallCount == 0 && sqlRecorder.TotalCommands == 0,
            $"add={addNull?.ParamName}, del={delNull?.ParamName}, async={factory.AsyncCallCount}");

        var nonEmptyDeferredAdd = new SinglePassEnumerable<Country>(
            new Country { Name = "SinglePass-Add-1" },
            new Country { Name = "SinglePass-Add-2" });
        var addedDeferred = await repo.AddRangeAsync(nonEmptyDeferredAdd);
        var addedFirstPass = addedDeferred.ToList();
        var addedSecondPass = addedDeferred.ToList();
        Check("deferred-add-range-single-pass",
            addedFirstPass.Count == 2
            && addedFirstPass.All(c => c.Id > 0)
            && ReferenceEquals(addedFirstPass[0], addedSecondPass[0])
            && ReferenceEquals(addedFirstPass[1], addedSecondPass[1])
            && nonEmptyDeferredAdd.Enumerations == 1
            && factory.AsyncCallCount == 1
            && factory.Made.Count == 1
            && factory.Made[0].IsDisposed
            && repo.SavedOn.Count == 1,
            $"count={addedFirstPass.Count}, enums={nonEmptyDeferredAdd.Enumerations}, async={factory.AsyncCallCount}, disposed={factory.Made.Count(x => x.IsDisposed)}");

        var betaId = await GetCountryIdAsync(options, "Beta");
        var gammaId = await GetCountryIdAsync(options, "Gamma");
        var nonEmptyDeferredDelete = new SinglePassEnumerable<Country>(
            new Country { Id = betaId, Name = "" },
            new Country { Id = gammaId, Name = "" });
        var deleted = await repo.DeleteRangeAsync(nonEmptyDeferredDelete);
        Check("deferred-delete-range-single-pass",
            deleted == 2 && nonEmptyDeferredDelete.Enumerations == 1 && factory.AsyncCallCount == 2 && factory.Made.Count == 2 && factory.Made.All(x => x.IsDisposed) && repo.SavedOn.Count == 2,
            $"deleted={deleted}, enums={nonEmptyDeferredDelete.Enumerations}, async={factory.AsyncCallCount}, disposed={factory.Made.Count(x => x.IsDisposed)}");
    }

    // 5. ApplySpecification<TResult> null guard on both ContextFactoryRepositoryBase and RepositoryBase.
    {
        var spyEval = new SpySpecificationEvaluator(SpecificationEvaluator.Default);
        var factory = new AsyncRecordingContextFactory(options);
        var factoryRepo = new CustomDerivedRepository(factory, spyEval);
        await using var db = new CleanupContext(options);
        var scopedRepo = new CustomScopedRepository(db, spyEval);

        ArgumentNullException? factoryEx = null;
        try { _ = factoryRepo.ExposeApplyProjection<string>(null!, db); } catch (ArgumentNullException ex) { factoryEx = ex; }

        ArgumentNullException? scopedEx = null;
        try { _ = scopedRepo.ExposeApplyProjection<string>(null!); } catch (ArgumentNullException ex) { scopedEx = ex; }

        Check("apply-specification-projection-null-guards",
            factoryEx?.ParamName == "specification"
            && scopedEx?.ParamName == "specification"
            && spyEval.ProjectionCalls == 0,
            $"factoryEx={factoryEx?.ParamName}, scopedEx={scopedEx?.ParamName}, projCalls={spyEval.ProjectionCalls}");
    }
}
finally
{
    SqlConnection.ClearAllPools();
    await using var db = new CleanupContext(options);
    await db.Database.EnsureDeletedAsync();
}

if (failures > 0)
{
    Console.WriteLine($"FAILED ({failures} checks failed)");
    return 1;
}

Console.WriteLine("ALL CHECKS PASSED");
return 0;

static async Task<int> GetCountryIdAsync(DbContextOptions<CleanupContext> options, string name)
{
    await using var db = new CleanupContext(options);
    return await db.Countries.Where(c => c.Name == name).Select(c => c.Id).SingleAsync();
}

static Specification<Country> NameIs(string name)
{
    var spec = new Specification<Country>();
    spec.Query.Where(c => c.Name == name);
    return spec;
}

static Specification<Country, string> NameProjection(string name)
{
    var spec = new Specification<Country, string>();
    spec.Query.Where(c => c.Name == name).Select(c => c.Name);
    return spec;
}

static Specification<Country> OrderedCountries()
{
    var spec = new Specification<Country>();
    spec.Query.OrderBy(c => c.Name);
    return spec;
}

static Specification<Country, string> OrderedCountryNames()
{
    var spec = new Specification<Country, string>();
    spec.Query.OrderBy(c => c.Name).Select(c => c.Name);
    return spec;
}

public sealed class Country
{
    public int Id { get; set; }
    public required string Name { get; set; }
}

public sealed class CleanupContext(DbContextOptions<CleanupContext> options) : DbContext(options)
{
    public bool IsDisposed { get; private set; }
    public DbSet<Country> Countries => Set<Country>();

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

public sealed class AsyncRecordingContextFactory(DbContextOptions<CleanupContext> options, Action? onCreateAsync = null) : IDbContextFactory<CleanupContext>
{
    public int SyncCallCount { get; private set; }
    public int AsyncCallCount { get; private set; }
    public List<CancellationToken> Tokens { get; } = [];
    public List<CleanupContext> Made { get; } = [];

    public CleanupContext CreateDbContext()
    {
        SyncCallCount++;
        throw new InvalidOperationException("Synchronous CreateDbContext() must not be called.");
    }

    public async Task<CleanupContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
    {
        AsyncCallCount++;
        Tokens.Add(cancellationToken);
        await Task.Yield();
        onCreateAsync?.Invoke();
        cancellationToken.ThrowIfCancellationRequested();
        var context = new CleanupContext(options);
        Made.Add(context);
        return context;
    }
}

public sealed class AuditingCountryRepository(IDbContextFactory<CleanupContext> dbContextFactory)
    : ContextFactoryRepositoryBase<Country, CleanupContext>(dbContextFactory)
{
    public List<CleanupContext> SavedOn { get; } = [];

    protected override Task<int> SaveChangesAsync(CleanupContext dbContext, CancellationToken cancellationToken = default)
    {
        SavedOn.Add(dbContext);
        return base.SaveChangesAsync(dbContext, cancellationToken);
    }
}

public sealed class CustomDerivedRepository : ContextFactoryRepositoryBase<Country, CleanupContext>
{
    public CustomDerivedRepository(IDbContextFactory<CleanupContext> dbContextFactory)
        : base(dbContextFactory)
    {
    }

    public CustomDerivedRepository(IDbContextFactory<CleanupContext> dbContextFactory, ISpecificationEvaluator specificationEvaluator)
        : base(dbContextFactory, specificationEvaluator)
    {
    }

    public IDbContextFactory<CleanupContext> ExposedFactory => DbContextFactory;
    public ISpecificationEvaluator ExposedEvaluator => SpecificationEvaluator;

    public async Task<int> CountMatchingCustomAsync(ISpecification<Country> spec, CancellationToken cancellationToken = default)
    {
        await using var db = await DbContextFactory.CreateDbContextAsync(cancellationToken);
        return await SpecificationEvaluator.GetQuery(db.Countries.AsQueryable(), spec).CountAsync(cancellationToken);
    }

    public async Task<int> WriteMatchingCustomAsync(ISpecification<Country> spec, CancellationToken cancellationToken = default)
    {
        await using var db = await DbContextFactory.CreateDbContextAsync(cancellationToken);
        var country = await SpecificationEvaluator.GetQuery(db.Countries.AsQueryable(), spec).SingleAsync(cancellationToken);
        country.Name = "Alpha-Custom";
        return await db.SaveChangesAsync(cancellationToken);
    }

    public IQueryable<TResult> ExposeApplyProjection<TResult>(ISpecification<Country, TResult> spec, CleanupContext dbContext)
        => ApplySpecification(spec, dbContext);
}

public sealed class SinglePassEnumerable<T>(params T[] items) : IEnumerable<T>
{
    public int Enumerations { get; private set; }

    public IEnumerator<T> GetEnumerator()
    {
        Enumerations++;
        if (Enumerations > 1)
        {
            throw new InvalidOperationException($"Single-pass input was enumerated {Enumerations} times.");
        }

        return ((IEnumerable<T>)items).GetEnumerator();
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class CustomScopedRepository(CleanupContext dbContext, ISpecificationEvaluator evaluator)
    : RepositoryBase<Country>(dbContext, evaluator)
{
    public IQueryable<TResult> ExposeApplyProjection<TResult>(ISpecification<Country, TResult> spec)
        => ApplySpecification(spec);
}

public sealed class SpySpecificationEvaluator(ISpecificationEvaluator inner) : ISpecificationEvaluator
{
    public int EntityCalls { get; private set; }
    public int ProjectionCalls { get; private set; }

    public IQueryable<TResult> GetQuery<T, TResult>(IQueryable<T> inputQuery, ISpecification<T, TResult> specification) where T : class
    {
        ProjectionCalls++;
        return inner.GetQuery(inputQuery, specification);
    }

    public IQueryable<T> GetQuery<T>(IQueryable<T> inputQuery, ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full) where T : class
    {
        EntityCalls++;
        return inner.GetQuery(inputQuery, specification, stage);
    }
}

public sealed class SqlRecorder : DbCommandInterceptor
{
    public int TotalCommands { get; private set; }

    public void Reset() => TotalCommands = 0;

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        TotalCommands++;
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        TotalCommands++;
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        TotalCommands++;
        return base.NonQueryExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        TotalCommands++;
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        TotalCommands++;
        return base.ScalarExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        TotalCommands++;
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }
}
