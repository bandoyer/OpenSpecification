// Self-checking EF Core SQL Server + In-Memory verification driver for #172 (public APIs only — zero reflection):
// 1. Custom ISpecification<T, TResult> with leading ThenBy/ThenByDescending in ResultOrderExpressions
//    (single-step, multi-step with and without primary, distinct) throws exact ArgumentException
//    (ParamName == "specification", naming spec type and ResultOrderExpressions) with 0 SQL across
//    RepositoryBase<T>.ListAsync/PagedListAsync, DbSetExtensions.ToListAsync, SpecificationEvaluator.GetQuery,
//    InMemorySpecificationEvaluator.Evaluate/EvaluatePaged, and InMemoryRepository<T>.ListAsync.
// 2. Explicit ISpecification<T, TResult>.ResultOrderExpressions re-implementations on Specification<T, TResult>
//    subclasses (non-grouped single/multi and grouped) throw the same ArgumentException with 0 SQL.
// 3. ResultOrderHelper.HasOrdering does not mask ThenBy-only ResultOrderExpressions on conflicts with entity
//    OrderBy, entity Skip, entity Take, or group OrderBy (NotSupportedException, 0 SQL, across ListAsync/CountAsync/AnyAsync/GetQuery/Evaluate).
// 4. OrderEvaluator single-step own-storage (via public IOrderedSpecificationBuilder<T>) and explicit re-implementation
//    ThenBy/ThenByDescending throws exact ArgumentException (ParamName == "specification", naming spec type and OrderExpressions) with 0 SQL.
// 5. GroupingStagePlan.Apply single-step and multi-step leading ThenBy/ThenByDescending (via public IOrderedGroupedSpecificationBuilder)
//    throws exact ArgumentException (ParamName == "specification", naming spec type and group ordering) with 0 SQL.
// 6. GroupingStagePlan.HasOrdering does not mask ThenBy/ThenByDescending-only group steps on conflicts with Distinct() or post-select OrderBy
//    (NotSupportedException, 0 SQL, across ListAsync/CountAsync/AnyAsync/GetQuery/Evaluate).
// 7. Expanded projection matrix across ThenBy/ThenByDescending × single/with-primary/then-only × distinct × custom/reimpl/grouped.
// 8. Valid ordering matrix and control across entity, post-projection, and grouped OrderBy/OrderByDescending + ThenBy/ThenByDescending
//    matching identically on SQL Server and in memory.
using System.Data.Common;
using System.Linq.Expressions;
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
    await VerifyGroupOrderingMaskAsync();
    await VerifyExpandedProjectionMatrixAsync();
    await VerifyValidOrderingMatrixAsync();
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
        && IsLeadingThenBy(listEx, expectedSpecName, "ResultOrderExpressions", out _)
        && IsLeadingThenBy(pagedEx, expectedSpecName, "ResultOrderExpressions", out _)
        && IsLeadingThenBy(dbSetEx, expectedSpecName, "ResultOrderExpressions", out _)
        && IsLeadingThenBy(getQueryEx, expectedSpecName, "ResultOrderExpressions", out _)
        && IsLeadingThenBy(memEvalEx, expectedSpecName, "ResultOrderExpressions", out _)
        && IsLeadingThenBy(memPagedEx, expectedSpecName, "ResultOrderExpressions", out _)
        && IsLeadingThenBy(memRepoEx, expectedSpecName, "ResultOrderExpressions", out _);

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
    var steps = new[] { OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.ThenBy) };
    var specs = new (string Label, ISpecification<Row, string> Spec)[]
    {
        ("entity-order", new CustomProjectedSpec(false, [OrderExpressionInfo<Row>.Create(r => r.Code, OrderTypeEnum.OrderBy)], steps)),
        ("entity-skip", new CustomProjectedSpec(false, [], steps, skip: 1)),
        ("entity-take", new CustomProjectedSpec(false, [], steps, take: 1)),
        ("group-order", new GroupedReimplResultOrderSpec(withGroupOrder: true, OrderTypeEnum.ThenBy)),
    };

    foreach (var (label, spec) in specs)
    {
        sqlInterceptor.Reset();
        var errors = new[]
        {
            await CatchAsync(() => repo.ListAsync(spec)),
            await CatchAsync(() => repo.CountAsync(spec)),
            await CatchAsync(() => repo.AnyAsync(spec)),
            CatchSync(() => _ = SpecificationEvaluator.Default.GetQuery(db.Rows, spec)),
            await CatchAsync(() => memRepo.ListAsync(spec)),
            await CatchAsync(() => memRepo.CountAsync(spec)),
            await CatchAsync(() => memRepo.AnyAsync(spec)),
            CatchSync(() => _ = InMemorySpecificationEvaluator.Default.Evaluate(seed, spec).ToList()),
        };

        Check(
            $"public-conflict-{label}",
            sqlInterceptor.Count == 0 && errors.All(ex => ex is NotSupportedException),
            $"sql={sqlInterceptor.Count} errors={string.Join(",", errors.Select(e => e?.GetType().Name ?? "none"))}");
    }
}

async Task VerifyOrderEvaluatorSingleStepAsync()
{
    await using var db = new LeadingThenByDbContext(options);
    var repo = new RowRepository(db);

    foreach (var step in new[] { OrderTypeEnum.ThenBy, OrderTypeEnum.ThenByDescending })
    foreach (var own in new[] { false, true })
    {
        ISpecification<Row> spec;
        var specName = own ? nameof(OwnEntitySpec) : nameof(ReimplEntitySpec);
        if (own)
        {
            var built = new OwnEntitySpec();
            var ordered = new PublicEntityBuilder(built);
            if (step == OrderTypeEnum.ThenBy) ordered.ThenBy(r => r.Name);
            else ordered.ThenByDescending(r => r.Name);
            spec = built;
        }
        else
        {
            spec = new ReimplEntitySpec(step);
        }

        sqlInterceptor.Reset();
        var ef = await CatchAsync(() => repo.ListAsync(spec));
        var query = CatchSync(() => _ = OrderEvaluator.Instance.GetQuery(db.Rows, spec));
        var mem = CatchSync(() => _ = OrderEvaluator.Instance.Evaluate(seed, spec).ToList());

        var ok = sqlInterceptor.Count == 0
            && IsLeadingThenBy(ef, specName, "OrderExpressions", out _)
            && IsLeadingThenBy(query, specName, "OrderExpressions", out _)
            && IsLeadingThenBy(mem, specName, "OrderExpressions", out _);

        Check($"public-entity-{specName}-{step}", ok, $"sql={sqlInterceptor.Count} ef={ef?.GetType().Name} query={query?.GetType().Name} mem={mem?.GetType().Name}");
    }
}

async Task VerifyGroupingStagePlanAsync()
{
    await using var db = new LeadingThenByDbContext(options);
    var repo = new RowRepository(db);

    foreach (var first in new[] { OrderTypeEnum.ThenBy, OrderTypeEnum.ThenByDescending })
    foreach (var tail in new[] { "single", "with-primary", "then-only" })
    {
        var spec = new PlainGroupedSpec();
        IOrderedGroupedSpecificationBuilder<Row, string, string> groupBuilder = new PublicGroupBuilder(spec);
        groupBuilder = first == OrderTypeEnum.ThenBy
            ? groupBuilder.ThenBy(g => g.Key)
            : groupBuilder.ThenByDescending(g => g.Key);

        if (tail == "with-primary") groupBuilder.OrderBy(g => g.Key);
        if (tail == "then-only") groupBuilder.ThenByDescending(g => g.Count());

        sqlInterceptor.Reset();
        var ef = await CatchAsync(() => repo.ListAsync(spec));
        var query = CatchSync(() => _ = SpecificationEvaluator.Default.GetQuery(db.Rows, spec));
        var mem = CatchSync(() => _ = InMemorySpecificationEvaluator.Default.Evaluate(seed, spec).ToList());
        var paged = CatchSync(() => _ = InMemorySpecificationEvaluator.Default.EvaluatePaged(seed, spec, filter));

        Check(
            $"public-group-{first}-{tail}",
            sqlInterceptor.Count == 0
                && new[] { ef, query, mem, paged }.All(ex => IsLeadingThenBy(ex, nameof(PlainGroupedSpec), "group ordering", out _)),
            $"sql={sqlInterceptor.Count} ef={ef?.GetType().Name} query={query?.GetType().Name} mem={mem?.GetType().Name} memPaged={paged?.GetType().Name}");
    }
}

async Task VerifyGroupOrderingMaskAsync()
{
    await using var db = new LeadingThenByDbContext(options);
    var repo = new RowRepository(db);
    var memRepo = new InMemoryRepository<Row>(seed);

    foreach (var desc in new[] { false, true })
    foreach (var conflict in new[] { "distinct", "result-order" })
    {
        var spec = new PlainGroupedSpec();
        var groupBuilder = new PublicGroupBuilder(spec);
        if (desc) groupBuilder.ThenByDescending(g => g.Key);
        else groupBuilder.ThenBy(g => g.Key);

        var resultBuilder = new PublicGroupResultBuilder(spec);
        if (conflict == "distinct") resultBuilder.Distinct();
        else resultBuilder.OrderBy(n => n);

        sqlInterceptor.Reset();
        var errors = new[]
        {
            await CatchAsync(() => repo.ListAsync(spec)),
            await CatchAsync(() => repo.CountAsync(spec)),
            await CatchAsync(() => repo.AnyAsync(spec)),
            CatchSync(() => _ = SpecificationEvaluator.Default.GetQuery(db.Rows, spec)),
            await CatchAsync(() => memRepo.ListAsync(spec)),
            await CatchAsync(() => memRepo.CountAsync(spec)),
            await CatchAsync(() => memRepo.AnyAsync(spec)),
            CatchSync(() => _ = InMemorySpecificationEvaluator.Default.Evaluate(seed, spec).ToList()),
        };

        Check(
            $"group-hasordering-desc={desc}-{conflict}",
            sqlInterceptor.Count == 0 && errors.All(ex => ex is NotSupportedException),
            $"sql={sqlInterceptor.Count} errors={string.Join(",", errors.Select(e => e?.GetType().Name ?? "none"))}");
    }
}

async Task VerifyExpandedProjectionMatrixAsync()
{
    foreach (var first in new[] { OrderTypeEnum.ThenBy, OrderTypeEnum.ThenByDescending })
    foreach (var tail in new[] { "single", "with-primary", "then-only" })
    {
        var steps = tail switch
        {
            "single" => new[] { first },
            "with-primary" => new[] { first, OrderTypeEnum.OrderByDescending },
            _ => new[] { first, OrderTypeEnum.ThenByDescending },
        };

        foreach (var distinct in new[] { false, true })
        {
            var custom = new CustomProjectedSpec(distinct, [], steps.Select(t => OrderExpressionInfo<string>.Create(n => n, t)).ToArray());
            await VerifyProjectionSpecAsync($"matrix-custom-{first}-{tail}-distinct={distinct}", custom, nameof(CustomProjectedSpec));

            var reimpl = new ReimplResultOrderSpec(steps);
            if (distinct) reimpl.Query.Select(r => r.Name).Distinct();
            await VerifyProjectionSpecAsync($"matrix-reimpl-{first}-{tail}-distinct={distinct}", reimpl, nameof(ReimplResultOrderSpec));

            var grouped = new GroupedReimplResultOrderSpec(withGroupOrder: false, steps);
            if (distinct) new PublicGroupResultBuilder(grouped).Distinct();
            await VerifyProjectionSpecAsync($"matrix-grouped-{first}-{tail}-distinct={distinct}", grouped, nameof(GroupedReimplResultOrderSpec));
        }
    }
}

async Task VerifyValidOrderingMatrixAsync()
{
    await using var db = new LeadingThenByDbContext(options);
    var repo = new RowRepository(db);

    foreach (var primaryDesc in new[] { false, true })
    foreach (var secondaryDesc in new[] { false, true })
    {
        var entity = new Specification<Row>();
        var entityOrdered = primaryDesc ? entity.Query.OrderByDescending(r => r.Group) : entity.Query.OrderBy(r => r.Group);
        if (secondaryDesc) entityOrdered.ThenByDescending(r => r.Name); else entityOrdered.ThenBy(r => r.Name);
        var expectedEntity = primaryDesc ? seed.OrderByDescending(r => r.Group) : seed.OrderBy(r => r.Group);
        var expectedCodes = (secondaryDesc ? expectedEntity.ThenByDescending(r => r.Name) : expectedEntity.ThenBy(r => r.Name)).Select(r => r.Code).ToArray();
        var entityEf = (await repo.ListAsync(entity)).Select(r => r.Code).ToArray();
        var entityMem = InMemorySpecificationEvaluator.Default.Evaluate(seed, entity).Select(r => r.Code).ToArray();

        var projected = new Specification<Row, string>();
        var projDistinct = projected.Query.Select(r => r.Name).Distinct();
        var projOrdered = primaryDesc ? projDistinct.OrderByDescending(n => n.Length) : projDistinct.OrderBy(n => n.Length);
        if (secondaryDesc) projOrdered.ThenByDescending(n => n); else projOrdered.ThenBy(n => n);
        var expectedProj0 = primaryDesc ? seed.Select(r => r.Name).Distinct().OrderByDescending(n => n.Length) : seed.Select(r => r.Name).Distinct().OrderBy(n => n.Length);
        var expectedProj = (secondaryDesc ? expectedProj0.ThenByDescending(n => n) : expectedProj0.ThenBy(n => n)).ToArray();
        var projEf = (await repo.ListAsync(projected)).ToArray();
        var projMem = InMemorySpecificationEvaluator.Default.Evaluate(seed, projected).ToArray();

        var grouped = new Specification<Row, string>();
        var groupedStage = grouped.Query.GroupBy(r => r.Group);
        var groupOrdered = primaryDesc ? groupedStage.OrderByDescending(x => x.Count()) : groupedStage.OrderBy(x => x.Count());
        var groupContinued = secondaryDesc ? groupOrdered.ThenByDescending(x => x.Key) : groupOrdered.ThenBy(x => x.Key);
        groupContinued.Select(x => x.Key);
        var expectedGroups0 = primaryDesc ? seed.GroupBy(r => r.Group).OrderByDescending(x => x.Count()) : seed.GroupBy(r => r.Group).OrderBy(x => x.Count());
        var expectedGroups = (secondaryDesc ? expectedGroups0.ThenByDescending(x => x.Key) : expectedGroups0.ThenBy(x => x.Key)).Select(x => x.Key).ToArray();
        var groupEf = (await repo.ListAsync(grouped)).ToArray();
        var groupMem = InMemorySpecificationEvaluator.Default.Evaluate(seed, grouped).ToArray();

        Check(
            $"valid-matrix-primaryDesc={primaryDesc}-secondaryDesc={secondaryDesc}",
            entityEf.SequenceEqual(expectedCodes) && entityMem.SequenceEqual(expectedCodes)
                && projEf.SequenceEqual(expectedProj) && projMem.SequenceEqual(expectedProj)
                && groupEf.SequenceEqual(expectedGroups) && groupMem.SequenceEqual(expectedGroups),
            $"entity={string.Join(",", entityEf)} proj={string.Join(",", projEf)} group={string.Join(",", groupEf)}");
    }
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
    int skip = -1,
    int take = -1) : ISpecification<Row, string>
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
    public int Take => take;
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

public sealed class ReimplEntitySpec(OrderTypeEnum step) : Specification<Row>, ISpecification<Row>
{
    IEnumerable<OrderExpressionInfo<Row>> ISpecification<Row>.OrderExpressions => [OrderExpressionInfo<Row>.Create(r => r.Name, step)];
}

public sealed class PublicEntityBuilder(Specification<Row> specification) : IOrderedSpecificationBuilder<Row>
{
    public Specification<Row> Specification => specification;
}

public sealed class PublicGroupBuilder(Specification<Row, string> specification) : IOrderedGroupedSpecificationBuilder<Row, string, string>
{
    public Specification<Row, string> Specification => specification;
}

public sealed class PublicGroupResultBuilder(Specification<Row, string> specification) : IGroupedResultSpecificationBuilder<Row, string>
{
    public Specification<Row, string> Specification => specification;
}
