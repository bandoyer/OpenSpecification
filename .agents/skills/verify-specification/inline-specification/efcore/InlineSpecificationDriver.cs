// Self-checking verification driver for #133 (Specification.For<T> and Specification.For<T, TResult>):
// - pair-*: each query runs twice, once with a named Specification<T> / Specification<T, TResult> subclass and once with
//   the same query built inline by Specification.For, through RepositoryBase<T>, ContextFactoryRepositoryBaseOfT,
//   DbSetExtensions, InMemoryRepository<T> and Evaluate/EvaluatePaged, printed side by side as `named=` and `inline=`.
// - failure-*: the null guard, an exception thrown inside configure, a projection without Select, and a
//   PostProcessingAction passed to CountAsync (with the SQL commands it ran).
// Names are lower case, so SQL Server's case-insensitive collation and in-memory ordinal comparison order them alike.
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;
using OpenSpecification.Testing;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User ID=sa;Password=P@ssword1;TrustServerCertificate=True;Encrypt=False;";
var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString)
{
    InitialCatalog = "VerifySpecificationInlineSpecificationEFCore",
};
var commands = new CommandCounter();
var options = new DbContextOptionsBuilder<AtlasContext>().UseSqlServer(builder.ConnectionString).AddInterceptors(commands).Options;

var failures = new List<string>();
var pairTotal = 0;
var pairEqual = 0;

await using (var setup = new AtlasContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
}

try
{
    await SeedAsync();
    await VerifyPairsAsync();
    await VerifyFailuresAsync();
}
finally
{
    await using var teardown = new AtlasContext(options);
    await teardown.Database.EnsureDeletedAsync();
}

Console.WriteLine($"inline: {pairEqual}/{pairTotal} equal");
if (pairEqual != pairTotal) failures.Add($"inline: {pairEqual}/{pairTotal} equal");

if (failures.Count > 0)
{
    Console.Error.WriteLine($"FAILURES ({failures.Count}):");
    foreach (var f in failures) Console.Error.WriteLine($"  - {f}");
    return 1;
}

Console.WriteLine("inline-specification: ALL PASS");
return 0;

void Check(string label, bool pass, string detail, string? expected = null)
{
    Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {label}: {detail}");
    if (!pass) failures.Add(expected is null ? $"{label}: {detail}" : $"{label}: expected {expected}, got {detail}");
}

void Pair(string label, string named, string inline)
{
    pairTotal++;
    var equal = named == inline && named.Length > 0 && named != "null" && named != "[]" && !named.StartsWith("[] ");
    if (equal) pairEqual++;
    Console.WriteLine($"{label}: named={named} inline={inline}{(equal ? "" : "  <-- DIFFERENT OR EMPTY")}");
}

static string Show(Country? c) => c is null ? "null" : $"{c.Name}({c.Cities.Count} cities)";
static string Rows(IEnumerable<Country> countries) => "[" + string.Join(", ", countries.Select(Show)) + "]";
static string Items<T>(IEnumerable<T> items) => "[" + string.Join(", ", items) + "]";
static string Page<T>(PagedResult<T> page, Func<T, string> show) =>
    $"{Items(page.Items.Select(show))} page {page.Pagination.Page}/{page.Pagination.TotalPages} total {page.Pagination.TotalItems}";

static async Task<Exception?> CaptureAsync(Func<Task> call)
{
    try
    {
        await call();
        return null;
    }
    catch (Exception ex)
    {
        return ex;
    }
}

static string DescribeException(Exception? ex)
{
    if (ex is null) return "no exception";
    var param = ex is ArgumentException { ParamName: { } name } ? $" (ParamName {name})" : "";
    return $"{ex.GetType().Name}{param}: {ex.Message}";
}

async Task SeedAsync()
{
    await using var db = new AtlasContext(options);
    db.Countries.AddRange(
        new Country { Name = "norway", Continent = "europe", Population = 5, Cities = [new() { Name = "oslo" }, new() { Name = "bergen" }] },
        new Country { Name = "albania", Continent = "europe", Population = 3, Cities = [new() { Name = "tirana" }, new() { Name = "durres" }] },
        new Country { Name = "peru", Continent = "americas", Population = 33, Cities = [new() { Name = "lima" }] },
        new Country { Name = "chile", Continent = "americas", Population = 19, Cities = [new() { Name = "santiago" }] },
        new Country { Name = "kenya", Continent = "africa", Population = 54, Cities = [new() { Name = "nairobi" }] },
        new Country { Name = "spain", Continent = "europe", Population = 48, Cities = [new() { Name = "madrid" }, new() { Name = "sevilla" }, new() { Name = "bilbao" }] },
        new Country { Name = "ghana", Continent = "africa", Population = 33, Cities = [] });
    await db.SaveChangesAsync();
}

// The inline counterparts of the named specifications at the end of this file.
static Specification<Country> InlineLargeWithCities() => Specification.For<Country>(q => q
    .Where(x => x.Population > 4)
    .Include(x => x.Cities)
    .OrderBy(x => x.Continent)
    .ThenByDescending(x => x.Population)
    .Skip(1)
    .Take(3));

static Specification<Country, string> InlineEuropeanNames() => Specification.For<Country, string>(q => q
    .Where(x => x.Continent == "europe")
    .Select(x => x.Name)
    .OrderByDescending(x => x));

static Specification<Country, ContinentTotal> InlineContinentTotals() => Specification.For<Country, ContinentTotal>(q => q
    .GroupBy(x => x.Continent)
    .Select(g => new ContinentTotal(g.Key, g.Count(), g.Sum(x => x.Population))));

static Specification<Country> InlineByName(string name) => Specification.For<Country>(q => q.Where(x => x.Name == name).Include(x => x.Cities));

async Task VerifyPairsAsync()
{
    var page = new PagingFilter { Page = 2, PageSize = 2 };

    // RepositoryBase<T>
    await using (var db = new AtlasContext(options))
    {
        var repo = new CountryRepository(db);
        Pair("pair-repo-list", Rows(await repo.ListAsync(new LargeWithCities())), Rows(await repo.ListAsync(InlineLargeWithCities())));
        Pair("pair-repo-first", Show(await repo.FirstOrDefaultAsync(new LargeWithCities())), Show(await repo.FirstOrDefaultAsync(InlineLargeWithCities())));
        Pair("pair-repo-single", Show(await repo.SingleOrDefaultAsync(new ByName("peru"))), Show(await repo.SingleOrDefaultAsync(InlineByName("peru"))));
        Pair("pair-repo-count", (await repo.CountAsync(new LargeWithCities())).ToString(), (await repo.CountAsync(InlineLargeWithCities())).ToString());
        Pair("pair-repo-any", (await repo.AnyAsync(new LargeWithCities())).ToString(), (await repo.AnyAsync(InlineLargeWithCities())).ToString());
        Pair("pair-repo-paged-entity",
            Page(await repo.PagedListAsync(new ByContinent(), page), c => c.Name),
            Page(await repo.PagedListAsync(Specification.For<Country>(q => q.OrderBy(x => x.Continent).ThenBy(x => x.Name)), page), c => c.Name));
        Pair("pair-repo-paged-projection",
            Page(await repo.PagedListAsync(new EuropeanNames(), page), n => n),
            Page(await repo.PagedListAsync(InlineEuropeanNames(), page), n => n));
        Pair("pair-repo-projection-list", Items(await repo.ListAsync(new EuropeanNames())), Items(await repo.ListAsync(InlineEuropeanNames())));
        Pair("pair-repo-groupby",
            Items((await repo.ListAsync(new ContinentTotals())).OrderBy(x => x.Continent, StringComparer.Ordinal)),
            Items((await repo.ListAsync(InlineContinentTotals())).OrderBy(x => x.Continent, StringComparer.Ordinal)));
        Pair("pair-repo-async-enumerable",
            Rows(await repo.AsAsyncEnumerable(new LargeWithCities()).ToListAsync()),
            Rows(await repo.AsAsyncEnumerable(InlineLargeWithCities()).ToListAsync()));
    }

    // ContextFactoryRepositoryBaseOfT
    var factoryRepo = new FactoryCountryRepository(new AtlasContextFactory(options));
    Pair("pair-factory-list", Rows(await factoryRepo.ListAsync(new LargeWithCities())), Rows(await factoryRepo.ListAsync(InlineLargeWithCities())));
    Pair("pair-factory-first", Show(await factoryRepo.FirstOrDefaultAsync(new LargeWithCities())), Show(await factoryRepo.FirstOrDefaultAsync(InlineLargeWithCities())));

    // DbSetExtensions
    await using (var db = new AtlasContext(options))
    {
        Pair("pair-dbset-tolist", Rows(await db.Countries.ToListAsync(new LargeWithCities())), Rows(await db.Countries.ToListAsync(InlineLargeWithCities())));
        Pair("pair-dbset-withspecification",
            Items(await db.Countries.WithSpecification(new EuropeanNames()).ToListAsync()),
            Items(await db.Countries.WithSpecification(InlineEuropeanNames()).ToListAsync()));
    }

    // InMemoryRepository<T> and Evaluate/EvaluatePaged over the rows the database holds.
    List<Country> rows;
    await using (var db = new AtlasContext(options))
    {
        rows = await db.Countries.Include(x => x.Cities).AsNoTracking().OrderBy(x => x.Id).ToListAsync();
    }
    var mem = new InMemoryRepository<Country>(rows);
    Pair("pair-mem-list", Rows(await mem.ListAsync(new LargeWithCities())), Rows(await mem.ListAsync(InlineLargeWithCities())));
    Pair("pair-mem-single", Show(await mem.SingleOrDefaultAsync(new ByName("peru"))), Show(await mem.SingleOrDefaultAsync(InlineByName("peru"))));
    Pair("pair-mem-paged", Page(await mem.PagedListAsync(new EuropeanNames(), page), n => n), Page(await mem.PagedListAsync(InlineEuropeanNames(), page), n => n));
    Pair("pair-evaluate", Rows(new LargeWithCities().Evaluate(rows)), Rows(InlineLargeWithCities().Evaluate(rows)));
    Pair("pair-evaluate-projection", Items(new EuropeanNames().Evaluate(rows)), Items(InlineEuropeanNames().Evaluate(rows)));
    Pair("pair-evaluate-paged", Page(new EuropeanNames().EvaluatePaged(rows, page), n => n), Page(InlineEuropeanNames().EvaluatePaged(rows, page), n => n));
}

async Task VerifyFailuresAsync()
{
    var nullEntity = await CaptureAsync(() => Task.FromResult(Specification.For<Country>(null!)));
    Console.WriteLine($"failure-null-configure: {DescribeException(nullEntity)}");
    Check(
        "failure-null-configure",
        nullEntity?.GetType() == typeof(ArgumentNullException) && ((ArgumentNullException)nullEntity).ParamName == "configure",
        $"{nullEntity?.GetType().Name ?? "no exception"} (ParamName {(nullEntity as ArgumentException)?.ParamName ?? "null"})",
        "ArgumentNullException (ParamName configure)");

    var nullProjection = await CaptureAsync(() => Task.FromResult(Specification.For<Country, string>(null!)));
    Console.WriteLine($"failure-null-configure-projection: {DescribeException(nullProjection)}");
    Check(
        "failure-null-configure-projection",
        nullProjection?.GetType() == typeof(ArgumentNullException) && ((ArgumentNullException)nullProjection).ParamName == "configure",
        $"{nullProjection?.GetType().Name ?? "no exception"} (ParamName {(nullProjection as ArgumentException)?.ParamName ?? "null"})",
        "ArgumentNullException (ParamName configure)");

    // #135's analyzer reports this deliberately failing specification at build time; the driver checks the throw.
#pragma warning disable OSPEC005
    var duplicateSkip = await CaptureAsync(() => Task.FromResult(Specification.For<Country>(q => q.Skip(1).Skip(2))));
#pragma warning restore OSPEC005
    Console.WriteLine($"failure-configure-throws: {DescribeException(duplicateSkip)}");
    Check(
        "failure-configure-throws",
        duplicateSkip?.GetType() == typeof(DuplicateSkipException),
        duplicateSkip?.GetType().Name ?? "no exception",
        nameof(DuplicateSkipException));

    await using (var db = new AtlasContext(options))
    {
        var repo = new CountryRepository(db);
        var named = await CaptureAsync(() => repo.ListAsync(new NoSelect()));
        // #135's analyzer reports this deliberately failing specification at build time; the driver checks the throw.
#pragma warning disable OSPEC001
        var inline = await CaptureAsync(() => repo.ListAsync(Specification.For<Country, string>(q => q.Where(x => x.Population > 4))));
#pragma warning restore OSPEC001
        Console.WriteLine($"failure-no-select: named {DescribeException(named)} | inline {DescribeException(inline)}");
        var sameType = named?.GetType() == typeof(SelectorNotFoundException) && inline?.GetType() == typeof(SelectorNotFoundException);
        var namesTypes = named?.Message.Contains("Specification 'NoSelect'", StringComparison.Ordinal) == true
            && inline?.Message.Contains("Specification 'Specification<Country, String>'", StringComparison.Ordinal) == true;
        Check(
            "failure-no-select",
            sameType && namesTypes,
            $"named {named?.GetType().Name ?? "no exception"}, inline {inline?.GetType().Name ?? "no exception"}, same type {sameType}, names each spec {namesTypes}",
            "both SelectorNotFoundException naming their specification types");
    }

    await using (var db = new AtlasContext(options))
    {
        var repo = new CountryRepository(db);
        var counted = commands.Count;
        _ = await repo.CountAsync(Specification.For<Country>(q => q.Where(x => x.Population > 4)));
        var plainCountCommands = commands.Count - counted;
        Check(
            "failure-postprocessing-counter-counts",
            plainCountCommands == 1,
            $"a plain CountAsync runs {plainCountCommands} sql command",
            "1 sql command");

        var spec = Specification.For<Country>(q => q.PostProcessingAction(countries => countries.Reverse()));
        var before = commands.Count;
#pragma warning disable OSPEC004
        var outcome = await CaptureAsync(() => repo.CountAsync(spec));
#pragma warning restore OSPEC004
        var ran = commands.Count - before;
        Console.WriteLine($"failure-postprocessing-count: {DescribeException(outcome)} | sql commands {ran}");
        var namesSpec = outcome?.Message.Contains("Specification 'Specification<Country>'", StringComparison.Ordinal) == true;
        Check(
            "failure-postprocessing-count",
            outcome?.GetType() == typeof(NotSupportedException) && namesSpec && ran == 0,
            $"{outcome?.GetType().Name ?? "no exception"}, names Specification<Country> {namesSpec}, sql commands {ran}",
            "NotSupportedException naming Specification<Country> with 0 sql commands");
    }
}

public sealed record ContinentTotal(string Continent, int Countries, int Population);

public sealed class Country
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Continent { get; set; } = "";
    public int Population { get; set; }
    public List<City> Cities { get; set; } = [];
}

public sealed class City
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int CountryId { get; set; }
}

public sealed class LargeWithCities : Specification<Country>
{
    public LargeWithCities() => Query
        .Where(x => x.Population > 4)
        .Include(x => x.Cities)
        .OrderBy(x => x.Continent)
        .ThenByDescending(x => x.Population)
        .Skip(1)
        .Take(3);
}

public sealed class ByName : Specification<Country>
{
    public ByName(string name) => Query.Where(x => x.Name == name).Include(x => x.Cities);
}

public sealed class ByContinent : Specification<Country>
{
    public ByContinent() => Query.OrderBy(x => x.Continent).ThenBy(x => x.Name);
}

public sealed class EuropeanNames : Specification<Country, string>
{
    public EuropeanNames() => Query
        .Where(x => x.Continent == "europe")
        .Select(x => x.Name)
        .OrderByDescending(x => x);
}

public sealed class ContinentTotals : Specification<Country, ContinentTotal>
{
    public ContinentTotals() => Query
        .GroupBy(x => x.Continent)
        .Select(g => new ContinentTotal(g.Key, g.Count(), g.Sum(x => x.Population)));
}

// #135's analyzer reports this deliberately failing specification at build time; the driver checks the throw.
#pragma warning disable OSPEC001
public sealed class NoSelect : Specification<Country, string>
{
    public NoSelect() => Query.Where(x => x.Population > 4);
}
#pragma warning restore OSPEC001

public sealed class AtlasContext(DbContextOptions<AtlasContext> options) : DbContext(options)
{
    public DbSet<Country> Countries => Set<Country>();
    public DbSet<City> Cities => Set<City>();
}

public sealed class AtlasContextFactory(DbContextOptions<AtlasContext> options) : IDbContextFactory<AtlasContext>
{
    public AtlasContext CreateDbContext() => new(options);
}

public sealed class CountryRepository(AtlasContext context) : RepositoryBase<Country>(context);

public sealed class FactoryCountryRepository(IDbContextFactory<AtlasContext> factory)
    : ContextFactoryRepositoryBaseOfT<Country, AtlasContext>(factory);

public sealed class CommandCounter : DbCommandInterceptor
{
    private int _count;
    public int Count => _count;

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _count);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Interlocked.Increment(ref _count);
        return base.ReaderExecuting(command, eventData, result);
    }
}
