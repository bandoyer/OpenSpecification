// Self-checking EF Core SQL Server + In-Memory verification driver for #184:
// 1. IncludeEvaluator.Instance is a public static get-only property (not a mutable field) and evaluates EF Core Include/ThenInclude on SQL Server.
// 2. Specification<T>.HasItems and TryGetItem provide zero-allocation, non-mutating, thread-safe lookup on empty specs (plus populated, missing, null-key, and non-allocating Describe() on subclasses).
// 3. ISpecification<T>.Describe() delegates to Specification<T>.Describe(), formats custom ISpecification<T> and custom ISpecification<T, TResult> (direct and upcast) with null-safe non-enumerating counts, and throws ArgumentNullException on null.
// 4. InMemoryRepository<T> observes pre-canceled CancellationToken across all 16 read methods without evaluating the spec, avoids double EnsurePageable on PagedListAsync (preserving "PagedListAsync" operation name and custom evaluator overrides), and matches case-insensitive Id/<TypeName>Id keys with exact-match and Id-first precedence.
// 5. SpecificationEvaluator.GetQuery null query guard, SearchExpressionInfo<T> searchTerm ParamName, InMemorySpecificationEvaluator.EvaluatePaged grouped entity PostProcessingAction error naming EvaluatePaged, multi-clause SQL LIKE + span-based in-memory SearchMemoryEvaluator/SearchValidator parity, and entity builder null builder + Include(string)/TagWith(string) guards.
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;
using OpenSpecification.Testing;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User ID=sa;Password=P@ssword1;TrustServerCertificate=True;Encrypt=False;";
var csb = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString)
{
    InitialCatalog = "VerifySpecificationCoreApiPolish",
};

var options = new DbContextOptionsBuilder<PolishDbContext>()
    .UseSqlServer(csb.ConnectionString)
    .Options;

var failures = new List<string>();

await using (var setup = new PolishDbContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
    setup.Customers.AddRange(
        new Customer
        {
            Name = "Alice Anderson",
            City = "Oslo",
            Orders = [new Order { Code = "ORD-1", Items = [new OrderItem { Sku = "SKU-A" }] }],
        },
        new Customer
        {
            Name = "Bob Builder",
            City = "Bergen",
            Orders = [new Order { Code = "ORD-2", Items = [new OrderItem { Sku = "SKU-B" }] }],
        },
        new Customer
        {
            Name = "Cara Nordic",
            City = "Oslo",
            Orders = [new Order { Code = "ORD-3", Items = [new OrderItem { Sku = "SKU-C" }] }],
        });
    await setup.SaveChangesAsync();
}

try
{
    await VerifyIncludeEvaluatorInstanceAsync();
    VerifySpecificationItemsLookup();
    VerifyISpecificationDescribe();
    await VerifyInMemoryRepositoryParityAsync();
    await VerifyGuardsAndSearchParityAsync();
}
finally
{
    await using var teardown = new PolishDbContext(options);
    await teardown.Database.EnsureDeletedAsync();
}

if (failures.Count > 0)
{
    Console.WriteLine($"core-api-polish-and-guards: FAIL ({failures.Count} failures)");
    foreach (var f in failures)
    {
        Console.WriteLine($"  FAIL: {f}");
    }
    return 1;
}

Console.WriteLine("core-api-polish-and-guards: ALL PASS");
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

void CheckThrows<TException>(string label, Action action, string? expectedParamName = null, string? expectedMessageSubstring = null)
    where TException : Exception
{
    try
    {
        action();
        Check(label, false, $"expected {typeof(TException).Name}, threw nothing");
    }
    catch (TException ex)
    {
        var paramOk = expectedParamName is null || (ex is ArgumentException argEx && argEx.ParamName == expectedParamName);
        var msgOk = expectedMessageSubstring is null || ex.Message.Contains(expectedMessageSubstring, StringComparison.Ordinal);
        Check(label, paramOk && msgOk, $"got {ex.GetType().Name}(ParamName={(ex as ArgumentException)?.ParamName}, Message={ex.Message})");
    }
    catch (Exception ex)
    {
        Check(label, false, $"expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
    }
}

async Task CheckThrowsAsync<TException>(string label, Func<Task> action, string? expectedMessageSubstring = null)
    where TException : Exception
{
    try
    {
        await action();
        Check(label, false, $"expected {typeof(TException).Name}, threw nothing");
    }
    catch (TException ex)
    {
        var msgOk = expectedMessageSubstring is null || ex.Message.Contains(expectedMessageSubstring, StringComparison.Ordinal);
        Check(label, msgOk, $"got {ex.GetType().Name}: {ex.Message}");
    }
    catch (Exception ex)
    {
        Check(label, false, $"expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
    }
}

// 1. IncludeEvaluator.Instance read-only property + live EF Core SQL Server Include/ThenInclude
async Task VerifyIncludeEvaluatorInstanceAsync()
{
    var prop = typeof(IncludeEvaluator).GetProperty(nameof(IncludeEvaluator.Instance), BindingFlags.Public | BindingFlags.Static);
    var field = typeof(IncludeEvaluator).GetField(nameof(IncludeEvaluator.Instance), BindingFlags.Public | BindingFlags.Static);
    Check("include-evaluator-instance-property",
        prop is not null && prop.CanRead && !prop.CanWrite && field is null && prop.GetValue(null) is IncludeEvaluator,
        $"prop={prop is not null}, canRead={prop?.CanRead}, canWrite={prop?.CanWrite}, field={field is not null}");

    await using var db = new PolishDbContext(options);
    var spec = new Specification<Customer>();
    spec.Query.Where(c => c.City == "Oslo").Include(c => c.Orders).ThenInclude(o => o.Items).OrderBy(c => c.Name);
    var rows = await IncludeEvaluator.Instance.GetQuery(db.Customers.Where(c => c.City == "Oslo").OrderBy(c => c.Name), spec).ToListAsync();
    Check("include-evaluator-sql-hydration",
        rows.Count == 2 && rows[0].Orders.Count == 1 && rows[0].Orders[0].Items[0].Sku == "SKU-A"
        && rows[1].Orders.Count == 1 && rows[1].Orders[0].Items[0].Sku == "SKU-C",
        $"count={rows.Count}");
}

// 2. Non-allocating, non-mutating, thread-safe Items lookup on Specification<T>
void VerifySpecificationItemsLookup()
{
    var empty = new Specification<Customer>();
    var emptySub = new EmptyCustomerSubSpec();

    // Warm up JIT and type metadata cache before allocation check.
    _ = empty.HasItems;
    _ = empty.TryGetItem("missing", out _);
    _ = emptySub.HasItems;
    _ = emptySub.TryGetItem("missing", out _);
    _ = emptySub.Describe();

    var freshBuiltIn = new Specification<Customer>();
    var freshSub = new EmptyCustomerSubSpec();
    var before = GC.GetAllocatedBytesForCurrentThread();
    var h1 = freshBuiltIn.HasItems;
    var t1 = freshBuiltIn.TryGetItem("missing", out var v1);
    var h2 = freshSub.HasItems;
    var t2 = freshSub.TryGetItem("missing", out var v2);
    var after = GC.GetAllocatedBytesForCurrentThread();
    Check("items-empty-zero-alloc",
        !h1 && !t1 && v1 is null && !h2 && !t2 && v2 is null && after == before,
        $"allocated={after - before}");

    // Describe() on a normal Specification<T> subclass must leave _items unallocated.
    var subForDescribe = new EmptyCustomerSubSpec();
    var desc = subForDescribe.Describe();
    var beforeAfterDescribe = GC.GetAllocatedBytesForCurrentThread();
    var hAfter = subForDescribe.HasItems;
    var tAfter = subForDescribe.TryGetItem("k", out _);
    var afterAfterDescribe = GC.GetAllocatedBytesForCurrentThread();
    Check("items-describe-subclass-no-mutation",
        desc == "EmptyCustomerSubSpec: Where(1)" && !hAfter && !tAfter && afterAfterDescribe == beforeAfterDescribe,
        $"desc={desc}, alloc={afterAfterDescribe - beforeAfterDescribe}");

    // Populated lookup and missing key.
    empty.Items["tenant"] = 42;
    var foundOk = empty.TryGetItem("tenant", out var foundVal);
    var missingOk = empty.TryGetItem("other", out var missingVal);
    Check("items-populated-lookup",
        empty.HasItems && foundOk && Equals(foundVal, 42) && !missingOk && missingVal is null);

    // Null key throws ArgumentNullException("key") even when empty.
    CheckThrows<ArgumentNullException>("items-trygetitem-null-key-empty", () => freshBuiltIn.TryGetItem(null!, out _), "key");
    CheckThrows<ArgumentNullException>("items-trygetitem-null-key-populated", () => empty.TryGetItem(null!, out _), "key");

    // Concurrent reads on a shared empty spec never allocate or throw.
    var sharedEmpty = new Specification<Customer>();
    Parallel.For(0, 64, _i =>
    {
        if (sharedEmpty.HasItems || sharedEmpty.TryGetItem("k", out _))
        {
            throw new InvalidOperationException("Unexpected item found on empty spec.");
        }
    });
    Check("items-concurrent-empty-reads", !sharedEmpty.HasItems);

    // Explicit ISpecification<T>.Items re-implementations (independent, merging base.Items, seeding base.Items) honored by Describe().
    var reimplItems = new ReimplItemsSubSpec();
    Check("items-reimpl-describe", reimplItems.Describe() == "ReimplItemsSubSpec: Items(1)", reimplItems.Describe());

    var mergingItems = new ReimplMergingItemsSubSpec();
    Check("items-reimpl-merging-describe",
        mergingItems.Describe() == "ReimplMergingItemsSubSpec: Items(1)"
        && ((ISpecification<Customer>)mergingItems).Describe() == "ReimplMergingItemsSubSpec: Items(1)",
        mergingItems.Describe());

    var seedingItems = new ReimplSeedingItemsSubSpec();
    Check("items-reimpl-seeding-describe",
        seedingItems.Describe() == "ReimplSeedingItemsSubSpec: Items(1)"
        && ((ISpecification<Customer>)seedingItems).Describe() == "ReimplSeedingItemsSubSpec: Items(1)",
        seedingItems.Describe());
}

// 3. ISpecification<T>.Describe() extension
void VerifyISpecificationDescribe()
{
    CheckThrows<ArgumentNullException>("describe-extension-null-guard", () => ((ISpecification<Customer>)null!).Describe(), "specification");

    ISpecification<Customer> builtInEntity = Specification.For<Customer>(q => q.Where(c => c.Id > 0).OrderBy(c => c.Name).Take(5));
    Check("describe-extension-delegates-entity",
        builtInEntity.Describe() == ((Specification<Customer>)builtInEntity).Describe()
        && builtInEntity.Describe() == "Specification<Customer>: Where(1), OrderBy(1), Take(5)",
        builtInEntity.Describe());

    ISpecification<Customer> builtInProjectedUpcast = Specification.For<Customer, string>(q => q.Where(c => c.Id > 0).Select(c => c.Name).Distinct().OrderBy(n => n).Skip(1).Take(2));
    Check("describe-extension-delegates-projected-upcast",
        builtInProjectedUpcast.Describe() == "Specification<Customer, String>: Where(1), Select, Distinct, ResultOrderBy(1), ResultSkip(1), ResultTake(2)",
        builtInProjectedUpcast.Describe());

    ISpecification<Customer> customEntity = new CustomEntitySpec();
    Check("describe-extension-custom-entity",
        customEntity.Describe() == "CustomEntitySpec: Where(1), Search(1), Include(1), ThenInclude(1), IncludeString(1), OrderBy(1), Distinct, Skip(2), Take(3), PostProcessingAction(entity), AsNoTracking, AsSplitQuery, IgnoreQueryFilters, IgnoreQueryFilters(1), IgnoreAutoIncludes, TagWith(1), Items(1)",
        customEntity.Describe());

    ISpecification<Customer, string> customProjDirect = new CustomProjectedSpec();
    ISpecification<Customer> customProjUpcast = customProjDirect;
    const string expectedProj = "CustomProjectedSpec: Where(1), Select, Distinct, ResultOrderBy(1), ResultSkip(1), ResultTake(2), PostProcessingAction(result)";
    Check("describe-extension-custom-projected-direct", customProjDirect.Describe() == expectedProj, customProjDirect.Describe());
    Check("describe-extension-custom-projected-upcast", customProjUpcast.Describe() == expectedProj, customProjUpcast.Describe());

    ISpecification<Customer> customNulls = new CustomNullCollectionsSpec();
    Check("describe-extension-custom-null-collections", customNulls.Describe() == "CustomNullCollectionsSpec: (empty)", customNulls.Describe());

    var selectBacked = new CustomSelectBackedSpec();
    var selectDesc = ((ISpecification<Customer>)selectBacked).Describe();
    Check("describe-extension-custom-non-enumerating",
        selectDesc == "CustomSelectBackedSpec: OrderBy(2), TagWith(2)" && selectBacked.FactoryCalls == 0,
        $"desc={selectDesc}, calls={selectBacked.FactoryCalls}");

    var projSelectBacked = new CustomProjectedSelectBackedSpec();
    ISpecification<Customer, string> projSelectDirect = projSelectBacked;
    ISpecification<Customer> projSelectUpcast = projSelectBacked;
    var projDirectDesc = projSelectDirect.Describe();
    var projUpcastDesc = projSelectUpcast.Describe();
    Check("describe-extension-custom-projected-select-backed",
        projDirectDesc == "CustomProjectedSelectBackedSpec: Select, ResultOrderBy(2)"
        && projUpcastDesc == projDirectDesc,
        $"direct={projDirectDesc}, upcast={projUpcastDesc}");

    var projReadOnlyBacked = new CustomProjectedReadOnlyBackedSpec();
    ISpecification<Customer, string> projReadOnlyDirect = projReadOnlyBacked;
    ISpecification<Customer> projReadOnlyUpcast = projReadOnlyBacked;
    var projRoDirectDesc = projReadOnlyDirect.Describe();
    var projRoUpcastDesc = projReadOnlyUpcast.Describe();
    Check("describe-extension-custom-projected-non-enumerating",
        projRoDirectDesc == "CustomProjectedReadOnlyBackedSpec: Select, ResultOrderBy(2)"
        && projRoUpcastDesc == projRoDirectDesc
        && projReadOnlyBacked.OrderSequence.GetEnumeratorCalls == 0,
        $"direct={projRoDirectDesc}, upcast={projRoUpcastDesc}, enums={projReadOnlyBacked.OrderSequence.GetEnumeratorCalls}");

    var observedEmptyIncludes = new ObservedEmptyIncludes();
    ISpecification<Customer> emptyIncludesSpec = new CustomEmptyIncludesSpec(observedEmptyIncludes);
    var emptyIncludesDesc = emptyIncludesSpec.Describe();
    Check("describe-extension-custom-zero-includes-non-enumerating",
        emptyIncludesDesc == "CustomEmptyIncludesSpec: (empty)" && observedEmptyIncludes.GetEnumeratorCalls == 0,
        $"desc={emptyIncludesDesc}, calls={observedEmptyIncludes.GetEnumeratorCalls}");
}

// 4. InMemoryRepository<T> cancellation parity, single EnsurePageable, case-insensitive convention keys
async Task VerifyInMemoryRepositoryParityAsync()
{
    var customers = new List<Customer>
    {
        new() { Id = 1, Name = "Alice", City = "Oslo" },
        new() { Id = 2, Name = "Bob", City = "Bergen" },
    };
    var repo = new InMemoryRepository<Customer>(customers);
    var canceled = new CancellationToken(true);
    var filter = new PagingFilter { Page = 1, PageSize = 10 };

    var evalCount = 0;
    Func<bool> countEval = () => { evalCount++; return true; };
    var entitySpec = Specification.For<Customer>(q => q.Where(c => countEval() && c.Id > 0));
    var projSpec = Specification.For<Customer, string>(q => q.Where(c => countEval() && c.Id > 0).Select(c => c.Name));

    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-getbyid", () => repo.GetByIdAsync(1, canceled));
    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-first-entity", () => repo.FirstOrDefaultAsync(entitySpec, canceled));
    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-first-proj", () => repo.FirstOrDefaultAsync(projSpec, canceled));
    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-single-entity", () => repo.SingleOrDefaultAsync(entitySpec, canceled));
    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-single-proj", () => repo.SingleOrDefaultAsync(projSpec, canceled));
    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-list-all", () => repo.ListAsync(canceled));
    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-list-entity", () => repo.ListAsync(entitySpec, canceled));
    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-list-proj", () => repo.ListAsync(projSpec, canceled));
    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-count-all", () => repo.CountAsync(canceled));
    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-count-entity", () => repo.CountAsync(entitySpec, canceled));
    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-count-proj", () => repo.CountAsync(projSpec, canceled));
    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-any-all", () => repo.AnyAsync(canceled));
    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-any-entity", () => repo.AnyAsync(entitySpec, canceled));
    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-any-proj", () => repo.AnyAsync(projSpec, canceled));
    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-paged-entity", () => repo.PagedListAsync(entitySpec, filter, canceled));
    await CheckThrowsAsync<OperationCanceledException>("inmem-cancel-paged-proj", () => repo.PagedListAsync(projSpec, filter, canceled));
    Check("inmem-cancel-zero-spec-evaluations", evalCount == 0, $"evalCount={evalCount}");

    // Single EnsurePageable + operation name "PagedListAsync" + custom evaluator override preserved.
    var postSpec = Specification.For<Customer>(q => q.PostProcessingAction(xs => xs));
    await CheckThrowsAsync<NotSupportedException>("inmem-paged-postproc-opname", () => repo.PagedListAsync(postSpec, filter), "PagedListAsync");

    var countingEntitySpec = new CountingPostProcessingProbeSpec();
    var defaultPaged = await repo.PagedListAsync(countingEntitySpec, filter);
    var countingProjSpec = new CountingProjectedPostProcessingProbeSpec();
    var defaultProjPaged = await repo.PagedListAsync(countingProjSpec, filter);
    Check("inmem-paged-single-ensurepageable",
        defaultPaged.Items.Count == 2 && countingEntitySpec.PostProcessingReads == 1
        && defaultProjPaged.Items.Count == 2 && countingProjSpec.PostProcessingReads == 1,
        $"entityReads={countingEntitySpec.PostProcessingReads}, projReads={countingProjSpec.PostProcessingReads}");

    var customEval = new RecordingPagedEvaluator();
    var customRepo = new InMemoryRepository<Customer>(customers, evaluator: customEval);
    _ = await customRepo.PagedListAsync(Specification.For<Customer>(_ => { }), filter);
    _ = await customRepo.PagedListAsync(Specification.For<Customer, string>(q => q.Select(c => c.Name)), filter);
    Check("inmem-paged-custom-evaluator-override",
        customEval.EntityPagedCalls == 1 && customEval.ProjectedPagedCalls == 1,
        $"entity={customEval.EntityPagedCalls}, proj={customEval.ProjectedPagedCalls}");

    // Case-insensitive convention keys with exact-match and Id-first precedence.
    var upperIdRepo = new InMemoryRepository<UpperIdEntity>([new UpperIdEntity { ID = 7, Label = "seven" }]);
    Check("inmem-key-uppercase-id", (await upperIdRepo.GetByIdAsync(7))?.Label == "seven");

    var upperTypeIdRepo = new InMemoryRepository<UpperTypeIdEntity>([new UpperTypeIdEntity { UpperTypeIdEntityID = "K9", Label = "nine" }]);
    Check("inmem-key-uppercase-typename-id", (await upperTypeIdRepo.GetByIdAsync("K9"))?.Label == "nine");

    var bothCaseRepo = new InMemoryRepository<BothCaseIdEntity>([new BothCaseIdEntity { Id = 10, ID = 99 }]);
    Check("inmem-key-exact-id-preferred", (await bothCaseRepo.GetByIdAsync(10)) is not null && (await bothCaseRepo.GetByIdAsync(99)) is null);

    var idBeatsTypeIdRepo = new InMemoryRepository<LowerIdAndTypeIdEntity>([new LowerIdAndTypeIdEntity { id = 5, LowerIdAndTypeIdEntityId = 55 }]);
    Check("inmem-key-ci-id-beats-typename-id", (await idBeatsTypeIdRepo.GetByIdAsync(5)) is not null && (await idBeatsTypeIdRepo.GetByIdAsync(55)) is null);
}

// 5. Missing guards, SearchExtension SQL Server + Span in-memory parity, entity builder guards
async Task VerifyGuardsAndSearchParityAsync()
{
    var entitySpec = Specification.For<Customer>(q => q.Where(c => c.Id > 0));
    var projSpec = Specification.For<Customer, string>(q => q.Select(c => c.Name));
    CheckThrows<ArgumentNullException>("speceval-getquery-null-query-entity",
        () => SpecificationEvaluator.Default.GetQuery((IQueryable<Customer>)null!, entitySpec), "query");
    CheckThrows<ArgumentNullException>("speceval-getquery-null-query-proj",
        () => SpecificationEvaluator.Default.GetQuery((IQueryable<Customer>)null!, projSpec), "query");

    CheckThrows<ArgumentException>("searchinfo-null-term-paramname",
        () => _ = new SearchExpressionInfo<Customer>(c => c.Name, null!), "searchTerm");
    CheckThrows<ArgumentException>("searchinfo-empty-term-paramname",
        () => _ = new SearchExpressionInfo<Customer>(c => c.Name, ""), "searchTerm");

    var groupedEntityPostSpec = new Specification<Customer, string>();
    groupedEntityPostSpec.Query.PostProcessingAction(xs => xs);
    groupedEntityPostSpec.Query.GroupBy(c => c.City).Select(g => g.Key);
    CheckThrows<NotSupportedException>("inmem-evalpaged-grouped-entity-postproc",
        () => InMemorySpecificationEvaluator.Default.EvaluatePaged(Array.Empty<Customer>(), groupedEntityPostSpec, new PagingFilter()),
        expectedMessageSubstring: "EvaluatePaged");

    // Multi-clause OR-group and multi-group Search parity between EF Core SQL Server and in-memory Span SearchMemoryEvaluator/SearchValidator.
    var searchSpec = new Specification<Customer>();
    searchSpec.Query
        .Search(c => c.Name, "%Alice%", group: 1)
        .Search(c => c.Name, "%Cara%", group: 1)
        .Search(c => c.City, "%Osl%", group: 2)
        .Search(c => c.City, "%Ber%", group: 2)
        .OrderBy(c => c.Name);

    await using var db = new PolishDbContext(options);
    var sqlNames = (await SpecificationEvaluator.Default.GetQuery(db.Customers, searchSpec).ToListAsync()).Select(c => c.Name).ToArray();
    var allCustomers = await db.Customers.AsNoTracking().ToListAsync();
    var memNames = searchSpec.Evaluate(allCustomers).Select(c => c.Name).ToArray();
    var valNames = allCustomers.Where(searchSpec.IsSatisfiedBy).OrderBy(c => c.Name).Select(c => c.Name).ToArray();
    Check("search-sql-inmemory-validator-parity",
        sqlNames.SequenceEqual(["Alice Anderson", "Cara Nordic"])
        && memNames.SequenceEqual(sqlNames)
        && valNames.SequenceEqual(sqlNames),
        $"sql=[{string.Join(",", sqlNames)}], mem=[{string.Join(",", memNames)}], val=[{string.Join(",", valNames)}]");

    // Entity builder null builder guards (both condition: true and condition: false).
    ISpecificationBuilder<Customer> nullB = null!;
    ISpecificationBuilder<Customer, string> nullPB = null!;
    IOrderedSpecificationBuilder<Customer> nullOB = null!;
    IOrderedSpecificationBuilder<Customer, string> nullOPB = null!;
    IIncludableSpecificationBuilder<Customer, List<Order>> nullIB = null!;
    IIncludableSpecificationBuilder<Customer, string, List<Order>> nullIPB = null!;
    IIncludableSpecificationBuilder<Customer, Order> nullSingleIB = null!;
    IIncludableSpecificationBuilder<Customer, string, Order> nullSingleIPB = null!;

    CheckThrows<ArgumentNullException>("builder-null-where", () => nullB.Where(c => c.Id > 0, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-where-proj", () => nullPB.Where(c => c.Id > 0, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-search", () => nullB.Search(c => c.Name, "%a%", false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-search-proj", () => nullPB.Search(c => c.Name, "%a%", false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-orderby", () => nullB.OrderBy(c => c.Id, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-orderby-proj", () => nullPB.OrderBy(c => c.Id, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-thenby", () => nullOB.ThenBy(c => c.Name, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-thenby-proj", () => nullOPB.ThenBy(c => c.Name, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-include-str", () => nullB.Include("Orders", false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-include-str-proj", () => nullPB.Include("Orders", false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-include-expr", () => nullB.Include(c => c.Orders, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-include-expr-proj", () => nullPB.Include(c => c.Orders, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-theninclude-enum", () => nullIB.ThenInclude(o => o.Items, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-theninclude-enum-proj", () => nullIPB.ThenInclude(o => o.Items, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-theninclude-ref", () => nullSingleIB.ThenInclude(o => o.Items, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-theninclude-ref-proj", () => nullSingleIPB.ThenInclude(o => o.Items, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-distinct", () => nullB.Distinct(false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-distinct-proj", () => nullPB.Distinct(false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-skip", () => nullB.Skip(1, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-skip-proj", () => nullPB.Skip(1, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-take", () => nullB.Take(1, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-take-proj", () => nullPB.Take(1, false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-postproc", () => nullB.PostProcessingAction(xs => xs), "builder");
    CheckThrows<ArgumentNullException>("builder-null-postproc-proj", () => nullPB.PostProcessingAction(xs => xs), "builder");
    CheckThrows<ArgumentNullException>("builder-null-ignoreqf", () => nullB.IgnoreQueryFilters(false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-ignoreqf-named", () => nullB.IgnoreQueryFilters(false, "SoftDelete"), "builder");
    CheckThrows<ArgumentNullException>("builder-null-ignoreauto", () => nullB.IgnoreAutoIncludes(false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-split", () => nullB.AsSplitQuery(false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-notracking", () => nullB.AsNoTracking(false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-notrackingid", () => nullB.AsNoTrackingWithIdentityResolution(false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-tracking", () => nullB.AsTracking(false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-tagwith", () => nullB.TagWith("t", false), "builder");
    CheckThrows<ArgumentNullException>("builder-null-applycriteria", () => nullB.ApplyCriteria(entitySpec, false), "builder");

    // Include(string) and TagWith(string) null/whitespace guards (and condition: false no-ops).
    var s = new Specification<Customer>();
    CheckThrows<ArgumentNullException>("builder-include-str-null", () => s.Query.Include((string)null!), "includeString");
    CheckThrows<ArgumentException>("builder-include-str-whitespace", () => s.Query.Include("   "), "includeString");
    CheckThrows<ArgumentNullException>("builder-tagwith-null", () => s.Query.TagWith(null!), "tag");
    CheckThrows<ArgumentException>("builder-tagwith-whitespace", () => s.Query.TagWith("   "), "tag");
    s.Query.Include((string)null!, false).Include(" ", false).TagWith(null!, false).TagWith(" ", false);
    Check("builder-include-tagwith-false-condition-noop", !s.IncludeStrings.Any() && !s.QueryTags.Any());
}

public sealed class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string City { get; set; } = "";
    public List<Order> Orders { get; set; } = [];
}

public sealed class Order
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public int CustomerId { get; set; }
    public List<OrderItem> Items { get; set; } = [];
}

public sealed class OrderItem
{
    public int Id { get; set; }
    public string Sku { get; set; } = "";
    public int OrderId { get; set; }
}

public sealed class PolishDbContext(DbContextOptions<PolishDbContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
}

public sealed class EmptyCustomerSubSpec : Specification<Customer>
{
    public EmptyCustomerSubSpec() => Query.Where(c => c.Id > 0);
}

public sealed class ReimplItemsSubSpec : Specification<Customer>, ISpecification<Customer>
{
    private readonly Dictionary<string, object> _customItems = new() { ["reimpl"] = 1 };
    Dictionary<string, object> ISpecification<Customer>.Items => _customItems;
}

public sealed class ReimplMergingItemsSubSpec : Specification<Customer>, ISpecification<Customer>
{
    Dictionary<string, object> ISpecification<Customer>.Items => new(base.Items) { ["tenant"] = 1 };
}

public sealed class ReimplSeedingItemsSubSpec : Specification<Customer>, ISpecification<Customer>
{
    Dictionary<string, object> ISpecification<Customer>.Items
    {
        get
        {
            var items = base.Items;
            items.TryAdd("tenant", 1);
            return items;
        }
    }
}

public sealed class CustomEntitySpec : ISpecification<Customer>
{
    public Dictionary<string, object> Items { get; } = new() { ["k"] = 1 };
    public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [new(c => c.Id > 0)];
    public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [OrderExpressionInfo<Customer>.Create(c => c.Name, OrderTypeEnum.OrderBy)];
    public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions =>
        [IncludeExpressionInfo<Customer>.Include(c => c.Orders), IncludeExpressionInfo<Customer>.ThenIncludeAfterEnumerable<Order, List<OrderItem>>(o => o.Items)];
    public IEnumerable<string> IncludeStrings => ["Orders"];
    public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [new(c => c.Name, "%A%")];
    public int Take => 3;
    public int Skip => 2;
    public Func<IEnumerable<Customer>, IEnumerable<Customer>>? PostProcessingAction => xs => xs;
    public IEnumerable<string> QueryTags => ["tag1"];
    public bool AsTracking => false;
    public bool AsNoTracking => true;
    public bool AsSplitQuery => true;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => true;
    public bool IgnoreAutoIncludes => true;
    public IEnumerable<string> IgnoredQueryFilters => ["SoftDelete"];
    public bool IsDistinct => true;
    public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    public bool IsSatisfiedBy(Customer entity) => SpecificationValidator.Default.IsValid(entity, this);
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
}

public sealed class CustomProjectedSpec : ISpecification<Customer, string>
{
    public Expression<Func<Customer, string>>? Selector => c => c.Name;
    public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
    public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => xs => xs;
    Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
    public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [OrderExpressionInfo<string>.Create(s => s, OrderTypeEnum.OrderBy)];
    public int ResultSkip => 1;
    public int ResultTake => 2;
    public bool IsGrouped => false;
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [new(c => c.Id > 0)];
    public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public bool IsDistinct => true;
    public IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    IEnumerable<Customer> ISpecification<Customer>.Evaluate(IEnumerable<Customer> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, (ISpecification<Customer>)this);
    public bool IsSatisfiedBy(Customer entity) => SpecificationValidator.Default.IsValid(entity, this);
    public PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
    PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Customer>)this, filter);
    PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Customer>)this, filter, settings);
}

public sealed class CustomNullCollectionsSpec : ISpecification<Customer>
{
    public Dictionary<string, object> Items => null!;
    public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => null!;
    public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => null!;
    public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => null!;
    public IEnumerable<string> IncludeStrings => null!;
    public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => null!;
    public int Take => -1;
    public int Skip => -1;
    public Func<IEnumerable<Customer>, IEnumerable<Customer>>? PostProcessingAction => null;
    public IEnumerable<string> QueryTags => null!;
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<string> IgnoredQueryFilters => null!;
    public bool IsDistinct => false;
    public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => entities;
    public bool IsSatisfiedBy(Customer entity) => true;
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
}

public sealed class CustomSelectBackedSpec : ISpecification<Customer>
{
    public int FactoryCalls { get; private set; }
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions =>
        new[] { OrderTypeEnum.OrderBy, OrderTypeEnum.ThenBy }.Select(t => { FactoryCalls++; return OrderExpressionInfo<Customer>.Create(c => c.Id, t); });
    public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public Func<IEnumerable<Customer>, IEnumerable<Customer>>? PostProcessingAction => null;
    public IEnumerable<string> QueryTags =>
        new[] { "a", "b" }.Select(t => { FactoryCalls++; return t; });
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
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
}

public sealed class ReadOnlyCountOnly<TItem>(int count) : IReadOnlyCollection<TItem>
{
    public int Count => count;
    public int GetEnumeratorCalls { get; private set; }
    public IEnumerator<TItem> GetEnumerator() { GetEnumeratorCalls++; throw new InvalidOperationException("ENUMERATED"); }
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class CustomProjectedReadOnlyBackedSpec : ISpecification<Customer, string>
{
    public ReadOnlyCountOnly<OrderExpressionInfo<string>> OrderSequence { get; } = new(2);
    public Expression<Func<Customer, string>>? Selector => c => c.Name;
    public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
    public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
    Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
    public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => OrderSequence;
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public bool IsDistinct => false;
    public IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => [];
    IEnumerable<Customer> ISpecification<Customer>.Evaluate(IEnumerable<Customer> entities) => entities;
    public bool IsSatisfiedBy(Customer entity) => true;
    public PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
    PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Customer>)this, filter);
    PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Customer>)this, filter, settings);
}

public sealed class CustomProjectedSelectBackedSpec : ISpecification<Customer, string>
{
    public int FactoryCalls { get; private set; }
    public Expression<Func<Customer, string>>? Selector => c => c.Name;
    public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
    public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
    Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
    public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions =>
        new[] { OrderTypeEnum.OrderBy, OrderTypeEnum.ThenBy }.Select(t => { FactoryCalls++; return OrderExpressionInfo<string>.Create(s => s, t); });
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public bool IsDistinct => false;
    public IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    IEnumerable<Customer> ISpecification<Customer>.Evaluate(IEnumerable<Customer> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, (ISpecification<Customer>)this);
    public bool IsSatisfiedBy(Customer entity) => SpecificationValidator.Default.IsValid(entity, this);
    public PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
    PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Customer>)this, filter);
    PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Customer>)this, filter, settings);
}

public sealed class ObservedEmptyIncludes : List<IncludeExpressionInfo<Customer>>, IEnumerable<IncludeExpressionInfo<Customer>>
{
    public int GetEnumeratorCalls { get; private set; }
    IEnumerator<IncludeExpressionInfo<Customer>> IEnumerable<IncludeExpressionInfo<Customer>>.GetEnumerator()
    {
        GetEnumeratorCalls++;
        return base.GetEnumerator();
    }
}

public sealed class CustomEmptyIncludesSpec(IEnumerable<IncludeExpressionInfo<Customer>> includes) : ISpecification<Customer>
{
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => includes;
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
    public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => entities;
    public bool IsSatisfiedBy(Customer entity) => true;
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
}

public sealed class CountingPostProcessingProbeSpec : Specification<Customer>, ISpecification<Customer>
{
    public int PostProcessingReads { get; private set; }
    Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction
    {
        get
        {
            PostProcessingReads++;
            return null;
        }
    }
}

public sealed class CountingProjectedPostProcessingProbeSpec : Specification<Customer, string>, ISpecification<Customer>
{
    public CountingProjectedPostProcessingProbeSpec() => Query.Select(c => c.Name);
    public int PostProcessingReads { get; private set; }
    Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction
    {
        get
        {
            PostProcessingReads++;
            return null;
        }
    }
}

public sealed class RecordingPagedEvaluator : InMemorySpecificationEvaluator
{
    public int EntityPagedCalls { get; private set; }
    public int ProjectedPagedCalls { get; private set; }

    public override PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter, PaginationSettings settings)
    {
        EntityPagedCalls++;
        return base.EvaluatePaged(source, specification, filter, settings);
    }

    public override PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter, PaginationSettings settings)
    {
        ProjectedPagedCalls++;
        return base.EvaluatePaged(source, specification, filter, settings);
    }
}

public sealed class UpperIdEntity
{
    public int ID { get; set; }
    public string Label { get; set; } = "";
}

public sealed class UpperTypeIdEntity
{
    public string UpperTypeIdEntityID { get; set; } = "";
    public string Label { get; set; } = "";
}

public sealed class BothCaseIdEntity
{
    public int Id { get; set; }
    public int ID { get; set; }
}

public sealed class LowerIdAndTypeIdEntity
{
    public int id { get; set; }
    public int LowerIdAndTypeIdEntityId { get; set; }
}
