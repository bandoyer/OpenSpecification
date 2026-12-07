// Self-checking EF Core consumer driver for #127: verifies reflection-level absence of removed caching,
// SingleResultSpecification/ISingleResultSpecification, and Specification<T>.IsChainDiscarded APIs,
// verifies SingleOrDefaultAsync accepts plain Specification<T>/ISpecification<T> and
// Specification<T, TResult>/ISpecification<T, TResult> across RepositoryBase<T>,
// ContextFactoryRepositoryBaseOfT<TEntity, TContext>, and DbSetExtensions (1 match, 0 matches,
// 2 matches throwing InvalidOperationException, cancelled token throwing TaskCanceledException,
// DbSet default/null throwing ArgumentNullException("specification"), and DbContext disposal),
// and verifies a custom ISpecification<T> without CacheKey/CacheEnabled/Query runs cleanly.
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.Paging;
using OpenSpecification.EntityFrameworkCore;

const string Catalog = "VerifySpecificationV11RemovalsEFCore";

var server = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER");
if (string.IsNullOrEmpty(server))
{
    Console.Error.WriteLine("SPECIFICATION_TEST_SQL_SERVER is unset; verify run sets it.");
    return 2;
}

var options = new DbContextOptionsBuilder<RemovalsContext>()
    .UseSqlServer(new SqlConnectionStringBuilder(server) { InitialCatalog = Catalog }.ToString())
    .Options;

await using (var db = new RemovalsContext(options))
{
    await db.Database.EnsureDeletedAsync();
    await db.Database.EnsureCreatedAsync();
    db.Items.AddRange(
        new Item { Code = "A1", Group = "Solo", Label = "Alpha" },
        new Item { Code = "B1", Group = "Pair", Label = "Beta-1" },
        new Item { Code = "B2", Group = "Pair", Label = "Beta-2" });
    await db.SaveChangesAsync();
}

var failures = new List<string>();
void Check(string label, bool ok, string detail)
{
    Console.WriteLine($"{label}: {(ok ? "PASS" : "FAIL")} ({detail})");
    if (!ok) failures.Add($"{label}: {detail}");
}

try
{
    RunReflectionChecks(Check);
    await RunRepositoryChecks(options, Check);
    await RunContextFactoryChecks(options, Check);
    await RunDbSetChecks(options, Check);
    await RunCustomSpecificationCheck(options, Check);
}
finally
{
    SqlConnection.ClearAllPools();
    await using var db = new RemovalsContext(options);
    await db.Database.EnsureDeletedAsync();
}

if (failures.Count > 0)
{
    Console.Error.WriteLine($"v11-removals: {failures.Count} check(s) failed:");
    foreach (var f in failures) Console.Error.WriteLine($"  - {f}");
    return 1;
}

Console.WriteLine("v11-removals: ALL PASS");
return 0;

static void RunReflectionChecks(Action<string, bool, string> check)
{
    var asm = typeof(Specification<>).Assembly;
    var removedTypes = new[]
    {
        "OpenSpecification.SingleResultSpecification`1",
        "OpenSpecification.SingleResultSpecification`2",
        "OpenSpecification.ISingleResultSpecification",
        "OpenSpecification.ISingleResultSpecification`1",
        "OpenSpecification.ISingleResultSpecification`2",
        "OpenSpecification.ICacheSpecificationBuilder`1",
        "OpenSpecification.ICacheSpecificationBuilder`2",
    };

    var foundTypes = removedTypes.Where(name => asm.GetType(name, throwOnError: false) is not null).ToList();
    check("reflection-removed-types", foundTypes.Count == 0, foundTypes.Count == 0 ? "none found" : string.Join(", ", foundTypes));

    var cacheMembers = new List<string>();
    if (typeof(ISpecification<Item>).GetProperty("CacheKey") is not null) cacheMembers.Add("ISpecification<T>.CacheKey");
    if (typeof(ISpecification<Item>).GetProperty("CacheEnabled") is not null) cacheMembers.Add("ISpecification<T>.CacheEnabled");
    if (typeof(Specification<Item>).GetProperty("CacheKey") is not null) cacheMembers.Add("Specification<T>.CacheKey");
    if (typeof(Specification<Item>).GetProperty("CacheEnabled") is not null) cacheMembers.Add("Specification<T>.CacheEnabled");
    if (typeof(Specification<Item>).GetField("IsChainDiscarded", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance) is not null)
        cacheMembers.Add("Specification<T>.IsChainDiscarded");

    var builderMethods = typeof(SpecificationBuilderExtensions)
        .GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Where(m => m.Name is "EnableCache" or "WithCacheKey")
        .Select(m => m.Name)
        .Distinct()
        .ToList();
    cacheMembers.AddRange(builderMethods.Select(n => $"SpecificationBuilderExtensions.{n}"));

    check("reflection-removed-members", cacheMembers.Count == 0, cacheMembers.Count == 0 ? "none found" : string.Join(", ", cacheMembers));

    var repoSingleMethods = typeof(IReadRepositoryBase<Item>)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance)
        .Where(m => m.Name == "SingleOrDefaultAsync")
        .ToList();
    var entityParam = repoSingleMethods.Single(m => !m.IsGenericMethod).GetParameters()[0].ParameterType;
    var projParam = repoSingleMethods.Single(m => m.IsGenericMethod).GetParameters()[0].ParameterType.GetGenericTypeDefinition();
    check(
        "reflection-single-signatures",
        entityParam == typeof(ISpecification<Item>) && projParam == typeof(ISpecification<,>),
        $"entity={entityParam.Name}, proj={projParam.Name}");
}

static async Task RunRepositoryChecks(DbContextOptions<RemovalsContext> options, Action<string, bool, string> check)
{
    await using var db = new RemovalsContext(options);
    var repo = new ItemRepository(db);
    var cancelled = new CancellationToken(canceled: true);

    ISpecification<Item> oneEntity = EntitySpec(x => x.Code == "A1");
    ISpecification<Item> noEntity = EntitySpec(x => x.Code == "MISSING");
    ISpecification<Item> twoEntities = EntitySpec(x => x.Group == "Pair");

    ISpecification<Item, string> oneProj = ProjSpec(x => x.Code == "A1");
    ISpecification<Item, string> noProj = ProjSpec(x => x.Code == "MISSING");
    ISpecification<Item, string> twoProj = ProjSpec(x => x.Group == "Pair");

    var eHit = (await repo.SingleOrDefaultAsync(oneEntity))?.Label;
    var eMiss = await repo.SingleOrDefaultAsync(noEntity);
    var eDup = await CatchType(() => repo.SingleOrDefaultAsync(twoEntities));
    var eCancel = await CatchType(() => repo.SingleOrDefaultAsync(oneEntity, cancelled));

    var pHit = await repo.SingleOrDefaultAsync(oneProj);
    var pMiss = await repo.SingleOrDefaultAsync(noProj);
    var pDup = await CatchType(() => repo.SingleOrDefaultAsync(twoProj));
    var pCancel = await CatchType(() => repo.SingleOrDefaultAsync(oneProj, cancelled));

    check(
        "repo-single-entity",
        eHit == "Alpha" && eMiss is null && eDup == nameof(InvalidOperationException) && eCancel == nameof(TaskCanceledException),
        $"hit={eHit}, miss={eMiss is null}, dup={eDup}, cancel={eCancel}");
    check(
        "repo-single-proj",
        pHit == "Alpha" && pMiss is null && pDup == nameof(InvalidOperationException) && pCancel == nameof(TaskCanceledException),
        $"hit={pHit}, miss={pMiss is null}, dup={pDup}, cancel={pCancel}");
}

static async Task RunContextFactoryChecks(DbContextOptions<RemovalsContext> options, Action<string, bool, string> check)
{
    var cancelled = new CancellationToken(canceled: true);

    async Task<(string Result, string Tally, bool DisposedAll)> RunOne(Func<ItemFactoryRepository, Task<string?>> call)
    {
        var factory = new CountingFactory(options);
        var repo = new ItemFactoryRepository(factory);
        string result;
        try
        {
            result = await call(repo) ?? "<null>";
        }
        catch (Exception ex)
        {
            result = ex.GetType().Name;
        }
        return (result, factory.Tally, factory.MadeCount == 1 && factory.DisposedCount == 1);
    }

    ISpecification<Item> oneEntity = EntitySpec(x => x.Code == "A1");
    ISpecification<Item> noEntity = EntitySpec(x => x.Code == "MISSING");
    ISpecification<Item> twoEntities = EntitySpec(x => x.Group == "Pair");

    ISpecification<Item, string> oneProj = ProjSpec(x => x.Code == "A1");
    ISpecification<Item, string> noProj = ProjSpec(x => x.Code == "MISSING");
    ISpecification<Item, string> twoProj = ProjSpec(x => x.Group == "Pair");

    var eHit = await RunOne(async r => (await r.SingleOrDefaultAsync(oneEntity))?.Label);
    var eMiss = await RunOne(async r => (await r.SingleOrDefaultAsync(noEntity))?.Label);
    var eDup = await RunOne(async r => (await r.SingleOrDefaultAsync(twoEntities))?.Label);
    var eCancel = await RunOne(async r => (await r.SingleOrDefaultAsync(oneEntity, cancelled))?.Label);

    var pHit = await RunOne(r => r.SingleOrDefaultAsync(oneProj));
    var pMiss = await RunOne(r => r.SingleOrDefaultAsync(noProj));
    var pDup = await RunOne(r => r.SingleOrDefaultAsync(twoProj));
    var pCancel = await RunOne(r => r.SingleOrDefaultAsync(oneProj, cancelled));

    check(
        "factory-single-entity",
        eHit is { Result: "Alpha", DisposedAll: true }
        && eMiss is { Result: "<null>", DisposedAll: true }
        && eDup is { Result: nameof(InvalidOperationException), DisposedAll: true }
        && eCancel is { Result: nameof(TaskCanceledException), DisposedAll: true },
        $"hit={eHit.Result}({eHit.Tally}), miss={eMiss.Result}({eMiss.Tally}), dup={eDup.Result}({eDup.Tally}), cancel={eCancel.Result}({eCancel.Tally})");

    check(
        "factory-single-proj",
        pHit is { Result: "Alpha", DisposedAll: true }
        && pMiss is { Result: "<null>", DisposedAll: true }
        && pDup is { Result: nameof(InvalidOperationException), DisposedAll: true }
        && pCancel is { Result: nameof(TaskCanceledException), DisposedAll: true },
        $"hit={pHit.Result}({pHit.Tally}), miss={pMiss.Result}({pMiss.Tally}), dup={pDup.Result}({pDup.Tally}), cancel={pCancel.Result}({pCancel.Tally})");
}

static async Task RunDbSetChecks(DbContextOptions<RemovalsContext> options, Action<string, bool, string> check)
{
    await using var db = new RemovalsContext(options);
    var cancelled = new CancellationToken(canceled: true);

    ISpecification<Item> oneEntity = EntitySpec(x => x.Code == "A1");
    ISpecification<Item> noEntity = EntitySpec(x => x.Code == "MISSING");
    ISpecification<Item> twoEntities = EntitySpec(x => x.Group == "Pair");

    ISpecification<Item, string> oneProj = ProjSpec(x => x.Code == "A1");
    ISpecification<Item, string> noProj = ProjSpec(x => x.Code == "MISSING");
    ISpecification<Item, string> twoProj = ProjSpec(x => x.Group == "Pair");

    var eHit = (await db.Items.SingleOrDefaultAsync(oneEntity))?.Label;
    var eMiss = await db.Items.SingleOrDefaultAsync(noEntity);
    var eDup = await CatchType(() => db.Items.SingleOrDefaultAsync(twoEntities));
    var eCancel = await CatchType(() => db.Items.SingleOrDefaultAsync(oneEntity, cancelled));

    var pHit = await db.Items.SingleOrDefaultAsync(oneProj);
    var pMiss = await db.Items.SingleOrDefaultAsync(noProj);
    var pDup = await CatchType(() => db.Items.SingleOrDefaultAsync(twoProj));
    var pCancel = await CatchType(() => db.Items.SingleOrDefaultAsync(oneProj, cancelled));

    var defaultErr = await CatchArgNull(() => db.Items.SingleOrDefaultAsync(default!));
    var nullErr = await CatchArgNull(() => db.Items.SingleOrDefaultAsync(null!));

    check(
        "dbset-single-entity",
        eHit == "Alpha" && eMiss is null && eDup == nameof(InvalidOperationException) && eCancel == nameof(TaskCanceledException),
        $"hit={eHit}, miss={eMiss is null}, dup={eDup}, cancel={eCancel}");
    check(
        "dbset-single-proj",
        pHit == "Alpha" && pMiss is null && pDup == nameof(InvalidOperationException) && pCancel == nameof(TaskCanceledException),
        $"hit={pHit}, miss={pMiss is null}, dup={pDup}, cancel={pCancel}");
    check(
        "dbset-single-null-guards",
        defaultErr == "ArgumentNullException(specification)" && nullErr == "ArgumentNullException(specification)",
        $"default={defaultErr}, null={nullErr}");
}

static async Task RunCustomSpecificationCheck(DbContextOptions<RemovalsContext> options, Action<string, bool, string> check)
{
    await using var db = new RemovalsContext(options);
    var repo = new ItemRepository(db);
    var hit = (await repo.SingleOrDefaultAsync(new CustomSingleItemSpec("A1")))?.Label;
    check("custom-ispecification-without-cache-or-query", hit == "Alpha", $"hit={hit}");
}

static Specification<Item> EntitySpec(Expression<Func<Item, bool>> predicate)
{
    var spec = new Specification<Item>();
    spec.Query.Where(predicate);
    return spec;
}

static Specification<Item, string> ProjSpec(Expression<Func<Item, bool>> predicate)
{
    var spec = new Specification<Item, string>();
    spec.Query.Where(predicate).Select(x => x.Label);
    return spec;
}

static async Task<string> CatchType(Func<Task> action)
{
    try
    {
        await action();
        return "<none>";
    }
    catch (Exception ex)
    {
        return ex.GetType().Name;
    }
}

static async Task<string> CatchArgNull(Func<Task> action)
{
    try
    {
        await action();
        return "<none>";
    }
    catch (ArgumentNullException ex)
    {
        return $"{ex.GetType().Name}({ex.ParamName})";
    }
    catch (Exception ex)
    {
        return ex.GetType().Name;
    }
}

public sealed class Item
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Group { get; set; }
    public required string Label { get; set; }
}

public sealed class RemovalsContext(DbContextOptions<RemovalsContext> options) : DbContext(options)
{
    public bool Disposed { get; private set; }
    public DbSet<Item> Items => Set<Item>();

    public override void Dispose()
    {
        Disposed = true;
        base.Dispose();
    }

    public override ValueTask DisposeAsync()
    {
        Disposed = true;
        return base.DisposeAsync();
    }
}

public sealed class CountingFactory(DbContextOptions<RemovalsContext> options) : IDbContextFactory<RemovalsContext>
{
    private readonly List<RemovalsContext> _made = [];
    public int MadeCount => _made.Count;
    public int DisposedCount => _made.Count(c => c.Disposed);
    public string Tally => $"{MadeCount}/{DisposedCount}";

    public RemovalsContext CreateDbContext()
    {
        var context = new RemovalsContext(options);
        _made.Add(context);
        return context;
    }
}

public sealed class ItemRepository(RemovalsContext context) : RepositoryBase<Item>(context);

public sealed class ItemFactoryRepository(IDbContextFactory<RemovalsContext> factory)
    : ContextFactoryRepositoryBaseOfT<Item, RemovalsContext>(factory);

sealed class CustomSingleItemSpec(string code) : ISpecification<Item>
{
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Item>> WhereExpressions { get; } = [new WhereExpressionInfo<Item>(x => x.Code == code)];
    public IEnumerable<OrderExpressionInfo<Item>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<Item>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Item>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public Func<IEnumerable<Item>, IEnumerable<Item>>? PostProcessingAction => null;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<Item> Evaluate(IEnumerable<Item> entities) => entities.Where(x => x.Code == code);
    public bool IsSatisfiedBy(Item entity) => entity.Code == code;
    public bool IsDistinct => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public PagedResult<Item> EvaluatePaged(IEnumerable<Item> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<Item> EvaluatePaged(IEnumerable<Item> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}
