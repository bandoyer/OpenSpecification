// Self-checking EF Core SQL Server + In-Memory verification driver for #218:
// 1. GroupBy rejects ResultSkip/ResultTake consistently (NotSupportedException naming spec type & advising group Skip/Take, 0 SQL, 0 enumerations) across Evaluate, EvaluatePaged, ListAsync, CountAsync, AnyAsync, PagedListAsync, and ToPagedListAsync.
// 2. OrderExpressionInfo<T>.Create rejects undefined OrderTypeEnum values with ArgumentOutOfRangeException("orderType") while preserving ArgumentNullException("keySelector") precedence.
// 3. Custom ISpecification and explicit Specification<T> re-implementations returning null! for collection properties succeed cleanly across Core evaluators/validators/ApplyCriteria and EF Core SQL Server evaluators/queries.
// 4. WithProjectionOf copies explicit ISpecification<T> / ISpecification<T, TResult> re-implementations consistently (verified on SQL Server and in-memory) and handles explicit Skip => -1 cleanly.
// 5. Describe() shows concurrent Select/SelectMany on grouped specs and reports explicit ISpecification<T, TResult>.IsGrouped => true.
// 6. EnsurePageable validates missing/concurrent Selector/SelectorMany before ValidateNonGroupedProjection and PagedWithSkipOrTake (0 SQL across PagedListAsync, ToPagedListAsync, EvaluatePaged).
// 7. SearchMemoryEvaluator and SearchValidator validate LIKE patterns eagerly and cache validation on SearchExpressionInfo<T> (empty sequences, null properties, short-circuited OR/AND, custom fallback, plus repeated valid matches).
// 8. ApplyCriteria overflow reports initialMaxGroup (2147483646) and formatted generic type name (Specification<Customer>) across own-storage and fallback paths, while preserving ApplyCriteria(null!, false) eager null check and mixed cross-stage Skip+Take evaluation-time NotSupportedException.
// 9. Missing ArgumentNullException guards (SpecificationValidator ctor/null-element/IsValid, WhereValidator.IsValid, SearchValidator.IsValid, InMemorySpecificationEvaluator ctor/null-element, PagedResult<T> ctor, all 4 PostProcessingAction overloads).
// 10. Specification<T>.TryGetItem returns false (with null out-value) when Items["k"] = null! so [NotNullWhen(true)] is never violated.
using System.Collections;
using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User ID=sa;Password=P@ssword1;TrustServerCertificate=True;Encrypt=False;";
var csb = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString)
{
    InitialCatalog = "VerifySpecificationCoreGuardsHardening",
};

var sqlCounter = new SqlCounterInterceptor();
var options = new DbContextOptionsBuilder<HardeningDbContext>()
    .UseSqlServer(csb.ConnectionString)
    .AddInterceptors(sqlCounter)
    .Options;

var failures = new List<string>();

await using (var setup = new HardeningDbContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
    setup.Customers.AddRange(
        new Customer
        {
            Name = "Alice",
            City = "Oslo",
            Note = "vip",
            Orders = [new Order { Code = "ORD-1" }],
        },
        new Customer
        {
            Name = "Bob",
            City = "Bergen",
            Note = null,
            Orders = [new Order { Code = "ORD-2" }],
        },
        new Customer
        {
            Name = "Cara",
            City = "Oslo",
            Note = "std",
            Orders = [new Order { Code = "ORD-3" }],
        });
    await setup.SaveChangesAsync();
}

try
{
    await VerifyGroupByResultPagingAsync();
    VerifyOrderTypeEnumValidation();
    await VerifyNullCollectionSafetyAsync();
    await VerifyWithProjectionOfReimplementationsAsync();
    VerifyDescribeGrouped();
    await VerifyEnsurePageableSelectorOrderAsync();
    VerifyLikeEagerValidation();
    await VerifyApplyCriteriaOverflowAndGuardrailsAsync();
    VerifyCoreNullGuards();
    VerifyTryGetItemNullValue();
}
finally
{
    await using var teardown = new HardeningDbContext(options);
    await teardown.Database.EnsureDeletedAsync();
}

if (failures.Count > 0)
{
    Console.WriteLine($"core-guards-evaluator-hardening: FAIL ({failures.Count} failures)");
    foreach (var f in failures)
    {
        Console.WriteLine($"  FAIL: {f}");
    }
    return 1;
}

Console.WriteLine("core-guards-evaluator-hardening: ALL CHECKS PASSED");
return 0;

void Check(string label, bool condition, string detail = "")
{
    if (condition)
    {
        Console.WriteLine($"{label}: PASS");
    }
    else
    {
        var msg = string.IsNullOrEmpty(detail) ? label : $"{label} ({detail})";
        Console.WriteLine($"{label}: FAIL {detail}");
        failures.Add(msg);
    }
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

async Task VerifyGroupByResultPagingAsync()
{
    await using var db = new HardeningDbContext(options);
    var repo = new CustomerRepository(db);
    var filter = new PagingFilter { Page = 1, PageSize = 10 };
    var memRows = new List<Customer> { new() { Id = 1, Name = "Alice", City = "Oslo" } };
    var takeZeroSpec = new GroupedWithResultTakeZeroSpec();
    var skipZeroCustomOrderSpec = new GroupedWithResultSkipZeroCustomOrderSpec();

    var evalTake = Catch(() => takeZeroSpec.Evaluate(memRows).ToList());
    var evalSkip0 = Catch(() => skipZeroCustomOrderSpec.Evaluate(memRows).ToList());
    var singlePass = new SinglePassEnumerable<Customer>(memRows);
    var pagedTake = Catch(() => takeZeroSpec.EvaluatePaged(singlePass, filter));
    var pagedSkip0 = Catch(() => skipZeroCustomOrderSpec.EvaluatePaged(singlePass, filter));

    sqlCounter.Reset();
    var efList = await CatchAsync(() => repo.ListAsync(takeZeroSpec));
    var efCount = await CatchAsync(() => repo.CountAsync(takeZeroSpec));
    var efAny = await CatchAsync(() => repo.AnyAsync(takeZeroSpec));
    var efPaged = await CatchAsync(() => repo.PagedListAsync(takeZeroSpec, filter));
    var efPagedSkip0 = await CatchAsync(() => repo.PagedListAsync(skipZeroCustomOrderSpec, filter));
    var efDbSetPaged = await CatchAsync(() => db.Customers.ToPagedListAsync(skipZeroCustomOrderSpec, filter));
    var sqlCount = sqlCounter.Count;

    Check("groupby-result-paging-inmemory",
        evalTake is NotSupportedException && evalTake.Message.Contains(nameof(GroupedWithResultTakeZeroSpec), StringComparison.Ordinal)
        && evalSkip0 is NotSupportedException && evalSkip0.Message.Contains(nameof(GroupedWithResultSkipZeroCustomOrderSpec), StringComparison.Ordinal)
        && pagedTake is NotSupportedException
        && pagedSkip0 is NotSupportedException
        && singlePass.Enumerations == 0,
        $"evalTake={evalTake?.GetType().Name}, evalSkip0={evalSkip0?.GetType().Name}, pagedTake={pagedTake?.GetType().Name}, pagedSkip0={pagedSkip0?.GetType().Name}, enums={singlePass.Enumerations}");

    Check("groupby-result-paging-efcore-zero-sql",
        efList is NotSupportedException
        && efCount is NotSupportedException
        && efAny is NotSupportedException
        && efPaged is NotSupportedException
        && efPagedSkip0 is NotSupportedException
        && efDbSetPaged is NotSupportedException
        && sqlCount == 0,
        $"list={efList?.GetType().Name}, count={efCount?.GetType().Name}, any={efAny?.GetType().Name}, paged={efPaged?.GetType().Name}, pagedSkip0={efPagedSkip0?.GetType().Name}, dbSetPaged={efDbSetPaged?.GetType().Name}, sql={sqlCount}");
}

void VerifyOrderTypeEnumValidation()
{
    var ex0 = Catch(() => OrderExpressionInfo<Customer>.Create(c => c.Id, (OrderTypeEnum)0));
    var ex5 = Catch(() => OrderExpressionInfo<Customer>.Create(c => c.Id, (OrderTypeEnum)5));
    var exNeg = Catch(() => OrderExpressionInfo<Customer>.Create(c => c.Id, (OrderTypeEnum)(-1)));
    var exNullFirst = Catch(() => OrderExpressionInfo<Customer>.Create<int>(null!, (OrderTypeEnum)999));

    var valid = OrderExpressionInfo<Customer>.Create(c => c.Id, OrderTypeEnum.OrderBy);

    Check("order-enum-validation",
        ex0 is ArgumentOutOfRangeException { ParamName: "orderType" }
        && ex5 is ArgumentOutOfRangeException { ParamName: "orderType" }
        && exNeg is ArgumentOutOfRangeException { ParamName: "orderType" }
        && exNullFirst is ArgumentNullException { ParamName: "keySelector" }
        && valid.OrderType == OrderTypeEnum.OrderBy,
        $"0={ex0?.GetType().Name}, 5={ex5?.GetType().Name}, -1={exNeg?.GetType().Name}, null+999={exNullFirst?.GetType().Name}");
}

async Task VerifyNullCollectionSafetyAsync()
{
    await using var db = new HardeningDbContext(options);
    var repo = new CustomerRepository(db);
    var filter = new PagingFilter { Page = 1, PageSize = 10 };
    var customNull = new CustomNullCollectionsProjectedSpec();
    var reimplNull = new ReimplNullCollectionsEntitySpec();

    var efCustomList = await repo.ListAsync(customNull);
    var efCustomPaged = await repo.PagedListAsync(customNull, filter);
    var efReimplList = await repo.ListAsync(reimplNull);
    var efDbSetList = await db.Customers.WithSpecification(customNull).ToListAsync();

    var memRows = new List<Customer> { new() { Id = 1, Name = "Alice", City = "Oslo" } };
    var whereQ = Catch(() => WhereEvaluator.Instance.GetQuery(memRows.AsQueryable(), customNull).ToList());
    var whereM = Catch(() => WhereEvaluator.Instance.Evaluate(memRows, customNull).ToList());
    var orderQ = Catch(() => OrderEvaluator.Instance.GetQuery(memRows.AsQueryable(), customNull).ToList());
    var orderM = Catch(() => OrderEvaluator.Instance.Evaluate(memRows, customNull).ToList());
    var searchM = Catch(() => SearchMemoryEvaluator.Instance.Evaluate(memRows, customNull).ToList());
    var whereV = WhereValidator.Instance.IsValid(memRows[0], customNull);
    var searchV = SearchValidator.Instance.IsValid(memRows[0], customNull);
    var memEval = InMemorySpecificationEvaluator.Default.Evaluate(memRows, customNull).ToList();
    var memPaged = InMemorySpecificationEvaluator.Default.EvaluatePaged(memRows, customNull, filter);
    var applyTarget = new Specification<Customer>();
    var applyEx = Catch(() => applyTarget.Query.ApplyCriteria(customNull));

    Check("null-collection-efcore-sql",
        efCustomList.Count == 3
        && efCustomPaged.Items.Count == 3
        && efReimplList.Count == 3
        && efDbSetList.Count == 3,
        $"customList={efCustomList.Count}, customPaged={efCustomPaged.Items.Count}, reimplList={efReimplList.Count}, dbSet={efDbSetList.Count}");

    Check("null-collection-core",
        whereQ is null && whereM is null && orderQ is null && orderM is null && searchM is null
        && whereV && searchV
        && memEval.SequenceEqual(["Alice"])
        && memPaged.Items.SequenceEqual(["Alice"])
        && applyEx is null,
        $"whereQ={whereQ?.GetType().Name ?? "ok"}, orderQ={orderQ?.GetType().Name ?? "ok"}, searchM={searchM?.GetType().Name ?? "ok"}, apply={applyEx?.GetType().Name ?? "ok"}");
}

async Task VerifyWithProjectionOfReimplementationsAsync()
{
    await using var db = new HardeningDbContext(options);
    var repo = new CustomerRepository(db);

    var source = new ReimplSourceSpec();
    var projection = new ReimplProjectionSpec();
    var composed = source.WithProjectionOf(projection);

    var efResult = await repo.ListAsync(composed);
    var allCustomers = await db.Customers.AsNoTracking().ToListAsync();
    var memResult = composed.Evaluate(allCustomers).ToList();

    var clearSkip = new ReimplClearSkipSourceSpec();
    var plainProj = new Specification<Customer, string>();
    plainProj.Query.Select(c => c.Name);
    var clearSkipComposed = clearSkip.WithProjectionOf(plainProj);

    var nullColSource = new ReimplNullCollectionsEntitySpec();
    var nullColComposed = nullColSource.WithProjectionOf(plainProj);
    var nullColEf = await repo.ListAsync(nullColComposed);

    Check("withprojectionof-reimpl-efcore-and-inmemory",
        efResult.SequenceEqual(["Cara"])
        && memResult.SequenceEqual(["Cara"])
        && composed.AsNoTracking
        && composed.QueryTags.SequenceEqual(["reimpl-tag"])
        && composed.Items.TryGetValue("k", out var v) && Equals(v, 42)
        && composed.IsDistinct
        && composed.ResultSkip == 0
        && composed.ResultTake == 1
        && !clearSkipComposed.Describe().Contains("Skip(-1)", StringComparison.Ordinal)
        && clearSkipComposed.Skip == -1
        && nullColEf.Count == 3,
        $"ef=[{string.Join(",", efResult)}], mem=[{string.Join(",", memResult)}], clearDesc={clearSkipComposed.Describe()}, nullColEf={nullColEf.Count}");
}

void VerifyDescribeGrouped()
{
    var groupedWithSelect = new Specification<Customer, string>();
    groupedWithSelect.Query.Select(c => c.Name);
    groupedWithSelect.Query.GroupBy(c => c.City).Select(g => g.Key);

    var groupedWithSelectMany = new Specification<Customer, string>();
    groupedWithSelectMany.Query.SelectMany(c => c.Orders.Select(o => o.Code));
    groupedWithSelectMany.Query.GroupBy(c => c.City).Select(g => g.Key);

    var explicitIsGrouped = new ExplicitIsGroupedOnlySpec();

    var d1 = groupedWithSelect.Describe();
    var d2 = groupedWithSelectMany.Describe();
    var d3 = explicitIsGrouped.Describe();

    Check("describe-grouped",
        d1 == "Specification<Customer, String>: GroupBy(Select), Select"
        && d2 == "Specification<Customer, String>: GroupBy(Select), SelectMany"
        && d3 == "ExplicitIsGroupedOnlySpec: GroupBy",
        $"d1='{d1}' | d2='{d2}' | d3='{d3}'");
}

async Task VerifyEnsurePageableSelectorOrderAsync()
{
    await using var db = new HardeningDbContext(options);
    var repo = new CustomerRepository(db);
    var filter = new PagingFilter { Page = 1, PageSize = 10 };

    var missingSkip = new Specification<Customer, string>();
    missingSkip.Query.Skip(1);
    var missingSkipDistinct = new Specification<Customer, string>();
    missingSkipDistinct.Query.Skip(1).Distinct();
    var missingSkipZeroDistinct = new Specification<Customer, string>();
    missingSkipZeroDistinct.Query.Skip(0).Distinct();
    var concurrentTake = new Specification<Customer, string>();
    concurrentTake.Query.Select(c => c.Name);
    concurrentTake.Query.SelectMany(c => c.Orders.Select(o => o.Code));
    concurrentTake.Query.Take(1);

    sqlCounter.Reset();
    var ef1 = await CatchAsync(() => repo.PagedListAsync(missingSkip, filter));
    var ef2 = await CatchAsync(() => repo.PagedListAsync(missingSkipDistinct, filter));
    var ef3 = await CatchAsync(() => db.Customers.ToPagedListAsync(missingSkipZeroDistinct, filter));
    var ef4 = await CatchAsync(() => repo.PagedListAsync(concurrentTake, filter));
    var sqlCount = sqlCounter.Count;

    var mem1 = Catch(() => missingSkip.EvaluatePaged([], filter));
    var mem2 = Catch(() => missingSkipDistinct.EvaluatePaged([], filter));
    var mem3 = Catch(() => missingSkipZeroDistinct.EvaluatePaged([], filter));
    var mem4 = Catch(() => concurrentTake.EvaluatePaged([], filter));

    Check("ensurepageable-selector-order",
        ef1 is SelectorNotFoundException && ef2 is SelectorNotFoundException && ef3 is SelectorNotFoundException && ef4 is ConcurrentSelectorsException
        && mem1 is SelectorNotFoundException && mem2 is SelectorNotFoundException && mem3 is SelectorNotFoundException && mem4 is ConcurrentSelectorsException
        && sqlCount == 0,
        $"ef=[{ef1?.GetType().Name},{ef2?.GetType().Name},{ef3?.GetType().Name},{ef4?.GetType().Name}], mem=[{mem1?.GetType().Name},{mem2?.GetType().Name},{mem3?.GetType().Name},{mem4?.GetType().Name}], sql={sqlCount}");
}

void VerifyLikeEagerValidation()
{
    var invalidSingle = new Specification<Customer>();
    invalidSingle.Query.Search(c => c.Note, "[abc");

    var shortCircuitOr = new Specification<Customer>();
    shortCircuitOr.Query.Search(c => c.Name, "%Alice%", 1).Search(c => c.Note, "[]", 1);

    var shortCircuitAnd = new Specification<Customer>();
    shortCircuitAnd.Query.Search(c => c.Name, "%Nomatch%", 1).Search(c => c.Note, "[abc", 2);

    var customInvalid = new CustomInvalidSearchSpec();
    var aliceNullNote = new Customer { Id = 1, Name = "Alice", City = "Oslo", Note = null };

    var evalEmpty = Catch(() => invalidSingle.Evaluate([]).ToList());
    var evalNull = Catch(() => invalidSingle.Evaluate([aliceNullNote]).ToList());
    var evalOr = Catch(() => shortCircuitOr.Evaluate([aliceNullNote]).ToList());
    var evalCustEmpty = Catch(() => InMemorySpecificationEvaluator.Default.Evaluate([], customInvalid).ToList());

    var valNull = Catch(() => invalidSingle.IsSatisfiedBy(aliceNullNote));
    var valOr = Catch(() => shortCircuitOr.IsSatisfiedBy(aliceNullNote));
    var valAnd = Catch(() => shortCircuitAnd.IsSatisfiedBy(aliceNullNote));
    var valCust = Catch(() => SearchValidator.Instance.IsValid(aliceNullNote, customInvalid));

    // Repeated valid matching exercises the cached _isPatternValidated fast path.
    var validSpec = new Specification<Customer>();
    validSpec.Query.Search(c => c.Name, "[A-C]%");
    var validRows = new[]
    {
        new Customer { Id = 1, Name = "Alice", City = "Oslo" },
        new Customer { Id = 2, Name = "Zed", City = "Oslo" },
        new Customer { Id = 3, Name = "Bob", City = "Bergen" },
    };
    var run1 = validSpec.Evaluate(validRows).Select(c => c.Name).ToList();
    var run2 = validSpec.Evaluate(validRows).Select(c => c.Name).ToList();
    var valValid = validSpec.IsSatisfiedBy(validRows[0]) && !validSpec.IsSatisfiedBy(validRows[1]);

    Check("like-eager-validation",
        evalEmpty is InvalidSearchPatternException
        && evalNull is InvalidSearchPatternException
        && evalOr is InvalidSearchPatternException
        && evalCustEmpty is InvalidSearchPatternException
        && valNull is InvalidSearchPatternException
        && valOr is InvalidSearchPatternException
        && valAnd is InvalidSearchPatternException
        && valCust is InvalidSearchPatternException
        && run1.SequenceEqual(["Alice", "Bob"])
        && run2.SequenceEqual(["Alice", "Bob"])
        && valValid,
        $"eval=[{evalEmpty?.GetType().Name},{evalNull?.GetType().Name},{evalOr?.GetType().Name},{evalCustEmpty?.GetType().Name}], val=[{valNull?.GetType().Name},{valOr?.GetType().Name},{valAnd?.GetType().Name},{valCust?.GetType().Name}]");
}

async Task VerifyApplyCriteriaOverflowAndGuardrailsAsync()
{
    var twoGroups = new Specification<Customer>();
    twoGroups.Query.Search(c => c.Name, "%a%", 1).Search(c => c.City, "%b%", 2);
    var targetOwn = new Specification<Customer>();
    targetOwn.Query.Search(c => c.Name, "%x%", int.MaxValue - 1);
    var exOwn = Catch(() => targetOwn.Query.ApplyCriteria(twoGroups));

    var customTwo = new CustomTwoSearchGroupsSpec();
    var targetFallback = new Specification<Customer>();
    targetFallback.Query.Search(c => c.Name, "%x%", int.MaxValue - 1);
    var exFallback = Catch(() => targetFallback.Query.ApplyCriteria(customTwo));

    // Guardrails: ApplyCriteria(null!, false) still throws ArgumentNullException; mixed cross-stage Skip+Take still fails at evaluation with 0 SQL.
    var eagerNullFalse = Catch(() => new Specification<Customer>().Query.ApplyCriteria(null!, false));

    await using var db = new HardeningDbContext(options);
    var repo = new CustomerRepository(db);
    var mixedCrossStage = new Specification<Customer, string>();
    mixedCrossStage.Query.Skip(1).Select(c => c.Name).Take(2);
    sqlCounter.Reset();
    var mixedEf = await CatchAsync(() => repo.ListAsync(mixedCrossStage));
    var mixedSql = sqlCounter.Count;
    var mixedMem = Catch(() => mixedCrossStage.Evaluate([]).ToList());

    Check("applycriteria-overflow-and-guardrails",
        exOwn is InvalidOperationException
        && exOwn.Message.Contains("Specification<Customer>", StringComparison.Ordinal)
        && exOwn.Message.Contains("2147483646", StringComparison.Ordinal)
        && !exOwn.Message.Contains("2147483647", StringComparison.Ordinal)
        && exFallback is InvalidOperationException
        && exFallback.Message.Contains(nameof(CustomTwoSearchGroupsSpec), StringComparison.Ordinal)
        && exFallback.Message.Contains("2147483646", StringComparison.Ordinal)
        && !exFallback.Message.Contains("2147483647", StringComparison.Ordinal)
        && eagerNullFalse is ArgumentNullException { ParamName: "specification" }
        && mixedEf is NotSupportedException && mixedSql == 0
        && mixedMem is NotSupportedException,
        $"own='{exOwn?.Message}', fallback='{exFallback?.Message}', eagerNull={eagerNullFalse?.GetType().Name}, mixedEf={mixedEf?.GetType().Name}, sql={mixedSql}");
}

void VerifyCoreNullGuards()
{
    var c = new Customer { Id = 1, Name = "Alice", City = "Oslo" };
    var p = new Pagination(1, 10, 0, 1, false, false);

    var g1 = Catch(() => _ = new SpecificationValidator(null!));
    var g2 = Catch(() => _ = new SpecificationValidator([null!]));
    var g3 = Catch(() => SpecificationValidator.Default.IsValid(c, null!));
    var g4 = Catch(() => WhereValidator.Instance.IsValid(c, null!));
    var g5 = Catch(() => SearchValidator.Instance.IsValid(c, null!));
    var g6 = Catch(() => _ = new InMemorySpecificationEvaluator(null!));
    var g7 = Catch(() => _ = new InMemorySpecificationEvaluator([null!]));
    var g8 = Catch(() => _ = new PagedResult<string>(null!, p));
    var g9 = Catch(() => _ = new PagedResult<string>([], null!));
    var g10 = Catch(() => new Specification<Customer>().Query.PostProcessingAction(null!));
    var g11 = Catch(() => new Specification<Customer, string>().Query.PostProcessingAction(null!));
    var g12 = Catch(() => new Specification<Customer, string>().Query.Select(x => x.Name).PostProcessingAction(null!));
    var g13 = Catch(() => new Specification<Customer, string>().Query.GroupBy(x => x.City).Select(g => g.Key).PostProcessingAction(null!));

    Check("core-null-guards",
        g1 is ArgumentNullException { ParamName: "validators" }
        && g2 is ArgumentNullException { ParamName: "validators" }
        && g3 is ArgumentNullException { ParamName: "specification" }
        && g4 is ArgumentNullException { ParamName: "specification" }
        && g5 is ArgumentNullException { ParamName: "specification" }
        && g6 is ArgumentNullException { ParamName: "evaluators" }
        && g7 is ArgumentNullException { ParamName: "evaluators" }
        && g8 is ArgumentNullException { ParamName: "items" }
        && g9 is ArgumentNullException { ParamName: "pagination" }
        && g10 is ArgumentNullException { ParamName: "filter" }
        && g11 is ArgumentNullException { ParamName: "filter" }
        && g12 is ArgumentNullException { ParamName: "filter" }
        && g13 is ArgumentNullException { ParamName: "filter" },
        $"params=[{(g1 as ArgumentNullException)?.ParamName},{(g2 as ArgumentNullException)?.ParamName},{(g3 as ArgumentNullException)?.ParamName},{(g4 as ArgumentNullException)?.ParamName},{(g5 as ArgumentNullException)?.ParamName},{(g6 as ArgumentNullException)?.ParamName},{(g7 as ArgumentNullException)?.ParamName},{(g8 as ArgumentNullException)?.ParamName},{(g9 as ArgumentNullException)?.ParamName},{(g10 as ArgumentNullException)?.ParamName},{(g11 as ArgumentNullException)?.ParamName},{(g12 as ArgumentNullException)?.ParamName},{(g13 as ArgumentNullException)?.ParamName}]");
}

void VerifyTryGetItemNullValue()
{
    var spec = new Specification<Customer>();
    spec.Items["null-key"] = null!;
    spec.Items["real-key"] = "ok";

    var foundNull = spec.TryGetItem("null-key", out var nullOut);
    var foundReal = spec.TryGetItem("real-key", out var realOut);

    Check("trygetitem-null-value",
        !foundNull && nullOut is null && foundReal && Equals(realOut, "ok"),
        $"foundNull={foundNull}, nullOut={nullOut ?? "<null>"}, foundReal={foundReal}, realOut={realOut}");
}

public sealed class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string City { get; set; } = "";
    public string? Note { get; set; }
    public List<Order> Orders { get; set; } = [];
}

public sealed class Order
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public int CustomerId { get; set; }
}

public sealed class HardeningDbContext(DbContextOptions<HardeningDbContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
}

public sealed class CustomerRepository(HardeningDbContext db) : RepositoryBase<Customer>(db);

public sealed class SqlCounterInterceptor : DbCommandInterceptor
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

public sealed class SinglePassEnumerable<T>(IEnumerable<T> inner) : IEnumerable<T>
{
    public int Enumerations { get; private set; }
    public IEnumerator<T> GetEnumerator()
    {
        Enumerations++;
        return inner.GetEnumerator();
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class GroupedWithResultTakeZeroSpec : Specification<Customer, string>, ISpecification<Customer, string>
{
    public GroupedWithResultTakeZeroSpec() => Query.GroupBy(c => c.City).Select(g => g.Key);
    int ISpecification<Customer, string>.ResultTake => 0;
}

public sealed class GroupedWithResultSkipZeroCustomOrderSpec : Specification<Customer, string>, ISpecification<Customer, string>
{
    public GroupedWithResultSkipZeroCustomOrderSpec() => Query.GroupBy(c => c.City).Select(g => g.Key);
    int ISpecification<Customer, string>.ResultSkip => 0;
    IEnumerable<OrderExpressionInfo<string>> ISpecification<Customer, string>.ResultOrderExpressions => [];
}

public sealed class CustomNullCollectionsProjectedSpec : ISpecification<Customer, string>
{
    public Expression<Func<Customer, string>>? Selector => c => c.Name;
    public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
    public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
    Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
    public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => null!;
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    public Dictionary<string, object> Items => null!;
    public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => null!;
    public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => null!;
    public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => null!;
    public IEnumerable<string> IncludeStrings => null!;
    public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => null!;
    public int Take => -1;
    public int Skip => -1;
    public IEnumerable<string> QueryTags => null!;
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<string> IgnoredQueryFilters => null!;
    public bool IsDistinct => false;
    public IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => [];
    IEnumerable<Customer> ISpecification<Customer>.Evaluate(IEnumerable<Customer> entities) => entities;
    public bool IsSatisfiedBy(Customer entity) => true;
    public PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

public sealed class ReimplNullCollectionsEntitySpec : Specification<Customer>, ISpecification<Customer>
{
    IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions => null!;
    IEnumerable<SearchExpressionInfo<Customer>> ISpecification<Customer>.SearchCriterias => null!;
    IEnumerable<OrderExpressionInfo<Customer>> ISpecification<Customer>.OrderExpressions => null!;
    IEnumerable<IncludeExpressionInfo<Customer>> ISpecification<Customer>.IncludeExpressions => null!;
    IEnumerable<string> ISpecification<Customer>.IncludeStrings => null!;
    IEnumerable<string> ISpecification<Customer>.QueryTags => null!;
    IEnumerable<string> ISpecification<Customer>.IgnoredQueryFilters => null!;
    Dictionary<string, object> ISpecification<Customer>.Items => null!;
}

public sealed class ReimplSourceSpec : Specification<Customer>, ISpecification<Customer>
{
    private readonly Dictionary<string, object> _items = new() { ["k"] = 42 };
    IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions => [new(c => c.City == "Oslo")];
    IEnumerable<SearchExpressionInfo<Customer>> ISpecification<Customer>.SearchCriterias => [new(c => c.Name, "%a%")];
    IEnumerable<string> ISpecification<Customer>.QueryTags => ["reimpl-tag"];
    bool ISpecification<Customer>.AsNoTracking => true;
    Dictionary<string, object> ISpecification<Customer>.Items => _items;
}

public sealed class ReimplClearSkipSourceSpec : Specification<Customer>, ISpecification<Customer>
{
    public ReimplClearSkipSourceSpec() => Query.Skip(5);
    int ISpecification<Customer>.Skip => -1;
}

public sealed class ReimplProjectionSpec : Specification<Customer, string>, ISpecification<Customer, string>
{
    Expression<Func<Customer, string>>? ISpecification<Customer, string>.Selector => c => c.Name;
    bool ISpecification<Customer>.IsDistinct => true;
    IEnumerable<OrderExpressionInfo<string>> ISpecification<Customer, string>.ResultOrderExpressions => [OrderExpressionInfo<string>.Create(s => s, OrderTypeEnum.OrderByDescending)];
    int ISpecification<Customer, string>.ResultSkip => 0;
    int ISpecification<Customer, string>.ResultTake => 1;
}

#pragma warning disable OSPEC001 // Intentionally omits Select/GroupBy to verify Describe() on explicit IsGrouped => true
public sealed class ExplicitIsGroupedOnlySpec : Specification<Customer, string>, ISpecification<Customer, string>
{
    bool ISpecification<Customer, string>.IsGrouped => true;
}
#pragma warning restore OSPEC001

public sealed class CustomInvalidSearchSpec : ISpecification<Customer>
{
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias =>
    [
        new(c => c.Name, "%Nomatch%", 1),
        new(c => c.Note, "[abc", 2),
    ];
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
    public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => entities;
    public bool IsSatisfiedBy(Customer entity) => true;
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

public sealed class CustomTwoSearchGroupsSpec : ISpecification<Customer>
{
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias =>
    [
        new(c => c.Name, "%a%", 1),
        new(c => c.City, "%b%", 2),
    ];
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
    public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => entities;
    public bool IsSatisfiedBy(Customer entity) => true;
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}
