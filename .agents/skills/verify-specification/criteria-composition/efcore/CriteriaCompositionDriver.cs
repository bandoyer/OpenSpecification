// Self-checking verification driver for #15 (Query.ApplyCriteria):
// - compose-*: a specification that reuses another's Where and Search criteria with Query.ApplyCriteria, run through
//   RepositoryBase<T> on SQL Server, InMemoryRepository<T> seeded with the database's rows, Evaluate/EvaluatePaged,
//   IsSatisfiedBy and WithProjectionOf, each printed with the ids or names it returned and checked against the expected set.
// - search-*: search groups from the applied specification stay ANDed with the target's own default-group Search.
// - ignore-*: the applied specification's OrderBy/Skip/Take/Include/AsNoTracking/Distinct/PostProcessingAction stay behind.
// - failure-*: a null specification, condition: false, and isolation of the applied specification.
// Names are lower case, so SQL Server's case-insensitive collation and in-memory ordinal comparison agree.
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
    InitialCatalog = "VerifySpecificationCriteriaCompositionEFCore",
};
var commands = new CommandCounter();
var options = new DbContextOptionsBuilder<ShopContext>().UseSqlServer(builder.ConnectionString).AddInterceptors(commands).Options;

var failures = new List<string>();

await using (var setup = new ShopContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
}

try
{
    await SeedAsync();
    await VerifyAsync();
}
finally
{
    await using var teardown = new ShopContext(options);
    await teardown.Database.EnsureDeletedAsync();
}

if (failures.Count > 0)
{
    Console.Error.WriteLine($"FAILURES ({failures.Count}):");
    foreach (var f in failures) Console.Error.WriteLine($"  - {f}");
    return 1;
}

Console.WriteLine("criteria-composition: ALL PASS");
return 0;

void Check(string label, string actual, string expected)
{
    var pass = string.Equals(actual, expected, StringComparison.Ordinal);
    Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {label}: {actual}");
    if (!pass) failures.Add($"{label}: expected '{expected}', got '{actual}'");
}

static string Names(IEnumerable<Customer> customers) => Items(customers.Select(c => c.Name).Order(StringComparer.Ordinal));
static string Items(IEnumerable<string> items) => "[" + string.Join(", ", items) + "]";
static string Page(PagedResult<string> page) =>
    $"{Items(page.Items)} page {page.Pagination.Page}/{page.Pagination.TotalPages} total {page.Pagination.TotalItems}";

static async Task<string> Outcome(Func<Task> call)
{
    try
    {
        await call();
        return "no exception";
    }
    catch (Exception ex)
    {
        var param = ex is ArgumentException { ParamName: { } name } ? $" (ParamName {name})" : "";
        return $"{ex.GetType().Name}{param}";
    }
}

async Task SeedAsync()
{
    await using var db = new ShopContext(options);
    db.Customers.AddRange(
        new Customer { Name = "ann", Email = "ann@x.io", City = "oslo", Age = 30, IsActive = true, Orders = [new() { Total = 10 }] },
        new Customer { Name = "bob", Email = "bob@y.io", City = "oslo", Age = 17, IsActive = true },
        new Customer { Name = "cid", Email = "cid@x.io", City = "lima", Age = 45, IsActive = true, Orders = [new() { Total = 20 }] },
        new Customer { Name = "dee", Email = "dee@x.io", City = "oslo", Age = 50, IsActive = false },
        new Customer { Name = "eve", Email = "eve@z.io", City = "oslo", Age = 22, IsActive = true },
        new Customer { Name = "fay", Email = "fay@x.io", City = "lima", Age = 19, IsActive = true },
        new Customer { Name = "gus", Email = "gus@a.io", City = "bergen", Age = 64, IsActive = true });
    await db.SaveChangesAsync();
}

async Task VerifyAsync()
{
    await using var db = new ShopContext(options);
    var repo = new CustomerRepository(db);
    var rows = await db.Customers.AsNoTracking().Include(c => c.Orders).ToListAsync();
    var mem = new InMemoryRepository<Customer>(rows);
    var activeAdults = "[ann, cid, eve, fay, gus]";

    // Criterion 1: named composition through EF Core (one SQL command with all three predicates), in memory,
    // Evaluate and IsSatisfiedBy.
    var inOslo = new ActiveAdultsIn("oslo");
    commands.Reset();
    var efOslo = Names(await repo.ListAsync(inOslo));
    Check("compose-ef-list", efOslo, "[ann, eve]");
    Check("compose-ef-commands", commands.Count.ToString(), "1");
    var sql = commands.LastCommandText;
    Check("compose-ef-sql-where", string.Join(",", new[] { "[IsActive]", "[Age] >= 18", "[City] =" }.Select(p => sql.Contains(p) ? "has " + p : "MISSING " + p)),
        "has [IsActive],has [Age] >= 18,has [City] =");
    Check("compose-mem-list", Names(await mem.ListAsync(inOslo)), "[ann, eve]");
    Check("compose-evaluate", Names(inOslo.Evaluate(rows)), "[ann, eve]");
    Check("compose-is-satisfied-by", Names(rows.Where(inOslo.IsSatisfiedBy)), "[ann, eve]");

    // Criterion 2: projected and inline targets, and EvaluatePaged.
    var projected = new ActiveAdultNames();
    Check("compose-projected-ef", Items(await repo.ListAsync(projected)), activeAdults);
    Check("compose-projected-mem", Items(await mem.ListAsync(projected)), activeAdults);
    var inline = Specification.For<Customer>(q => q.ApplyCriteria(new ActiveAdults()));
    Check("compose-inline-ef", Names(await repo.ListAsync(inline)), activeAdults);
    Check("compose-inline-mem", Names(await mem.ListAsync(inline)), activeAdults);
    var inlineProjected = Specification.For<Customer, string>(q => q.ApplyCriteria(new ActiveAdults()).Select(c => c.Name).OrderBy(x => x));
    Check("compose-inline-projected-ef", Items(await repo.ListAsync(inlineProjected)), activeAdults);
    Check("compose-evaluate-paged", Page(projected.EvaluatePaged(rows, new PagingFilter { Page = 2, PageSize = 2 })), "[eve, fay] page 2/3 total 5");
    var withProjection = Specification.For<Customer>(q => q.ApplyCriteria(new ActiveAdults()))
        .WithProjectionOf(Specification.For<Customer, string>(q => q.Select(c => c.Name)));
    Check("compose-with-projection-of-ef", Items((await repo.ListAsync(withProjection)).Order(StringComparer.Ordinal)), activeAdults);

    // Criterion 3: the criteria of a projected inline specification, applied to an entity specification.
    var activeNames = Specification.For<Customer, string>(q => q.Where(c => c.IsActive).Select(c => c.Name));
    var fromProjected = Specification.For<Customer>(q => q.ApplyCriteria(activeNames));
    Check("compose-from-projected-ef", Names(await repo.ListAsync(fromProjected)), "[ann, bob, cid, eve, fay, gus]");
    Check("compose-from-projected-mem", Names(await mem.ListAsync(fromProjected)), "[ann, bob, cid, eve, fay, gus]");

    // Criterion 4: (Name OR Email) AND City, never (Name OR Email OR City).
    var search = new NameOrEmailLikeInCity("%x%", "%o%");
    Check("search-groups", Items(search.SearchCriterias.Select(s => $"{s.SearchTerm}@{s.SearchGroup}")), "[%o%@1, %x%@2, %x%@2]");
    Check("search-ef", Names(await repo.ListAsync(search)), "[ann, dee]");
    Check("search-mem", Names(await mem.ListAsync(search)), "[ann, dee]");
    Check("search-evaluate", Names(search.Evaluate(rows)), "[ann, dee]");

    // Criterion 5: the applied specification's other clauses stay behind.
    var ignoring = Specification.For<Customer>(q => q.ApplyCriteria(new ActiveAdultsPagedAndShaped()));
    Check("ignore-state", $"order={ignoring.OrderExpressions.Count()} skip={ignoring.Skip} take={ignoring.Take} include={ignoring.IncludeExpressions.Count()} "
        + $"noTracking={ignoring.AsNoTracking} distinct={ignoring.IsDistinct} post={ignoring.PostProcessingAction is not null}",
        "order=0 skip=-1 take=-1 include=0 noTracking=False distinct=False post=False");
    Check("ignore-ef-list", Names(await repo.ListAsync(ignoring)), activeAdults);
    Check("ignore-ef-count", (await repo.CountAsync(ignoring)).ToString(), "5");
    Check("ignore-mem-list", Names(await mem.ListAsync(ignoring)), activeAdults);

    // Criterion 6: condition: false adds nothing.
    var skipped = Specification.For<Customer>(q => q.ApplyCriteria(new ActiveAdults(), condition: false));
    Check("failure-condition-false-ef", Names(await repo.ListAsync(skipped)), "[ann, bob, cid, dee, eve, fay, gus]");

    // Criterion 7: a null specification fails while building, before any query.
    commands.Reset();
    Check("failure-null-entity", await Outcome(() => { Specification.For<Customer>(q => q.ApplyCriteria(null!)); return Task.CompletedTask; }),
        "ArgumentNullException (ParamName specification)");
    // #135's analyzer reports this deliberately failing specification at build time; the driver checks the throw.
#pragma warning disable OSPEC001
    Check("failure-null-projected", await Outcome(() => { Specification.For<Customer, string>(q => q.ApplyCriteria(null!)); return Task.CompletedTask; }),
        "ArgumentNullException (ParamName specification)");
#pragma warning restore OSPEC001
    Check("failure-null-commands", commands.Count.ToString(), "0");

    // Criterion 8: the applied specification is unchanged by later additions to the target.
    var source = new NameOrEmailLike("%x%");
    var target = Specification.For<Customer>(q => q.ApplyCriteria(source).Where(c => c.Age > 40).Search(c => c.City, "%o%", 5));
    Check("failure-isolation-state", $"target where={target.WhereExpressions.Count()} search={target.SearchCriterias.Count()}; source where={source.WhereExpressions.Count()} search={source.SearchCriterias.Count()}",
        "target where=1 search=3; source where=0 search=2");
    Check("failure-isolation-source-ef", Names(await repo.ListAsync(source)), "[ann, cid, dee, fay]");
    Check("failure-isolation-target-ef", Names(await repo.ListAsync(target)), "[dee]");
}

public sealed class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string City { get; set; } = "";
    public int Age { get; set; }
    public bool IsActive { get; set; }
    public List<Order> Orders { get; set; } = [];
}

public sealed class Order
{
    public int Id { get; set; }
    public int Total { get; set; }
    public int CustomerId { get; set; }
}

public sealed class ActiveAdults : Specification<Customer>
{
    public ActiveAdults() => Query.Where(c => c.IsActive).Where(c => c.Age >= 18);
}

public sealed class ActiveAdultsIn : Specification<Customer>
{
    public ActiveAdultsIn(string city) => Query.ApplyCriteria(new ActiveAdults()).Where(c => c.City == city);
}

public sealed class ActiveAdultNames : Specification<Customer, string>
{
    public ActiveAdultNames() => Query.ApplyCriteria(new ActiveAdults()).Select(c => c.Name).OrderBy(x => x);
}

public sealed class NameOrEmailLike : Specification<Customer>
{
    public NameOrEmailLike(string term) => Query.Search(c => c.Name, term).Search(c => c.Email, term);
}

public sealed class NameOrEmailLikeInCity : Specification<Customer>
{
    public NameOrEmailLikeInCity(string term, string city) => Query.ApplyCriteria(new NameOrEmailLike(term)).Search(c => c.City, city);
}

public sealed class ActiveAdultsPagedAndShaped : Specification<Customer>
{
    public ActiveAdultsPagedAndShaped()
    {
        Query.Where(c => c.IsActive).Where(c => c.Age >= 18).Include(c => c.Orders);
        Query.OrderByDescending(c => c.Age);
        Query.Skip(1).Take(2);
        Query.AsNoTracking();
        Query.Distinct();
        Query.PostProcessingAction(customers => customers.Reverse());
    }
}

public sealed class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
}

public sealed class CustomerRepository(ShopContext context) : RepositoryBase<Customer>(context);

public sealed class CommandCounter : DbCommandInterceptor
{
    private int _count;
    public int Count => _count;
    public string LastCommandText { get; private set; } = "";

    public void Reset() => Interlocked.Exchange(ref _count, 0);

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _count);
        LastCommandText = command.CommandText;
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Interlocked.Increment(ref _count);
        LastCommandText = command.CommandText;
        return base.ReaderExecuting(command, eventData, result);
    }
}
