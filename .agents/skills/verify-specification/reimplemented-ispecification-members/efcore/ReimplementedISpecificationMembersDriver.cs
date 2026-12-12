// Verify builder ownership on named specifications and single-pass ordering on direct custom specifications.
using System.Collections;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User ID=sa;Password=P@ssword1;TrustServerCertificate=True;Encrypt=False;";
var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString)
{
    InitialCatalog = "VerifySpecificationReimplementedMembers",
};

var options = new DbContextOptionsBuilder<ReimplDbContext>()
    .UseSqlServer(builder.ConnectionString)
    .Options;

var failures = new List<string>();

await using (var setup = new ReimplDbContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
}

try
{
    await SeedAsync();
    await VerifySinglePassOrderingOwnershipAsync();
    await VerifyBuilderCollectionsAsync();
}
finally
{
    await using var teardown = new ReimplDbContext(options);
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

Console.WriteLine("reimplemented-ispecification-members: ALL PASS");
return 0;

void Check(string label, bool condition, string detail)
{
    Console.WriteLine($"{label}: {(condition ? "ok" : "FAIL")} ({detail})");
    if (!condition)
    {
        failures.Add($"{label}: {detail}");
    }
}

async Task SeedAsync()
{
    await using var db = new ReimplDbContext(options);
    db.Rows.AddRange(
        new Row { Code = 1, Name = "alpha", Group = "A" },
        new Row { Code = 2, Name = "beta", Group = "A" },
        new Row { Code = 3, Name = "gamma", Group = "B" });
    await db.SaveChangesAsync();
}

async Task VerifyBuilderCollectionsAsync()
{
    await using var db = new ReimplDbContext(options);
    var repo = new ReimplRepository<Row>(db);
    var rows = await db.Rows.AsNoTracking().OrderBy(r => r.Code).ToListAsync();
    var spec = new NamedFilter();
    var direct = await repo.ListAsync(spec);
    var memory = spec.Evaluate(rows);
    Check("builder-filter", direct.Single().Code == 2 && memory.Single().Code == 2
        && spec.IsSatisfiedBy(rows[1]) && !spec.IsSatisfiedBy(rows[0]), spec.Describe());

    var projection = Specification.For<Row, int>(q => q.Select(r => r.Code));
    var composed = spec.WithProjectionOf(projection);
    Check("builder-composition", (await repo.ListAsync(composed)).SequenceEqual([2])
        && composed.Items["tenant"] is 42 && composed.QueryTags.SequenceEqual(["builder"]), composed.Describe());

    // Use two contexts to check the committed result independently of tracking.
    var removed = await repo.ExecuteDeleteAsync(spec);
    await using var check = new ReimplDbContext(options);
    var remaining = await check.Rows.OrderBy(r => r.Code).Select(r => r.Code).ToArrayAsync();
    Check("builder-delete", removed == 1 && remaining.SequenceEqual([1, 3]), string.Join(",", remaining));
}

async Task VerifySinglePassOrderingOwnershipAsync()
{
    await using var db = new ReimplDbContext(options);
    var repo = new ReimplRepository<Row>(db);
    var factoryRepo = new ReimplFactoryRepository<Row>(new SimpleDbContextFactory(options));
    var inMemory = await db.Rows.AsNoTracking().OrderBy(r => r.Code).ToListAsync();
    var filter = new PageFilter(1, 2);

    var custom = new CustomSinglePassProjectedSpec(0, false, true, false);
    var page = await repo.PagedListAsync(custom, filter);
    Check("custom-entity-order", page.Items.SequenceEqual([3, 2]) && custom.OrderEnumerations == 1, "repository");

    var result = new CustomSinglePassProjectedSpec(-1, false, false, true);
    var resultPage = await factoryRepo.PagedListAsync(result, filter);
    Check("custom-result-order", resultPage.Items.SequenceEqual([3, 2]) && result.ResultOrderEnumerations == 1, "factory");

    var memory = new CustomSinglePassProjectedSpec(-1, false, false, true);
    Check("custom-in-memory", memory.Evaluate(inMemory).SequenceEqual([3, 2, 1]) && memory.ResultOrderEnumerations == 1, "memory");

    var distinct = new CustomSinglePassProjectedSpec(-1, true, false, false);
    var distinctPage = await db.Rows.ToPagedListAsync(distinct, filter);
    Check("custom-distinct", distinctPage.Items.Count == 2 && distinct.OrderEnumerations <= 1
        && distinct.ResultOrderEnumerations <= 1, "DbSet");
}

#pragma warning disable OSPEC008 // Intentional hybrid fixture
sealed class NamedFilter : Specification<Row>, ISpecification<Row>
#pragma warning restore OSPEC008
{
    public NamedFilter()
    {
        Query.Where(r => r.Code == 2).TagWith("builder");
        Items["tenant"] = 42;
    }

    IEnumerable<WhereExpressionInfo<Row>> ISpecification<Row>.WhereExpressions => [new(r => r.Code == 1)];
    IEnumerable<string> ISpecification<Row>.QueryTags => ["interface"];
    Dictionary<string, object> ISpecification<Row>.Items => [];
}

public sealed class Row
{
    public int Id { get; set; }
    public int Code { get; set; }
    public string Name { get; set; } = "";
    public string Group { get; set; } = "";
}

public sealed class ReimplDbContext(DbContextOptions<ReimplDbContext> options) : DbContext(options)
{
    public DbSet<Row> Rows => Set<Row>();
}

public sealed class SimpleDbContextFactory(DbContextOptions<ReimplDbContext> options) : IDbContextFactory<ReimplDbContext>
{
    public ReimplDbContext CreateDbContext() => new(options);
}

public sealed class ReimplRepository<T>(DbContext dbContext) : RepositoryBase<T>(dbContext) where T : class;

public sealed class ReimplFactoryRepository<T>(IDbContextFactory<ReimplDbContext> factory)
    : ContextFactoryRepositoryBase<T, ReimplDbContext>(factory) where T : class;

public sealed record PageFilter(int? Page, int? PageSize) : IPagingFilter;

public sealed class SinglePassEnumerable<T>(params T[] items) : IEnumerable<T>
{
    public int Enumerations { get; private set; }

    public IEnumerator<T> GetEnumerator()
    {
        Enumerations++;
        if (Enumerations > 1)
        {
            throw new InvalidOperationException($"Sequence was enumerated {Enumerations} times (expected single-pass).");
        }

        foreach (var item in items)
        {
            yield return item;
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

sealed class CustomSinglePassProjectedSpec(int skip, bool isDistinct, bool entityOrder, bool resultOrder) : ISpecification<Row, int>
{
    private readonly SinglePassEnumerable<OrderExpressionInfo<Row>> _orders = entityOrder
        ? new(OrderExpressionInfo<Row>.Create(r => r.Code, OrderTypeEnum.OrderByDescending))
        : new();
    private readonly SinglePassEnumerable<OrderExpressionInfo<int>> _resultOrders = resultOrder
        ? new(OrderExpressionInfo<int>.Create(x => x, OrderTypeEnum.OrderByDescending))
        : new();

    public int OrderEnumerations => _orders.Enumerations;
    public int ResultOrderEnumerations => _resultOrders.Enumerations;

    public Expression<Func<Row, int>>? Selector => r => r.Code;
    public Expression<Func<Row, IEnumerable<int>>>? SelectorMany => null;
    public Func<IEnumerable<int>, IEnumerable<int>>? PostProcessingAction => null;
    Func<IEnumerable<Row>, IEnumerable<Row>>? ISpecification<Row>.PostProcessingAction => null;
    public IEnumerable<OrderExpressionInfo<int>> ResultOrderExpressions => _resultOrders;
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Row>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Row>> OrderExpressions => _orders;
    public IEnumerable<IncludeExpressionInfo<Row>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Row>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => skip;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public bool IsDistinct => isDistinct;
    public IEnumerable<int> Evaluate(IEnumerable<Row> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    IEnumerable<Row> ISpecification<Row>.Evaluate(IEnumerable<Row> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, (ISpecification<Row>)this);
    public bool IsSatisfiedBy(Row entity) => true;
    public PagedResult<int> EvaluatePaged(IEnumerable<Row> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public PagedResult<int> EvaluatePaged(IEnumerable<Row> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
    PagedResult<Row> ISpecification<Row>.EvaluatePaged(IEnumerable<Row> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Row>)this, filter);
    PagedResult<Row> ISpecification<Row>.EvaluatePaged(IEnumerable<Row> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Row>)this, filter, settings);
}
