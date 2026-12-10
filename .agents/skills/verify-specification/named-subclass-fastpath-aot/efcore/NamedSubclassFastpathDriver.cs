// Self-checking EF Core SQL Server + In-Memory verification driver for #216:
// 1. Named Specification<T> and Specification<T, TResult> subclasses: exact SQL, hydration, Describe(),
//    HasItems == false, IgnoreQueryFiltersEvaluator, and zero T[1] OneOrMany<T>.GetValues allocations
//    across all 8 collection properties on first evaluation and Describe().
// 2. Lazy per-property sentinel probing: unrequested getters (OrderExpressions, IncludeExpressions,
//    IncludeStrings) are never invoked during CriteriaOnly (CountAsync / AnyAsync).
// 3. Explicit and implicit (: ISpecification<T> + new) re-implementations: partial re-impls, conditional
//    base.* delegation, [] clear-to-empty, null! collections, throwing first-probe recovery (ThreadStatic
//    restoration + Unknown bitmask preservation), single-pass ordering ownership, Query.ApplyCriteria,
//    HasOwnOrdering paging checks, invalid whitespace IgnoredQueryFilters validation, and Items re-impls.
// 4. Hybrid, cross-entity, and double-projection PostProcessingGuard, BulkSpecificationGuard (0 SQL /
//    0 deletions), DistinctEvaluator, and Describe() fidelity.
// 5. Concurrent multi-threaded first-use probing on fresh derived types across distinct properties.
using System.Collections;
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
    InitialCatalog = "VerifySpecificationNamedSubclassFastpath",
};

var sqlInterceptor = new SqlCaptureInterceptor();
var options = new DbContextOptionsBuilder<FastpathDbContext>()
    .UseSqlServer(builder.ConnectionString)
    .AddInterceptors(sqlInterceptor)
    .Options;

var failures = new List<string>();

await using (var setup = new FastpathDbContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
}

try
{
    await SeedAsync();
    await VerifyNamedSubclassParityAndZeroAllocAsync();
    await VerifyLazyProbingAsync();
    await VerifyReimplementationsAndFailurePathsAsync();
    await VerifyGuardsDistinctAndHybridsAsync();
    await VerifyConcurrentFirstUseProbingAsync();
}
finally
{
    await using var teardown = new FastpathDbContext(options);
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

Console.WriteLine("named-subclass-fastpath-aot: ALL PASS");
return 0;

void Check(string label, bool condition, string detail)
{
    Console.WriteLine($"{label}: {(condition ? "ok" : "FAIL")} ({detail})");
    if (!condition)
    {
        failures.Add($"{label}: {detail}");
    }
}

async Task SeedAsync()
{
    await using var db = new FastpathDbContext(options);
    db.Parents.AddRange(
        new Parent
        {
            Code = 1,
            Name = "alpha",
            Tag = "T1",
            IsDeleted = false,
            TenantId = 1,
            Children = [new Child { Label = "C1" }],
        },
        new Parent
        {
            Code = 2,
            Name = "beta",
            Tag = "T1",
            IsDeleted = false,
            TenantId = 1,
            Children = [new Child { Label = "C2" }],
        },
        new Parent
        {
            Code = 3,
            Name = "gamma",
            Tag = "T2",
            IsDeleted = true,
            TenantId = 1,
            Children = [new Child { Label = "C3" }],
        },
        new Parent
        {
            Code = 4,
            Name = "delta",
            Tag = "T2",
            IsDeleted = false,
            TenantId = 2,
            Children = [new Child { Label = "C4" }],
        });
    await db.SaveChangesAsync();
}

async Task VerifyNamedSubclassParityAndZeroAllocAsync()
{
    await using var db = new FastpathDbContext(options);
    var repo = new FastpathRepository<Parent>(db);

    // 1a. Parity between named entity subclass and exact Specification.For
    var namedEntity = new AllSingleClausesNamedSpec();
    var exactEntity = Specification.For<Parent>(q => q
        .Where(p => p.Code > 0)
        .Search(p => p.Name, "%a%")
        .OrderBy(p => p.Code)
        .Include(p => p.Children)
        .Include(nameof(Parent.Children))
        .TagWith("fast-tag")
        .IgnoreQueryFilters("SoftDelete"));

    var namedSql = SpecificationEvaluator.Default.GetQuery(db.Parents, namedEntity).ToQueryString();
    var exactSql = SpecificationEvaluator.Default.GetQuery(db.Parents, exactEntity).ToQueryString();
    var namedRows = await repo.ListAsync(namedEntity);
    var exactRows = await repo.ListAsync(exactEntity);
    Check("named-entity-sql-and-hydration-parity",
        namedSql == exactSql
        && namedRows.Select(r => $"{r.Code}:{r.Children.Count}").SequenceEqual(exactRows.Select(r => $"{r.Code}:{r.Children.Count}"))
        && namedRows.Select(r => r.Code).SequenceEqual([1, 2, 3]),
        $"codes=[{string.Join(",", namedRows.Select(r => r.Code))}]");

    var namedDesc = namedEntity.Describe();
    var exactDescSuffix = exactEntity.Describe()[(exactEntity.Describe().IndexOf(':') + 1)..];
    Check("named-entity-describe-and-nonalloc-items",
        namedDesc == $"AllSingleClausesNamedSpec:{exactDescSuffix}" && !namedEntity.HasItems && !namedEntity.TryGetItem("k", out _),
        $"desc={namedDesc}, hasItems={namedEntity.HasItems}");

    // 1b. Parity for named projection subclass with ResultOrderExpressions
    var namedProj = new SingleResultOrderNamedSpec();
    var exactProj = Specification.For<Parent, string>(q => q
        .Where(p => p.Code > 0)
        .Select(p => p.Name)
        .OrderBy(n => n));

    var namedProjSql = SpecificationEvaluator.Default.GetQuery(db.Parents, namedProj).ToQueryString();
    var exactProjSql = SpecificationEvaluator.Default.GetQuery(db.Parents, exactProj).ToQueryString();
    var namedProjRows = await repo.ListAsync(namedProj);
    var exactProjRows = await repo.ListAsync(exactProj);
    Check("named-projection-sql-and-rows-parity",
        namedProjSql == exactProjSql
        && namedProjRows.SequenceEqual(exactProjRows)
        && namedProjRows.SequenceEqual(["alpha", "beta"]),
        $"rows=[{string.Join(",", namedProjRows)}]");

    // 1c. Named subclass IgnoreQueryFiltersEvaluator (0, 1, 2 named filters + parameterless precedence)
    var namedZeroFilter = await repo.ListAsync(new ActiveParentsNamedSpec());
    var namedTwoFilters = await repo.ListAsync(new TwoFiltersNamedSpec());
    var namedAllFilters = await repo.ListAsync(new AllFiltersNamedSpec());
    Check("named-ignore-query-filters-parity",
        namedZeroFilter.Select(r => r.Code).SequenceEqual([1, 2])
        && namedTwoFilters.Select(r => r.Code).SequenceEqual([1, 2, 3, 4])
        && namedAllFilters.Select(r => r.Code).SequenceEqual([1, 2, 3, 4]),
        $"zero=[{string.Join(",", namedZeroFilter.Select(r => r.Code))}], two=[{string.Join(",", namedTwoFilters.Select(r => r.Code))}], all=[{string.Join(",", namedAllFilters.Select(r => r.Code))}]");

    // 1d. Zero T[1] OneOrMany<T>.GetValues allocation on first vs second Describe() and GetQuery()
    // Warm up past tiered-JIT promotion before measuring median per-instance deltas.
    var entityDescribeDelta = MeasureMedianFirstVsSecondDelta(() => new AllSingleClausesNamedSpec(), s => _ = s.Describe());
    Check("named-entity-describe-zero-oneormany-t1-alloc",
        entityDescribeDelta == 0,
        $"medianFirstMinusSecondBytes={entityDescribeDelta}");

    // Compare named vs exact Specification<Parent> median first-vs-second GetQuery delta so lazy Expression.Parameters
    // caching inside System.Linq.Expressions cancels out while any OneOrMany<T>.GetValues T[1] allocation shows up.
    var namedEntityEvalDelta = MeasureMedianFirstVsSecondDelta(() => new AllSingleClausesNoFilterNamedSpec(), s => _ = SpecificationEvaluator.Default.GetQuery(db.Parents, s));
    var exactEntityEvalDelta = MeasureMedianFirstVsSecondDelta(CreateExactAllSingleClausesNoFilter, s => _ = SpecificationEvaluator.Default.GetQuery(db.Parents, s));
    Check("named-entity-getquery-zero-oneormany-t1-alloc",
        namedEntityEvalDelta == exactEntityEvalDelta,
        $"namedMedianDelta={namedEntityEvalDelta}, exactMedianDelta={exactEntityEvalDelta}");

    var projDescribeDelta = MeasureMedianFirstVsSecondDelta(() => new SingleResultOrderNamedSpec(), s => _ = s.Describe());
    Check("named-projection-describe-zero-oneormany-t1-alloc",
        projDescribeDelta == 0,
        $"medianFirstMinusSecondBytes={projDescribeDelta}");

    var namedProjEvalDelta = MeasureMedianFirstVsSecondDelta(() => new SingleResultOrderNamedSpec(), s => _ = SpecificationEvaluator.Default.GetQuery(db.Parents, s));
    var exactProjEvalDelta = MeasureMedianFirstVsSecondDelta(CreateExactSingleResultOrder, s => _ = SpecificationEvaluator.Default.GetQuery(db.Parents, s));
    Check("named-projection-getquery-zero-oneormany-t1-alloc",
        namedProjEvalDelta == exactProjEvalDelta,
        $"namedMedianDelta={namedProjEvalDelta}, exactMedianDelta={exactProjEvalDelta}");
}

static Specification<Parent> CreateExactAllSingleClausesNoFilter()
{
    var spec = new Specification<Parent>();
    spec.Query
        .Where(p => p.Code > 0)
        .Search(p => p.Name, "%a%")
        .OrderBy(p => p.Code)
        .Include(p => p.Children)
        .Include(nameof(Parent.Children))
        .TagWith("fast-tag");
    return spec;
}

static Specification<Parent, string> CreateExactSingleResultOrder()
{
    var spec = new Specification<Parent, string>();
    spec.Query
        .Where(p => p.Code > 0)
        .Select(p => p.Name)
        .OrderBy(n => n);
    return spec;
}

long MeasureMedianFirstVsSecondDelta<TSpec>(Func<TSpec> factory, Action<TSpec> action)
{
    for (var w = 0; w < 64; w++)
    {
        var warm = factory();
        action(warm);
        action(warm);
    }

    const int samples = 15;
    var deltas = new long[samples];
    for (var i = 0; i < samples; i++)
    {
        var spec = factory();
        var b0 = GC.GetAllocatedBytesForCurrentThread();
        action(spec);
        var b1 = GC.GetAllocatedBytesForCurrentThread();
        action(spec);
        var b2 = GC.GetAllocatedBytesForCurrentThread();
        deltas[i] = (b1 - b0) - (b2 - b1);
    }

    Array.Sort(deltas);
    return deltas[samples / 2];
}

async Task VerifyLazyProbingAsync()
{
    await using var db = new FastpathDbContext(options);
    var repo = new FastpathRepository<Parent>(db);

    var lazyEntity = new LazyThrowingUnusedGettersSpec();
    var count = await repo.CountAsync(lazyEntity);
    var any = await repo.AnyAsync(lazyEntity);
    Check("lazy-probe-criteria-only-never-invokes-unused-getters",
        count == 2 && any && lazyEntity.UnusedGetterCalls == 0,
        $"count={count}, any={any}, unusedCalls={lazyEntity.UnusedGetterCalls}");

    var lazyProj = new LazyThrowingProjectedSpec();
    var projCount = await repo.CountAsync((ISpecification<Parent>)lazyProj);
    Check("lazy-probe-upcast-projection-criteria-only-never-invokes-unused-getters",
        projCount == 2 && lazyProj.UnusedGetterCalls == 0,
        $"count={projCount}, unusedCalls={lazyProj.UnusedGetterCalls}");
}

async Task VerifyReimplementationsAndFailurePathsAsync()
{
    await using var db = new FastpathDbContext(options);
    var repo = new FastpathRepository<Parent>(db);
    var allRows = await db.Parents.IgnoreQueryFilters().AsNoTracking().OrderBy(p => p.Code).ToListAsync();

    // 3a. Partial explicit re-implementation: OrderExpressions re-implemented, Where stays on own fast path
    _ = new PartialReimplOrderOnlySpec().Describe();
    var partial = new PartialReimplOrderOnlySpec();
    var efPartial = (await repo.ListAsync(partial)).Select(p => p.Code).ToArray();
    var memPartial = InMemorySpecificationEvaluator.Default.Evaluate(allRows.Where(p => !p.IsDeleted && p.TenantId == 1), partial).Select(p => p.Code).ToArray();
    var partialWhereAllocDelta = MeasureMedianFirstVsSecondDelta(() => new PartialReimplOrderOnlySpec(), s => _ = WhereEvaluator.Instance.GetQuery(db.Parents, s));
    Check("partial-reimpl-order-honored-and-where-zero-alloc",
        efPartial.SequenceEqual([2, 1]) && memPartial.SequenceEqual([2, 1]) && partialWhereAllocDelta == 0,
        $"ef=[{string.Join(",", efPartial)}], mem=[{string.Join(",", memPartial)}], whereDelta={partialWhereAllocDelta}");

    // 3b. Implicit (: ISpecification<T> + public new) re-implementation
    var implicitSpec = new ImplicitNewWhereSpec();
    var efImplicit = (await repo.ListAsync(implicitSpec)).Select(p => p.Code).ToArray();
    var memImplicit = InMemorySpecificationEvaluator.Default.Evaluate(allRows, implicitSpec).Select(p => p.Code).ToArray();
    var validImplicit = implicitSpec.IsSatisfiedBy(allRows[1]) && !implicitSpec.IsSatisfiedBy(allRows[0]);
    Check("implicit-new-reimpl-honored",
        efImplicit.SequenceEqual([2]) && memImplicit.SequenceEqual([2]) && validImplicit && implicitSpec.Describe() == "ImplicitNewWhereSpec: Where(1)",
        $"ef=[{string.Join(",", efImplicit)}], mem=[{string.Join(",", memImplicit)}], valid={validImplicit}, desc={implicitSpec.Describe()}");

    // 3c. Conditional base.* delegation must NEVER falsely cache Own
    var condBase = new ConditionalBaseWhereSpec { UseOverride = false };
    var firstCondEf = (await repo.ListAsync(condBase)).Select(p => p.Code).ToArray();
    condBase.UseOverride = true;
    var secondCondEf = (await repo.ListAsync(condBase)).Select(p => p.Code).ToArray();
    var secondCondMem = InMemorySpecificationEvaluator.Default.Evaluate(allRows, condBase).Select(p => p.Code).ToArray();
    var appliedSpec = Specification.For<Parent>(q => q.ApplyCriteria(condBase));
    var appliedEf = (await repo.ListAsync(appliedSpec)).Select(p => p.Code).ToArray();
    Check("conditional-base-delegation-never-caches-own",
        firstCondEf.SequenceEqual([1])
        && secondCondEf.SequenceEqual([2])
        && secondCondMem.SequenceEqual([2])
        && appliedEf.SequenceEqual([2])
        && condBase.IsSatisfiedBy(allRows[1])
        && !condBase.IsSatisfiedBy(allRows[0]),
        $"first=[{string.Join(",", firstCondEf)}], second=[{string.Join(",", secondCondEf)}], applied=[{string.Join(",", appliedEf)}]");

    // 3d. Clear-to-empty [] and null! explicit re-implementations never falsely cache Own
    var clearEmpty = new ReimplClearEmptyWhereSpec();
    var clearEf = (await repo.ListAsync(clearEmpty)).Select(p => p.Code).ToArray();
    var clearDesc = clearEmpty.Describe();
    var nullCollections = new ReimplNullCollectionsSpec();
    var nullDesc = nullCollections.Describe();
    Check("clear-empty-and-null-reimpl-never-cache-own",
        clearEf.SequenceEqual([1, 2]) && clearDesc == "ReimplClearEmptyWhereSpec: (empty)" && nullDesc == "ReimplNullCollectionsSpec: (empty)",
        $"clearEf=[{string.Join(",", clearEf)}], clearDesc={clearDesc}, nullDesc={nullDesc}");

    // 3e. Throwing explicit getter on first probe restores ThreadStatic state and leaves bitmask Unknown
    var threwFirst = false;
    var threwSecond = false;
    try
    {
        _ = SpecificationEvaluator.Default.GetQuery(db.Parents, new ThrowingFirstProbeSpec());
    }
    catch (InvalidOperationException ex) when (ex.Message == "probe-boom")
    {
        threwFirst = true;
    }

    // Ordinary named subclass immediately after failed probe must work cleanly (probe state restored).
    var afterThrowCodes = (await repo.ListAsync(new ActiveParentsNamedSpec())).Select(p => p.Code).ToArray();
    try
    {
        _ = SpecificationEvaluator.Default.GetQuery(db.Parents, new ThrowingFirstProbeSpec());
    }
    catch (InvalidOperationException ex) when (ex.Message == "probe-boom")
    {
        threwSecond = true;
    }
    Check("throwing-first-probe-restores-state-and-keeps-unknown",
        threwFirst && threwSecond && afterThrowCodes.SequenceEqual([1, 2]),
        $"threwFirst={threwFirst}, threwSecond={threwSecond}, after=[{string.Join(",", afterThrowCodes)}]");

    // 3f. Single-pass OrderExpressions & ResultOrderExpressions enumerated at most once (including HasOwnOrdering paging)
    var filter = new PagingFilter { Page = 1, PageSize = 2 };
    var singlePassEntity = new SinglePassReimplOrderSpec();
    var spEntityPage = await repo.PagedListAsync(singlePassEntity, filter);
    var singlePassResult = new SinglePassReimplResultOrderSpec();
    var spResultPage = await repo.PagedListAsync(singlePassResult, filter);
    var singlePassResultMem = new SinglePassReimplResultOrderSpec();
    var spMemPage = InMemorySpecificationEvaluator.Default.EvaluatePaged(allRows.Where(p => !p.IsDeleted && p.TenantId == 1), singlePassResultMem, filter);
    Check("single-pass-reimpl-ordering-enumerated-once",
        spEntityPage.Items.SequenceEqual(["beta", "alpha"]) && singlePassEntity.OrderEnumerations == 1
        && spResultPage.Items.SequenceEqual(["beta", "alpha"]) && singlePassResult.ResultOrderEnumerations == 1
        && spMemPage.Items.SequenceEqual(["beta", "alpha"]) && singlePassResultMem.ResultOrderEnumerations == 1,
        $"entityEnums={singlePassEntity.OrderEnumerations}, efResultEnums={singlePassResult.ResultOrderEnumerations}, memResultEnums={singlePassResultMem.ResultOrderEnumerations}");

    // 3g. Invalid whitespace IgnoredQueryFilters on explicitly re-implemented and custom specs throws ArgumentException("specification") with 0 SQL
    sqlInterceptor.Reset();
    var reimplBadFilterOk = false;
    try
    {
        _ = await repo.ListAsync(new ReimplInvalidIgnoredFilterSpec());
    }
    catch (ArgumentException ex) when (ex.ParamName == "specification")
    {
        reimplBadFilterOk = true;
    }

    var customBadFilterOk = false;
    try
    {
        _ = await repo.ListAsync(new CustomInvalidIgnoredFilterSpec());
    }
    catch (ArgumentException ex) when (ex.ParamName == "specification")
    {
        customBadFilterOk = true;
    }
    Check("invalid-whitespace-ignored-query-filters-throws-zero-sql",
        reimplBadFilterOk && customBadFilterOk && sqlInterceptor.Commands.Count == 0,
        $"reimpl={reimplBadFilterOk}, custom={customBadFilterOk}, sql={sqlInterceptor.Commands.Count}");

    // 3h. Explicit ISpecification<T>.Items re-implementations (custom, merging base.Items, null!)
    var customItems = new ReimplCustomItemsSpec();
    var mergingItems = new ReimplMergingItemsSpec();
    var nullItems = new ReimplNullCollectionsSpec();
    Check("reimpl-items-describe-parity",
        customItems.Describe() == "ReimplCustomItemsSpec: Items(2)" && !customItems.HasItems
        && mergingItems.Describe() == "ReimplMergingItemsSpec: Items(1)"
        && nullItems.Describe() == "ReimplNullCollectionsSpec: (empty)",
        $"custom={customItems.Describe()}, merging={mergingItems.Describe()}, null={nullItems.Describe()}");
}

async Task VerifyGuardsDistinctAndHybridsAsync()
{
    await using var db = new FastpathDbContext(options);
    var repo = new FastpathRepository<Parent>(db);
    var activeRows = await db.Parents.AsNoTracking().OrderBy(p => p.Code).ToListAsync();
    var memRepo = new InMemoryRepository<Parent>(activeRows);

    // 4a. PostProcessingGuard & BulkSpecificationGuard on named, upcast, hybrid, double-projection, and cross-entity specs
    sqlInterceptor.Reset();
#pragma warning disable OSPEC004 // Intentionally exercises runtime PostProcessingGuard rejection on CountAsync
    var upcastPostThrew = await ThrowsAsync<NotSupportedException>(() => repo.CountAsync((ISpecification<Parent>)new NamedProjectionPostSpec()));
#pragma warning restore OSPEC004
    var hybridPostThrew = await ThrowsAsync<NotSupportedException>(() => repo.CountAsync((ISpecification<Parent>)new HybridProjectionSpec(withPost: true)));
    var doublePostThrew = await ThrowsAsync<NotSupportedException>(() => repo.CountAsync((ISpecification<Parent>)new DoubleProjectionPostSpec()));
    var upcastBulkThrew = await ThrowsAsync<NotSupportedException>(() => repo.DeleteRangeAsync((ISpecification<Parent>)new SingleResultOrderNamedSpec()));
    var hybridBulkThrew = await ThrowsAsync<NotSupportedException>(() => repo.ExecuteDeleteAsync((ISpecification<Parent>)new HybridProjectionSpec(withPost: false)));
    var sqlAfterRejections = sqlInterceptor.Commands.Count;

    var crossEntity = new CrossEntityHybridSpec();
    var crossCount = await repo.CountAsync((ISpecification<Parent>)crossEntity);
    var memCrossCount = await memRepo.CountAsync((ISpecification<Parent>)crossEntity);
    Check("guards-named-upcast-hybrid-double-and-cross-entity",
        upcastPostThrew && hybridPostThrew && doublePostThrew && upcastBulkThrew && hybridBulkThrew
        && sqlAfterRejections == 0 && crossCount == 2 && memCrossCount == 2,
        $"sql={sqlAfterRejections}, crossEf={crossCount}, crossMem={memCrossCount}");

    // 4b. DistinctEvaluator on named entity, named projection, hybrid projection, and cross-entity hybrid specs
    var dupSource = new[] { activeRows[0], activeRows[0], activeRows[1] };
    var namedDistinctEntity = InMemorySpecificationEvaluator.Default.Evaluate(dupSource, new NamedEntityDistinctSpec()).ToList();
    var namedDistinctProj = await repo.ListAsync(new NamedProjectionDistinctSpec());
    var hybridDistinctEntity = InMemorySpecificationEvaluator.Default.Evaluate(dupSource, (ISpecification<Parent>)new HybridDistinctProjectionSpec()).ToList();
    var hybridDistinctProj = InMemorySpecificationEvaluator.Default.Evaluate(dupSource, (ISpecification<Parent, string>)new HybridDistinctProjectionSpec()).ToList();
    var crossDistinctEntity = InMemorySpecificationEvaluator.Default.Evaluate(dupSource, (ISpecification<Parent>)new CrossEntityHybridDistinctSpec()).ToList();
    Check("distinct-evaluator-named-hybrid-and-cross-entity",
        namedDistinctEntity.Count == 2
        && namedDistinctProj.SequenceEqual(["T1"])
        && hybridDistinctEntity.Count == 3
        && hybridDistinctProj.SequenceEqual(["T1"])
        && crossDistinctEntity.Count == 2,
        $"namedEnt={namedDistinctEntity.Count}, namedProj=[{string.Join(",", namedDistinctProj)}], hybridEnt={hybridDistinctEntity.Count}, hybridProj=[{string.Join(",", hybridDistinctProj)}], crossEnt={crossDistinctEntity.Count}");

    // 4c. Hybrid Describe()
    var hybridDesc = new HybridProjectionSpec(withPost: true).Describe();
    Check("hybrid-describe-parity",
        hybridDesc == "HybridProjectionSpec: Where(1), Select, ResultOrderBy(1), PostProcessingAction(result)",
        $"desc={hybridDesc}");
}

async Task VerifyConcurrentFirstUseProbingAsync()
{
    await using var db = new FastpathDbContext(options);
    var sampleRows = await db.Parents.AsNoTracking().OrderBy(p => p.Code).ToListAsync();

    const int threads = 16;
    using var barrier = new Barrier(threads);
    var tasks = Enumerable.Range(0, threads).Select(i => Task.Run(() =>
    {
        barrier.SignalAndWait();
        var named = new ConcurrentNamedSpec();
        var evalNamed = InMemorySpecificationEvaluator.Default.Evaluate(sampleRows, named).Select(p => p.Code).ToArray();
        var descNamed = named.Describe();

        var partial = new ConcurrentPartialReimplSpec();
        var evalPartial = InMemorySpecificationEvaluator.Default.Evaluate(sampleRows, partial).Select(p => p.Code).ToArray();
        var descPartial = partial.Describe();

        return evalNamed.SequenceEqual([1, 2])
            && descNamed == "ConcurrentNamedSpec: Where(1), OrderBy(1), TagWith(1)"
            && evalPartial.SequenceEqual([2, 1])
            && descPartial == "ConcurrentPartialReimplSpec: Where(1), OrderBy(1)";
    })).ToArray();

    var results = await Task.WhenAll(tasks);
    Check("concurrent-first-use-probing",
        results.All(r => r),
        $"passed={results.Count(r => r)}/{threads}");
}

static async Task<bool> ThrowsAsync<TException>(Func<Task> action) where TException : Exception
{
    try
    {
        await action();
        return false;
    }
    catch (TException)
    {
        return true;
    }
}

sealed class Parent
{
    public int Id { get; set; }
    public int Code { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
    public bool IsDeleted { get; set; }
    public int TenantId { get; set; }
    public List<Child> Children { get; set; } = [];
}

sealed class Child
{
    public int Id { get; set; }
    public int ParentId { get; set; }
    public string Label { get; set; } = string.Empty;
}

sealed class OtherRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

sealed class FastpathDbContext(DbContextOptions<FastpathDbContext> options) : DbContext(options)
{
    public DbSet<Parent> Parents => Set<Parent>();
    public DbSet<Child> Children => Set<Child>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Parent>()
            .HasQueryFilter("SoftDelete", p => !p.IsDeleted)
            .HasQueryFilter("MultiTenant", p => p.TenantId == 1);
    }
}

sealed class FastpathRepository<T>(FastpathDbContext dbContext) : RepositoryBase<T>(dbContext) where T : class;

sealed class SqlCaptureInterceptor : DbCommandInterceptor
{
    public List<string> Commands { get; } = [];
    public void Reset() => Commands.Clear();

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Commands.Add(command.CommandText);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Commands.Add(command.CommandText);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }
}

sealed class AllSingleClausesNamedSpec : Specification<Parent>
{
    public AllSingleClausesNamedSpec()
    {
        Query
            .Where(p => p.Code > 0)
            .Search(p => p.Name, "%a%")
            .OrderBy(p => p.Code)
            .Include(p => p.Children)
            .Include(nameof(Parent.Children))
            .TagWith("fast-tag")
            .IgnoreQueryFilters("SoftDelete");
    }
}

sealed class AllSingleClausesNoFilterNamedSpec : Specification<Parent>
{
    public AllSingleClausesNoFilterNamedSpec()
    {
        Query
            .Where(p => p.Code > 0)
            .Search(p => p.Name, "%a%")
            .OrderBy(p => p.Code)
            .Include(p => p.Children)
            .Include(nameof(Parent.Children))
            .TagWith("fast-tag");
    }
}

sealed class SingleResultOrderNamedSpec : Specification<Parent, string>
{
    public SingleResultOrderNamedSpec()
    {
        Query
            .Where(p => p.Code > 0)
            .Select(p => p.Name)
            .OrderBy(n => n);
    }
}

sealed class ActiveParentsNamedSpec : Specification<Parent>
{
    public ActiveParentsNamedSpec()
    {
        Query.Where(p => p.Code > 0).OrderBy(p => p.Code);
    }
}

sealed class TwoFiltersNamedSpec : Specification<Parent>
{
    public TwoFiltersNamedSpec()
    {
        Query.IgnoreQueryFilters("SoftDelete", "MultiTenant").OrderBy(p => p.Code);
    }
}

sealed class AllFiltersNamedSpec : Specification<Parent>
{
    public AllFiltersNamedSpec()
    {
        Query.IgnoreQueryFilters("SoftDelete").IgnoreQueryFilters().OrderBy(p => p.Code);
    }
}

sealed class LazyThrowingUnusedGettersSpec : Specification<Parent>, ISpecification<Parent>
{
    public int UnusedGetterCalls { get; private set; }

    public LazyThrowingUnusedGettersSpec()
    {
        Query.Where(p => p.Code > 0);
    }

    IEnumerable<OrderExpressionInfo<Parent>> ISpecification<Parent>.OrderExpressions
    {
        get { UnusedGetterCalls++; throw new InvalidOperationException("OrderExpressions invoked eagerly"); }
    }

    IEnumerable<IncludeExpressionInfo<Parent>> ISpecification<Parent>.IncludeExpressions
    {
        get { UnusedGetterCalls++; throw new InvalidOperationException("IncludeExpressions invoked eagerly"); }
    }

    IEnumerable<string> ISpecification<Parent>.IncludeStrings
    {
        get { UnusedGetterCalls++; throw new InvalidOperationException("IncludeStrings invoked eagerly"); }
    }
}

sealed class LazyThrowingProjectedSpec : Specification<Parent, string>, ISpecification<Parent>
{
    public int UnusedGetterCalls { get; private set; }

    public LazyThrowingProjectedSpec()
    {
        Query.Where(p => p.Code > 0).Select(p => p.Name);
    }

    IEnumerable<OrderExpressionInfo<Parent>> ISpecification<Parent>.OrderExpressions
    {
        get { UnusedGetterCalls++; throw new InvalidOperationException("OrderExpressions invoked eagerly"); }
    }

    IEnumerable<IncludeExpressionInfo<Parent>> ISpecification<Parent>.IncludeExpressions
    {
        get { UnusedGetterCalls++; throw new InvalidOperationException("IncludeExpressions invoked eagerly"); }
    }

    IEnumerable<string> ISpecification<Parent>.IncludeStrings
    {
        get { UnusedGetterCalls++; throw new InvalidOperationException("IncludeStrings invoked eagerly"); }
    }
}

sealed class PartialReimplOrderOnlySpec : Specification<Parent>, ISpecification<Parent>
{
    private static readonly OrderExpressionInfo<Parent>[] Desc =
        [OrderExpressionInfo<Parent>.Create(p => p.Code, OrderTypeEnum.OrderByDescending)];

    public PartialReimplOrderOnlySpec()
    {
        Query.Where(p => p.Code > 0).OrderBy(p => p.Code);
    }

    IEnumerable<OrderExpressionInfo<Parent>> ISpecification<Parent>.OrderExpressions => Desc;
}

sealed class ImplicitNewWhereSpec : Specification<Parent>, ISpecification<Parent>
{
    private static readonly WhereExpressionInfo<Parent>[] Override = [new(p => p.Code == 2)];

    public ImplicitNewWhereSpec()
    {
        Query.Where(p => p.Code == 1);
    }

    public new IEnumerable<WhereExpressionInfo<Parent>> WhereExpressions => Override;
}

sealed class ConditionalBaseWhereSpec : Specification<Parent>, ISpecification<Parent>
{
    private static readonly WhereExpressionInfo<Parent>[] Override = [new(p => p.Code == 2)];
    public bool UseOverride { get; set; }

    public ConditionalBaseWhereSpec()
    {
        Query.Where(p => p.Code == 1);
    }

    IEnumerable<WhereExpressionInfo<Parent>> ISpecification<Parent>.WhereExpressions
        => UseOverride ? Override : base.WhereExpressions;
}

sealed class ReimplClearEmptyWhereSpec : Specification<Parent>, ISpecification<Parent>
{
    public ReimplClearEmptyWhereSpec()
    {
        Query.Where(p => p.Code == 999);
    }

    IEnumerable<WhereExpressionInfo<Parent>> ISpecification<Parent>.WhereExpressions => [];
}

sealed class ReimplNullCollectionsSpec : Specification<Parent>, ISpecification<Parent>
{
    public ReimplNullCollectionsSpec()
    {
        Query.Where(p => p.Code == 999);
    }

    IEnumerable<WhereExpressionInfo<Parent>> ISpecification<Parent>.WhereExpressions => null!;
    IEnumerable<SearchExpressionInfo<Parent>> ISpecification<Parent>.SearchCriterias => null!;
    IEnumerable<IncludeExpressionInfo<Parent>> ISpecification<Parent>.IncludeExpressions => null!;
    IEnumerable<string> ISpecification<Parent>.IncludeStrings => null!;
    IEnumerable<OrderExpressionInfo<Parent>> ISpecification<Parent>.OrderExpressions => null!;
    IEnumerable<string> ISpecification<Parent>.IgnoredQueryFilters => null!;
    IEnumerable<string> ISpecification<Parent>.QueryTags => null!;
    Dictionary<string, object> ISpecification<Parent>.Items => null!;
}

sealed class ThrowingFirstProbeSpec : Specification<Parent>, ISpecification<Parent>
{
    IEnumerable<WhereExpressionInfo<Parent>> ISpecification<Parent>.WhereExpressions
        => throw new InvalidOperationException("probe-boom");
}

sealed class StrictSinglePassEnumerable<T>(params T[] items) : IEnumerable<T>
{
    public int Enumerations { get; private set; }

    public IEnumerator<T> GetEnumerator()
    {
        Enumerations++;
        if (Enumerations > 1)
            throw new InvalidOperationException($"Enumerated {Enumerations} times.");

        foreach (var item in items)
            yield return item;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

sealed class SinglePassReimplOrderSpec : Specification<Parent, string>, ISpecification<Parent>
{
    private readonly StrictSinglePassEnumerable<OrderExpressionInfo<Parent>> _orders =
        new(OrderExpressionInfo<Parent>.Create(p => p.Code, OrderTypeEnum.OrderByDescending));

    public SinglePassReimplOrderSpec() => Query.Select(p => p.Name);
    public int OrderEnumerations => _orders.Enumerations;
    IEnumerable<OrderExpressionInfo<Parent>> ISpecification<Parent>.OrderExpressions => _orders;
}

sealed class SinglePassReimplResultOrderSpec : Specification<Parent, string>, ISpecification<Parent, string>
{
    private readonly StrictSinglePassEnumerable<OrderExpressionInfo<string>> _resultOrders =
        new(OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.OrderByDescending));

    public SinglePassReimplResultOrderSpec() => Query.Select(p => p.Name);
    public int ResultOrderEnumerations => _resultOrders.Enumerations;
    IEnumerable<OrderExpressionInfo<string>> ISpecification<Parent, string>.ResultOrderExpressions => _resultOrders;
}

sealed class ReimplInvalidIgnoredFilterSpec : Specification<Parent>, ISpecification<Parent>
{
    public ReimplInvalidIgnoredFilterSpec() => Query.IgnoreQueryFilters("SoftDelete");
    IEnumerable<string> ISpecification<Parent>.IgnoredQueryFilters => ["SoftDelete", "   "];
}

sealed class CustomInvalidIgnoredFilterSpec : ISpecification<Parent>
{
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Parent>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Parent>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<Parent>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Parent>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public Func<IEnumerable<Parent>, IEnumerable<Parent>>? PostProcessingAction => null;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<string> IgnoredQueryFilters => ["SoftDelete", " "];
    public bool IsDistinct => false;
    public IEnumerable<Parent> Evaluate(IEnumerable<Parent> entities) => entities;
    public bool IsSatisfiedBy(Parent entity) => true;
    public PagedResult<Parent> EvaluatePaged(IEnumerable<Parent> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<Parent> EvaluatePaged(IEnumerable<Parent> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

sealed class ReimplCustomItemsSpec : Specification<Parent>, ISpecification<Parent>
{
    private readonly Dictionary<string, object> _items = new() { ["a"] = 1, ["b"] = 2 };
    Dictionary<string, object> ISpecification<Parent>.Items => _items;
}

sealed class ReimplMergingItemsSpec : Specification<Parent>, ISpecification<Parent>
{
    Dictionary<string, object> ISpecification<Parent>.Items => new(base.Items) { ["tenant"] = 1 };
}

sealed class NamedProjectionPostSpec : Specification<Parent, string>
{
    public NamedProjectionPostSpec()
    {
        Query.Select(p => p.Name).PostProcessingAction(xs => xs);
    }
}

sealed class HybridProjectionSpec : Specification<Parent>, ISpecification<Parent, string>
{
    private readonly bool _withPost;

    public HybridProjectionSpec(bool withPost)
    {
        _withPost = withPost;
        Query.Where(p => p.Code > 0);
    }

    Expression<Func<Parent, string>>? ISpecification<Parent, string>.Selector => p => p.Name;
    Expression<Func<Parent, IEnumerable<string>>>? ISpecification<Parent, string>.SelectorMany => null;
    Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Parent, string>.PostProcessingAction => _withPost ? xs => xs : null;
    IEnumerable<OrderExpressionInfo<string>> ISpecification<Parent, string>.ResultOrderExpressions => [OrderExpressionInfo<string>.Create(s => s, OrderTypeEnum.OrderBy)];
    int ISpecification<Parent, string>.ResultSkip => -1;
    int ISpecification<Parent, string>.ResultTake => -1;
    bool ISpecification<Parent, string>.IsGrouped => false;
    IEnumerable<string> ISpecification<Parent, string>.Evaluate(IEnumerable<Parent> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    PagedResult<string> ISpecification<Parent, string>.EvaluatePaged(IEnumerable<Parent> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    PagedResult<string> ISpecification<Parent, string>.EvaluatePaged(IEnumerable<Parent> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
}

sealed class DoubleProjectionPostSpec : Specification<Parent, string>, ISpecification<Parent, int>
{
    public DoubleProjectionPostSpec() => Query.Select(p => p.Name);

    Expression<Func<Parent, int>>? ISpecification<Parent, int>.Selector => p => p.Code;
    Expression<Func<Parent, IEnumerable<int>>>? ISpecification<Parent, int>.SelectorMany => null;
    Func<IEnumerable<int>, IEnumerable<int>>? ISpecification<Parent, int>.PostProcessingAction => xs => xs;
    IEnumerable<OrderExpressionInfo<int>> ISpecification<Parent, int>.ResultOrderExpressions => [];
    int ISpecification<Parent, int>.ResultSkip => -1;
    int ISpecification<Parent, int>.ResultTake => -1;
    bool ISpecification<Parent, int>.IsGrouped => false;
    IEnumerable<int> ISpecification<Parent, int>.Evaluate(IEnumerable<Parent> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, (ISpecification<Parent, int>)this);
    PagedResult<int> ISpecification<Parent, int>.EvaluatePaged(IEnumerable<Parent> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Parent, int>)this, filter);
    PagedResult<int> ISpecification<Parent, int>.EvaluatePaged(IEnumerable<Parent> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Parent, int>)this, filter, settings);
}

sealed class CrossEntityHybridSpec : Specification<Parent>, ISpecification<OtherRow, string>
{
    public CrossEntityHybridSpec() => Query.Where(p => p.Code > 0);

    Dictionary<string, object> ISpecification<OtherRow>.Items => [];
    IEnumerable<WhereExpressionInfo<OtherRow>> ISpecification<OtherRow>.WhereExpressions => [];
    IEnumerable<OrderExpressionInfo<OtherRow>> ISpecification<OtherRow>.OrderExpressions => [];
    IEnumerable<IncludeExpressionInfo<OtherRow>> ISpecification<OtherRow>.IncludeExpressions => [];
    IEnumerable<string> ISpecification<OtherRow>.IncludeStrings => [];
    IEnumerable<SearchExpressionInfo<OtherRow>> ISpecification<OtherRow>.SearchCriterias => [];
    int ISpecification<OtherRow>.Take => -1;
    int ISpecification<OtherRow>.Skip => -1;
    Func<IEnumerable<OtherRow>, IEnumerable<OtherRow>>? ISpecification<OtherRow>.PostProcessingAction => null;
    IEnumerable<string> ISpecification<OtherRow>.QueryTags => [];
    bool ISpecification<OtherRow>.AsTracking => false;
    bool ISpecification<OtherRow>.AsNoTracking => false;
    bool ISpecification<OtherRow>.AsSplitQuery => false;
    bool ISpecification<OtherRow>.AsNoTrackingWithIdentityResolution => false;
    bool ISpecification<OtherRow>.IgnoreQueryFilters => false;
    bool ISpecification<OtherRow>.IgnoreAutoIncludes => false;
    IEnumerable<string> ISpecification<OtherRow>.IgnoredQueryFilters => [];
    bool ISpecification<OtherRow>.IsDistinct => false;
    IEnumerable<OtherRow> ISpecification<OtherRow>.Evaluate(IEnumerable<OtherRow> entities) => entities;
    bool ISpecification<OtherRow>.IsSatisfiedBy(OtherRow entity) => true;
    PagedResult<OtherRow> ISpecification<OtherRow>.EvaluatePaged(IEnumerable<OtherRow> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<OtherRow> ISpecification<OtherRow>.EvaluatePaged(IEnumerable<OtherRow> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    Expression<Func<OtherRow, string>>? ISpecification<OtherRow, string>.Selector => r => r.Name;
    Expression<Func<OtherRow, IEnumerable<string>>>? ISpecification<OtherRow, string>.SelectorMany => null;
    Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<OtherRow, string>.PostProcessingAction => xs => xs;
    IEnumerable<OrderExpressionInfo<string>> ISpecification<OtherRow, string>.ResultOrderExpressions => [];
    int ISpecification<OtherRow, string>.ResultSkip => -1;
    int ISpecification<OtherRow, string>.ResultTake => -1;
    bool ISpecification<OtherRow, string>.IsGrouped => false;
    IEnumerable<string> ISpecification<OtherRow, string>.Evaluate(IEnumerable<OtherRow> entities) => [];
    PagedResult<string> ISpecification<OtherRow, string>.EvaluatePaged(IEnumerable<OtherRow> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<string> ISpecification<OtherRow, string>.EvaluatePaged(IEnumerable<OtherRow> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

sealed class NamedEntityDistinctSpec : Specification<Parent>
{
    public NamedEntityDistinctSpec() => Query.Distinct();
}

sealed class NamedProjectionDistinctSpec : Specification<Parent, string>
{
    public NamedProjectionDistinctSpec() => Query.Select(p => p.Tag).Distinct();
}

sealed class HybridDistinctProjectionSpec : Specification<Parent>, ISpecification<Parent, string>
{
    public HybridDistinctProjectionSpec() => Query.Distinct();

    Expression<Func<Parent, string>>? ISpecification<Parent, string>.Selector => p => p.Tag;
    Expression<Func<Parent, IEnumerable<string>>>? ISpecification<Parent, string>.SelectorMany => null;
    Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Parent, string>.PostProcessingAction => null;
    IEnumerable<OrderExpressionInfo<string>> ISpecification<Parent, string>.ResultOrderExpressions => [];
    int ISpecification<Parent, string>.ResultSkip => -1;
    int ISpecification<Parent, string>.ResultTake => -1;
    bool ISpecification<Parent, string>.IsGrouped => false;
    IEnumerable<string> ISpecification<Parent, string>.Evaluate(IEnumerable<Parent> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    PagedResult<string> ISpecification<Parent, string>.EvaluatePaged(IEnumerable<Parent> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    PagedResult<string> ISpecification<Parent, string>.EvaluatePaged(IEnumerable<Parent> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
}

sealed class CrossEntityHybridDistinctSpec : Specification<Parent>, ISpecification<OtherRow, string>
{
    public CrossEntityHybridDistinctSpec() => Query.Distinct();

    Dictionary<string, object> ISpecification<OtherRow>.Items => [];
    IEnumerable<WhereExpressionInfo<OtherRow>> ISpecification<OtherRow>.WhereExpressions => [];
    IEnumerable<OrderExpressionInfo<OtherRow>> ISpecification<OtherRow>.OrderExpressions => [];
    IEnumerable<IncludeExpressionInfo<OtherRow>> ISpecification<OtherRow>.IncludeExpressions => [];
    IEnumerable<string> ISpecification<OtherRow>.IncludeStrings => [];
    IEnumerable<SearchExpressionInfo<OtherRow>> ISpecification<OtherRow>.SearchCriterias => [];
    int ISpecification<OtherRow>.Take => -1;
    int ISpecification<OtherRow>.Skip => -1;
    Func<IEnumerable<OtherRow>, IEnumerable<OtherRow>>? ISpecification<OtherRow>.PostProcessingAction => null;
    IEnumerable<string> ISpecification<OtherRow>.QueryTags => [];
    bool ISpecification<OtherRow>.AsTracking => false;
    bool ISpecification<OtherRow>.AsNoTracking => false;
    bool ISpecification<OtherRow>.AsSplitQuery => false;
    bool ISpecification<OtherRow>.AsNoTrackingWithIdentityResolution => false;
    bool ISpecification<OtherRow>.IgnoreQueryFilters => false;
    bool ISpecification<OtherRow>.IgnoreAutoIncludes => false;
    IEnumerable<string> ISpecification<OtherRow>.IgnoredQueryFilters => [];
    bool ISpecification<OtherRow>.IsDistinct => false;
    IEnumerable<OtherRow> ISpecification<OtherRow>.Evaluate(IEnumerable<OtherRow> entities) => entities;
    bool ISpecification<OtherRow>.IsSatisfiedBy(OtherRow entity) => true;
    PagedResult<OtherRow> ISpecification<OtherRow>.EvaluatePaged(IEnumerable<OtherRow> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<OtherRow> ISpecification<OtherRow>.EvaluatePaged(IEnumerable<OtherRow> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    Expression<Func<OtherRow, string>>? ISpecification<OtherRow, string>.Selector => r => r.Name;
    Expression<Func<OtherRow, IEnumerable<string>>>? ISpecification<OtherRow, string>.SelectorMany => null;
    Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<OtherRow, string>.PostProcessingAction => null;
    IEnumerable<OrderExpressionInfo<string>> ISpecification<OtherRow, string>.ResultOrderExpressions => [];
    int ISpecification<OtherRow, string>.ResultSkip => -1;
    int ISpecification<OtherRow, string>.ResultTake => -1;
    bool ISpecification<OtherRow, string>.IsGrouped => false;
    IEnumerable<string> ISpecification<OtherRow, string>.Evaluate(IEnumerable<OtherRow> entities) => [];
    PagedResult<string> ISpecification<OtherRow, string>.EvaluatePaged(IEnumerable<OtherRow> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<string> ISpecification<OtherRow, string>.EvaluatePaged(IEnumerable<OtherRow> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

sealed class ConcurrentNamedSpec : Specification<Parent>
{
    public ConcurrentNamedSpec()
    {
        Query.Where(p => p.Code > 0).OrderBy(p => p.Code).TagWith("concurrent");
    }
}

sealed class ConcurrentPartialReimplSpec : Specification<Parent>, ISpecification<Parent>
{
    private static readonly OrderExpressionInfo<Parent>[] Desc =
        [OrderExpressionInfo<Parent>.Create(p => p.Code, OrderTypeEnum.OrderByDescending)];

    public ConcurrentPartialReimplSpec()
    {
        Query.Where(p => p.Code > 0).OrderBy(p => p.Code);
    }

    IEnumerable<OrderExpressionInfo<Parent>> ISpecification<Parent>.OrderExpressions => Desc;
}
