// Self-checking EF Core + In-Memory verification driver for #168:
// 1. Cached single-item OneOrMany<T>.Values reference stability across repeated and concurrent reads
//    for all 8 Specification<T> / Specification<T, TResult> collection properties, plus 1->2 transition
//    and clone isolation.
// 2. IgnoreQueryFiltersEvaluator and EF Core RepositoryBase<T> on SQL Server for 0, 1 (repeated), 2+,
//    parameterless precedence, custom ISpecification<T>, and explicitly re-implemented IgnoredQueryFilters
//    (including null/empty/whitespace key ArgumentException validation).
// 3. OrderEvaluator (GetQuery and Evaluate) and EF Core SQL Server / InMemorySpecificationEvaluator
//    for 0, 1, and 2+ order clauses, DuplicateOrderChainException, and 2-clause leading ThenBy ArgumentException.
// 4. Builder_ApplyCriteria across EF Core SQL Server and InMemorySpecificationEvaluator for 0-Search
//    (0/1/2+ Where, exact and named subclass), 1-Search, 2+-Search, self-application, custom ISpecification<T>,
//    explicitly re-implemented WhereExpressions/SearchCriterias, null guards, and atomic int.MaxValue overflow.
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User ID=sa;Password=P@ssword1;TrustServerCertificate=True;Encrypt=False;";
var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString)
{
    InitialCatalog = "VerifySpecificationOneOrManyAndHotpathAllocs",
};

var options = new DbContextOptionsBuilder<PerfDbContext>()
    .UseSqlServer(builder.ConnectionString)
    .Options;

var failures = new List<string>();

await using (var setup = new PerfDbContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
}

try
{
    await VerifyOneOrManyValuesCachingAsync();
    await VerifyIgnoreQueryFiltersAsync();
    await VerifyOrderEvaluatorAsync();
    await VerifyApplyCriteriaAsync();
}
finally
{
    await using var teardown = new PerfDbContext(options);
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

Console.WriteLine("oneormany-and-hotpath-allocs: ALL PASS");
return 0;

void Check(string label, bool condition, string detail)
{
    Console.WriteLine($"{label}: {(condition ? "ok" : "FAIL")} ({detail})");
    if (!condition)
    {
        failures.Add($"{label}: {detail}");
    }
}

async Task ResetAndSeedAsync()
{
    await using var db = new PerfDbContext(options);
    db.Items.RemoveRange(db.Items.IgnoreQueryFilters());
    await db.SaveChangesAsync();

    db.Items.AddRange(
        new CatalogItem { Group = 2, Name = "Beta", Code = "B1", IsDeleted = false, TenantId = 1 },
        new CatalogItem { Group = 1, Name = "Charlie", Code = "C1", IsDeleted = false, TenantId = 1 },
        new CatalogItem { Group = 1, Name = "Alpha", Code = "A1", IsDeleted = false, TenantId = 1 },
        new CatalogItem { Group = 1, Name = "DeletedRow", Code = "D1", IsDeleted = true, TenantId = 1 },
        new CatalogItem { Group = 2, Name = "OtherTenant", Code = "T2", IsDeleted = false, TenantId = 2 },
        new CatalogItem { Group = 2, Name = "DeletedOtherTenant", Code = "DT2", IsDeleted = true, TenantId = 2 });

    await db.SaveChangesAsync();
}

async Task VerifyOneOrManyValuesCachingAsync()
{
    // Populate one item in each of the 8 OneOrMany-backed collections on Specification<T, TResult>.
    var spec = new Specification<CatalogItem, string>();
    spec.Query
        .Where(x => x.Group > 0)
        .Search(x => x.Name, "%a%")
        .OrderBy(x => x.Group)
        .Include(x => x.Tags)
        .Include("Tags")
        .TagWith("tag-1")
        .IgnoreQueryFilters("SoftDelete")
        .Select(x => x.Name)
        .OrderBy(n => n);

    // Concurrent reads across threads must all observe the exact same cached reference for every collection.
    await AssertConcurrentStableRefAsync("values-where-stable", () => spec.WhereExpressions);
    await AssertConcurrentStableRefAsync("values-search-stable", () => spec.SearchCriterias);
    await AssertConcurrentStableRefAsync("values-order-stable", () => spec.OrderExpressions);
    await AssertConcurrentStableRefAsync("values-include-stable", () => spec.IncludeExpressions);
    await AssertConcurrentStableRefAsync("values-includestring-stable", () => spec.IncludeStrings);
    await AssertConcurrentStableRefAsync("values-querytags-with-metadata-stable", () => spec.QueryTags);
    await AssertConcurrentStableRefAsync("values-ignoredfilters-stable", () => spec.IgnoredQueryFilters);
    await AssertConcurrentStableRefAsync("values-resultorder-stable", () => spec.ResultOrderExpressions);

    // QueryTags without IgnoredQueryFilters (stored directly in _queryMetadata, without QueryMetadata box).
    var tagOnlySpec = new Specification<CatalogItem>();
    tagOnlySpec.Query.TagWith("solo-tag");
    await AssertConcurrentStableRefAsync("values-querytags-direct-stable", () => tagOnlySpec.QueryTags);

    // Transition from cached single-item array to 2 items on QueryTags (direct _queryMetadata) and then add IgnoredQueryFilters.
    tagOnlySpec.Query.TagWith("second-tag");
    Check("values-querytags-direct-transition-2",
        tagOnlySpec.QueryTags.SequenceEqual(["solo-tag", "second-tag"]),
        $"tags=[{string.Join(",", tagOnlySpec.QueryTags)}]");

    var tagThenFilterSpec = new Specification<CatalogItem>();
    tagThenFilterSpec.Query.TagWith("solo-tag");
    var cachedTagRef = tagThenFilterSpec.QueryTags;
    tagThenFilterSpec.Query.IgnoreQueryFilters("SoftDelete");
    Check("values-querytags-preserved-after-filter",
        ReferenceEquals(cachedTagRef, tagThenFilterSpec.QueryTags) && tagThenFilterSpec.QueryTags.SequenceEqual(["solo-tag"]),
        $"sameRef={ReferenceEquals(cachedTagRef, tagThenFilterSpec.QueryTags)}");

    // Clone isolation after single-item caching: WithProjectionOf clones the source Specification<T>.
    var projTemplate = Specification.For<CatalogItem, string>(q => q.Select(x => x.Name));
    var cloned = spec.WithProjectionOf(projTemplate);

    // Add a second item to every collection on spec after caching and cloning.
    spec.Query
        .Where(x => x.Name != "")
        .Search(x => x.Code, "%1%", 2)
        .Include(x => x.Tags)
        .Include("Tags2")
        .TagWith("tag-2")
        .IgnoreQueryFilters("MultiTenant");
    spec.Query.OrderBy(x => x.Group).ThenBy(x => x.Name);

    Check("values-transition-where-2", spec.WhereExpressions.Count() == 2, $"count={spec.WhereExpressions.Count()}");
    Check("values-transition-search-2", spec.SearchCriterias.Count() == 2, $"count={spec.SearchCriterias.Count()}");
    Check("values-transition-include-2", spec.IncludeExpressions.Count() == 2, $"count={spec.IncludeExpressions.Count()}");
    Check("values-transition-includestring-2", spec.IncludeStrings.SequenceEqual(["Tags", "Tags2"]), $"count={spec.IncludeStrings.Count()}");
    Check("values-transition-querytags-2", spec.QueryTags.SequenceEqual(["tag-1", "tag-2"]), $"count={spec.QueryTags.Count()}");
    Check("values-transition-ignoredfilters-2", spec.IgnoredQueryFilters.SequenceEqual(["SoftDelete", "MultiTenant"]), $"count={spec.IgnoredQueryFilters.Count()}");

    // Cloned spec must remain isolated with 1 item in each copied collection.
    Check("values-clone-isolation",
        cloned.WhereExpressions.Count() == 1
        && cloned.SearchCriterias.Count() == 1
        && cloned.IncludeExpressions.Count() == 1
        && cloned.IncludeStrings.SequenceEqual(["Tags"])
        && cloned.QueryTags.SequenceEqual(["tag-1"])
        && cloned.IgnoredQueryFilters.SequenceEqual(["SoftDelete"]),
        $"where={cloned.WhereExpressions.Count()}, tags={cloned.QueryTags.Count()}, filters={cloned.IgnoredQueryFilters.Count()}");
}

async Task AssertConcurrentStableRefAsync<T>(string label, Func<IEnumerable<T>> getter)
{
    const int threads = 8;
    using var barrier = new Barrier(threads);
    var results = new IEnumerable<T>[threads];

    var tasks = Enumerable.Range(0, threads).Select(i => Task.Run(() =>
    {
        barrier.SignalAndWait();
        results[i] = getter();
    })).ToArray();

    await Task.WhenAll(tasks);

    var first = results[0];
    var allSame = results.All(r => ReferenceEquals(r, first)) && ReferenceEquals(getter(), first);
    Check(label, allSame, $"sameRef={allSame}, count={first.Count()}");
}

async Task VerifyIgnoreQueryFiltersAsync()
{
    await ResetAndSeedAsync();

    await using var db = new PerfDbContext(options);
    var repo = new CatalogRepository(db);

    // 0 filters: only non-deleted Tenant 1 rows (Beta, Charlie, Alpha -> 3)
    var zeroSpec = new Specification<CatalogItem>();
    var zeroRows = await repo.ListAsync(zeroSpec);
    var zeroSql = IgnoreQueryFiltersEvaluator.Instance.GetQuery(db.Items, zeroSpec).ToQueryString();
    var expectedZeroSql = db.Items.ToQueryString();
    Check("iqf-0-filters", zeroRows.Count == 3 && zeroSql == expectedZeroSql, $"rows={zeroRows.Count}");

    // 1 named filter evaluated repeatedly on the same spec: SoftDelete ignored -> Tenant 1 including DeletedRow (4)
    var oneSpec = new Specification<CatalogItem>();
    oneSpec.Query.IgnoreQueryFilters("SoftDelete");
    var oneSql1 = IgnoreQueryFiltersEvaluator.Instance.GetQuery(db.Items, oneSpec).ToQueryString();
    var oneSql2 = IgnoreQueryFiltersEvaluator.Instance.GetQuery(db.Items, oneSpec).ToQueryString();
    var expectedOneSql = db.Items.IgnoreQueryFilters(["SoftDelete"]).ToQueryString();
    var oneRows = await repo.ListAsync(oneSpec);
    Check("iqf-1-filter-repeated",
        oneSql1 == expectedOneSql && oneSql2 == expectedOneSql && oneRows.Count == 4,
        $"rows={oneRows.Count}, sqlMatch={oneSql1 == expectedOneSql}");

    // 2 named filters: SoftDelete + MultiTenant ignored -> all 6 rows
    var twoSpec = new Specification<CatalogItem>();
    twoSpec.Query.IgnoreQueryFilters("SoftDelete", "MultiTenant");
    var twoSql = IgnoreQueryFiltersEvaluator.Instance.GetQuery(db.Items, twoSpec).ToQueryString();
    var expectedTwoSql = db.Items.IgnoreQueryFilters(["SoftDelete", "MultiTenant"]).ToQueryString();
    var twoRows = await repo.ListAsync(twoSpec);
    Check("iqf-2-filters", twoSql == expectedTwoSql && twoRows.Count == 6, $"rows={twoRows.Count}");

    // Parameterless IgnoreQueryFilters() precedence
    var allSpec = new Specification<CatalogItem>();
    allSpec.Query.IgnoreQueryFilters("SoftDelete").IgnoreQueryFilters();
    var allSql = IgnoreQueryFiltersEvaluator.Instance.GetQuery(db.Items, allSpec).ToQueryString();
    var expectedAllSql = db.Items.IgnoreQueryFilters().ToQueryString();
    var allRows = await repo.ListAsync(allSpec);
    Check("iqf-all-precedence", allSql == expectedAllSql && allRows.Count == 6, $"rows={allRows.Count}");

    // Custom ISpecification<T>
    var customListSpec = new CustomIgnoredFiltersSpec(new List<string> { "SoftDelete" });
    var customRows = await repo.ListAsync(customListSpec);
    Check("iqf-custom-valid", customRows.Count == 4, $"rows={customRows.Count}");

    // Explicit ISpecification<T>.IgnoredQueryFilters re-implementation on Specification<T> subclass
    var explicitSpec = new ExplicitIgnoredFiltersSpec(["MultiTenant"]);
    var explicitSql = IgnoreQueryFiltersEvaluator.Instance.GetQuery(db.Items, explicitSpec).ToQueryString();
    var expectedExplicitSql = db.Items.IgnoreQueryFilters(["MultiTenant"]).ToQueryString();
    var explicitRows = await repo.ListAsync(explicitSpec);
    Check("iqf-explicit-reimpl-valid",
        explicitSql == expectedExplicitSql && explicitRows.Count == 4,
        $"rows={explicitRows.Count}");

    // Invalid keys on custom and explicitly re-implemented specs must throw ArgumentException(ParamName="specification")
    foreach (var (tag, badKey) in new[] { ("null", (string?)null), ("empty", ""), ("ws", "   ") })
    {
        AssertThrowsArgEx($"iqf-custom-invalid-{tag}",
            () => IgnoreQueryFiltersEvaluator.Instance.GetQuery(db.Items, new CustomIgnoredFiltersSpec(["SoftDelete", badKey!])),
            "specification");
        AssertThrowsArgEx($"iqf-explicit-invalid-{tag}",
            () => IgnoreQueryFiltersEvaluator.Instance.GetQuery(db.Items, new ExplicitIgnoredFiltersSpec(["SoftDelete", badKey!])),
            "specification");
    }
}

async Task VerifyOrderEvaluatorAsync()
{
    await ResetAndSeedAsync();

    await using var db = new PerfDbContext(options);
    var repo = new CatalogRepository(db);
    var inMemory = await db.Items.AsNoTracking().ToListAsync();

    // 0 order clauses
    var noOrder = new Specification<CatalogItem>();
    Check("order-0-clauses",
        OrderEvaluator.Instance.Evaluate(inMemory, noOrder).Select(x => x.Name).SequenceEqual(inMemory.Select(x => x.Name)),
        "unchanged");

    // 1 order clause
    var oneOrder = new Specification<CatalogItem>();
    oneOrder.Query.OrderBy(x => x.Name);
    var oneEf = (await repo.ListAsync(oneOrder)).Select(x => x.Name).ToArray();
    var oneMem = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, oneOrder).Select(x => x.Name).ToArray();
    Check("order-1-clause",
        oneEf.SequenceEqual(["Alpha", "Beta", "Charlie"]) && oneMem.SequenceEqual(oneEf),
        $"ef=[{string.Join(",", oneEf)}]");

    // 2+ order clauses: OrderBy + ThenBy
    var ascAsc = new Specification<CatalogItem>();
    ascAsc.Query.OrderBy(x => x.Group).ThenBy(x => x.Name);
    var ascAscEf = (await repo.ListAsync(ascAsc)).Select(x => x.Name).ToArray();
    var ascAscMem = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, ascAsc).Select(x => x.Name).ToArray();
    Check("order-2-asc-asc",
        ascAscEf.SequenceEqual(["Alpha", "Charlie", "Beta"]) && ascAscMem.SequenceEqual(ascAscEf),
        $"ef=[{string.Join(",", ascAscEf)}]");

    // OrderBy + ThenByDescending
    var ascDesc = new Specification<CatalogItem>();
    ascDesc.Query.OrderBy(x => x.Group).ThenByDescending(x => x.Name);
    var ascDescEf = (await repo.ListAsync(ascDesc)).Select(x => x.Name).ToArray();
    var ascDescMem = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, ascDesc).Select(x => x.Name).ToArray();
    Check("order-2-asc-desc",
        ascDescEf.SequenceEqual(["Charlie", "Alpha", "Beta"]) && ascDescMem.SequenceEqual(ascDescEf),
        $"ef=[{string.Join(",", ascDescEf)}]");

    // OrderByDescending + ThenBy
    var descAsc = new Specification<CatalogItem>();
    descAsc.Query.OrderByDescending(x => x.Group).ThenBy(x => x.Name);
    var descAscEf = (await repo.ListAsync(descAsc)).Select(x => x.Name).ToArray();
    var descAscMem = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, descAsc).Select(x => x.Name).ToArray();
    Check("order-2-desc-asc",
        descAscEf.SequenceEqual(["Beta", "Alpha", "Charlie"]) && descAscMem.SequenceEqual(descAscEf),
        $"ef=[{string.Join(",", descAscEf)}]");

    // OrderByDescending + ThenByDescending
    var descDesc = new Specification<CatalogItem>();
    descDesc.Query.OrderByDescending(x => x.Group).ThenByDescending(x => x.Name);
    var descDescEf = (await repo.ListAsync(descDesc)).Select(x => x.Name).ToArray();
    var descDescMem = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, descDesc).Select(x => x.Name).ToArray();
    Check("order-2-desc-desc",
        descDescEf.SequenceEqual(["Beta", "Charlie", "Alpha"]) && descDescMem.SequenceEqual(descDescEf),
        $"ef=[{string.Join(",", descDescEf)}]");

    // Duplicate OrderBy chain throws DuplicateOrderChainException on both GetQuery and Evaluate
    var dupOrder = new Specification<CatalogItem>();
    dupOrder.Query.OrderBy(x => x.Group).OrderBy(x => x.Name);
    AssertThrows<DuplicateOrderChainException>("order-duplicate-getquery",
        () => OrderEvaluator.Instance.GetQuery(db.Items, dupOrder));
    AssertThrows<DuplicateOrderChainException>("order-duplicate-evaluate",
        () => OrderEvaluator.Instance.Evaluate(inMemory, dupOrder));

    // 2-clause leading ThenBy throws ArgumentException naming the specification type
    var leadingThenBy = new LeadingThenByCustomSpec();
    AssertThrowsArgEx("order-leading-thenby-getquery",
        () => OrderEvaluator.Instance.GetQuery(db.Items, leadingThenBy),
        "specification",
        nameof(LeadingThenByCustomSpec));
    AssertThrowsArgEx("order-leading-thenby-evaluate",
        () => OrderEvaluator.Instance.Evaluate(inMemory, leadingThenBy),
        "specification",
        nameof(LeadingThenByCustomSpec));
}

async Task VerifyApplyCriteriaAsync()
{
    await ResetAndSeedAsync();

    await using var db = new PerfDbContext(options);
    var repo = new CatalogRepository(db);
    var inMemory = await db.Items.AsNoTracking().ToListAsync();

    // 0-Search exact Specification<T> (0, 1, 2 Where) and named subclass
    var emptySource = new Specification<CatalogItem>();
    var oneWhereSource = new Specification<CatalogItem>();
    oneWhereSource.Query.Where(x => x.Group == 1);
    var twoWhereNamed = new Group1NonBetaSpec();

    var composed0 = new Specification<CatalogItem>();
    composed0.Query.ApplyCriteria(emptySource).ApplyCriteria(oneWhereSource).ApplyCriteria(twoWhereNamed).OrderBy(x => x.Name);
    var ef0 = (await repo.ListAsync(composed0)).Select(x => x.Name).ToArray();
    var mem0 = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, composed0).Select(x => x.Name).ToArray();
    Check("apply-0-search-where",
        ef0.SequenceEqual(["Alpha"]) && mem0.SequenceEqual(ef0),
        $"ef=[{string.Join(",", ef0)}]");

    // 1-Search source
    var oneSearch = new Specification<CatalogItem>();
    oneSearch.Query.Search(x => x.Name, "%a%");
    var composed1 = new Specification<CatalogItem>();
    composed1.Query.Search(x => x.Code, "C%").ApplyCriteria(oneSearch).OrderBy(x => x.Name);
    var ef1 = (await repo.ListAsync(composed1)).Select(x => x.Name).ToArray();
    var mem1 = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, composed1).Select(x => x.Name).ToArray();
    Check("apply-1-search",
        ef1.SequenceEqual(["Charlie"])
        && mem1.SequenceEqual(ef1)
        && composed1.SearchCriterias.Select(s => s.SearchGroup).SequenceEqual([1, 2]),
        $"ef=[{string.Join(",", ef1)}], groups=[{string.Join(",", composed1.SearchCriterias.Select(s => s.SearchGroup))}]");

    // 2+-Search with distinct groups: (Name LIKE 'A%' OR Name LIKE 'B%') AND Code LIKE '%1' AND Name LIKE '%l%' -> Alpha
    var multiSearch = new Specification<CatalogItem>();
    multiSearch.Query
        .Search(x => x.Name, "A%", 5)
        .Search(x => x.Name, "B%", 5)
        .Search(x => x.Code, "%1", 9);
    var composedMulti = new Specification<CatalogItem>();
    composedMulti.Query.Search(x => x.Name, "%l%", 3).ApplyCriteria(multiSearch).OrderBy(x => x.Name);
    var efMulti = (await repo.ListAsync(composedMulti)).Select(x => x.Name).ToArray();
    var memMulti = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, composedMulti).Select(x => x.Name).ToArray();
    Check("apply-multi-search-groups",
        efMulti.SequenceEqual(["Alpha"])
        && memMulti.SequenceEqual(efMulti)
        && composedMulti.SearchCriterias.Select(s => s.SearchGroup).SequenceEqual([3, 4, 4, 5]),
        $"ef=[{string.Join(",", efMulti)}], groups=[{string.Join(",", composedMulti.SearchCriterias.Select(s => s.SearchGroup))}]");

    // Self-application (spec.Query.ApplyCriteria(spec))
    var selfSpec = new Specification<CatalogItem>();
    selfSpec.Query.Where(x => x.Group == 1).Search(x => x.Name, "%A%");
    selfSpec.Query.ApplyCriteria(selfSpec);
    Check("apply-self",
        selfSpec.WhereExpressions.Count() == 2
        && selfSpec.SearchCriterias.Select(s => s.SearchGroup).SequenceEqual([1, 2]),
        $"where={selfSpec.WhereExpressions.Count()}, groups=[{string.Join(",", selfSpec.SearchCriterias.Select(s => s.SearchGroup))}]");

    // Custom ISpecification<T>
    var customCriteria = new CustomCriteriaSpec(
        [new WhereExpressionInfo<CatalogItem>(x => x.Group == 1)],
        [new SearchExpressionInfo<CatalogItem>(x => x.Name, "Ch%", 7)]);
    var composedCustom = new Specification<CatalogItem>();
    composedCustom.Query.ApplyCriteria(customCriteria).OrderBy(x => x.Name);
    var efCustom = (await repo.ListAsync(composedCustom)).Select(x => x.Name).ToArray();
    Check("apply-custom-spec",
        efCustom.SequenceEqual(["Charlie"]) && composedCustom.SearchCriterias.Select(s => s.SearchGroup).SequenceEqual([2]),
        $"ef=[{string.Join(",", efCustom)}]");

    // Explicit ISpecification<T>.WhereExpressions / SearchCriterias re-implementation on Specification<T> subclass
    var explicitCriteria = new ExplicitCriteriaReimplSpec();
    var composedExplicit = new Specification<CatalogItem>();
    composedExplicit.Query.ApplyCriteria(explicitCriteria);
    var efExplicit = (await repo.ListAsync(composedExplicit)).Select(x => x.Name).ToArray();
    Check("apply-explicit-reimpl",
        efExplicit.SequenceEqual(["Beta"]) && composedExplicit.SearchCriterias.Select(s => s.SearchGroup).SequenceEqual([2]),
        $"ef=[{string.Join(",", efExplicit)}]");

    // Source isolation: mutating target after ApplyCriteria does not mutate source
    composed0.Query.Where(x => x.Code == "Z9");
    Check("apply-source-isolated",
        twoWhereNamed.WhereExpressions.Count() == 2 && oneSearch.SearchCriterias.Count() == 1,
        $"namedWhere={twoWhereNamed.WhereExpressions.Count()}, oneSearch={oneSearch.SearchCriterias.Count()}");

    // Failure paths: null specification (condition: true and false)
    var guardTarget = new Specification<CatalogItem>();
    AssertThrows<ArgumentNullException>("apply-null-true", () => guardTarget.Query.ApplyCriteria(null!, true));
    AssertThrows<ArgumentNullException>("apply-null-false", () => guardTarget.Query.ApplyCriteria(null!, false));

    // Failure path: target at int.MaxValue + source with Search -> atomic InvalidOperationException (adds neither Where nor Search)
    var maxTarget = new Specification<CatalogItem>();
    maxTarget.Query.Search(x => x.Name, "%a%", int.MaxValue);
    var sourceWithBoth = new Specification<CatalogItem>();
    sourceWithBoth.Query.Where(x => x.Group == 1).Search(x => x.Code, "%1");
    AssertThrows<InvalidOperationException>("apply-maxvalue-overflow-throws", () => maxTarget.Query.ApplyCriteria(sourceWithBoth));
    Check("apply-maxvalue-overflow-atomic",
        !maxTarget.WhereExpressions.Any() && maxTarget.SearchCriterias.Select(s => s.SearchGroup).SequenceEqual([int.MaxValue]),
        $"where={maxTarget.WhereExpressions.Count()}, search={maxTarget.SearchCriterias.Count()}");

    // Target at int.MaxValue + source with 0 Search -> succeeds and adds Where
    maxTarget.Query.ApplyCriteria(twoWhereNamed);
    Check("apply-maxvalue-zero-search-ok",
        maxTarget.WhereExpressions.Count() == 2,
        $"where={maxTarget.WhereExpressions.Count()}");
}

void AssertThrows<TException>(string label, Action action) where TException : Exception
{
    try
    {
        action();
        Check(label, false, $"did not throw {typeof(TException).Name}");
    }
    catch (TException ex)
    {
        Check(label, true, ex.GetType().Name);
    }
}

void AssertThrowsArgEx(string label, Action action, string expectedParam, string? expectedMessageFragment = null)
{
    try
    {
        action();
        Check(label, false, "did not throw ArgumentException");
    }
    catch (ArgumentException ex)
    {
        var ok = ex.ParamName == expectedParam
            && (expectedMessageFragment is null || ex.Message.Contains(expectedMessageFragment, StringComparison.Ordinal));
        Check(label, ok, $"param={ex.ParamName}, msg={ex.Message}");
    }
}

sealed class CatalogItem
{
    public int Id { get; set; }
    public int Group { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public bool IsDeleted { get; set; }
    public int TenantId { get; set; }
    public List<CatalogTag> Tags { get; set; } = [];
}

sealed class CatalogTag
{
    public int Id { get; set; }
    public int CatalogItemId { get; set; }
    public string Label { get; set; } = "";
}

sealed class PerfDbContext(DbContextOptions<PerfDbContext> options) : DbContext(options)
{
    public DbSet<CatalogItem> Items => Set<CatalogItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CatalogItem>()
            .HasQueryFilter("SoftDelete", x => !x.IsDeleted)
            .HasQueryFilter("MultiTenant", x => x.TenantId == 1);
    }
}

sealed class CatalogRepository(PerfDbContext db) : RepositoryBase<CatalogItem>(db);

sealed class Group1NonBetaSpec : Specification<CatalogItem>
{
    public Group1NonBetaSpec()
    {
        Query.Where(x => x.Group == 1).Where(x => x.Name != "Charlie");
    }
}

sealed class ExplicitIgnoredFiltersSpec(IEnumerable<string> keys) : Specification<CatalogItem>, ISpecification<CatalogItem>
{
    IEnumerable<string> ISpecification<CatalogItem>.IgnoredQueryFilters => keys;
}

sealed class ExplicitCriteriaReimplSpec : Specification<CatalogItem>, ISpecification<CatalogItem>
{
    public ExplicitCriteriaReimplSpec()
    {
        // Deliberately populate base with a different Where so bypassing explicit re-implementation would fail.
        Query.Where(x => x.Group == 999);
    }

    IEnumerable<WhereExpressionInfo<CatalogItem>> ISpecification<CatalogItem>.WhereExpressions
        => [new WhereExpressionInfo<CatalogItem>(x => x.Group == 2)];

    IEnumerable<SearchExpressionInfo<CatalogItem>> ISpecification<CatalogItem>.SearchCriterias
        => [new SearchExpressionInfo<CatalogItem>(x => x.Name, "B%", 4)];
}

class CustomBaseSpec : ISpecification<CatalogItem>
{
    public Dictionary<string, object> Items { get; } = [];
    public virtual IEnumerable<WhereExpressionInfo<CatalogItem>> WhereExpressions => [];
    public virtual IEnumerable<OrderExpressionInfo<CatalogItem>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<CatalogItem>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public virtual IEnumerable<SearchExpressionInfo<CatalogItem>> SearchCriterias => [];
    public IEnumerable<string> QueryTags => [];
    public int Take => -1;
    public int Skip => -1;
    public Func<IEnumerable<CatalogItem>, IEnumerable<CatalogItem>>? PostProcessingAction => null;
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public bool IsDistinct => false;
    public virtual IEnumerable<string> IgnoredQueryFilters => [];
    public IEnumerable<CatalogItem> Evaluate(IEnumerable<CatalogItem> entities) => entities;
    public bool IsSatisfiedBy(CatalogItem entity) => true;
    public PagedResult<CatalogItem> EvaluatePaged(IEnumerable<CatalogItem> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<CatalogItem> EvaluatePaged(IEnumerable<CatalogItem> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

sealed class CustomIgnoredFiltersSpec(IEnumerable<string> keys) : CustomBaseSpec
{
    public override IEnumerable<string> IgnoredQueryFilters => keys;
}

sealed class LeadingThenByCustomSpec : CustomBaseSpec
{
    public override IEnumerable<OrderExpressionInfo<CatalogItem>> OrderExpressions =>
    [
        OrderExpressionInfo<CatalogItem>.Create(x => x.Group, OrderTypeEnum.ThenBy),
        OrderExpressionInfo<CatalogItem>.Create(x => x.Name, OrderTypeEnum.OrderBy),
    ];
}

sealed class CustomCriteriaSpec(
    IEnumerable<WhereExpressionInfo<CatalogItem>> wheres,
    IEnumerable<SearchExpressionInfo<CatalogItem>> searches) : CustomBaseSpec
{
    public override IEnumerable<WhereExpressionInfo<CatalogItem>> WhereExpressions => wheres;
    public override IEnumerable<SearchExpressionInfo<CatalogItem>> SearchCriterias => searches;
}
