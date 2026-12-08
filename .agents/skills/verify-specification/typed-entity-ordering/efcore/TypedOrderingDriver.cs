// Self-checking EF Core driver for #131 (strongly typed TKey for entity OrderBy/ThenBy).
// Replaces the default consumer's *.cs files. Uses its own database (VerifySpecificationTypedOrderingEFCore)
// and drops it in finally. Prints one "label: PASS|FAIL" line per check and exits 0 only when all pass.
using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.Paging;
using OpenSpecification.EntityFrameworkCore;

var baseConn = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User Id=sa;Password=Your_password123;TrustServerCertificate=True;";
var connBuilder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(baseConn)
{
    InitialCatalog = "VerifySpecificationTypedOrderingEFCore",
};

var sqlCounter = new SqlCommandCounter();
var options = new DbContextOptionsBuilder<OrderingContext>()
    .UseSqlServer(connBuilder.ConnectionString)
    .AddInterceptors(sqlCounter)
    .Options;

var failures = new List<string>();
void Check(string name, bool condition, string detail = "")
{
    Console.WriteLine($"{name}: {(condition ? "PASS" : "FAIL")}{(string.IsNullOrEmpty(detail) ? "" : " - " + detail)}");
    if (!condition)
    {
        failures.Add($"{name}: {detail}");
    }
}

// Guids increase in both their first and last byte groups, so SQL Server's uniqueidentifier order (last group
// first) and .NET's Guid order (first group first) agree. Names sort the same under SQL Server's default collation and ordinal comparison.
var seed = OrderingSeed.Items();

await using (var setup = new OrderingContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
    setup.Items.AddRange(OrderingSeed.Items());
    await setup.SaveChangesAsync();
}

try
{
    // 1. Public API surface of OrderExpressionInfo<T> and the key type the builder stores.
    {
        var infoType = typeof(OrderExpressionInfo<OrdItem>);
        var publicCtors = infoType.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        var keySelectorProp = infoType.GetProperty("KeySelector");
        var keySelectorFuncProp = infoType.GetProperty("KeySelectorFunc");
        var created = OrderExpressionInfo<OrdItem>.Create(x => x.Id, OrderTypeEnum.OrderBy);

        var spec = new Specification<OrdItem>();
        spec.Query.OrderBy(x => x.Group).ThenByDescending(x => x.CreatedAt).ThenBy(x => x.Code)
            .ThenBy(x => x.Price).ThenBy(x => x.Status).ThenBy(x => x.Rank).ThenBy(x => x.Name);
        var returnTypes = spec.OrderExpressions.Select(o => o.KeySelector.ReturnType).ToArray();
        Type[] expectedTypes = [typeof(int), typeof(DateTime), typeof(Guid), typeof(decimal), typeof(OrdStatus), typeof(int?), typeof(string)];

        Check("typed-api-surface",
            infoType.IsAbstract
            && publicCtors.Length == 0
            && keySelectorProp?.PropertyType == typeof(LambdaExpression)
            && keySelectorFuncProp is null
            && created.OrderType == OrderTypeEnum.OrderBy
            && created.KeySelector.ReturnType == typeof(int)
            && created.KeySelector is Expression<Func<OrdItem, int>>
            && returnTypes.SequenceEqual(expectedTypes),
            $"abstract={infoType.IsAbstract}, publicCtors={publicCtors.Length}, keySelector={keySelectorProp?.PropertyType.Name}, keySelectorFunc={keySelectorFuncProp is not null}, returnTypes=[{string.Join(",", returnTypes.Select(t => t.Name))}]");
    }

    // 2. Each value-type key on SQL Server and in memory: same SQL as direct EF Core, no Convert(..., Object), same order.
    await CheckKey("key-int", q => q.OrderBy(x => x.Id), q => q.OrderBy(x => x.Id), e => e.OrderBy(x => x.Id));
    await CheckKey("key-guid", q => q.OrderBy(x => x.Code), q => q.OrderBy(x => x.Code), e => e.OrderBy(x => x.Code));
    await CheckKey("key-datetime", q => q.OrderByDescending(x => x.CreatedAt), q => q.OrderByDescending(x => x.CreatedAt), e => e.OrderByDescending(x => x.CreatedAt));
    await CheckKey("key-decimal", q => q.OrderBy(x => x.Price), q => q.OrderBy(x => x.Price), e => e.OrderBy(x => x.Price));
    await CheckKey("key-enum", q => q.OrderBy(x => x.Status).ThenBy(x => x.Id), q => q.OrderBy(x => x.Status).ThenBy(x => x.Id), e => e.OrderBy(x => x.Status).ThenBy(x => x.Id));
    await CheckKey("key-nullable-int", q => q.OrderBy(x => x.Rank).ThenBy(x => x.Id), q => q.OrderBy(x => x.Rank).ThenBy(x => x.Id), e => e.OrderBy(x => x.Rank).ThenBy(x => x.Id));
    await CheckKey("key-two-key-chain", q => q.OrderBy(x => x.Group).ThenByDescending(x => x.CreatedAt), q => q.OrderBy(x => x.Group).ThenByDescending(x => x.CreatedAt), e => e.OrderBy(x => x.Group).ThenByDescending(x => x.CreatedAt),
        expectedNames: ["Echo", "Bravo", "Alpha", "Delta", "Charlie", "Foxtrot"]);

    // 3. A stored Expression<Func<T, object?>> still compiles (TKey = object) and orders as before.
    {
        Expression<Func<OrdItem, object?>> stored = x => x.Id;
        await CheckKey("object-key-compat", q => q.OrderBy(stored), q => q.OrderBy(stored), e => e.OrderBy(stored.Compile()), expectObjectConvert: true);
    }

    // 4. Conditional chains keep their IsChainDiscarded semantics.
    {
        var rootOff = new Specification<OrdItem>();
        rootOff.Query.OrderBy(x => x.Id, false).ThenBy(x => x.Name);

        var midOff = new Specification<OrdItem>();
        midOff.Query.OrderBy(x => x.Group).ThenBy(x => x.Name, false).ThenBy(x => x.Price);

        var allOn = new Specification<OrdItem>();
        allOn.Query.OrderBy(x => x.Group, true).ThenByDescending(x => x.CreatedAt, true);

        var afterDiscard = new Specification<OrdItem>();
        afterDiscard.Query.OrderBy(x => x.Id, false).ThenBy(x => x.Name);
        afterDiscard.Query.OrderByDescending(x => x.Price);

        Check("conditional-chains",
            !rootOff.OrderExpressions.Any()
            && midOff.OrderExpressions.Select(o => o.OrderType).SequenceEqual([OrderTypeEnum.OrderBy])
            && midOff.OrderExpressions.Single().KeySelector.ReturnType == typeof(int)
            && allOn.OrderExpressions.Select(o => o.OrderType).SequenceEqual([OrderTypeEnum.OrderBy, OrderTypeEnum.ThenByDescending])
            && afterDiscard.OrderExpressions.Select(o => o.OrderType).SequenceEqual([OrderTypeEnum.OrderByDescending])
            && afterDiscard.OrderExpressions.Single().KeySelector.ReturnType == typeof(decimal),
            $"rootOff={rootOff.OrderExpressions.Count()}, midOff={midOff.OrderExpressions.Count()}, allOn={allOn.OrderExpressions.Count()}, afterDiscard={afterDiscard.OrderExpressions.Count()}");
    }

    // 5. A custom ISpecification<T> built from OrderExpressionInfo<T>.Create.
    {
        await using var db = new OrderingContext(options);
        var custom = new CustomOrderSpec(
        [
            OrderExpressionInfo<OrdItem>.Create(x => x.Group, OrderTypeEnum.OrderBy),
            OrderExpressionInfo<OrdItem>.Create(x => x.CreatedAt, OrderTypeEnum.ThenByDescending),
        ]);
        var actual = SpecificationEvaluator.Default.GetQuery(db.Items, custom);
        var direct = db.Items.OrderBy(x => x.Group).ThenByDescending(x => x.CreatedAt);
        var sqlNames = (await new OrdItemRepo(db).ListAsync(custom)).Select(x => x.Name).ToArray();
        var memNames = InMemorySpecificationEvaluator.Default.Evaluate(seed, custom).Select(x => x.Name).ToArray();
        string[] expected = ["Echo", "Bravo", "Alpha", "Delta", "Charlie", "Foxtrot"];

        Check("custom-ispecification",
            actual.ToQueryString() == direct.ToQueryString()
            && !HasObjectConvert(actual.Expression)
            && sqlNames.SequenceEqual(expected)
            && memNames.SequenceEqual(expected),
            $"sqlMatch={actual.ToQueryString() == direct.ToQueryString()}, sql=[{string.Join(",", sqlNames)}], mem=[{string.Join(",", memNames)}]");
    }

    // 6. Failure paths.
    {
        await using var db = new OrderingContext(options);

        var twice = new Specification<OrdItem>();
        twice.Query.OrderBy(x => x.Id);
        twice.Query.OrderBy(x => x.Name);
        var before = sqlCounter.Count;
        var sqlThrows = await ThrowsAsync<DuplicateOrderChainException>(() => new OrdItemRepo(db).ListAsync(twice));
        var sqlSent = sqlCounter.Count - before;
        var memThrows = Throws<DuplicateOrderChainException>(() => InMemorySpecificationEvaluator.Default.Evaluate(seed, twice).ToList());
        Check("failure-duplicate-chain", sqlThrows && sqlSent == 0 && memThrows, $"sqlThrows={sqlThrows}, sqlSent={sqlSent}, memThrows={memThrows}");

        var nullThrows = ThrowsArgNull("keySelector", () => OrderExpressionInfo<OrdItem>.Create<int>(null!, OrderTypeEnum.OrderBy));
        Check("failure-null-key-selector", nullThrows);

        // A custom spec whose only step is ThenBy has no primary ordering to continue. Before #136 this threw
        // ArgumentNullException (ParamName "source") from Queryable/Enumerable.ThenBy; since #136 the evaluators throw
        // ArgumentException (ParamName "specification") naming the spec type.
        var thenOnly = new CustomOrderSpec([OrderExpressionInfo<OrdItem>.Create(x => x.Id, OrderTypeEnum.ThenBy)]);
        before = sqlCounter.Count;
        var thenOnlySql = ThrowsLeadingThenBy(() => SpecificationEvaluator.Default.GetQuery(db.Items, thenOnly));
        var thenOnlySent = sqlCounter.Count - before;
        var thenOnlyMem = ThrowsLeadingThenBy(() => InMemorySpecificationEvaluator.Default.Evaluate(seed, thenOnly).ToList());
        Check("failure-thenby-only-root",
            thenOnlySql && thenOnlySent == 0 && thenOnlyMem,
            $"sqlThrows={thenOnlySql}, sqlSent={thenOnlySent}, memThrows={thenOnlyMem}");
    }
}
finally
{
    await using var teardown = new OrderingContext(options);
    await teardown.Database.EnsureDeletedAsync();
}

if (failures.Count > 0)
{
    Console.Error.WriteLine($"FAILED ({failures.Count}):");
    foreach (var failure in failures)
    {
        Console.Error.WriteLine("  - " + failure);
    }
    return 1;
}

Console.WriteLine("ALL CHECKS PASSED");
return 0;

async Task CheckKey(
    string name,
    Action<ISpecificationBuilder<OrdItem>> build,
    Func<IQueryable<OrdItem>, IQueryable<OrdItem>> directQuery,
    Func<IEnumerable<OrdItem>, IEnumerable<OrdItem>> directMemory,
    string[]? expectedNames = null,
    bool expectObjectConvert = false)
{
    await using var db = new OrderingContext(options);
    var spec = new Specification<OrdItem>();
    build(spec.Query);

    var actual = SpecificationEvaluator.Default.GetQuery(db.Items, spec);
    var direct = directQuery(db.Items);
    var actualSql = actual.ToQueryString();
    var sqlMatch = actualSql == direct.ToQueryString();
    var hasConvert = HasObjectConvert(actual.Expression);

    var sqlNames = (await new OrdItemRepo(db).ListAsync(spec)).Select(x => x.Name).ToArray();
    var directSqlNames = (await direct.ToListAsync()).Select(x => x.Name).ToArray();
    var memNames = InMemorySpecificationEvaluator.Default.Evaluate(seed, spec).Select(x => x.Name).ToArray();
    var specMemNames = spec.Evaluate(seed).Select(x => x.Name).ToArray();
    var directMemNames = directMemory(seed).Select(x => x.Name).ToArray();

    var ordered = sqlNames.Length == seed.Count
        && sqlNames.SequenceEqual(directSqlNames)
        && memNames.SequenceEqual(directMemNames)
        && specMemNames.SequenceEqual(directMemNames)
        && memNames.SequenceEqual(sqlNames)
        && (expectedNames is null || sqlNames.SequenceEqual(expectedNames));

    Console.WriteLine($"sql {name}: {actualSql.ReplaceLineEndings(" ")}");
    Check(name,
        sqlMatch && hasConvert == expectObjectConvert && ordered,
        $"sqlMatch={sqlMatch}, objectConvert={hasConvert}, sql=[{string.Join(",", sqlNames)}], mem=[{string.Join(",", memNames)}]");
}

static bool HasObjectConvert(Expression expression)
{
    var finder = new ObjectConvertFinder();
    finder.Visit(expression);
    return finder.Found;
}

static bool Throws<TException>(Action action) where TException : Exception
{
    try
    {
        action();
        return false;
    }
    catch (TException)
    {
        return true;
    }
}

static async Task<bool> ThrowsAsync<TException>(Func<Task> action) where TException : Exception
{
    try
    {
        await action();
        return false;
    }
    catch (TException)
    {
        return true;
    }
}

static bool ThrowsLeadingThenBy(Action action)
{
    try
    {
        action();
        return false;
    }
    catch (ArgumentException ex) when (ex.GetType() == typeof(ArgumentException))
    {
        return ex.ParamName == "specification" && ex.Message.Contains("'CustomOrderSpec'", StringComparison.Ordinal)
            && ex.Message.Contains("leading OrderBy or OrderByDescending", StringComparison.Ordinal);
    }
}

static bool ThrowsArgNull(string expectedParam, Action action)
{
    try
    {
        action();
        return false;
    }
    catch (ArgumentNullException ex)
    {
        return ex.ParamName == expectedParam;
    }
}

sealed class ObjectConvertFinder : ExpressionVisitor
{
    public bool Found { get; private set; }

    protected override Expression VisitUnary(UnaryExpression node)
    {
        if (node.NodeType is ExpressionType.Convert or ExpressionType.ConvertChecked && node.Type == typeof(object))
        {
            Found = true;
        }

        return base.VisitUnary(node);
    }
}

public sealed class SqlCommandCounter : DbCommandInterceptor
{
    public int Count;

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Interlocked.Increment(ref Count);
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref Count);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}

public enum OrdStatus
{
    Draft = 0,
    Active = 1,
    Archived = 2,
}

public sealed class OrdItem
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public int Group { get; set; }
    public Guid Code { get; set; }
    public DateTime CreatedAt { get; set; }
    public decimal Price { get; set; }
    public OrdStatus Status { get; set; }
    public int? Rank { get; set; }
}

static class OrderingSeed
{
    // Inserted in this order, so SQL Server assigns Ids 1..6 to Alpha..Foxtrot.
    public static List<OrdItem> Items() =>
    [
        Item(1, "Alpha", 1, 4, new DateTime(2026, 1, 3), 30.5m, OrdStatus.Active, 2),
        Item(2, "Bravo", 1, 6, new DateTime(2026, 1, 5), 10.25m, OrdStatus.Draft, null),
        Item(3, "Charlie", 2, 1, new DateTime(2026, 1, 1), 99m, OrdStatus.Archived, 1),
        Item(4, "Delta", 2, 3, new DateTime(2026, 1, 4), 5m, OrdStatus.Active, null),
        Item(5, "Echo", 1, 2, new DateTime(2026, 1, 6), 42m, OrdStatus.Draft, 3),
        Item(6, "Foxtrot", 3, 5, new DateTime(2026, 1, 2), 0.75m, OrdStatus.Archived, 0),
    ];

    private static OrdItem Item(int id, string name, int group, int code, DateTime createdAt, decimal price, OrdStatus status, int? rank) => new()
    {
        Id = id,
        Name = name,
        Group = group,
        Code = new Guid($"{code:x8}-0000-0000-0000-{code:x12}"),
        CreatedAt = createdAt,
        Price = price,
        Status = status,
        Rank = rank,
    };
}

public sealed class OrderingContext(DbContextOptions<OrderingContext> options) : DbContext(options)
{
    public DbSet<OrdItem> Items => Set<OrdItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OrdItem>().Property(x => x.Id).ValueGeneratedNever();
        modelBuilder.Entity<OrdItem>().Property(x => x.Price).HasPrecision(18, 2);
    }
}

public sealed class OrdItemRepo(OrderingContext db) : RepositoryBase<OrdItem>(db);

sealed class CustomOrderSpec(IReadOnlyList<OrderExpressionInfo<OrdItem>> orders) : ISpecification<OrdItem>
{
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<OrdItem>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<OrdItem>> OrderExpressions => orders;
    public IEnumerable<IncludeExpressionInfo<OrdItem>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<OrdItem>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public Func<IEnumerable<OrdItem>, IEnumerable<OrdItem>>? PostProcessingAction => null;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<OrdItem> Evaluate(IEnumerable<OrdItem> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    public bool IsSatisfiedBy(OrdItem entity) => true;
    public bool IsDistinct => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public PagedResult<OrdItem> EvaluatePaged(IEnumerable<OrdItem> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<OrdItem> EvaluatePaged(IEnumerable<OrdItem> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}
