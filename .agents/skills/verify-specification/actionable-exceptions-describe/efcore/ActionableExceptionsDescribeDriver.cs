// Self-checking verification driver for #136 (actionable specification exceptions and Specification<T>.Describe()):
// - describe-*: Describe() strings for entity, empty, projected (Select/SelectMany) and grouped specifications, repeat
//   calls, 0 SQL, [DebuggerDisplay] on both Specification classes, and ToString() unchanged.
// - ctor-*: each of the six exceptions' (string), (string, Exception), () and (Exception) constructors.
// - builder-*: duplicate Skip/Take/GroupBy and grouped Skip/Take thrown while building, naming the specification type.
// - eval-*: SelectorNotFound, ConcurrentSelectors, DuplicateOrderChain, the leading ThenBy ArgumentException (#131),
//   and the GroupBy/projection-ordering/bulk NotSupportedExceptions, through EF Core (0 SQL) and in memory.
// A message check prints the exception type and whether the message names the specification type and each fix hint.
using System.Data.Common;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User ID=sa;Password=P@ssword1;TrustServerCertificate=True;Encrypt=False;";
var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString)
{
    InitialCatalog = "VerifySpecificationActionableExceptionsEFCore",
};
var commands = new CommandCounter();
var options = new DbContextOptionsBuilder<ShopContext>().UseSqlServer(builder.ConnectionString).AddInterceptors(commands).Options;

var failures = new List<string>();

await using (var setup = new ShopContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
    setup.Customers.AddRange(
        new Customer { Name = "ann", City = "oslo", Orders = [new() { Total = 10 }] },
        new Customer { Name = "bob", City = "lima" });
    await setup.SaveChangesAsync();
}

try
{
    await using var db = new ShopContext(options);
    var repo = new CustomerRepository(db);
    var rows = await db.Customers.AsNoTracking().Include(c => c.Orders).ToListAsync();

    VerifyDescribe();
    VerifyConstructors();
    VerifyBuilder();
    await VerifyEvaluation(repo, rows);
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

Console.WriteLine("actionable-exceptions-describe: ALL PASS");
return 0;

void Check(string label, string actual, string expected)
{
    var pass = string.Equals(actual, expected, StringComparison.Ordinal);
    Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {label}: {actual}");
    if (!pass) failures.Add($"{label}: expected '{expected}', got '{actual}'");
}

// "<ExceptionType> names=<bool> hints=<bool>" plus the message, so the evidence keeps the text the caller reads.
static string Describe(Exception? ex, string typeName, params string[] hints)
{
    if (ex is null) return "no exception";
    var param = ex is ArgumentException { ParamName: { } name } ? $"({name})" : "";
    var names = ex.Message.Contains($"'{typeName}'", StringComparison.Ordinal);
    var missing = hints.Where(h => !ex.Message.Contains(h, StringComparison.Ordinal)).ToArray();
    Console.WriteLine($"     message: {ex.Message}");
    return $"{ex.GetType().Name}{param} names={names} hints={(missing.Length == 0 ? "all" : "missing " + string.Join("|", missing))}";
}

static Exception? Catch(Action action)
{
    try { action(); return null; }
    catch (Exception ex) { return ex; }
}

static async Task<Exception?> CatchAsync(Func<Task> action)
{
    try { await action(); return null; }
    catch (Exception ex) { return ex; }
}

string Expect(string exceptionType, string param = "") => $"{exceptionType}{param} names=True hints=all";

void VerifyDescribe()
{
    // Criterion 1: an entity specification.
    commands.Reset();
    var spec = new OrdersByCustomerSpec();
    var first = spec.Describe();
    Check("describe-entity", first,
        "OrdersByCustomerSpec: Where(2), Search(1), Include(1), ThenInclude(1), OrderBy(2), Skip(10), Take(20), AsNoTracking, TagWith(1)");
    Check("describe-entity-repeat", (spec.Describe() == first).ToString(), "True");
    Check("describe-entity-commands", commands.Count.ToString(), "0");

    // Criterion 2: empty specifications.
    Check("describe-empty", new Specification<Customer>().Describe(), "Specification<Customer>: (empty)");
    Check("describe-empty-for", Specification.For<Customer, string>(_ => { }).Describe(), "Specification<Customer, String>: (empty)");

    // Criterion 3: projections.
    Check("describe-select", new ActiveNamesSpec().Describe(),
        "ActiveNamesSpec: Where(1), Select, Distinct, ResultOrderBy(1), ResultTake(5), PostProcessingAction(result)");
    Check("describe-select-many", Specification.For<Customer, Order>(q => q.SelectMany(c => c.Orders)).Describe(),
        "Specification<Customer, Order>: SelectMany");

    // Criterion 4: a grouped specification.
    Check("describe-grouped", new CityTotalsSpec().Describe(),
        "CityTotalsSpec: GroupBy(Having(1), OrderBy(1), Select, Skip(1), Take(2)), AsNoTracking");

    // Criterion 5: the debugger display and ToString().
    var display = string.Join(" | ", new[] { typeof(Specification<>), typeof(Specification<,>) }
        .Select(t => $"{t.Name}={t.GetCustomAttribute<DebuggerDisplayAttribute>(inherit: false)?.Value ?? "none"}"));
    Check("describe-debugger-display", display, "Specification`1={Describe(),nq} | Specification`2={Describe(),nq}");
    Check("describe-tostring", spec.ToString() ?? "null", typeof(OrdersByCustomerSpec).FullName!);
}

void VerifyConstructors()
{
    // Criterion 6: the new (string) and (string, Exception) constructors, and the old ones' default messages.
    var inner = new InvalidOperationException("inner");
    var cases = new (string Name, Func<string, Exception> Message, Func<string, Exception, Exception> MessageInner, Func<Exception> Default, Func<Exception, Exception> DefaultInner, string Hint)[]
    {
        (nameof(SelectorNotFoundException), m => new SelectorNotFoundException(m), (m, i) => new SelectorNotFoundException(m, i), () => new SelectorNotFoundException(), i => new SelectorNotFoundException(i), "GroupBy(...).Select(...)"),
        (nameof(ConcurrentSelectorsException), m => new ConcurrentSelectorsException(m), (m, i) => new ConcurrentSelectorsException(m, i), () => new ConcurrentSelectorsException(), i => new ConcurrentSelectorsException(i), "GroupBy(...).Select(...)"),
        (nameof(DuplicateOrderChainException), m => new DuplicateOrderChainException(m), (m, i) => new DuplicateOrderChainException(m, i), () => new DuplicateOrderChainException(), i => new DuplicateOrderChainException(i), "ThenBy()"),
        (nameof(DuplicateSkipException), m => new DuplicateSkipException(m), (m, i) => new DuplicateSkipException(m, i), () => new DuplicateSkipException(), i => new DuplicateSkipException(i), "Skip()"),
        (nameof(DuplicateTakeException), m => new DuplicateTakeException(m), (m, i) => new DuplicateTakeException(m, i), () => new DuplicateTakeException(), i => new DuplicateTakeException(i), "Take()"),
        (nameof(DuplicateGroupByException), m => new DuplicateGroupByException(m), (m, i) => new DuplicateGroupByException(m, i), () => new DuplicateGroupByException(), i => new DuplicateGroupByException(i), "GroupBy()"),
    };

    foreach (var c in cases)
    {
        var withMessage = c.Message("custom");
        var withInner = c.MessageInner("custom", inner);
        var plain = c.Default();
        var plainInner = c.DefaultInner(inner);
        Check($"ctor-{c.Name}",
            $"message={withMessage.Message == "custom"} inner={ReferenceEquals(withInner.InnerException, inner) && withInner.Message == "custom"} "
            + $"default-hint={plain.Message.Contains(c.Hint, StringComparison.Ordinal)} default-inner={ReferenceEquals(plainInner.InnerException, inner) && plainInner.Message == plain.Message}",
            "message=True inner=True default-hint=True default-inner=True");
    }
}

void VerifyBuilder()
{
    // Criterion 7: duplicates while building name the specification type.
    Check("builder-duplicate-skip", Describe(Catch(() => new TwoSkipsSpec()), nameof(TwoSkipsSpec), "Skip()"), Expect(nameof(DuplicateSkipException)));
    Check("builder-duplicate-take", Describe(Catch(() => new TwoTakesSpec()), nameof(TwoTakesSpec), "Take()"), Expect(nameof(DuplicateTakeException)));
    Check("builder-duplicate-groupby", Describe(Catch(() => new TwoGroupBysSpec()), nameof(TwoGroupBysSpec), "GroupBy()"), Expect(nameof(DuplicateGroupByException)));
    Check("builder-duplicate-group-skip", Describe(Catch(() => new TwoGroupSkipsSpec()), nameof(TwoGroupSkipsSpec), "Skip()"), Expect(nameof(DuplicateSkipException)));
    Check("builder-duplicate-group-take", Describe(Catch(() => new TwoGroupTakesSpec()), nameof(TwoGroupTakesSpec), "Take()"), Expect(nameof(DuplicateTakeException)));
}

async Task VerifyEvaluation(CustomerRepository repo, List<Customer> rows)
{
    var mem = InMemorySpecificationEvaluator.Default;
    var selectorHints = new[] { "Select()", "SelectMany()", "GroupBy(...).Select(...)" };

    async Task Both(string label, ISpecification<Customer> efSpec, Func<Task> ef, Action inMemory, string typeName, string expected, params string[] hints)
    {
        commands.Reset();
        Check($"{label}-ef", Describe(await CatchAsync(ef), typeName, hints), expected);
        Check($"{label}-ef-commands", commands.Count.ToString(), "0");
        Check($"{label}-mem", Describe(Catch(inMemory), typeName, hints), expected);
    }

    // Criterion 8: no selector.
    var noSelector = new NoSelectorSpec();
    await Both("eval-selector-not-found", noSelector, () => repo.ListAsync(noSelector), () => mem.Evaluate(rows, noSelector).ToList(),
        nameof(NoSelectorSpec), Expect(nameof(SelectorNotFoundException)), selectorHints);
    commands.Reset();
    Check("eval-selector-not-found-paged", Describe(await CatchAsync(() => repo.PagedListAsync(noSelector, new PagingFilter { Page = 1, PageSize = 2 })), nameof(NoSelectorSpec), selectorHints),
        Expect(nameof(SelectorNotFoundException)));
    Check("eval-selector-not-found-paged-commands", commands.Count.ToString(), "0");

    // Criterion 9: concurrent selectors.
    var both = new CustomProjection { Selector = c => c.Name, SelectorMany = c => c.Orders.Select(o => o.Total.ToString()) };
    await Both("eval-concurrent-custom", both, () => repo.ListAsync(both), () => mem.Evaluate(rows, both).ToList(),
        nameof(CustomProjection), Expect(nameof(ConcurrentSelectorsException)), selectorHints);
    var groupAndSelect = new GroupAndSelectSpec();
    await Both("eval-concurrent-grouped", groupAndSelect, () => repo.ListAsync(groupAndSelect), () => mem.Evaluate(rows, groupAndSelect).ToList(),
        nameof(GroupAndSelectSpec), Expect(nameof(ConcurrentSelectorsException)), selectorHints);

    // Criterion 10: two order chains, on entities and on projected results.
    var twoChains = new CustomEntitySpec([OrderExpressionInfo<Customer>.Create(c => c.Name, OrderTypeEnum.OrderBy), OrderExpressionInfo<Customer>.Create(c => c.City, OrderTypeEnum.OrderBy)]);
    await Both("eval-duplicate-chain-entity", twoChains, () => repo.ListAsync(twoChains), () => mem.Evaluate(rows, twoChains).ToList(),
        nameof(CustomEntitySpec), Expect(nameof(DuplicateOrderChainException)), "ThenBy()", "ThenByDescending()");
    var twoResultChains = new CustomProjection
    {
        Selector = c => c.Name,
        ResultOrderExpressions = [OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.OrderBy), OrderExpressionInfo<string>.Create(n => n.Length, OrderTypeEnum.OrderByDescending)],
    };
    await Both("eval-duplicate-chain-result", twoResultChains, () => repo.ListAsync(twoResultChains), () => mem.Evaluate(rows, twoResultChains).ToList(),
        nameof(CustomProjection), Expect(nameof(DuplicateOrderChainException)), "ThenBy()", "ThenByDescending()");

    // Criterion 11: a leading ThenBy (#131).
    var leadingThenBy = new CustomEntitySpec([OrderExpressionInfo<Customer>.Create(c => c.Name, OrderTypeEnum.ThenBy)]);
    await Both("eval-leading-thenby", leadingThenBy, () => repo.ListAsync(leadingThenBy), () => mem.Evaluate(rows, leadingThenBy).ToList(),
        nameof(CustomEntitySpec), Expect(nameof(ArgumentException), "(specification)"), "OrderBy", "OrderByDescending");
    commands.Reset();
    Check("eval-leading-thenby-get-query", Describe(Catch(() => SpecificationEvaluator.Default.GetQuery(new ShopContext(options).Customers, leadingThenBy)), nameof(CustomEntitySpec), "OrderBy"),
        Expect(nameof(ArgumentException), "(specification)"));

    // Criterion 12: the shape NotSupportedExceptions name the type and keep today's fix.
    var shapes = new (string Label, Specification<Customer, string> Spec, string Hint)[]
    {
        ("eval-groupby-entity-order", new GroupByAfterOrderSpec(), "Remove entity OrderBy"),
        ("eval-groupby-entity-paging", new GroupByAfterPagingSpec(), "Remove entity Skip and Take"),
        ("eval-groupby-distinct-order", new GroupByDistinctOrderedSpec(), "Remove group OrderBy"),
        ("eval-groupby-two-orders", new GroupByTwoOrdersSpec(), "Remove either group OrderBy or post-select OrderBy"),
        ("eval-projection-distinct-order", new DistinctAfterOrderSpec(), "Remove OrderBy"),
        ("eval-projection-two-orders", new EntityAndResultOrderSpec(), "Remove either entity OrderBy or post-projection OrderBy"),
    };
    foreach (var (label, spec, hint) in shapes)
    {
        var name = spec.GetType().Name;
        await Both(label, spec, () => repo.ListAsync(spec), () => mem.Evaluate(rows, spec).ToList(), name, Expect(nameof(NotSupportedException)), hint);
    }

    commands.Reset();
    // A projection with no PostProcessingAction, so the bulk guard, not the PostProcessingAction guard, answers.
    var bulk = new NoSelectorSpec();
    Check("eval-bulk-projection", Describe(await CatchAsync(() => repo.ExecuteDeleteAsync(bulk)), nameof(NoSelectorSpec), "ISpecification<T>"), Expect(nameof(NotSupportedException)));
    Check("eval-bulk-projection-commands", commands.Count.ToString(), "0");
}

public sealed class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string City { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public List<Order> Orders { get; set; } = [];
}

public sealed class Order
{
    public int Id { get; set; }
    public int Total { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
}

public sealed class OrdersByCustomerSpec : Specification<Customer>
{
    public OrdersByCustomerSpec()
    {
        Query.Where(c => c.IsActive).Where(c => c.City != "");
        Query.Search(c => c.Name, "%a%");
        Query.Include(c => c.Orders).ThenInclude(o => o.Customer);
        Query.OrderBy(c => c.Name).ThenByDescending(c => c.Id);
        Query.Skip(10).Take(20);
        Query.AsNoTracking();
        Query.TagWith("orders");
    }
}

public sealed class ActiveNamesSpec : Specification<Customer, string>
{
    public ActiveNamesSpec()
    {
        Query.Where(c => c.IsActive);
        Query.Select(c => c.Name).Distinct().OrderBy(n => n).Take(5).PostProcessingAction(names => names);
    }
}

public sealed class CityTotalsSpec : Specification<Customer, string>
{
    public CityTotalsSpec()
    {
        Query.GroupBy(c => c.City).Having(g => g.Count() > 0).OrderBy(g => g.Key).Select(g => g.Key).Skip(1).Take(2);
        Query.AsNoTracking();
    }
}

public sealed class TwoSkipsSpec : Specification<Customer>
{
    public TwoSkipsSpec() => Query.Skip(1).Skip(2);
}

public sealed class TwoTakesSpec : Specification<Customer>
{
    public TwoTakesSpec() => Query.Take(1).Take(2);
}

public sealed class TwoGroupBysSpec : Specification<Customer, string>
{
    public TwoGroupBysSpec()
    {
        Query.GroupBy(c => c.City, g => g.Key);
        Query.GroupBy(c => c.Name, g => g.Key);
    }
}

public sealed class TwoGroupSkipsSpec : Specification<Customer, string>
{
    public TwoGroupSkipsSpec() => Query.GroupBy(c => c.City).Skip(1).Select(g => g.Key).Skip(2);
}

public sealed class TwoGroupTakesSpec : Specification<Customer, string>
{
    public TwoGroupTakesSpec() => Query.GroupBy(c => c.City).Take(1).Select(g => g.Key).Take(2);
}

public sealed class NoSelectorSpec : Specification<Customer, string>
{
    public NoSelectorSpec() => Query.Where(c => c.IsActive);
}

public sealed class GroupAndSelectSpec : Specification<Customer, string>
{
    public GroupAndSelectSpec()
    {
        Query.Select(c => c.Name);
        Query.GroupBy(c => c.City, g => g.Key);
    }
}

public sealed class GroupByAfterOrderSpec : Specification<Customer, string>
{
    public GroupByAfterOrderSpec()
    {
        Query.OrderBy(c => c.Name);
        Query.GroupBy(c => c.City, g => g.Key);
    }
}

public sealed class GroupByAfterPagingSpec : Specification<Customer, string>
{
    public GroupByAfterPagingSpec()
    {
        Query.Take(1);
        Query.GroupBy(c => c.City, g => g.Key);
    }
}

public sealed class GroupByDistinctOrderedSpec : Specification<Customer, string>
{
    public GroupByDistinctOrderedSpec() => Query.GroupBy(c => c.City).OrderBy(g => g.Key).Select(g => g.Key).Distinct();
}

public sealed class GroupByTwoOrdersSpec : Specification<Customer, string>
{
    public GroupByTwoOrdersSpec() => Query.GroupBy(c => c.City).OrderBy(g => g.Key).Select(g => g.Key).OrderBy(k => k);
}

public sealed class DistinctAfterOrderSpec : Specification<Customer, string>
{
    public DistinctAfterOrderSpec()
    {
        Query.OrderBy(c => c.Name);
        Query.Select(c => c.Name).Distinct();
    }
}

public sealed class EntityAndResultOrderSpec : Specification<Customer, string>
{
    public EntityAndResultOrderSpec()
    {
        Query.OrderBy(c => c.Name);
        Query.Select(c => c.Name).OrderBy(n => n);
    }
}

// A hand-written entity specification whose OrderExpressions are given.
public class CustomEntitySpec(IReadOnlyList<OrderExpressionInfo<Customer>> orders) : ISpecification<Customer>
{
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => orders;
    public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public Func<IEnumerable<Customer>, IEnumerable<Customer>>? PostProcessingAction => null;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public bool IsDistinct => false;
    public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    public bool IsSatisfiedBy(Customer entity) => true;
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

// A hand-written projection specification whose selectors and post-projection ordering are given.
public sealed class CustomProjection() : CustomEntitySpec([]), ISpecification<Customer, string>
{
    public Expression<Func<Customer, string>>? Selector { get; init; }
    public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany { get; init; }
    public new Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
    public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions { get; init; } = [];
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    public new IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    public new PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
    public new PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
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

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _count);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }
}
