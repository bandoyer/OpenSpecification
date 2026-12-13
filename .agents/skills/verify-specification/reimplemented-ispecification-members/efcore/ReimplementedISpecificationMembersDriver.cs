// Verify builder ownership on named specifications and reusable ordering on direct custom specifications.
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;
using OpenSpecification.Testing;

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
    await VerifyReusableCustomSpecificationsAsync();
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

async Task VerifyReusableCustomSpecificationsAsync()
{
    await using var db = new ReimplDbContext(options);
    var repo = new ReimplRepository<Row>(db);
    var factoryRepo = new ReimplFactoryRepository<Row>(new SimpleDbContextFactory(options));
    var inMemory = await db.Rows.AsNoTracking().OrderBy(r => r.Code).ToListAsync();
    var memoryRepo = new InMemoryRepository<Row>(inMemory);
    var filter = new PageFilter(1, 2);

    var entityOrder = new CustomProjectedSpec(skip: 0, isDistinct: false, entityOrder: true, resultOrder: false);
    var resultOrder = new CustomProjectedSpec(skip: -1, isDistinct: false, entityOrder: false, resultOrder: true);
    await CheckOrder("custom-entity-order", repo, entityOrder, "Skip(0)");
    await CheckOrder("custom-result-order", factoryRepo, resultOrder, "ResultOrderBy(1)");
    await CheckOrder("custom-in-memory", memoryRepo, resultOrder, "ResultOrderBy(1)");

    async Task CheckOrder(string label, IReadRepositoryBase<Row> repository, CustomProjectedSpec spec, string clause)
    {
        var description = spec.Describe();
        var count = await repository.CountAsync(spec);
        var any = await repository.AnyAsync(spec);
        var first = await repository.ListAsync(spec);
        var page = await repository.PagedListAsync(spec, filter);
        var second = await repository.ListAsync(spec);
        Check(label, description.Contains(clause) && count == 3 && any
            && first.SequenceEqual([3, 2, 1]) && second.SequenceEqual(first)
            && page.Items.SequenceEqual([3, 2]) && page.Pagination.TotalItems == count, description);
    }

    var distinct = new CustomProjectedSpec(-1, true, false, false);
    var distinctDesc = distinct.Describe();
    var distinctCount = await db.Rows.CountAsync(distinct);
    var distinctAny = await db.Rows.AnyAsync(distinct);
    var distinctList1 = await db.Rows.ToListAsync(distinct);
    var distinctPage = await db.Rows.ToPagedListAsync(distinct, filter);
    var distinctList2 = await db.Rows.ToListAsync(distinct);
    Check("custom-distinct", distinctDesc.Contains("Distinct")
        && distinctCount == 3 && distinctAny
        && distinctList1.OrderBy(x => x).SequenceEqual([1, 2, 3])
        && distinctPage.Items.Count == 2 && distinctPage.Pagination.TotalItems == 3
        && distinctList2.OrderBy(x => x).SequenceEqual([1, 2, 3]), distinctDesc);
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

sealed class CustomProjectedSpec(int skip, bool isDistinct, bool entityOrder, bool resultOrder) : ISpecification<Row, int>
{
    public Expression<Func<Row, int>>? Selector => r => r.Code;
    public Expression<Func<Row, IEnumerable<int>>>? SelectorMany => null;
    public Func<IEnumerable<int>, IEnumerable<int>>? PostProcessingAction => null;
    Func<IEnumerable<Row>, IEnumerable<Row>>? ISpecification<Row>.PostProcessingAction => null;
    public IEnumerable<OrderExpressionInfo<int>> ResultOrderExpressions => ReadResultOrders();
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Row>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Row>> OrderExpressions => ReadEntityOrders();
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

    private IEnumerable<OrderExpressionInfo<Row>> ReadEntityOrders()
    {
        if (entityOrder)
            yield return OrderExpressionInfo<Row>.Create(r => r.Code, OrderTypeEnum.OrderByDescending);
    }

    private IEnumerable<OrderExpressionInfo<int>> ReadResultOrders()
    {
        if (resultOrder)
            yield return OrderExpressionInfo<int>.Create(x => x, OrderTypeEnum.OrderByDescending);
    }
}
