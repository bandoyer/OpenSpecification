// Self-checking EF Core + In-Memory verification driver for #178:
// 1. DeleteRangeAsync(ISpecification<T>) executes SELECT asynchronously (0 sync ReaderExecuting calls) and observes
//    CancellationToken across RepositoryBase<T>, ContextFactoryRepositoryBaseOfT<TEntity, TContext>, and InMemoryRepository<T>.
// 2. DeleteRangeAsync(ISpecification<T>) rejects projection specifications (Select, SelectMany, GroupBy, custom
//    ISpecification<T, TResult>) with NotSupportedException (0 SQL, 0 factory contexts, 0 deletions), preserves
//    PostProcessingAction guard precedence, and still accepts cross-entity Specification<T> + ISpecification<TOther, TResult>.
// 3. AddRangeAsync(IEnumerable<T>) materializes deferred sequences once and returns the actual saved instances with
//    generated keys populated (preserving ICollection<T> reference identity on EF Core), and throws ArgumentNullException
//    eagerly (0 SQL, 0 factory contexts) on null entities.
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Testing;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User ID=sa;Password=P@ssword1;TrustServerCertificate=True;Encrypt=False;";
var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString)
{
    InitialCatalog = "VerifySpecificationDeleteRangeAddRangeEFCore",
};

var interceptor = new AsyncOnlyCommandInterceptor();
var options = new DbContextOptionsBuilder<AuditDbContext>()
    .UseSqlServer(builder.ConnectionString)
    .AddInterceptors(interceptor)
    .Options;

var failures = new List<string>();

await using (var setup = new AuditDbContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
}

try
{
    await VerifyAsyncDeleteRangeAsync();
    await VerifyCanceledDeleteRangeAsync();
    await VerifyProjectionGuardDeleteRangeAsync();
    await VerifyAddRangeMaterializationAsync();
    await VerifyAddRangeNullGuardAsync();
}
finally
{
    await using var teardown = new AuditDbContext(options);
    await teardown.Database.EnsureDeletedAsync();
}

if (failures.Count > 0)
{
    Console.Error.WriteLine($"FAILURES ({failures.Count}):");
    foreach (var f in failures)
    {
        Console.Error.WriteLine($"  - {f}");
    }
    return 1;
}

Console.WriteLine("ALL CHECKS PASSED");
return 0;

void CheckCondition(string label, bool condition, string detail)
{
    Console.WriteLine($"{label}: {(condition ? "ok" : "FAIL")} ({detail})");
    if (!condition)
    {
        failures.Add($"{label}: {detail}");
    }
}

async Task ResetAndSeedAsync()
{
    interceptor.BlockSyncReader = false;
    await using var db = new AuditDbContext(options);
    db.LineItems.RemoveRange(db.LineItems);
    db.Widgets.RemoveRange(db.Widgets);
    await db.SaveChangesAsync();

    var alpha = new Widget
    {
        Name = "Alpha",
        Category = "Core",
        Items = [new LineItem { Label = "A1" }, new LineItem { Label = "A2" }],
    };
    var beta = new Widget
    {
        Name = "Beta",
        Category = "Core",
        Items = [new LineItem { Label = "B1" }],
    };
    var gamma = new Widget
    {
        Name = "Gamma",
        Category = "Edge",
        Items = [new LineItem { Label = "G1" }],
    };
    db.Widgets.AddRange(alpha, beta, gamma);
    await db.SaveChangesAsync();
}

async Task<int> CountWidgetsAsync()
{
    interceptor.BlockSyncReader = false;
    await using var db = new AuditDbContext(options);
    return await db.Widgets.CountAsync();
}

async Task VerifyAsyncDeleteRangeAsync()
{
    await ResetAndSeedAsync();

    // RepositoryBase<T>
    interceptor.Reset();
    interceptor.BlockSyncReader = true;
    await using (var db = new AuditDbContext(options))
    {
        var repo = new WidgetRepository(db);
        var deleted = await repo.DeleteRangeAsync(new WidgetsByCategorySpec("Core"));
        CheckCondition(
            "repo-delete-range-async",
            deleted >= 2 && interceptor.SyncReaderCalls == 0 && interceptor.AsyncReaderCalls >= 1,
            $"deleted={deleted}, sync={interceptor.SyncReaderCalls}, async={interceptor.AsyncReaderCalls}");
    }
    CheckCondition("repo-delete-range-remaining", await CountWidgetsAsync() == 1, $"remaining={await CountWidgetsAsync()}");

    // ContextFactoryRepositoryBaseOfT
    await ResetAndSeedAsync();
    var factory = new RecordingContextFactory(options);
    interceptor.Reset();
    interceptor.BlockSyncReader = true;
    var factoryRepo = new WidgetFactoryRepository(factory);
    var factoryDeleted = await factoryRepo.DeleteRangeAsync(new WidgetsByCategorySpec("Edge"));
    CheckCondition(
        "factory-delete-range-async",
        factoryDeleted >= 1
            && interceptor.SyncReaderCalls == 0
            && interceptor.AsyncReaderCalls >= 1
            && factory.Made.Count == 1
            && factory.Made[0].IsDisposed,
        $"deleted={factoryDeleted}, sync={interceptor.SyncReaderCalls}, async={interceptor.AsyncReaderCalls}, contexts={factory.Made.Count}, disposed={factory.Made.SingleOrDefault()?.IsDisposed}");
    CheckCondition("factory-delete-range-remaining", await CountWidgetsAsync() == 2, $"remaining={await CountWidgetsAsync()}");
    interceptor.BlockSyncReader = false;
}

async Task VerifyCanceledDeleteRangeAsync()
{
    await ResetAndSeedAsync();
    using var cts = new CancellationTokenSource();
    cts.Cancel();

    // RepositoryBase<T> (with an already-open connection so EF Core would dispatch SQL unless the token is checked eagerly)
    await using (var db = new AuditDbContext(options))
    {
        await db.Database.OpenConnectionAsync();
        interceptor.Reset();
        var repo = new WidgetRepository(db);
        Exception? caught = null;
        try
        {
            await repo.DeleteRangeAsync(new WidgetsByCategorySpec("Core"), cts.Token);
        }
        catch (Exception ex)
        {
            caught = ex;
        }

        CheckCondition(
            "repo-delete-range-canceled",
            caught is OperationCanceledException && interceptor.TotalSqlCommands == 0 && repo.SaveCalls == 0,
            $"ex={caught?.GetType().Name ?? "none"}, sql={interceptor.TotalSqlCommands}, saves={repo.SaveCalls}");
    }
    CheckCondition("repo-delete-range-canceled-rows", await CountWidgetsAsync() == 3, $"remaining={await CountWidgetsAsync()}");

    // ContextFactoryRepositoryBaseOfT
    var factory = new RecordingContextFactory(options);
    var factoryRepo = new WidgetFactoryRepository(factory);
    interceptor.Reset();
    Exception? factoryCaught = null;
    try
    {
        await factoryRepo.DeleteRangeAsync(new WidgetsByCategorySpec("Core"), cts.Token);
    }
    catch (Exception ex)
    {
        factoryCaught = ex;
    }
    CheckCondition(
        "factory-delete-range-canceled",
        factoryCaught is OperationCanceledException
            && interceptor.TotalSqlCommands == 0
            && factoryRepo.SaveCalls == 0
            && factory.Made.Count == 0,
        $"ex={factoryCaught?.GetType().Name ?? "none"}, sql={interceptor.TotalSqlCommands}, saves={factoryRepo.SaveCalls}, contexts={factory.Made.Count}");
    CheckCondition("factory-delete-range-canceled-rows", await CountWidgetsAsync() == 3, $"remaining={await CountWidgetsAsync()}");

    // InMemoryRepository<T>
    var inMemory = new InMemoryRepository<Widget>([new Widget { Id = 1, Name = "Alpha", Category = "Core" }]);
    Exception? inMemoryCaught = null;
    try
    {
        await inMemory.DeleteRangeAsync(new WidgetsByCategorySpec("Core"), cts.Token);
    }
    catch (Exception ex)
    {
        inMemoryCaught = ex;
    }
    CheckCondition(
        "inmemory-delete-range-canceled",
        inMemoryCaught is OperationCanceledException && await inMemory.CountAsync() == 1,
        $"ex={inMemoryCaught?.GetType().Name ?? "none"}, count={await inMemory.CountAsync()}");
}

async Task VerifyProjectionGuardDeleteRangeAsync()
{
    await ResetAndSeedAsync();

    var projectionSpecs = new (string Name, ISpecification<Widget> Spec, string ExpectedType)[]
    {
        ("select", new WidgetSelectSpec(), nameof(WidgetSelectSpec)),
        ("select-many", new WidgetSelectManySpec(), nameof(WidgetSelectManySpec)),
        ("groupby", new WidgetGroupBySpec(), nameof(WidgetGroupBySpec)),
        ("custom-interface", new CustomProjectedWidgetSpec(), nameof(CustomProjectedWidgetSpec)),
    };

    var factory = new RecordingContextFactory(options);
    var factoryRepo = new WidgetFactoryRepository(factory);
    var inMemory = new InMemoryRepository<Widget>([
        new Widget { Id = 1, Name = "Alpha", Category = "Core" },
        new Widget { Id = 2, Name = "Gamma", Category = "Edge" },
    ]);

    foreach (var (name, spec, expectedType) in projectionSpecs)
    {
        // RepositoryBase<T>
        interceptor.Reset();
        await using (var db = new AuditDbContext(options))
        {
            var repo = new WidgetRepository(db);
            Exception? caught = null;
            try
            {
                await repo.DeleteRangeAsync(spec);
            }
            catch (Exception ex)
            {
                caught = ex;
            }
            CheckCondition(
                $"repo-delete-range-reject-{name}",
                caught is NotSupportedException && caught.Message.Contains(expectedType, StringComparison.Ordinal) && interceptor.TotalSqlCommands == 0,
                $"ex={caught?.GetType().Name ?? "none"}, sql={interceptor.TotalSqlCommands}, msg={caught?.Message}");
        }

        // ContextFactoryRepositoryBaseOfT
        factory.Made.Clear();
        interceptor.Reset();
        Exception? factoryCaught = null;
        try
        {
            await factoryRepo.DeleteRangeAsync(spec);
        }
        catch (Exception ex)
        {
            factoryCaught = ex;
        }
        CheckCondition(
            $"factory-delete-range-reject-{name}",
            factoryCaught is NotSupportedException
                && factoryCaught.Message.Contains(expectedType, StringComparison.Ordinal)
                && interceptor.TotalSqlCommands == 0
                && factory.Made.Count == 0,
            $"ex={factoryCaught?.GetType().Name ?? "none"}, sql={interceptor.TotalSqlCommands}, contexts={factory.Made.Count}");

        // InMemoryRepository<T>
        Exception? inMemoryCaught = null;
        try
        {
            await inMemory.DeleteRangeAsync(spec);
        }
        catch (Exception ex)
        {
            inMemoryCaught = ex;
        }
        CheckCondition(
            $"inmemory-delete-range-reject-{name}",
            inMemoryCaught is NotSupportedException
                && inMemoryCaught.Message.Contains(expectedType, StringComparison.Ordinal)
                && await inMemory.CountAsync() == 2,
            $"ex={inMemoryCaught?.GetType().Name ?? "none"}, count={await inMemory.CountAsync()}");
    }

    CheckCondition("projection-guard-rows-untouched", await CountWidgetsAsync() == 3, $"remaining={await CountWidgetsAsync()}");

    // PostProcessingAction precedence over projection guard
    var postProcProjection = new PostProcessedProjectionSpec();
    await using (var db = new AuditDbContext(options))
    {
        var repo = new WidgetRepository(db);
        Exception? repoCaught = null;
        try { await repo.DeleteRangeAsync(postProcProjection); } catch (Exception ex) { repoCaught = ex; }
        CheckCondition(
            "repo-postprocessing-precedence",
            repoCaught is NotSupportedException && repoCaught.Message.Contains("PostProcessingAction", StringComparison.Ordinal),
            $"ex={repoCaught?.GetType().Name ?? "none"}, msg={repoCaught?.Message}");
    }
    factory.Made.Clear();
    Exception? facPostCaught = null;
    try { await factoryRepo.DeleteRangeAsync(postProcProjection); } catch (Exception ex) { facPostCaught = ex; }
    CheckCondition(
        "factory-postprocessing-precedence",
        facPostCaught is NotSupportedException && facPostCaught.Message.Contains("PostProcessingAction", StringComparison.Ordinal) && factory.Made.Count == 0,
        $"ex={facPostCaught?.GetType().Name ?? "none"}, contexts={factory.Made.Count}");

    Exception? memPostCaught = null;
    try { await inMemory.DeleteRangeAsync(postProcProjection); } catch (Exception ex) { memPostCaught = ex; }
    CheckCondition(
        "inmemory-postprocessing-precedence",
        memPostCaught is NotSupportedException && memPostCaught.Message.Contains("PostProcessingAction", StringComparison.Ordinal),
        $"ex={memPostCaught?.GetType().Name ?? "none"}, msg={memPostCaught?.Message}");

    // Cross-entity Specification<Widget> also implementing ISpecification<OtherEntity, string> is accepted
    var crossSpec = new CrossEntityWidgetSpec("Edge");
    await using (var db = new AuditDbContext(options))
    {
        var repo = new WidgetRepository(db);
        var deleted = await repo.DeleteRangeAsync(crossSpec);
        CheckCondition("repo-cross-entity-accepted", deleted >= 1, $"deleted={deleted}");
    }
    await ResetAndSeedAsync();
    factory.Made.Clear();
    var facCrossDeleted = await factoryRepo.DeleteRangeAsync(crossSpec);
    CheckCondition("factory-cross-entity-accepted", facCrossDeleted >= 1 && factory.Made.Count == 1 && factory.Made[0].IsDisposed, $"deleted={facCrossDeleted}");

    var memCrossDeleted = await inMemory.DeleteRangeAsync(crossSpec);
    CheckCondition("inmemory-cross-entity-accepted", memCrossDeleted == 1 && await inMemory.CountAsync() == 1, $"deleted={memCrossDeleted}, remaining={await inMemory.CountAsync()}");
}

async Task VerifyAddRangeMaterializationAsync()
{
    await ResetAndSeedAsync();

    // RepositoryBase<T> (AutoSaveChanges = true) with deferred Select
    var repoEnumCount = 0;
    IEnumerable<Widget> deferredRepo = new[] { "D1", "D2" }.Select(n =>
    {
        repoEnumCount++;
        return new Widget { Name = n, Category = "Deferred" };
    });
    await using (var db = new AuditDbContext(options))
    {
        var repo = new WidgetRepository(db);
        var returned = await repo.AddRangeAsync(deferredRepo);
        var firstPass = returned.ToList();
        var secondPass = returned.ToList();
        CheckCondition(
            "repo-add-range-deferred",
            repoEnumCount == 2
                && firstPass.Count == 2
                && firstPass.All(w => w.Id > 0)
                && ReferenceEquals(firstPass[0], secondPass[0])
                && ReferenceEquals(firstPass[1], secondPass[1]),
            $"enumItems={repoEnumCount}, ids=[{string.Join(",", firstPass.Select(w => w.Id))}], sameRef={ReferenceEquals(firstPass[0], secondPass[0])}");

        // ICollection<T> reference identity preserved
        var array = new[] { new Widget { Name = "Arr1", Category = "Arr" } };
        var arrayReturned = await repo.AddRangeAsync(array);
        CheckCondition("repo-add-range-collection-identity", ReferenceEquals(arrayReturned, array) && array[0].Id > 0, $"sameRef={ReferenceEquals(arrayReturned, array)}, id={array[0].Id}");
    }

    // RepositoryBase<T> (AutoSaveChanges = false) with deferred Select
    var deferredAutoSaveCount = 0;
    IEnumerable<Widget> deferredManual = new[] { "M1", "M2" }.Select(n =>
    {
        deferredAutoSaveCount++;
        return new Widget { Name = n, Category = "Manual" };
    });
    await using (var db = new AuditDbContext(options))
    {
        var repo = new WidgetRepository(db, autoSaveChanges: false);
        var returned = await repo.AddRangeAsync(deferredManual);
        await repo.SaveChangesAsync();
        var firstPass = returned.ToList();
        var secondPass = returned.ToList();
        CheckCondition(
            "repo-add-range-deferred-manual-save",
            deferredAutoSaveCount == 2
                && firstPass.Count == 2
                && firstPass.All(w => w.Id > 0)
                && ReferenceEquals(firstPass[0], secondPass[0]),
            $"enumItems={deferredAutoSaveCount}, ids=[{string.Join(",", firstPass.Select(w => w.Id))}]");
    }

    // ContextFactoryRepositoryBaseOfT with deferred Select + ICollection<T> identity
    var factory = new RecordingContextFactory(options);
    var factoryRepo = new WidgetFactoryRepository(factory);
    var facEnumCount = 0;
    IEnumerable<Widget> deferredFactory = new[] { "F1", "F2" }.Select(n =>
    {
        facEnumCount++;
        return new Widget { Name = n, Category = "Factory" };
    });
    var facReturned = await factoryRepo.AddRangeAsync(deferredFactory);
    var facFirst = facReturned.ToList();
    var facSecond = facReturned.ToList();
    CheckCondition(
        "factory-add-range-deferred",
        facEnumCount == 2
            && facFirst.Count == 2
            && facFirst.All(w => w.Id > 0)
            && ReferenceEquals(facFirst[0], facSecond[0])
            && ReferenceEquals(facFirst[1], facSecond[1])
            && factory.Made.Count == 1
            && factory.Made[0].IsDisposed,
        $"enumItems={facEnumCount}, ids=[{string.Join(",", facFirst.Select(w => w.Id))}], sameRef={ReferenceEquals(facFirst[0], facSecond[0])}");

    var facArray = new[] { new Widget { Name = "FArr1", Category = "FArr" } };
    var facArrayReturned = await factoryRepo.AddRangeAsync(facArray);
    CheckCondition(
        "factory-add-range-collection-identity",
        ReferenceEquals(facArrayReturned, facArray) && facArray[0].Id > 0,
        $"sameRef={ReferenceEquals(facArrayReturned, facArray)}, id={facArray[0].Id}");

    // InMemoryRepository<T> with deferred Select
    var inMemory = new InMemoryRepository<Widget>();
    var memEnumCount = 0;
    IEnumerable<Widget> deferredMemory = new[] { "I1", "I2" }.Select((n, idx) =>
    {
        memEnumCount++;
        return new Widget { Id = idx + 1, Name = n, Category = "Mem" };
    });
    var memReturned = await inMemory.AddRangeAsync(deferredMemory);
    var memFirst = memReturned.ToList();
    var memSecond = memReturned.ToList();
    var stored = await inMemory.ListAsync();
    CheckCondition(
        "inmemory-add-range-deferred",
        memEnumCount == 2
            && memFirst.Count == 2
            && ReferenceEquals(memFirst[0], memSecond[0])
            && ReferenceEquals(memFirst[0], stored[0])
            && ReferenceEquals(memFirst[1], stored[1]),
        $"enumItems={memEnumCount}, storedMatch={ReferenceEquals(memFirst[0], stored[0])}");
}

async Task VerifyAddRangeNullGuardAsync()
{
    await ResetAndSeedAsync();

    // RepositoryBase<T>
    interceptor.Reset();
    await using (var db = new AuditDbContext(options))
    {
        var repo = new WidgetRepository(db);
        ArgumentNullException? caught = null;
        try { await repo.AddRangeAsync(null!); } catch (ArgumentNullException ex) { caught = ex; }
        CheckCondition(
            "repo-add-range-null",
            caught is not null && caught.ParamName == "entities" && interceptor.TotalSqlCommands == 0,
            $"param={caught?.ParamName ?? "none"}, sql={interceptor.TotalSqlCommands}");
    }

    // ContextFactoryRepositoryBaseOfT
    var factory = new RecordingContextFactory(options);
    var factoryRepo = new WidgetFactoryRepository(factory);
    interceptor.Reset();
    ArgumentNullException? facCaught = null;
    try { await factoryRepo.AddRangeAsync(null!); } catch (ArgumentNullException ex) { facCaught = ex; }
    CheckCondition(
        "factory-add-range-null",
        facCaught is not null && facCaught.ParamName == "entities" && interceptor.TotalSqlCommands == 0 && factory.Made.Count == 0,
        $"param={facCaught?.ParamName ?? "none"}, sql={interceptor.TotalSqlCommands}, contexts={factory.Made.Count}");

    // InMemoryRepository<T>
    var inMemory = new InMemoryRepository<Widget>();
    ArgumentNullException? memCaught = null;
    try { await inMemory.AddRangeAsync(null!); } catch (ArgumentNullException ex) { memCaught = ex; }
    CheckCondition(
        "inmemory-add-range-null",
        memCaught is not null && memCaught.ParamName == "entities" && await inMemory.CountAsync() == 0,
        $"param={memCaught?.ParamName ?? "none"}, count={await inMemory.CountAsync()}");

    CheckCondition("add-range-null-rows-untouched", await CountWidgetsAsync() == 3, $"remaining={await CountWidgetsAsync()}");
}

sealed class Widget
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public List<LineItem> Items { get; set; } = [];
}

sealed class LineItem
{
    public int Id { get; set; }
    public string Label { get; set; } = string.Empty;
    public int WidgetId { get; set; }
}

sealed class OtherEntity
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
}

sealed class AuditDbContext(DbContextOptions<AuditDbContext> options) : DbContext(options)
{
    public bool IsDisposed { get; private set; }
    public DbSet<Widget> Widgets => Set<Widget>();
    public DbSet<LineItem> LineItems => Set<LineItem>();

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

sealed class RecordingContextFactory(DbContextOptions<AuditDbContext> options) : IDbContextFactory<AuditDbContext>
{
    public List<AuditDbContext> Made { get; } = [];

    public AuditDbContext CreateDbContext()
    {
        var db = new AuditDbContext(options);
        Made.Add(db);
        return db;
    }
}

sealed class AsyncOnlyCommandInterceptor : DbCommandInterceptor
{
    public bool BlockSyncReader { get; set; }
    public int SyncReaderCalls { get; private set; }
    public int AsyncReaderCalls { get; private set; }
    public int TotalSqlCommands { get; private set; }

    public void Reset()
    {
        SyncReaderCalls = 0;
        AsyncReaderCalls = 0;
        TotalSqlCommands = 0;
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        SyncReaderCalls++;
        TotalSqlCommands++;
        if (BlockSyncReader)
        {
            throw new InvalidOperationException("Synchronous DB reader execution is forbidden.");
        }
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        AsyncReaderCalls++;
        TotalSqlCommands++;
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        TotalSqlCommands++;
        return base.NonQueryExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        TotalSqlCommands++;
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }
}

sealed class WidgetRepository(AuditDbContext dbContext, bool autoSaveChanges = true) : RepositoryBase<Widget>(dbContext)
{
    public int SaveCalls { get; private set; }
    protected override bool AutoSaveChanges => autoSaveChanges;

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveCalls++;
        return base.SaveChangesAsync(cancellationToken);
    }
}

sealed class WidgetFactoryRepository(IDbContextFactory<AuditDbContext> factory)
    : ContextFactoryRepositoryBaseOfT<Widget, AuditDbContext>(factory)
{
    public int SaveCalls { get; private set; }

    protected override Task<int> SaveChangesAsync(AuditDbContext dbContext, CancellationToken cancellationToken = default)
    {
        SaveCalls++;
        return base.SaveChangesAsync(dbContext, cancellationToken);
    }
}

sealed class WidgetsByCategorySpec : Specification<Widget>
{
    public WidgetsByCategorySpec(string category)
    {
        Query.Where(w => w.Category == category);
    }
}

sealed class WidgetSelectSpec : Specification<Widget, string>
{
    public WidgetSelectSpec()
    {
        Query.Where(w => w.Category == "Core").Select(w => w.Name);
    }
}

sealed class WidgetSelectManySpec : Specification<Widget, string>
{
    public WidgetSelectManySpec()
    {
        Query.Where(w => w.Category == "Core").SelectMany(w => w.Items.Select(i => i.Label));
    }
}

sealed class WidgetGroupBySpec : Specification<Widget, string>
{
    public WidgetGroupBySpec()
    {
        Query.GroupBy(w => w.Category).Select(g => g.Key);
    }
}

sealed class PostProcessedProjectionSpec : Specification<Widget, string>
{
    public PostProcessedProjectionSpec()
    {
        Query.Where(w => w.Category == "Core").Select(w => w.Name).PostProcessingAction(names => names);
    }
}

sealed class CustomProjectedWidgetSpec : ISpecification<Widget, string>
{
    private readonly Specification<Widget, string> _inner = new WidgetSelectSpec();

    public System.Linq.Expressions.Expression<Func<Widget, string>>? Selector => _inner.Selector;
    public System.Linq.Expressions.Expression<Func<Widget, IEnumerable<string>>>? SelectorMany => _inner.SelectorMany;
    public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => _inner.PostProcessingAction;
    public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => _inner.ResultOrderExpressions;
    public int ResultSkip => _inner.ResultSkip;
    public int ResultTake => _inner.ResultTake;
    public bool IsGrouped => _inner.IsGrouped;
    public Dictionary<string, object> Items => _inner.Items;
    public IEnumerable<WhereExpressionInfo<Widget>> WhereExpressions => _inner.WhereExpressions;
    public IEnumerable<OrderExpressionInfo<Widget>> OrderExpressions => _inner.OrderExpressions;
    public IEnumerable<IncludeExpressionInfo<Widget>> IncludeExpressions => _inner.IncludeExpressions;
    public IEnumerable<string> IncludeStrings => _inner.IncludeStrings;
    public IEnumerable<SearchExpressionInfo<Widget>> SearchCriterias => _inner.SearchCriterias;
    public int Take => _inner.Take;
    public int Skip => _inner.Skip;
    public bool IgnoreQueryFilters => _inner.IgnoreQueryFilters;
    public IEnumerable<string> IgnoredQueryFilters => _inner.IgnoredQueryFilters;
    public bool IgnoreAutoIncludes => _inner.IgnoreAutoIncludes;
    public bool AsSplitQuery => _inner.AsSplitQuery;
    public bool AsNoTracking => _inner.AsNoTracking;
    public bool AsTracking => _inner.AsTracking;
    public bool AsNoTrackingWithIdentityResolution => _inner.AsNoTrackingWithIdentityResolution;
    public bool IsDistinct => _inner.IsDistinct;
    public IEnumerable<string> QueryTags => _inner.QueryTags;
    Func<IEnumerable<Widget>, IEnumerable<Widget>>? ISpecification<Widget>.PostProcessingAction => null;
    public IEnumerable<string> Evaluate(IEnumerable<Widget> entities) => _inner.Evaluate(entities);
    IEnumerable<Widget> ISpecification<Widget>.Evaluate(IEnumerable<Widget> entities) => ((ISpecification<Widget>)_inner).Evaluate(entities);
    public bool IsSatisfiedBy(Widget entity) => _inner.IsSatisfiedBy(entity);
    public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Widget> entities, OpenSpecification.Paging.IPagingFilter filter) => _inner.EvaluatePaged(entities, filter);
    public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Widget> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => _inner.EvaluatePaged(entities, filter, settings);
    OpenSpecification.Paging.PagedResult<Widget> ISpecification<Widget>.EvaluatePaged(IEnumerable<Widget> entities, OpenSpecification.Paging.IPagingFilter filter) => ((ISpecification<Widget>)_inner).EvaluatePaged(entities, filter);
    OpenSpecification.Paging.PagedResult<Widget> ISpecification<Widget>.EvaluatePaged(IEnumerable<Widget> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => ((ISpecification<Widget>)_inner).EvaluatePaged(entities, filter, settings);
}

sealed class CrossEntityWidgetSpec : Specification<Widget>, ISpecification<OtherEntity, string>
{
    private readonly Specification<OtherEntity, string> _other = new();

    public CrossEntityWidgetSpec(string category)
    {
        Query.Where(w => w.Category == category);
        _other.Query.Select(o => o.Title);
    }

    System.Linq.Expressions.Expression<Func<OtherEntity, string>>? ISpecification<OtherEntity, string>.Selector => _other.Selector;
    System.Linq.Expressions.Expression<Func<OtherEntity, IEnumerable<string>>>? ISpecification<OtherEntity, string>.SelectorMany => _other.SelectorMany;
    Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<OtherEntity, string>.PostProcessingAction => _other.PostProcessingAction;
    IEnumerable<OrderExpressionInfo<string>> ISpecification<OtherEntity, string>.ResultOrderExpressions => _other.ResultOrderExpressions;
    int ISpecification<OtherEntity, string>.ResultSkip => _other.ResultSkip;
    int ISpecification<OtherEntity, string>.ResultTake => _other.ResultTake;
    bool ISpecification<OtherEntity, string>.IsGrouped => _other.IsGrouped;
    IEnumerable<WhereExpressionInfo<OtherEntity>> ISpecification<OtherEntity>.WhereExpressions => _other.WhereExpressions;
    IEnumerable<OrderExpressionInfo<OtherEntity>> ISpecification<OtherEntity>.OrderExpressions => _other.OrderExpressions;
    IEnumerable<IncludeExpressionInfo<OtherEntity>> ISpecification<OtherEntity>.IncludeExpressions => _other.IncludeExpressions;
    IEnumerable<SearchExpressionInfo<OtherEntity>> ISpecification<OtherEntity>.SearchCriterias => _other.SearchCriterias;
    Func<IEnumerable<OtherEntity>, IEnumerable<OtherEntity>>? ISpecification<OtherEntity>.PostProcessingAction => null;
    IEnumerable<string> ISpecification<OtherEntity, string>.Evaluate(IEnumerable<OtherEntity> entities) => _other.Evaluate(entities);
    IEnumerable<OtherEntity> ISpecification<OtherEntity>.Evaluate(IEnumerable<OtherEntity> entities) => ((ISpecification<OtherEntity>)_other).Evaluate(entities);
    bool ISpecification<OtherEntity>.IsSatisfiedBy(OtherEntity entity) => _other.IsSatisfiedBy(entity);
    OpenSpecification.Paging.PagedResult<string> ISpecification<OtherEntity, string>.EvaluatePaged(IEnumerable<OtherEntity> entities, OpenSpecification.Paging.IPagingFilter filter) => _other.EvaluatePaged(entities, filter);
    OpenSpecification.Paging.PagedResult<string> ISpecification<OtherEntity, string>.EvaluatePaged(IEnumerable<OtherEntity> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => _other.EvaluatePaged(entities, filter, settings);
    OpenSpecification.Paging.PagedResult<OtherEntity> ISpecification<OtherEntity>.EvaluatePaged(IEnumerable<OtherEntity> entities, OpenSpecification.Paging.IPagingFilter filter) => ((ISpecification<OtherEntity>)_other).EvaluatePaged(entities, filter);
    OpenSpecification.Paging.PagedResult<OtherEntity> ISpecification<OtherEntity>.EvaluatePaged(IEnumerable<OtherEntity> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => ((ISpecification<OtherEntity>)_other).EvaluatePaged(entities, filter, settings);
}
