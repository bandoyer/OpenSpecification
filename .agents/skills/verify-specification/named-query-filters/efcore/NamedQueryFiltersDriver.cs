// Drives #72's EF Core 10 named query filter support in IgnoreQueryFilters:
// v11 contract surface (#84: IgnoredQueryFilters on ISpecification<T>), selective named filter bypassing across repositories/DbSet/projections/paging,
// precedence with parameterless IgnoreQueryFilters(), unnamed filters, unknown/wrong-case keys,
// custom ISpecification<T>.IgnoredQueryFilters, builder validation & failure paths, and In-Memory no-op.
using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

const string Catalog = "VerifySpecificationNamedFiltersEFCore";

var server = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER");
if (string.IsNullOrEmpty(server))
{
    Console.Error.WriteLine("SPECIFICATION_TEST_SQL_SERVER is unset; verify run sets it.");
    return 2;
}

var sqlLog = new SqlCaptureInterceptor();
var connectionString = new SqlConnectionStringBuilder(server) { InitialCatalog = Catalog }.ToString();
var options = new DbContextOptionsBuilder<NamedFiltersContext>()
    .UseSqlServer(connectionString)
    .AddInterceptors(sqlLog)
    .Options;

await using (var db = new NamedFiltersContext(options))
{
    await db.Database.EnsureDeletedAsync();
    await db.Database.EnsureCreatedAsync();

    // Tenant 1: 3 active + 2 deleted = 5 rows; Tenant 2: 1 active + 1 deleted = 2 rows; Total = 7 rows.
    db.TenantItems.AddRange(
        new TenantItem { Code = "T1-A1", Category = "Alpha", TenantId = 1, IsDeleted = false, Tags = [new() { Label = "t1-a1" }] },
        new TenantItem { Code = "T1-A2", Category = "Alpha", TenantId = 1, IsDeleted = false, Tags = [new() { Label = "t1-a2" }] },
        new TenantItem { Code = "T1-A3", Category = "Beta",  TenantId = 1, IsDeleted = false, Tags = [new() { Label = "t1-a3" }] },
        new TenantItem { Code = "T1-D1", Category = "Beta",  TenantId = 1, IsDeleted = true,  Tags = [new() { Label = "t1-d1" }] },
        new TenantItem { Code = "T1-D2", Category = "Gamma", TenantId = 1, IsDeleted = true,  Tags = [new() { Label = "t1-d2" }] },
        new TenantItem { Code = "T2-A1", Category = "Alpha", TenantId = 2, IsDeleted = false, Tags = [new() { Label = "t2-a1" }] },
        new TenantItem { Code = "T2-D1", Category = "Delta", TenantId = 2, IsDeleted = true,  Tags = [new() { Label = "t2-d1" }] });

    db.UnnamedItems.AddRange(
        new UnnamedItem { Code = "U-A1", IsDeleted = false },
        new UnnamedItem { Code = "U-A2", IsDeleted = false },
        new UnnamedItem { Code = "U-D1", IsDeleted = true });

    await db.SaveChangesAsync();
}

try
{
    await NamedQueryFiltersDriver.Run(options, sqlLog);
}
finally
{
    SqlConnection.ClearAllPools();
    await using var db = new NamedFiltersContext(options);
    await db.Database.EnsureDeletedAsync();
}

return 0;

static class NamedQueryFiltersDriver
{
    public static async Task Run(DbContextOptions<NamedFiltersContext> options, SqlCaptureInterceptor sqlLog)
    {
        await RunContractSurface(options);
        await RunSelectiveFilters(options);
        await RunReposDbSetProjectionsAndClone(options);
        await RunPrecedenceUnnamedUnknownAndCustom(options);
        await RunValidationAndFailures(options, sqlLog);
        RunInMemoryNoop();
    }

    private static async Task RunContractSurface(DbContextOptions<NamedFiltersContext> options)
    {
        var sideInterfaceRemoved = typeof(ISpecification<TenantItem>).Assembly.GetType("OpenSpecification.IIgnoredQueryFiltersSpecification") is null;
        var specProp = typeof(Specification<TenantItem>).GetProperty(nameof(Specification<TenantItem>.IgnoredQueryFilters))?.PropertyType == typeof(IEnumerable<string>);
        var onInterface = typeof(ISpecification<TenantItem>).GetProperty("IgnoredQueryFilters")?.PropertyType == typeof(IEnumerable<string>)
            && typeof(ISpecification<TenantItem, string>).GetProperty("IgnoredQueryFilters") is null;

        var methods = typeof(SpecificationBuilderExtensions)
            .GetMethods()
            .Where(m => m.Name == nameof(SpecificationBuilderExtensions.IgnoreQueryFilters) && m.IsPublic && m.IsStatic)
            .ToList();
        var namedOverloadsCount = methods.Count(m => m.GetParameters().Any(p => p.ParameterType == typeof(string[])));

        // Unambiguous overload resolution checks (entity + projection)
        var s0 = new Specification<TenantItem>();
        s0.Query.IgnoreQueryFilters();
        var s1 = new Specification<TenantItem>();
        s1.Query.IgnoreQueryFilters(true);
        var s2 = new Specification<TenantItem>();
        s2.Query.IgnoreQueryFilters("SoftDelete");
        var s3 = new Specification<TenantItem>();
        s3.Query.IgnoreQueryFilters("SoftDelete", "MultiTenant");
        var s4 = new Specification<TenantItem>();
        s4.Query.IgnoreQueryFilters(["SoftDelete"]);
        var s5 = new Specification<TenantItem, string>();
        s5.Query.IgnoreQueryFilters(true, "SoftDelete").Select(x => x.Code);
        var s6 = new Specification<TenantItem, string>();
        s6.Query.IgnoreQueryFilters(true, ["SoftDelete", "MultiTenant"]).Select(x => x.Code);

        var overloadsOk = s0.IgnoreQueryFilters
            && s1.IgnoreQueryFilters
            && !s2.IgnoreQueryFilters && s2.IgnoredQueryFilters.SequenceEqual(["SoftDelete"])
            && !s3.IgnoreQueryFilters && s3.IgnoredQueryFilters.SequenceEqual(["SoftDelete", "MultiTenant"])
            && !s4.IgnoreQueryFilters && s4.IgnoredQueryFilters.SequenceEqual(["SoftDelete"])
            && !s5.IgnoreQueryFilters && s5.IgnoredQueryFilters.SequenceEqual(["SoftDelete"])
            && !s6.IgnoreQueryFilters && s6.IgnoredQueryFilters.SequenceEqual(["SoftDelete", "MultiTenant"]);

        // Custom ISpecification<T> with no ignored filters compiles and runs
        await using var db = new NamedFiltersContext(options);
        var plainCustom = new PlainCustomSpec();
        var plainCount = await db.TenantItems.WithSpecification(plainCustom).CountAsync();

        Console.WriteLine($"contract-surface: sideInterfaceRemoved={sideInterfaceRemoved}; prop={specProp}; onInterface={onInterface}; namedOverloads={namedOverloadsCount}; overloadsOk={overloadsOk}; plainCustomCount={plainCount}");
    }

    private static async Task RunSelectiveFilters(DbContextOptions<NamedFiltersContext> options)
    {
        await using var db = new NamedFiltersContext(options);
        var repo = new TenantItemRepo(db);

        var defaultSpec = new Specification<TenantItem>();
        defaultSpec.Query.OrderBy(x => x.Code);
        var defaultCodes = (await repo.ListAsync(defaultSpec)).Select(x => x.Code).ToList();

        var softDeleteSpec = new Specification<TenantItem>();
        softDeleteSpec.Query.IgnoreQueryFilters("SoftDelete").OrderBy(x => x.Code);
        var softDeleteCodes = (await repo.ListAsync(softDeleteSpec)).Select(x => x.Code).ToList();
        var specSql = SpecificationEvaluator.Default.GetQuery(db.TenantItems, softDeleteSpec).ToQueryString();
        var directSql = db.TenantItems.IgnoreQueryFilters(["SoftDelete"]).OrderBy(x => x.Code).ToQueryString();
        var sqlMatch = specSql == directSql;

        var chainedSpec = new Specification<TenantItem>();
        chainedSpec.Query.IgnoreQueryFilters("SoftDelete").IgnoreQueryFilters("MultiTenant").OrderBy(x => x.Code);
        var chainedCount = (await repo.ListAsync(chainedSpec)).Count;

        var multiKeySpec = new Specification<TenantItem>();
        multiKeySpec.Query.IgnoreQueryFilters("SoftDelete", "MultiTenant").OrderBy(x => x.Code);
        var multiKeyCount = (await repo.ListAsync(multiKeySpec)).Count;

        var dedupSpec = new Specification<TenantItem>();
        dedupSpec.Query.IgnoreQueryFilters("SoftDelete", "MultiTenant", "SoftDelete").IgnoreQueryFilters("MultiTenant");
        var dedupKeys = string.Join(",", dedupSpec.IgnoredQueryFilters);
        var flagStillFalse = !softDeleteSpec.IgnoreQueryFilters && !chainedSpec.IgnoreQueryFilters && !multiKeySpec.IgnoreQueryFilters;

        Console.WriteLine($"efcore-selective-filters: default=[{string.Join(",", defaultCodes)}]; softDelete=[{string.Join(",", softDeleteCodes)}]; sqlMatch={sqlMatch}; chained={chainedCount}; multiKey={multiKeyCount}; dedup=[{dedupKeys}]; flagFalse={flagStillFalse}");
    }

    private static async Task RunReposDbSetProjectionsAndClone(DbContextOptions<NamedFiltersContext> options)
    {
        await using var db = new NamedFiltersContext(options);
        var repo = new TenantItemRepo(db);
        var factory = new SimpleContextFactory(options);
        var factoryRepo = new TenantItemFactoryRepo(factory);

        var softSpec = new Specification<TenantItem>();
        softSpec.Query.IgnoreQueryFilters("SoftDelete").OrderBy(x => x.Code);

        var listCount = (await repo.ListAsync(softSpec)).Count;
        var countAsync = await repo.CountAsync(softSpec);

        var deletedOnlySpec = new Specification<TenantItem>();
        deletedOnlySpec.Query.Where(x => x.Code == "T1-D1").IgnoreQueryFilters("SoftDelete");
        var anyDeleted = await repo.AnyAsync(deletedOnlySpec);
        var firstDeleted = (await repo.FirstOrDefaultAsync(deletedOnlySpec))?.Code;
        var singleDeleted = (await repo.SingleOrDefaultAsync(new SingleDeletedItemSpec("T1-D2")))?.Code;

        var streamed = new List<string>();
        await foreach (var item in repo.AsAsyncEnumerable(softSpec))
        {
            streamed.Add(item.Code);
        }

        var p1 = await repo.PagedListAsync(softSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var p2 = await repo.PagedListAsync(softSpec, new PagingFilter { Page = 2, PageSize = 2 });
        var p3 = await repo.PagedListAsync(softSpec, new PagingFilter { Page = 3, PageSize = 2 });

        var factoryList = (await factoryRepo.ListAsync(softSpec)).Count;
        var factoryP2 = await factoryRepo.PagedListAsync(softSpec, new PagingFilter { Page = 2, PageSize = 2 });

        var withSpecCount = await db.TenantItems.WithSpecification(softSpec).CountAsync();
        var dbSetList = (await db.TenantItems.ToListAsync(softSpec)).Count;
        var dbSetCount = await db.TenantItems.CountAsync(softSpec);
        var dbSetP1 = await db.TenantItems.ToPagedListAsync(softSpec, new PagingFilter { Page = 1, PageSize = 2 });

        var selectSpec = new Specification<TenantItem, string>();
        selectSpec.Query.IgnoreQueryFilters("SoftDelete").OrderBy(x => x.Code).Select(x => x.Code);
        var selectCount = (await repo.ListAsync(selectSpec)).Count;

        var selectManySpec = new Specification<TenantItem, string>();
        selectManySpec.Query.IgnoreQueryFilters("SoftDelete").SelectMany(x => x.Tags.Select(t => t.Label));
        var selectManyCount = (await repo.ListAsync(selectManySpec)).Count;

        var groupSpec = new Specification<TenantItem, string>();
        groupSpec.Query.IgnoreQueryFilters("SoftDelete").GroupBy(x => x.Category).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}");
        var groupRes = string.Join(",", await repo.ListAsync(groupSpec));

        var distinctSpec = new Specification<TenantItem, string>();
        distinctSpec.Query.IgnoreQueryFilters("SoftDelete").Select(x => x.Category).Distinct().OrderBy(x => x);
        var distinctRes = string.Join(",", await repo.ListAsync(distinctSpec));

        // Clone / WithProjectionOf isolation
        var sourceSpec = new Specification<TenantItem>();
        sourceSpec.Query.IgnoreQueryFilters("SoftDelete");
        var projSpec = new Specification<TenantItem, string>();
        projSpec.Query.Select(x => x.Code);
        var combined = sourceSpec.WithProjectionOf(projSpec);
        combined.Query.IgnoreQueryFilters("MultiTenant");
        var cloneIsolated = sourceSpec.IgnoredQueryFilters.SequenceEqual(["SoftDelete"])
            && combined.IgnoredQueryFilters.SequenceEqual(["SoftDelete", "MultiTenant"])
            && (await repo.ListAsync(combined)).Count == 7
            && (await repo.ListAsync(sourceSpec)).Count == 5;

        Console.WriteLine(
            $"efcore-repos-dbset-projections: list={listCount}; count={countAsync}; any={anyDeleted}; first={firstDeleted}; single={singleDeleted}; stream={streamed.Count}; " +
            $"pages={p1.Items.Count}/{p2.Items.Count}/{p3.Items.Count}/{p1.Pagination.TotalItems}/{p1.Pagination.TotalPages}; " +
            $"factory={factoryList}/{factoryP2.Items.Count}; dbSet={withSpecCount}/{dbSetList}/{dbSetCount}/{dbSetP1.Items.Count}; " +
            $"select={selectCount}; selectMany={selectManyCount}; group=[{groupRes}]; distinct=[{distinctRes}]; cloneIsolated={cloneIsolated}");
    }

    private static async Task RunPrecedenceUnnamedUnknownAndCustom(DbContextOptions<NamedFiltersContext> options)
    {
        await using var db = new NamedFiltersContext(options);
        var repo = new TenantItemRepo(db);

        var namedThenAll = new Specification<TenantItem>();
        namedThenAll.Query.IgnoreQueryFilters("SoftDelete").IgnoreQueryFilters();
        var namedThenAllCount = (await repo.ListAsync(namedThenAll)).Count;

        var allThenNamed = new Specification<TenantItem>();
        allThenNamed.Query.IgnoreQueryFilters().IgnoreQueryFilters("SoftDelete");
        var allThenNamedCount = (await repo.ListAsync(allThenNamed)).Count;

        var unnamedWithNamedSpec = new Specification<UnnamedItem>();
        unnamedWithNamedSpec.Query.IgnoreQueryFilters("SoftDelete");
        var unnamedCount = await db.UnnamedItems.CountAsync(unnamedWithNamedSpec);

        var unknownKeySpec = new Specification<TenantItem>();
        unknownKeySpec.Query.IgnoreQueryFilters("DoesNotExist");
        var unknownCount = await repo.CountAsync(unknownKeySpec);

        var wrongCaseSpec = new Specification<TenantItem>();
        wrongCaseSpec.Query.IgnoreQueryFilters("softdelete");
        var wrongCaseCount = await repo.CountAsync(wrongCaseSpec);

        var customNamed = new CustomNamedFiltersSpec(["SoftDelete"]);
        var customCount = await db.TenantItems.WithSpecification(customNamed).CountAsync();
        var customSqlMatch = SpecificationEvaluator.Default.GetQuery(db.TenantItems, customNamed).ToQueryString()
            == db.TenantItems.IgnoreQueryFilters(["SoftDelete"]).ToQueryString();

        Console.WriteLine($"efcore-precedence-unnamed-unknown-custom: namedThenAll={namedThenAllCount}; allThenNamed={allThenNamedCount}; unnamed={unnamedCount}; unknown={unknownCount}; wrongCase={wrongCaseCount}; customCount={customCount}; customSqlMatch={customSqlMatch}");
    }

    private static async Task RunValidationAndFailures(DbContextOptions<NamedFiltersContext> options, SqlCaptureInterceptor sqlLog)
    {
        await using var db = new NamedFiltersContext(options);
        var repo = new TenantItemRepo(db);

        var nullThrows = Throws<ArgumentNullException>(() =>
        {
            var s = new Specification<TenantItem>();
            s.Query.IgnoreQueryFilters((string[])null!);
        });

        var condNullThrows = Throws<ArgumentNullException>(() =>
        {
            var s = new Specification<TenantItem>();
            s.Query.IgnoreQueryFilters(true, (string[])null!);
        });

        var atomicSpecNull = new Specification<TenantItem>();
        var atomicNullThrows = Throws<ArgumentException>(() => atomicSpecNull.Query.IgnoreQueryFilters("SoftDelete", null!))
            && !atomicSpecNull.IgnoredQueryFilters.Any();

        var atomicSpecEmpty = new Specification<TenantItem>();
        var atomicEmptyThrows = Throws<ArgumentException>(() => atomicSpecEmpty.Query.IgnoreQueryFilters("SoftDelete", ""))
            && !atomicSpecEmpty.IgnoredQueryFilters.Any();

        var atomicSpecWs = new Specification<TenantItem>();
        var atomicWsThrows = Throws<ArgumentException>(() => atomicSpecWs.Query.IgnoreQueryFilters("SoftDelete", "   "))
            && !atomicSpecWs.IgnoredQueryFilters.Any();

        var emptyArrSpec = new Specification<TenantItem>();
        emptyArrSpec.Query.IgnoreQueryFilters(Array.Empty<string>());
        var emptyArrOk = !emptyArrSpec.IgnoreQueryFilters && !emptyArrSpec.IgnoredQueryFilters.Any()
            && await repo.CountAsync(emptyArrSpec) == 3;

        var falseCondSpec = new Specification<TenantItem>();
        falseCondSpec.Query
            .IgnoreQueryFilters(false, "SoftDelete")
            .IgnoreQueryFilters(false, (string[])null!)
            .IgnoreQueryFilters(false, "");
        var falseCondOk = !falseCondSpec.IgnoreQueryFilters && !falseCondSpec.IgnoredQueryFilters.Any()
            && await repo.CountAsync(falseCondSpec) == 3;

        sqlLog.Reset();
        var customNullKeyThrows = Throws<ArgumentException>(() =>
            IgnoreQueryFiltersEvaluator.Instance.GetQuery(db.TenantItems, new CustomNamedFiltersSpec([null!])));
        var customWsKeyThrows = Throws<ArgumentException>(() =>
            IgnoreQueryFiltersEvaluator.Instance.GetQuery(db.TenantItems, new CustomNamedFiltersSpec(["  "])));
        var sqlCountOnInvalidCustom = sqlLog.Count;

        Console.WriteLine($"builder-validation-failures: null={nullThrows}; condNull={condNullThrows}; atomicNull={atomicNullThrows}; atomicEmpty={atomicEmptyThrows}; atomicWs={atomicWsThrows}; emptyArrOk={emptyArrOk}; falseCondOk={falseCondOk}; customNull={customNullKeyThrows}; customWs={customWsKeyThrows}; customSql={sqlCountOnInvalidCustom}");
    }

    private static void RunInMemoryNoop()
    {
        var spec = new Specification<TenantItem>();
        spec.Query.Where(x => x.TenantId == 1).IgnoreQueryFilters("SoftDelete");
        var data = new[]
        {
            new TenantItem { Code = "A", TenantId = 1, IsDeleted = false },
            new TenantItem { Code = "B", TenantId = 1, IsDeleted = true },
            new TenantItem { Code = "C", TenantId = 2, IsDeleted = false },
        };
        var count = spec.Evaluate(data).Count();
        Console.WriteLine($"inmemory-noop: count={count}");
    }

    private static bool Throws<TException>(Action action) where TException : Exception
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
}

sealed class NamedFiltersContext(DbContextOptions<NamedFiltersContext> options) : DbContext(options)
{
    public int CurrentTenantId { get; } = 1;
    public DbSet<TenantItem> TenantItems => Set<TenantItem>();
    public DbSet<UnnamedItem> UnnamedItems => Set<UnnamedItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TenantItem>()
            .HasQueryFilter("SoftDelete", x => !x.IsDeleted)
            .HasQueryFilter("MultiTenant", x => x.TenantId == CurrentTenantId);

        modelBuilder.Entity<UnnamedItem>()
            .HasQueryFilter(x => !x.IsDeleted);
    }
}

sealed class TenantItem
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Category { get; set; } = "";
    public int TenantId { get; set; }
    public bool IsDeleted { get; set; }
    public List<TenantItemTag> Tags { get; set; } = [];
}

sealed class TenantItemTag
{
    public int Id { get; set; }
    public string Label { get; set; } = "";
    public int TenantItemId { get; set; }
}

sealed class UnnamedItem
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public bool IsDeleted { get; set; }
}

#if HAS_SINGLE_RESULT_SPEC
sealed class SingleDeletedItemSpec : SingleResultSpecification<TenantItem>
#else
sealed class SingleDeletedItemSpec : Specification<TenantItem>
#endif
{
    public SingleDeletedItemSpec(string code)
    {
        Query.Where(x => x.Code == code).IgnoreQueryFilters("SoftDelete");
    }
}

sealed class TenantItemRepo(NamedFiltersContext db) : RepositoryBase<TenantItem>(db);

sealed class SimpleContextFactory(DbContextOptions<NamedFiltersContext> options) : IDbContextFactory<NamedFiltersContext>
{
    public NamedFiltersContext CreateDbContext() => new(options);
}

sealed class TenantItemFactoryRepo(IDbContextFactory<NamedFiltersContext> factory)
    : ContextFactoryRepositoryBaseOfT<TenantItem, NamedFiltersContext>(factory);

class PlainCustomSpec : ISpecification<TenantItem>
{
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<TenantItem>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<TenantItem>> OrderExpressions => [];
#if TYPED_INCLUDE_EXPRESSIONS
    public IEnumerable<IncludeExpressionInfo<TenantItem>> IncludeExpressions => [];
#else
    public IEnumerable<IncludeExpressionInfo> IncludeExpressions => [];
#endif
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<TenantItem>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public Func<IEnumerable<TenantItem>, IEnumerable<TenantItem>>? PostProcessingAction => null;
    public IEnumerable<string> QueryTags => [];
#if HAS_SINGLE_RESULT_SPEC
    public bool CacheEnabled => false;
    public string? CacheKey => null;
#endif
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<TenantItem> Evaluate(IEnumerable<TenantItem> entities) => entities;
    public bool IsSatisfiedBy(TenantItem entity) => true;
    public bool IsDistinct => false;
    public virtual IEnumerable<string> IgnoredQueryFilters => [];
    public PagedResult<TenantItem> EvaluatePaged(IEnumerable<TenantItem> entities, IPagingFilter filter) => throw new NotSupportedException();
    public PagedResult<TenantItem> EvaluatePaged(IEnumerable<TenantItem> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotSupportedException();
}

sealed class CustomNamedFiltersSpec(IEnumerable<string> keys) : PlainCustomSpec
{
    public override IEnumerable<string> IgnoredQueryFilters => keys;
}

sealed class SqlCaptureInterceptor : DbCommandInterceptor
{
    public int Count { get; private set; }
    public void Reset() => Count = 0;

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Count++;
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Count++;
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Count++;
        return base.ScalarExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Count++;
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }
}
