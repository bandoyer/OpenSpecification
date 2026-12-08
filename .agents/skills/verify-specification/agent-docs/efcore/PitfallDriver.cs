// Self-checking verification driver for #137's consumer skill (skills/openspecification/SKILL.md, "Pitfalls"):
// each pitfall-* line runs one "don't" from the skill's list as written, through RepositoryBase<T> on SQL Server, and
// prints the exception it throws and the SQL commands (reads, writes and scalars) it sent before throwing. The skill names the exception, and the
// OSPEC warning a package consumer's build shows for the same line; `verify build` on a --package consumer shows those
// warnings here, one per pitfall-* specification.
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User ID=sa;Password=P@ssword1;TrustServerCertificate=True;Encrypt=False;";
var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString)
{
    InitialCatalog = "VerifySpecificationAgentDocsEFCore",
};
var commands = new CommandCounter();
var options = new DbContextOptionsBuilder<ShopContext>().UseSqlServer(builder.ConnectionString).AddInterceptors(commands).Options;
var failures = new List<string>();

await using (var setup = new ShopContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
    setup.Customers.AddRange(
        new Customer { Name = "ann", City = "oslo", IsActive = true },
        new Customer { Name = "bob", City = "rome", IsActive = true },
        new Customer { Name = "cid", City = "oslo", IsActive = false });
    await setup.SaveChangesAsync();
}

try
{
    await using var db = new ShopContext(options);
    var repository = new Repository<Customer>(db);
    var filter = new PagingFilter { Page = 1, PageSize = 2 };

    // The counter works: a plain query sends one command.
    commands.Reset();
    var all = await repository.ListAsync(new ActiveCustomers());
    Check("control-list", $"{all.Count} rows, {commands.Count} sql", "2 rows, 1 sql");

    await Pitfall("pitfall-postprocessing-first", () => repository.FirstOrDefaultAsync(new ActiveSortedInMemory()), "NotSupportedException");
    await Pitfall("pitfall-paged-skip-take", () => repository.PagedListAsync(new FirstTenCustomers(), filter), "ArgumentException");
    await Pitfall("pitfall-entity-orderby-distinct", () => repository.ListAsync(new CityNamesOrderedByCustomer()), "NotSupportedException");
    await Pitfall("pitfall-no-selector", () => repository.ListAsync(new CustomerNamesWithoutSelect()), "SelectorNotFoundException");
    await Pitfall("pitfall-second-orderby", () => repository.ListAsync(new ByNameThenCity()), "DuplicateOrderChainException");
    await Pitfall("pitfall-select-and-selectmany", () => repository.ListAsync(new NamesAndOrderTotals()), "ConcurrentSelectorsException");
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

Console.WriteLine("agent-docs pitfalls: ALL PASS");
return 0;

async Task Pitfall(string label, Func<Task> call, string expected)
{
    commands.Reset();
    string outcome;
    try
    {
        await call();
        outcome = "no exception";
    }
    catch (Exception ex)
    {
        outcome = ex.GetType().Name;
    }
    Check(label, $"{outcome}, {commands.Count} sql", $"{expected}, 0 sql");
}

void Check(string label, string actual, string expected)
{
    var pass = string.Equals(actual, expected, StringComparison.Ordinal);
    Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {label}: {actual}");
    if (!pass) failures.Add($"{label}: expected '{expected}', got '{actual}'");
}

public sealed class Repository<T>(ShopContext db) : RepositoryBase<T>(db) where T : class;

public sealed class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string City { get; set; } = "";
    public bool IsActive { get; set; }
    public List<Order> Orders { get; set; } = [];
}

public sealed class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public decimal Total { get; set; }
}

public sealed class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
}

public sealed class ActiveCustomers : Specification<Customer>
{
    public ActiveCustomers() => Query.Where(c => c.IsActive);
}

// OSPEC004
public sealed class ActiveSortedInMemory : Specification<Customer>
{
    public ActiveSortedInMemory()
    {
        Query.Where(c => c.IsActive);
        Query.PostProcessingAction(customers => customers.OrderBy(c => c.Name));
    }
}

// OSPEC003, at the PagedListAsync call
public sealed class FirstTenCustomers : Specification<Customer>
{
    public FirstTenCustomers() => Query.OrderBy(c => c.Name).Take(10);
}

// OSPEC002
public sealed class CityNamesOrderedByCustomer : Specification<Customer, string>
{
    public CityNamesOrderedByCustomer()
    {
        Query.OrderBy(c => c.Name);
        Query.Select(c => c.City).Distinct();
    }
}

// OSPEC001
public sealed class CustomerNamesWithoutSelect : Specification<Customer, string>
{
    public CustomerNamesWithoutSelect() => Query.Where(c => c.IsActive);
}

// OSPEC005
public sealed class ByNameThenCity : Specification<Customer>
{
    public ByNameThenCity()
    {
        Query.OrderBy(c => c.Name);
        Query.OrderBy(c => c.City);
    }
}

// OSPEC006
public sealed class NamesAndOrderTotals : Specification<Customer, string>
{
    public NamesAndOrderTotals()
    {
        Query.Select(c => c.Name);
        Query.SelectMany(c => c.Orders.Select(o => o.Total.ToString()));
    }
}

public sealed class CommandCounter : DbCommandInterceptor
{
    private int _count;
    public int Count => _count;

    public void Reset() => Interlocked.Exchange(ref _count, 0);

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

    // Writes and scalars count too, so a pitfall that changed rows before throwing can't print "0 sql".
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _count);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Interlocked.Increment(ref _count);
        return base.NonQueryExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _count);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Interlocked.Increment(ref _count);
        return base.ScalarExecuting(command, eventData, result);
    }
}
