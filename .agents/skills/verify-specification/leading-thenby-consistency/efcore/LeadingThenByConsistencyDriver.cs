// Self-checking EF Core SQL Server + In-Memory verification driver for #172:
// 1. Custom ISpecification<T, TResult> with leading ThenBy/ThenByDescending in ResultOrderExpressions
//    (single-step, multi-step with and without primary, distinct) throws exact ArgumentException
//    (ParamName == "specification", naming spec type and ResultOrderExpressions) with 0 SQL across
//    RepositoryBase<T>.ListAsync/PagedListAsync, DbSetExtensions.ToListAsync, SpecificationEvaluator.GetQuery,
//    InMemorySpecificationEvaluator.Evaluate/EvaluatePaged, and InMemoryRepository<T>.ListAsync.
// 2. Explicit ISpecification<T, TResult>.ResultOrderExpressions re-implementations on Specification<T, TResult>
//    subclasses (non-grouped single/multi and grouped) throw the same ArgumentException with 0 SQL.
// 3. ResultOrderHelper.HasOrdering does not mask ThenBy-only ResultOrderExpressions on conflicts with entity
//    OrderBy, entity Skip, or group OrderBy (NotSupportedException, 0 SQL, across ListAsync/CountAsync/AnyAsync).
// 4. OrderEvaluator single-step own-storage ThenBy/ThenByDescending throws exact ArgumentException
//    (ParamName == "specification", naming spec type and OrderExpressions) with 0 SQL.
// 5. GroupingStagePlan.Apply single-step and multi-step leading ThenBy/ThenByDescending throws exact
//    ArgumentException (ParamName == "specification", naming spec type and group ordering) with 0 SQL.
// 6. Control: valid entity, post-projection, and grouped OrderBy + ThenBy chains match on SQL Server and in memory.
using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;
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
    InitialCatalog = "VerifySpecificationLeadingThenBy",
};

var sqlInterceptor = new SqlCounterInterceptor();
var options = new DbContextOptionsBuilder<LeadingThenByDbContext>()
    .UseSqlServer(builder.ConnectionString)
    .AddInterceptors(sqlInterceptor)
    .Options;

var seed = new List<Row>
{
    new() { Code = 1, Group = "B", Name = "Beta" },
    new() { Code = 2, Group = "A", Name = "Charlie" },
    new() { Code = 3, Group = "A", Name = "Alpha" },
    new() { Code = 4, Group = "B", Name = "Alpha" },
};

var failures = new List<string>();
var filter = new PagingFilter { Page = 1, PageSize = 10 };

await using (var setup = new LeadingThenByDbContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
    setup.Rows.AddRange(seed);
    await setup.SaveChangesAsync();
}

try
{
    await VerifyCustomResultOrderAsync();
    await VerifyReimplResultOrderAsync();
    await VerifyHasOrderingConflictsAsync();
    await VerifyOrderEvaluatorSingleStepAsync();
    await VerifyGroupingStagePlanAsync();
    await VerifyValidOrderingControlAsync();
}
finally
{
    await using var teardown = new LeadingThenByDbContext(options);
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

Console.WriteLine("leading-thenby-consistency: ALL PASS");
return 0;

void Check(string label, bool condition, string detail)
{
    Console.WriteLine($"{label}: {(condition ? "ok" : "FAIL")} ({detail})");
    if (!condition)
    {
        failures.Add($"{label}: {detail}");
    }
}

static bool IsLeadingThenBy(Exception? ex, string expectedSpecName, string expectedClause, out string detail)
{
    if (ex is null)
    {
        detail = "did not throw";
        return false;
    }

    if (ex.GetType() != typeof(ArgumentException))
    {
        detail = $"threw {ex.GetType().Name}: {ex.Message}";
        return false;
    }

    var argEx = (ArgumentException)ex;
    if (argEx.ParamName != "specification")
    {
        detail = $"ParamName='{argEx.ParamName ?? "<null>"}'";
        return false;
    }

    if (!argEx.Message.Contains($"Specification '{expectedSpecName}'", StringComparison.Ordinal)
        || !argEx.Message.Contains(expectedClause, StringComparison.Ordinal)
        || !argEx.Message.Contains("leading OrderBy or OrderByDescending", StringComparison.Ordinal))
    {
        detail = $"message='{argEx.Message}'";
        return false;
    }

    detail = "ArgumentException(specification)";
    return true;
}

static Exception? CatchSync(Action action)
{
    try
    {
        action();
        return null;
    }
    catch (Exception ex)
    {
        return ex;
    }
}

static async Task<Exception?> CatchAsync(Func<Task> action)
{
    try
    {
        await action();
        return null;
    }
    catch (Exception ex)
    {
        return ex;
    }
}

async Task VerifyProjectionSpecAsync(string label, ISpecification<Row, string> spec, string expectedSpecName)
{
    await using var db = new LeadingThenByDbContext(options);
    var repo = new RowRepository(db);
    var memRepo = new InMemoryRepository<Row>(seed);

    sqlInterceptor.Reset();
    var listEx = await CatchAsync(() => repo.ListAsync(spec));
    var pagedEx = await CatchAsync(() => repo.PagedListAsync(spec, filter));
    var dbSetEx = await CatchAsync(() => db.Rows.ToListAsync(spec));
    var getQueryEx = CatchSync(() => _ = SpecificationEvaluator.Default.GetQuery(db.Rows, spec));
    var sqlCount = sqlInterceptor.Count;

    var memEvalEx = CatchSync(() => _ = InMemorySpecificationEvaluator.Default.Evaluate(seed, spec).ToList());
    var memPagedEx = CatchSync(() => _ = InMemorySpecificationEvaluator.Default.EvaluatePaged(seed, spec, filter));
    var memRepoEx = await CatchAsync(() => memRepo.ListAsync(spec));

    var ok = sqlCount == 0
        && IsLeadingThenBy(listEx, expectedSpecName, "ResultOrderExpressions", out var d1)
        && IsLeadingThenBy(pagedEx, expectedSpecName, "ResultOrderExpressions", out var d2)
        && IsLeadingThenBy(dbSetEx, expectedSpecName, "ResultOrderExpressions", out var d3)
        && IsLeadingThenBy(getQueryEx, expectedSpecName, "ResultOrderExpressions", out var d4)
        && IsLeadingThenBy(memEvalEx, expectedSpecName, "ResultOrderExpressions", out var d5)
        && IsLeadingThenBy(memPagedEx, expectedSpecName, "ResultOrderExpressions", out var d6)
        && IsLeadingThenBy(memRepoEx, expectedSpecName, "ResultOrderExpressions", out var d7);

    Check(label, ok, $"sql={sqlCount} list={listEx?.GetType().Name ?? "none"} paged={pagedEx?.GetType().Name ?? "none"} dbset={dbSetEx?.GetType().Name ?? "none"} mem={memEvalEx?.GetType().Name ?? "none"} memPaged={memPagedEx?.GetType().Name ?? "none"}");
}

async Task VerifyCustomResultOrderAsync()
{
    await VerifyProjectionSpecAsync(
        "custom-result-single-thenby",
        new CustomProjectedSpec(false, [], [OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.ThenBy)]),
        nameof(CustomProjectedSpec));

    await VerifyProjectionSpecAsync(
        "custom-result-single-thenby-desc",
        new CustomProjectedSpec(false, [], [OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.ThenByDescending)]),
        nameof(CustomProjectedSpec));

    await VerifyProjectionSpecAsync(
        "custom-result-multi-thenby-orderby",
        new CustomProjectedSpec(false, [], [
            OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.ThenBy),
            OrderExpressionInfo<string>.Create(n => n.Length, OrderTypeEnum.OrderBy),
        ]),
        nameof(CustomProjectedSpec));

    await VerifyProjectionSpecAsync(
        "custom-result-multi-thenby-only",
        new CustomProjectedSpec(false, [], [
            OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.ThenBy),
            OrderExpressionInfo<string>.Create(n => n.Length, OrderTypeEnum.ThenByDescending),
        ]),
        nameof(CustomProjectedSpec));

    await VerifyProjectionSpecAsync(
        "custom-result-distinct-single-thenby",
        new CustomProjectedSpec(true, [], [OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.ThenBy)]),
        nameof(CustomProjectedSpec));
}

async Task VerifyReimplResultOrderAsync()
{
    await VerifyProjectionSpecAsync(
        "reimpl-result-single-thenby",
        new ReimplResultOrderSpec(OrderTypeEnum.ThenBy),
        nameof(ReimplResultOrderSpec));

    await VerifyProjectionSpecAsync(
        "reimpl-result-multi-thenby-orderby",
        new ReimplResultOrderSpec(OrderTypeEnum.ThenByDescending, OrderTypeEnum.OrderBy),
        nameof(ReimplResultOrderSpec));

    await VerifyProjectionSpecAsync(
        "reimpl-grouped-result-single-thenby",
        new GroupedReimplResultOrderSpec(withGroupOrder: false, OrderTypeEnum.ThenBy),
        nameof(GroupedReimplResultOrderSpec));
}

async Task VerifyHasOrderingConflictsAsync()
{
    await using var db = new LeadingThenByDbContext(options);
    var repo = new RowRepository(db);
    var memRepo = new InMemoryRepository<Row>(seed);

    var entityOrderAndThenBy = new CustomProjectedSpec(
        false,
        [OrderExpressionInfo<Row>.Create(r => r.Code, OrderTypeEnum.OrderBy)],
        [OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.ThenBy)]);

    var entitySkipAndThenBy = new CustomProjectedSpec(
        false,
        [],
        [OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.ThenByDescending)],
        skip: 1);

    var groupOrderAndThenBy = new GroupedReimplResultOrderSpec(withGroupOrder: true, OrderTypeEnum.ThenBy);

    sqlInterceptor.Reset();
    var ex1 = await CatchAsync(() => repo.ListAsync(entityOrderAndThenBy));
    var ex2 = await CatchAsync(() => repo.CountAsync(entityOrderAndThenBy));
    var ex3 = await CatchAsync(() => repo.AnyAsync(entityOrderAndThenBy));
    var ex4 = await CatchAsync(() => repo.CountAsync(entitySkipAndThenBy));
    var ex5 = await CatchAsync(() => repo.AnyAsync(entitySkipAndThenBy));
    var ex6 = await CatchAsync(() => repo.CountAsync(groupOrderAndThenBy));
    var ex7 = await CatchAsync(() => repo.AnyAsync(groupOrderAndThenBy));
    var sqlCount = sqlInterceptor.Count;

    var m1 = await CatchAsync(() => memRepo.ListAsync(entityOrderAndThenBy));
    var m2 = await CatchAsync(() => memRepo.CountAsync(entityOrderAndThenBy));
    var m3 = await CatchAsync(() => memRepo.AnyAsync(entityOrderAndThenBy));
    var m4 = await CatchAsync(() => memRepo.CountAsync(entitySkipAndThenBy));
    var m5 = await CatchAsync(() => memRepo.CountAsync(groupOrderAndThenBy));

    var ok = sqlCount == 0
        && ex1 is NotSupportedException && ex2 is NotSupportedException && ex3 is NotSupportedException
        && ex4 is NotSupportedException && ex5 is NotSupportedException
        && ex6 is NotSupportedException && ex7 is NotSupportedException
        && m1 is NotSupportedException && m2 is NotSupportedException && m3 is NotSupportedException
        && m4 is NotSupportedException && m5 is NotSupportedException;

    Check("has-ordering-conflicts-not-masked", ok, $"sql={sqlCount} ef=[{ex1?.GetType().Name},{ex2?.GetType().Name},{ex4?.GetType().Name},{ex6?.GetType().Name}] mem=[{m1?.GetType().Name},{m2?.GetType().Name},{m4?.GetType().Name},{m5?.GetType().Name}]");
}

async Task VerifyOrderEvaluatorSingleStepAsync()
{
    var addOrder = typeof(Specification<Row>).GetMethod(
        "Add",
        BindingFlags.Instance | BindingFlags.NonPublic,
        binder: null,
        types: [typeof(OrderExpressionInfo<Row>)],
        modifiers: null);
    if (addOrder is null)
    {
        Check("order-evaluator-single-step", false, "internal Specification<Row>.Add not found");
        return;
    }

    await using var db = new LeadingThenByDbContext(options);
    var repo = new RowRepository(db);

    var specAsc = new OwnEntitySpec();
    addOrder.Invoke(specAsc, [OrderExpressionInfo<Row>.Create(r => r.Name, OrderTypeEnum.ThenBy)]);
    var specDesc = new OwnEntitySpec();
    addOrder.Invoke(specDesc, [OrderExpressionInfo<Row>.Create(r => r.Name, OrderTypeEnum.ThenByDescending)]);

    sqlInterceptor.Reset();
    var efAsc = await CatchAsync(() => repo.ListAsync(specAsc));
    var efDesc = await CatchAsync(() => repo.ListAsync(specDesc));
    var sqlCount = sqlInterceptor.Count;

    var memAsc = CatchSync(() => _ = OrderEvaluator.Instance.Evaluate(seed, specAsc).ToList());
    var memDesc = CatchSync(() => _ = OrderEvaluator.Instance.Evaluate(seed, specDesc).ToList());

    var ok = sqlCount == 0
        && IsLeadingThenBy(efAsc, nameof(OwnEntitySpec), "OrderExpressions", out _)
        && IsLeadingThenBy(efDesc, nameof(OwnEntitySpec), "OrderExpressions", out _)
        && IsLeadingThenBy(memAsc, nameof(OwnEntitySpec), "OrderExpressions", out _)
        && IsLeadingThenBy(memDesc, nameof(OwnEntitySpec), "OrderExpressions", out _);

    Check("order-evaluator-single-step", ok, $"sql={sqlCount} efAsc={efAsc?.GetType().Name ?? "none"} efDesc={efDesc?.GetType().Name ?? "none"} memAsc={memAsc?.GetType().Name ?? "none"} memDesc={memDesc?.GetType().Name ?? "none"}");
}

async Task VerifyGroupingStagePlanAsync()
{
    var planProp = typeof(Specification<Row, string>).GetProperty("GroupByPlan", BindingFlags.Instance | BindingFlags.NonPublic);
    if (planProp is null)
    {
        Check("group-stage-plan-leading-thenby", false, "internal GroupByPlan property not found");
        return;
    }

    void AddGroupStep(Specification<Row, string> spec, OrderTypeEnum orderType)
    {
        var plan = planProp.GetValue(spec)!;
        var addStep = plan.GetType().GetMethod("AddOrderStep", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        Expression<Func<IGrouping<string, Row>, string>> keySel = g => g.Key;
        addStep.MakeGenericMethod(typeof(string)).Invoke(plan, [keySel, orderType]);
    }

    await using var db = new LeadingThenByDbContext(options);
    var repo = new RowRepository(db);

    var singleAsc = new PlainGroupedSpec();
    AddGroupStep(singleAsc, OrderTypeEnum.ThenBy);

    var singleDesc = new PlainGroupedSpec();
    AddGroupStep(singleDesc, OrderTypeEnum.ThenByDescending);

    var multiWithPrimary = new PlainGroupedSpec();
    AddGroupStep(multiWithPrimary, OrderTypeEnum.ThenBy);
    AddGroupStep(multiWithPrimary, OrderTypeEnum.OrderBy);

    var multiThenOnly = new PlainGroupedSpec();
    AddGroupStep(multiThenOnly, OrderTypeEnum.ThenBy);
    AddGroupStep(multiThenOnly, OrderTypeEnum.ThenByDescending);

    sqlInterceptor.Reset();
    var ef1 = await CatchAsync(() => repo.ListAsync(singleAsc));
    var ef2 = await CatchAsync(() => repo.ListAsync(singleDesc));
    var ef3 = await CatchAsync(() => repo.ListAsync(multiWithPrimary));
    var ef4 = await CatchAsync(() => repo.ListAsync(multiThenOnly));
    var sqlCount = sqlInterceptor.Count;

    var mem1 = CatchSync(() => _ = InMemorySpecificationEvaluator.Default.Evaluate(seed, singleAsc).ToList());
    var mem2 = CatchSync(() => _ = InMemorySpecificationEvaluator.Default.Evaluate(seed, singleDesc).ToList());
    var mem3 = CatchSync(() => _ = InMemorySpecificationEvaluator.Default.Evaluate(seed, multiWithPrimary).ToList());
    var mem4 = CatchSync(() => _ = InMemorySpecificationEvaluator.Default.Evaluate(seed, multiThenOnly).ToList());

    var ok = sqlCount == 0
        && IsLeadingThenBy(ef1, nameof(PlainGroupedSpec), "group ordering", out _)
        && IsLeadingThenBy(ef2, nameof(PlainGroupedSpec), "group ordering", out _)
        && IsLeadingThenBy(ef3, nameof(PlainGroupedSpec), "group ordering", out _)
        && IsLeadingThenBy(ef4, nameof(PlainGroupedSpec), "group ordering", out _)
        && IsLeadingThenBy(mem1, nameof(PlainGroupedSpec), "group ordering", out _)
        && IsLeadingThenBy(mem2, nameof(PlainGroupedSpec), "group ordering", out _)
        && IsLeadingThenBy(mem3, nameof(PlainGroupedSpec), "group ordering", out _)
        && IsLeadingThenBy(mem4, nameof(PlainGroupedSpec), "group ordering", out _);

    Check("group-stage-plan-leading-thenby", ok, $"sql={sqlCount} single=[{ef1?.GetType().Name ?? "none"},{mem1?.GetType().Name ?? "none"}] multi=[{ef3?.GetType().Name ?? "none"},{mem3?.GetType().Name ?? "none"}]");
}

async Task VerifyValidOrderingControlAsync()
{
    await using var db = new LeadingThenByDbContext(options);
    var repo = new RowRepository(db);
    var memEval = InMemorySpecificationEvaluator.Default;

    var entitySpec = Specification.For<Row>(q => q.OrderBy(r => r.Group).ThenBy(r => r.Name));
    var entityEf = (await repo.ListAsync(entitySpec)).Select(r => r.Code).ToArray();
    var entityMem = memEval.Evaluate(seed, entitySpec).Select(r => r.Code).ToArray();

    var projSpec = Specification.For<Row, string>(q => q.Select(r => r.Name).Distinct().OrderBy(n => n.Length).ThenByDescending(n => n));
    var projEf = (await repo.ListAsync(projSpec)).ToArray();
    var projMem = memEval.Evaluate(seed, projSpec).ToArray();

    var grpSpec = Specification.For<Row, string>(q => q.GroupBy(r => r.Group).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Key));
    var grpEf = (await repo.ListAsync(grpSpec)).ToArray();
    var grpMem = memEval.Evaluate(seed, grpSpec).ToArray();

    var ok = entityEf.SequenceEqual([3, 2, 4, 1]) && entityMem.SequenceEqual([3, 2, 4, 1])
        && projEf.SequenceEqual(["Beta", "Alpha", "Charlie"]) && projMem.SequenceEqual(["Beta", "Alpha", "Charlie"])
        && grpEf.SequenceEqual(["A", "B"]) && grpMem.SequenceEqual(["A", "B"]);

    Check("valid-ordering-control", ok, $"entity={string.Join(",", entityEf)} proj={string.Join(",", projEf)} grp={string.Join(",", grpEf)}");
}

public sealed class Row
{
    public int Id { get; set; }
    public int Code { get; set; }
    public string Group { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

public sealed class LeadingThenByDbContext(DbContextOptions<LeadingThenByDbContext> options) : DbContext(options)
{
    public DbSet<Row> Rows => Set<Row>();
}

public sealed class RowRepository(LeadingThenByDbContext db) : RepositoryBase<Row>(db);

public sealed class SqlCounterInterceptor : DbCommandInterceptor
{
    private int _count;
    public int Count => Volatile.Read(ref _count);
    public void Reset() => Interlocked.Exchange(ref _count, 0);

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _count);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _count);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _count);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }
}

public sealed class OwnEntitySpec : Specification<Row>;

public sealed class PlainGroupedSpec : Specification<Row, string>
{
    public PlainGroupedSpec() => Query.GroupBy(r => r.Group).Select(g => g.Key);
}

public sealed class ReimplResultOrderSpec : Specification<Row, string>, ISpecification<Row, string>
{
    private readonly OrderTypeEnum[] _steps;

    public ReimplResultOrderSpec(params OrderTypeEnum[] steps)
    {
        _steps = steps;
        Query.Select(r => r.Name);
    }

    IEnumerable<OrderExpressionInfo<string>> ISpecification<Row, string>.ResultOrderExpressions
        => _steps.Select(s => OrderExpressionInfo<string>.Create(n => n, s));
}

public sealed class GroupedReimplResultOrderSpec : Specification<Row, string>, ISpecification<Row, string>
{
    private readonly OrderTypeEnum[] _steps;

    public GroupedReimplResultOrderSpec(bool withGroupOrder, params OrderTypeEnum[] steps)
    {
        _steps = steps;
        if (withGroupOrder)
        {
            Query.GroupBy(r => r.Group).OrderBy(g => g.Key).Select(g => g.Key);
        }
        else
        {
            Query.GroupBy(r => r.Group).Select(g => g.Key);
        }
    }

    IEnumerable<OrderExpressionInfo<string>> ISpecification<Row, string>.ResultOrderExpressions
        => _steps.Select(s => OrderExpressionInfo<string>.Create(n => n, s));
}

public sealed class CustomProjectedSpec(
    bool isDistinct,
    OrderExpressionInfo<Row>[] entityOrders,
    OrderExpressionInfo<string>[] resultOrders,
    int skip = -1) : ISpecification<Row, string>
{
    public Expression<Func<Row, string>>? Selector => r => r.Name;
    public Expression<Func<Row, IEnumerable<string>>>? SelectorMany => null;
    public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
    Func<IEnumerable<Row>, IEnumerable<Row>>? ISpecification<Row>.PostProcessingAction => null;
    public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => resultOrders;
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Row>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Row>> OrderExpressions => entityOrders;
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
    public IEnumerable<string> Evaluate(IEnumerable<Row> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    IEnumerable<Row> ISpecification<Row>.Evaluate(IEnumerable<Row> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, (ISpecification<Row>)this);
    public bool IsSatisfiedBy(Row entity) => true;
    public PagedResult<string> EvaluatePaged(IEnumerable<Row> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public PagedResult<string> EvaluatePaged(IEnumerable<Row> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
    PagedResult<Row> ISpecification<Row>.EvaluatePaged(IEnumerable<Row> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Row>)this, filter);
    PagedResult<Row> ISpecification<Row>.EvaluatePaged(IEnumerable<Row> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Row>)this, filter, settings);
}
