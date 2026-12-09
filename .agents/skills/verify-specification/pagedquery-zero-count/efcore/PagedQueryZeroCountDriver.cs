// Self-checking EF Core SQL Server driver for #180: PagedQuery.ToPagedResultAsync zero-count short-circuit.
// Verifies RepositoryBase<T>.PagedListAsync, ContextFactoryRepositoryBaseOfT.PagedListAsync, and
// DbSetExtensions.ToPagedListAsync across entity, Select, SelectMany, Distinct (including positional records),
// and GroupBy+Having specifications, plus READ COMMITTED concurrent-insert consistency, count == 1 control,
// and eager invalid-specification rejection (0 SQL) on empty tables.
using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

const string Catalog = "VerifySpecificationPagedQueryZeroCountEFCore";

var server = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER");
if (string.IsNullOrEmpty(server))
{
    Console.Error.WriteLine("SPECIFICATION_TEST_SQL_SERVER is unset; verify run sets it.");
    return 2;
}

var connStr = new SqlConnectionStringBuilder(server) { InitialCatalog = Catalog }.ToString();
var baseOptions = new DbContextOptionsBuilder<ZeroCountContext>()
    .UseSqlServer(connStr)
    .Options;

var failed = false;

void Check(string name, bool condition, string detail)
{
    if (condition)
    {
        Console.WriteLine($"PASS {name}: {detail}");
    }
    else
    {
        failed = true;
        Console.WriteLine($"FAIL {name}: {detail}");
    }
}

void CheckZeroResult<T>(string name, PagedResult<T> result, List<string> commands, int expectedPageSize = 10)
{
    var p = result.Pagination;
    var ok = commands.Count == 1
        && SqlChecks.IsOuterSelectCount(commands[0])
        && result.Items.Count == 0
        && p.Page == 1
        && p.PageSize == expectedPageSize
        && p.TotalItems == 0
        && p.TotalPages == 1
        && !p.HasPrevious
        && !p.HasNext;
    Check(name, ok, $"sql={commands.Count}, items={result.Items.Count}, Page={p.Page}, PageSize={p.PageSize}, TotalItems={p.TotalItems}, TotalPages={p.TotalPages}, HasPrevious={p.HasPrevious}, HasNext={p.HasNext}");
}

await using (var setup = new ZeroCountContext(baseOptions))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
}

try
{
    var interceptor = new SqlCaptureInterceptor();
    var options = new DbContextOptionsBuilder<ZeroCountContext>()
        .UseSqlServer(connStr)
        .AddInterceptors(interceptor)
        .Options;
    var factory = new ZeroCountContextFactory(options);

    // 1. Empty table checks + invalid specification rejection (0 SQL)
    await using (var ctx = new ZeroCountContext(options))
    {
        var repo = new CountryRepository(ctx);
        var factoryRepo = new FactoryCountryRepository(factory);

        {
            var spec = new Specification<Country>();
            spec.Query.Include(c => c.Cities).OrderBy(c => c.Name);
            interceptor.Clear();
            var res = await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 });
            CheckZeroResult("repo-entity-empty-table", res, interceptor.Commands);
        }

        async Task CheckInvalid<TEx>(string name, Func<Task> act, Func<TEx, bool>? predicate = null) where TEx : Exception
        {
            interceptor.Clear();
            try
            {
                await act();
                Check(name, false, $"expected {typeof(TEx).Name} but succeeded (sql={interceptor.Commands.Count})");
            }
            catch (TEx ex)
            {
                var predicateOk = predicate is null || predicate(ex);
                Check(name, interceptor.Commands.Count == 0 && predicateOk, $"threw {ex.GetType().Name} with sql={interceptor.Commands.Count}");
            }
            catch (Exception ex)
            {
                Check(name, false, $"expected {typeof(TEx).Name} but got {ex.GetType().Name}: {ex.Message}");
            }
        }

        await CheckInvalid<DuplicateOrderChainException>("invalid-duplicate-order-empty", async () =>
        {
            var spec = new Specification<Country>();
            spec.Query.OrderBy(c => c.Name).OrderBy(c => c.Id);
            await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 });
        });

        await CheckInvalid<SelectorNotFoundException>("invalid-missing-selector-empty", async () =>
        {
            var spec = new Specification<Country, string?>();
            spec.Query.Where(c => c.Name == "x");
            await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 });
        });

        await CheckInvalid<ConcurrentSelectorsException>("invalid-concurrent-selectors-empty", async () =>
        {
            var spec = new Specification<Country, string?>();
            spec.Query.Select(c => c.Name);
            spec.Query.SelectMany(c => c.Cities.Select(x => x.Name));
            await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 });
        });

        await CheckInvalid<NotSupportedException>("invalid-entity-orderby-distinct-empty", async () =>
        {
            var spec = new Specification<Country, string?>();
            spec.Query.OrderBy(c => c.Name).Select(c => c.Name).Distinct();
            await ctx.Countries.ToPagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 });
        });

        await CheckInvalid<NotSupportedException>("invalid-postprocessing-empty", async () =>
        {
            var spec = new Specification<Country>();
            spec.Query.OrderBy(c => c.Name).PostProcessingAction(items => items);
            await factoryRepo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 });
        });

        var skipSpec = new Specification<Country>();
        skipSpec.Query.OrderBy(c => c.Name).Skip(5);
        var takeSpec = new Specification<Country>();
        takeSpec.Query.OrderBy(c => c.Name).Take(5);

        PagingRejectionEntryPoint[] pagingRejectionEntryPoints =
        [
            new(
                "repo",
                () => repo.PagedListAsync(skipSpec, new PagingFilter { Page = 1, PageSize = 10 }),
                () => repo.PagedListAsync(takeSpec, new PagingFilter { Page = 1, PageSize = 10 })),
            new(
                "factory",
                () => factoryRepo.PagedListAsync(skipSpec, new PagingFilter { Page = 1, PageSize = 10 }),
                () => factoryRepo.PagedListAsync(takeSpec, new PagingFilter { Page = 1, PageSize = 10 })),
            new(
                "dbset",
                () => ctx.Countries.ToPagedListAsync(skipSpec, new PagingFilter { Page = 1, PageSize = 10 }),
                () => ctx.Countries.ToPagedListAsync(takeSpec, new PagingFilter { Page = 1, PageSize = 10 })),
        ];

        foreach (var entryPoint in pagingRejectionEntryPoints)
        {
            await CheckInvalid<ArgumentException>(
                $"invalid-skip-{entryPoint.Name}-empty",
                entryPoint.SkipCall,
                ex => ex.ParamName == "specification");
            await CheckInvalid<ArgumentException>(
                $"invalid-take-{entryPoint.Name}-empty",
                entryPoint.TakeCall,
                ex => ex.ParamName == "specification");
        }
    }

    // 2. Seed rows: Alpha (0 cities) and Beta (1 city)
    await using (var seed = new ZeroCountContext(baseOptions))
    {
        seed.Countries.AddRange(
            new Country { Name = "Alpha", Region = "North" },
            new Country { Name = "Beta", Region = "South", Cities = [new City { Name = "BetaCity" }] });
        await seed.SaveChangesAsync();
    }

    await using (var ctx = new ZeroCountContext(options))
    {
        var repo = new CountryRepository(ctx);
        var factoryRepo = new FactoryCountryRepository(factory);

        // Non-zero threshold control (count == 1 -> 2 SQL commands, 1 item)
        {
            var spec = new Specification<Country>();
            spec.Query.Where(c => c.Name == "Alpha").Include(c => c.Cities).OrderBy(c => c.Name);
            interceptor.Clear();
            var res = await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 });
            Check("nonzero-threshold-1",
                interceptor.Commands.Count == 2 && res.Items.Count == 1 && res.Items[0].Name == "Alpha" && res.Pagination.TotalItems == 1,
                $"sql={interceptor.Commands.Count}, items={res.Items.Count}, TotalItems={res.Pagination.TotalItems}");
        }

        // Entity zero-match across all three callers
        {
            var spec = new Specification<Country>();
            spec.Query.Where(c => c.Name == "NoSuchCountry").Include(c => c.Cities).OrderBy(c => c.Name);

            interceptor.Clear();
            CheckZeroResult("repo-entity-zero", await repo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 }), interceptor.Commands);

            interceptor.Clear();
            CheckZeroResult("factory-entity-zero", await factoryRepo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 }), interceptor.Commands);

            interceptor.Clear();
            CheckZeroResult("dbset-entity-zero", await ctx.Countries.ToPagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 }), interceptor.Commands);
        }

        // Select projection zero-match across all three callers
        {
            var spec = new Specification<Country, string?>();
            spec.Query.Where(c => c.Name == "NoSuchCountry").OrderBy(c => c.Name).Select(c => c.Name);

            interceptor.Clear();
            CheckZeroResult("repo-select-zero", await repo.PagedListAsync(spec, new PagingFilter { Page = 3, PageSize = 5 }), interceptor.Commands, expectedPageSize: 5);

            interceptor.Clear();
            CheckZeroResult("factory-select-zero", await factoryRepo.PagedListAsync(spec, new PagingFilter { Page = 3, PageSize = 5 }), interceptor.Commands, expectedPageSize: 5);

            interceptor.Clear();
            CheckZeroResult("dbset-select-zero", await ctx.Countries.ToPagedListAsync(spec, new PagingFilter { Page = 3, PageSize = 5 }), interceptor.Commands, expectedPageSize: 5);
        }

        // SelectMany zero flattened rows on matching parent with 0 cities
        {
            var spec = new Specification<Country, string?>();
            spec.Query.Where(c => c.Name == "Alpha").OrderBy(c => c.Name).SelectMany(c => c.Cities.Select(x => x.Name));

            interceptor.Clear();
            CheckZeroResult("repo-selectmany-zero", await repo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 }), interceptor.Commands);

            interceptor.Clear();
            CheckZeroResult("dbset-selectmany-zero", await ctx.Countries.ToPagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 }), interceptor.Commands);
        }

        // Distinct projection zero-match (scalar + positional record)
        {
            var spec = new Specification<Country, string?>();
            spec.Query.Where(c => c.Name == "NoSuchCountry").Select(c => c.Region).Distinct();

            interceptor.Clear();
            CheckZeroResult("repo-distinct-zero", await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 }), interceptor.Commands);

            interceptor.Clear();
            CheckZeroResult("dbset-distinct-zero", await ctx.Countries.ToPagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 }), interceptor.Commands);

            var recordSpec = new Specification<Country, RegionRecord>();
            recordSpec.Query.Where(c => c.Name == "NoSuchCountry").Select(c => new RegionRecord(c.Region)).Distinct();

            interceptor.Clear();
            CheckZeroResult("repo-distinct-record-zero", await repo.PagedListAsync(recordSpec, new PagingFilter { Page = 1, PageSize = 10 }), interceptor.Commands);
        }

        // GroupBy + Having filtering out all groups on non-empty table
        {
            var spec = new Specification<Country, GroupRow>();
            spec.Query.GroupBy(c => c.Region)
                .Having(g => g.Count() > 100)
                .OrderBy(g => g.Key)
                .Select(g => new GroupRow(g.Key, g.Count()));

            interceptor.Clear();
            CheckZeroResult("repo-groupby-zero", await repo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 }), interceptor.Commands);

            interceptor.Clear();
            CheckZeroResult("dbset-groupby-zero", await ctx.Countries.ToPagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 }), interceptor.Commands);
        }
    }

    // 3. READ COMMITTED concurrent insert after COUNT returns 0 (both overloads)
    {
        var raceInterceptor = new InsertAfterCountInterceptor(baseOptions, "RaceRowEntity");
        var raceOptions = new DbContextOptionsBuilder<ZeroCountContext>()
            .UseSqlServer(connStr)
            .AddInterceptors(raceInterceptor)
            .Options;

        await using var ctx = new ZeroCountContext(raceOptions);
        var repo = new CountryRepository(ctx);
        var spec = new Specification<Country>();
        spec.Query.Where(c => c.Name == "RaceRowEntity").OrderBy(c => c.Name);

        CheckZeroResult("concurrent-insert-entity-zero", await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 }), raceInterceptor.Commands);
    }

    {
        var raceInterceptor = new InsertAfterCountInterceptor(baseOptions, "RaceRowProj");
        var raceOptions = new DbContextOptionsBuilder<ZeroCountContext>()
            .UseSqlServer(connStr)
            .AddInterceptors(raceInterceptor)
            .Options;

        await using var ctx = new ZeroCountContext(raceOptions);
        var repo = new CountryRepository(ctx);
        var spec = new Specification<Country, string?>();
        spec.Query.Where(c => c.Name == "RaceRowProj").OrderBy(c => c.Name).Select(c => c.Name);

        CheckZeroResult("concurrent-insert-projection-zero", await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 }), raceInterceptor.Commands);
    }
}
finally
{
    SqlConnection.ClearAllPools();
    await using var cleanup = new ZeroCountContext(baseOptions);
    await cleanup.Database.EnsureDeletedAsync();
}

if (failed)
{
    Console.Error.WriteLine("ONE OR MORE CHECKS FAILED");
    return 1;
}

Console.WriteLine("ALL CHECKS PASSED");
return 0;

public sealed record PagingRejectionEntryPoint(string Name, Func<Task> SkipCall, Func<Task> TakeCall);
public record GroupRow(string Region, int Count);
public record RegionRecord(string Region);

public sealed class Country
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Region { get; set; } = "";
    public List<City> Cities { get; set; } = [];
}

public sealed class City
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int CountryId { get; set; }
    public Country Country { get; set; } = default!;
}

public sealed class ZeroCountContext(DbContextOptions<ZeroCountContext> options) : DbContext(options)
{
    public DbSet<Country> Countries => Set<Country>();
    public DbSet<City> Cities => Set<City>();
}

public sealed class CountryRepository(ZeroCountContext dbContext) : RepositoryBase<Country>(dbContext);

public sealed class FactoryCountryRepository(IDbContextFactory<ZeroCountContext> factory)
    : ContextFactoryRepositoryBaseOfT<Country, ZeroCountContext>(factory);

public sealed class ZeroCountContextFactory(DbContextOptions<ZeroCountContext> options) : IDbContextFactory<ZeroCountContext>
{
    public ZeroCountContext CreateDbContext() => new(options);
}

public static class SqlChecks
{
    public static bool IsOuterSelectCount(string sql)
    {
        var span = sql.AsSpan();
        while (true)
        {
            span = span.TrimStart();
            if (span.StartsWith("--", StringComparison.Ordinal))
            {
                var newline = span.IndexOf('\n');
                if (newline < 0)
                {
                    return false;
                }

                span = span[(newline + 1)..];
                continue;
            }

            if (span.StartsWith("/*", StringComparison.Ordinal))
            {
                var end = span.IndexOf("*/", StringComparison.Ordinal);
                if (end < 0)
                {
                    return false;
                }

                span = span[(end + 2)..];
                continue;
            }

            break;
        }

        if (!span.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        span = span["SELECT".Length..];
        if (span.IsEmpty || !char.IsWhiteSpace(span[0]))
        {
            return false;
        }

        span = span.TrimStart();
        if (!span.StartsWith("COUNT", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        span = span["COUNT".Length..].TrimStart();
        return span.StartsWith("(", StringComparison.Ordinal);
    }
}

public sealed class SqlCaptureInterceptor : DbCommandInterceptor
{
    public List<string> Commands { get; } = [];
    public void Clear() => Commands.Clear();

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Commands.Add(command.CommandText);
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Commands.Add(command.CommandText);
        return base.ScalarExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }
}

public sealed class InsertAfterCountInterceptor(DbContextOptions<ZeroCountContext> insertOptions, string rowName) : DbCommandInterceptor
{
    private bool _inserted;
    public List<string> Commands { get; } = [];

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        if (!_inserted && SqlChecks.IsOuterSelectCount(command.CommandText))
        {
            _inserted = true;
            await using var other = new ZeroCountContext(insertOptions);
            other.Countries.Add(new Country { Name = rowName, Region = "Race" });
            await other.SaveChangesAsync(cancellationToken);
        }

        return await base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override async ValueTask<object?> ScalarExecutedAsync(DbCommand command, CommandExecutedEventData eventData, object? result, CancellationToken cancellationToken = default)
    {
        if (!_inserted && SqlChecks.IsOuterSelectCount(command.CommandText))
        {
            _inserted = true;
            await using var other = new ZeroCountContext(insertOptions);
            other.Countries.Add(new Country { Name = rowName, Region = "Race" });
            await other.SaveChangesAsync(cancellationToken);
        }

        return await base.ScalarExecutedAsync(command, eventData, result, cancellationToken);
    }
}
