// Drives #72's older-TFM (net9.0 / net8.0, EF Core 9 / 8) behavior:
// Core builder overloads compile cleanly on net8.0/net9.0; on EF Core 9 runtime,
// evaluating non-empty IgnoredQueryFilters with IgnoreQueryFilters == false throws
// NotSupportedException naming EF Core 10 / net10.0 with 0 SQL commands sent, while
// parameterless IgnoreQueryFilters() (alone or combined) and empty/false-condition calls still succeed.
using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;

const string Catalog = "VerifySpecificationNamedFiltersLegacy";

var server = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER");
if (string.IsNullOrEmpty(server))
{
    Console.Error.WriteLine("SPECIFICATION_TEST_SQL_SERVER is unset; verify run sets it.");
    return 2;
}

var sqlLog = new SqlCaptureInterceptor();
var connectionString = new SqlConnectionStringBuilder(server) { InitialCatalog = Catalog }.ToString();
var options = new DbContextOptionsBuilder<LegacyFiltersContext>()
    .UseSqlServer(connectionString)
    .AddInterceptors(sqlLog)
    .Options;

await using (var db = new LegacyFiltersContext(options))
{
    await db.Database.EnsureDeletedAsync();
    await db.Database.EnsureCreatedAsync();

    db.Items.AddRange(
        new LegacyItem { Code = "A1", IsDeleted = false },
        new LegacyItem { Code = "A2", IsDeleted = false },
        new LegacyItem { Code = "D1", IsDeleted = true });
    await db.SaveChangesAsync();
}

try
{
    await using var db = new LegacyFiltersContext(options);
    var repo = new LegacyRepo(db);

    sqlLog.Reset();
    var namedSpec = new Specification<LegacyItem>();
    namedSpec.Query.IgnoreQueryFilters("SoftDelete");
    var specThrows = false;
    var msgMentionsEf10 = false;
    try
    {
        await repo.ListAsync(namedSpec);
    }
    catch (NotSupportedException ex)
    {
        specThrows = true;
        msgMentionsEf10 = ex.Message.Contains("10", StringComparison.Ordinal)
            && (ex.Message.Contains("EF Core", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("Entity Framework Core", StringComparison.OrdinalIgnoreCase));
    }

    var customThrows = false;
    try
    {
        _ = IgnoreQueryFiltersEvaluator.Instance.GetQuery(db.Items, new CustomLegacyNamedSpec(["SoftDelete"]));
    }
    catch (NotSupportedException)
    {
        customThrows = true;
    }

    var sqlCommandsOnRefused = sqlLog.Count;
    Console.WriteLine($"legacy-named-refused: specThrows={specThrows}; msgMentionsEf10={msgMentionsEf10}; customThrows={customThrows}; sqlCommands={sqlCommandsOnRefused}");

    var allSpec = new Specification<LegacyItem>();
    allSpec.Query.IgnoreQueryFilters();
    var allCount = (await repo.ListAsync(allSpec)).Count;

    var combinedSpec = new Specification<LegacyItem>();
    combinedSpec.Query.IgnoreQueryFilters("SoftDelete").IgnoreQueryFilters();
    var combinedCount = (await repo.ListAsync(combinedSpec)).Count;

    var emptySpec = new Specification<LegacyItem>();
    emptySpec.Query.IgnoreQueryFilters(Array.Empty<string>());
    var emptyCount = (await repo.ListAsync(emptySpec)).Count;

    var falseCondSpec = new Specification<LegacyItem>();
    falseCondSpec.Query.IgnoreQueryFilters(false, "SoftDelete");
    var falseCondCount = (await repo.ListAsync(falseCondSpec)).Count;

    Console.WriteLine($"legacy-allowed-paths: all={allCount}; combined={combinedCount}; empty={emptyCount}; falseCond={falseCondCount}");
}
finally
{
    SqlConnection.ClearAllPools();
    await using var db = new LegacyFiltersContext(options);
    await db.Database.EnsureDeletedAsync();
}

return 0;

sealed class LegacyFiltersContext(DbContextOptions<LegacyFiltersContext> options) : DbContext(options)
{
    public DbSet<LegacyItem> Items => Set<LegacyItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LegacyItem>().HasQueryFilter(x => !x.IsDeleted);
    }
}

sealed class LegacyItem
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public bool IsDeleted { get; set; }
}

sealed class LegacyRepo(LegacyFiltersContext db) : RepositoryBase<LegacyItem>(db);

sealed class CustomLegacyNamedSpec(IEnumerable<string> keys) : ISpecification<LegacyItem>, IIgnoredQueryFiltersSpecification
{
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<LegacyItem>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<LegacyItem>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<LegacyItem>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public Func<IEnumerable<LegacyItem>, IEnumerable<LegacyItem>>? PostProcessingAction => null;
    public IEnumerable<string> QueryTags => [];
    public bool CacheEnabled => false;
    public string? CacheKey => null;
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<string> IgnoredQueryFilters => keys;
    public IEnumerable<LegacyItem> Evaluate(IEnumerable<LegacyItem> entities) => entities;
    public bool IsSatisfiedBy(LegacyItem entity) => true;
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
}
