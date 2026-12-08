// Self-checking EF Core + In-Memory verification driver for #183:
// 1. DistinctEvaluator on cross-entity (CrossEntityCustomSpec, CrossEntityHybridSpec) and hybrid
//    (HybridProjectionPostSpec) specifications across In-Memory and EF Core SQL Server.
// 2. PostProcessingGuard and BulkSpecificationGuard parity across named Specification<T>, upcast
//    Specification<T, TResult>, custom, hybrid, and cross-entity specifications (0 SQL, 0 enumerations, 0 deletions).
// 3. InMemoryRepository<T> grouped CountAsync, AnyAsync, and PagedListAsync parity with EF Core RepositoryBase<T>
//    (non-distinct, distinct with colliding projections, single/multiple Having, Having eliminating all groups,
//    group Skip/Take ignored by Count/Any, empty source, throwing Select selector not invoked on non-distinct Count/Any,
//    and invalid grouped spec fail-fast).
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
    InitialCatalog = "VerifySpecificationAotGuardsDistinctInMemory",
};

var interceptor = new SqlCountingInterceptor();
var options = new DbContextOptionsBuilder<AuditDbContext>()
    .UseSqlServer(builder.ConnectionString)
    .AddInterceptors(interceptor)
    .Options;

var failures = new List<string>();

await using (var setup = new AuditDbContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
}

try
{
    await VerifyDistinctCrossEntityAndHybridAsync();
    await VerifyGuardsParityAsync();
    await VerifyGroupedInMemoryParityAsync();
}
finally
{
    await using var teardown = new AuditDbContext(options);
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

Console.WriteLine("aot-guards-distinct-inmemory: ALL PASS");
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
    await using var db = new AuditDbContext(options);
    db.Orders.RemoveRange(db.Orders);
    db.Customers.RemoveRange(db.Customers);
    await db.SaveChangesAsync();

    db.Customers.AddRange(
        new Customer { Name = "Ada", City = "London" },
        new Customer { Name = "Ada", City = "Paris" },
        new Customer { Name = "Grace", City = "NewYork" });

    // Categories:
    //   "Books"   -> 2 orders (10, 20)   sum=30
    //   "Games"   -> 2 orders (15, 25)   sum=40  (same Count()=2 as Books!)
    //   "Music"   -> 1 order  (50)       sum=50
    //   "Archive" -> 1 order  (5)        sum=5   (Region = "South")
    db.Orders.AddRange(
        new Order { Region = "North", Category = "Books", Amount = 10 },
        new Order { Region = "North", Category = "Books", Amount = 20 },
        new Order { Region = "North", Category = "Games", Amount = 15 },
        new Order { Region = "North", Category = "Games", Amount = 25 },
        new Order { Region = "North", Category = "Music", Amount = 50 },
        new Order { Region = "South", Category = "Archive", Amount = 5 });

    await db.SaveChangesAsync();
}

async Task VerifyDistinctCrossEntityAndHybridAsync()
{
    await ResetAndSeedAsync();

    var ada = new Customer { Id = 1, Name = "Ada", City = "London" };
    var grace = new Customer { Id = 2, Name = "Grace", City = "NewYork" };
    var duplicatedInMemory = new List<Customer> { ada, ada, grace };

    // 1. CrossEntityCustomSpec: ISpecification<Customer>, ISpecification<Product, string> with IsDistinct=true
    var crossCustom = new CrossEntityCustomSpec(isDistinct: true, hasProductPostProcessing: false);
    var crossCustomInMem = DistinctEvaluator.Instance.Evaluate(duplicatedInMemory, (ISpecification<Customer>)crossCustom).ToList();
    Check("distinct-cross-custom-inmemory", crossCustomInMem.Count == 2, $"count={crossCustomInMem.Count}");

    var crossCustomExpr = DistinctEvaluator.Instance.GetQuery(duplicatedInMemory.AsQueryable(), (ISpecification<Customer>)crossCustom).Expression.ToString();
    Check("distinct-cross-custom-getquery-expr", crossCustomExpr.Contains(".Distinct()", StringComparison.Ordinal), crossCustomExpr);

    // 2. CrossEntityHybridSpec: Specification<Customer>, ISpecification<Product, string> with IsDistinct=true
    var crossHybrid = new CrossEntityHybridSpec(isDistinct: true, hasProductPostProcessing: false);
    var crossHybridInMem = DistinctEvaluator.Instance.Evaluate(duplicatedInMemory, crossHybrid).ToList();
    Check("distinct-cross-hybrid-inmemory", crossHybridInMem.Count == 2, $"count={crossHybridInMem.Count}");

    var crossHybridExpr = DistinctEvaluator.Instance.GetQuery(duplicatedInMemory.AsQueryable(), crossHybrid).Expression.ToString();
    Check("distinct-cross-hybrid-getquery-expr", crossHybridExpr.Contains(".Distinct()", StringComparison.Ordinal), crossHybridExpr);

    // 3. HybridProjectionPostSpec: Specification<Customer>, ISpecification<Customer, string> with IsDistinct=true
    var hybridProj = new HybridProjectionPostSpec(isDistinct: true, hasProjectionPostProcessing: false);
    var hybridUpcastInMem = DistinctEvaluator.Instance.Evaluate(duplicatedInMemory, (ISpecification<Customer>)hybridProj).ToList();
    Check("distinct-hybrid-proj-skips-entity-inmemory", hybridUpcastInMem.Count == 3, $"count={hybridUpcastInMem.Count}");

    var hybridUpcastExpr = DistinctEvaluator.Instance.GetQuery(duplicatedInMemory.AsQueryable(), (ISpecification<Customer>)hybridProj).Expression.ToString();
    Check("distinct-hybrid-proj-skips-entity-getquery-expr", !hybridUpcastExpr.Contains(".Distinct()", StringComparison.Ordinal), hybridUpcastExpr);

    var hybridProjectedInMem = InMemorySpecificationEvaluator.Default.Evaluate(duplicatedInMemory, (ISpecification<Customer, string>)hybridProj).ToList();
    Check("distinct-hybrid-proj-post-projection-inmemory",
        hybridProjectedInMem.SequenceEqual(["Ada", "Grace"]),
        $"items=[{string.Join(",", hybridProjectedInMem)}]");

    // 4. EF Core SQL Server checks
    await using var db = new AuditDbContext(options);
    var crossCustomSql = SpecificationEvaluator.Default.GetQuery(db.Customers.AsQueryable(), (ISpecification<Customer>)crossCustom).ToQueryString();
    Check("distinct-cross-custom-sql", crossCustomSql.Contains("SELECT DISTINCT", StringComparison.OrdinalIgnoreCase), "SQL contains SELECT DISTINCT");

    var crossHybridSql = SpecificationEvaluator.Default.GetQuery(db.Customers.AsQueryable(), (ISpecification<Customer>)crossHybrid).ToQueryString();
    Check("distinct-cross-hybrid-sql", crossHybridSql.Contains("SELECT DISTINCT", StringComparison.OrdinalIgnoreCase), "SQL contains SELECT DISTINCT");

    var hybridEntitySql = SpecificationEvaluator.Default.GetQuery(db.Customers.AsQueryable(), (ISpecification<Customer>)hybridProj).ToQueryString();
    Check("distinct-hybrid-proj-upcast-no-entity-distinct-sql", !hybridEntitySql.Contains("SELECT DISTINCT", StringComparison.OrdinalIgnoreCase), "Upcast SQL omits entity DISTINCT");

    var hybridProjectedSql = SpecificationEvaluator.Default.GetQuery(db.Customers.AsQueryable(), (ISpecification<Customer, string>)hybridProj).ToQueryString();
    var hybridProjectedRows = await SpecificationEvaluator.Default.GetQuery(db.Customers.AsQueryable(), (ISpecification<Customer, string>)hybridProj).OrderBy(x => x).ToListAsync();
    Check("distinct-hybrid-proj-sql-and-rows",
        hybridProjectedSql.Contains("SELECT DISTINCT", StringComparison.OrdinalIgnoreCase) && hybridProjectedRows.SequenceEqual(["Ada", "Grace"]),
        $"rows=[{string.Join(",", hybridProjectedRows)}]");
}

async Task VerifyGuardsParityAsync()
{
    await ResetAndSeedAsync();

    var namedEntityOk = new NamedEntitySpec();
    var namedEntityPost = new NamedEntityPostSpec();
    var namedProjOk = new NamedProjectionSpec();
    var namedProjPost = new NamedProjectionPostSpec();
    var reimplProjPost = new ReimplementedProjectionPostSpec();
    var dualProjPost = new DoubleProjectionPostSpec();
    var customProjPost = new CustomProjectionPostSpec();
    var hybridProjPost = new HybridProjectionPostSpec(isDistinct: false, hasProjectionPostProcessing: true);
    var hybridProjNoPost = new HybridProjectionPostSpec(isDistinct: false, hasProjectionPostProcessing: false);
    var crossCustom = new CrossEntityCustomSpec(isDistinct: false, hasProductPostProcessing: true);
    var crossHybrid = new CrossEntityHybridSpec(isDistinct: false, hasProductPostProcessing: true);

    var counting = new CountingEnumerable<Customer>([new Customer { Id = 1, Name = "Ada", City = "London" }]);
    var filter = new PagingFilter { Page = 1, PageSize = 10 };

    // In-memory EvaluatePaged fail-fast (0 enumerations)
    void AssertEvaluatePagedThrows(string label, ISpecification<Customer> spec, string expectedTypeName)
    {
        var before = counting.EnumerationCount;
        try
        {
            _ = InMemorySpecificationEvaluator.Default.EvaluatePaged(counting, spec, filter);
            Check(label, false, "did not throw");
        }
        catch (NotSupportedException ex)
        {
            Check(label,
                ex.Message.Contains(expectedTypeName, StringComparison.Ordinal) && counting.EnumerationCount == before,
                $"enumerations={counting.EnumerationCount - before}, msg={ex.Message}");
        }
    }

    AssertEvaluatePagedThrows("guard-evalpaged-named-entity-post", namedEntityPost, nameof(NamedEntityPostSpec));
    AssertEvaluatePagedThrows("guard-evalpaged-upcast-named-proj-post", namedProjPost, nameof(NamedProjectionPostSpec));
    AssertEvaluatePagedThrows("guard-evalpaged-upcast-reimpl-proj-post", reimplProjPost, nameof(ReimplementedProjectionPostSpec));
    AssertEvaluatePagedThrows("guard-evalpaged-upcast-dual-proj-post", dualProjPost, nameof(DoubleProjectionPostSpec));
    AssertEvaluatePagedThrows("guard-evalpaged-upcast-custom-proj-post", customProjPost, nameof(CustomProjectionPostSpec));
    AssertEvaluatePagedThrows("guard-evalpaged-upcast-hybrid-proj-post", hybridProjPost, nameof(HybridProjectionPostSpec));

    // Named without PostProcessingAction and CrossEntity specs succeed on EvaluatePaged
    Check("guard-evalpaged-named-entity-ok",
        InMemorySpecificationEvaluator.Default.EvaluatePaged(counting, namedEntityOk, filter).Items.Count == 1,
        "named entity ok");
    Check("guard-evalpaged-upcast-named-proj-ok",
        InMemorySpecificationEvaluator.Default.EvaluatePaged(counting, (ISpecification<Customer>)namedProjOk, filter).Items.Count == 1,
        "upcast named proj ok");
    Check("guard-evalpaged-cross-custom-ok",
        InMemorySpecificationEvaluator.Default.EvaluatePaged(counting, (ISpecification<Customer>)crossCustom, filter).Items.Count == 1,
        "cross-entity custom ok");
    Check("guard-evalpaged-cross-hybrid-ok",
        InMemorySpecificationEvaluator.Default.EvaluatePaged(counting, (ISpecification<Customer>)crossHybrid, filter).Items.Count == 1,
        "cross-entity hybrid ok");

    // InMemoryRepository fail-fast on unsupported paths and bulk ops
    var memRepo = new InMemoryRepository<Customer>([new Customer { Id = 1, Name = "Ada", City = "London" }]);

    async Task AssertThrowsZeroSqlAsync(string label, Func<Task> action, string expectedTypeName, bool checkSql)
    {
        var sqlBefore = interceptor.CommandCount;
        try
        {
            await action();
            Check(label, false, "did not throw");
        }
        catch (NotSupportedException ex)
        {
            var sqlDelta = interceptor.CommandCount - sqlBefore;
            Check(label,
                ex.Message.Contains(expectedTypeName, StringComparison.Ordinal) && (!checkSql || sqlDelta == 0),
                $"sqlDelta={sqlDelta}, msg={ex.Message}");
        }
    }

    await AssertThrowsZeroSqlAsync("guard-inmem-count-hybrid-post", () => memRepo.CountAsync((ISpecification<Customer>)hybridProjPost), nameof(HybridProjectionPostSpec), false);
    await AssertThrowsZeroSqlAsync("guard-inmem-any-custom-post", () => memRepo.AnyAsync((ISpecification<Customer>)customProjPost), nameof(CustomProjectionPostSpec), false);
    await AssertThrowsZeroSqlAsync("guard-inmem-first-upcast-proj-post", () => memRepo.FirstOrDefaultAsync((ISpecification<Customer>)namedProjPost), nameof(NamedProjectionPostSpec), false);
    await AssertThrowsZeroSqlAsync("guard-inmem-count-reimpl-proj-post", () => memRepo.CountAsync((ISpecification<Customer>)reimplProjPost), nameof(ReimplementedProjectionPostSpec), false);
    await AssertThrowsZeroSqlAsync("guard-inmem-count-dual-proj-post", () => memRepo.CountAsync((ISpecification<Customer>)dualProjPost), nameof(DoubleProjectionPostSpec), false);
    await AssertThrowsZeroSqlAsync("guard-inmem-bulk-delete-hybrid-nopost", () => memRepo.DeleteRangeAsync((ISpecification<Customer>)hybridProjNoPost), nameof(HybridProjectionPostSpec), false);
    await AssertThrowsZeroSqlAsync("guard-inmem-bulk-execdelete-named-proj", () => memRepo.ExecuteDeleteAsync((ISpecification<Customer>)namedProjOk), nameof(NamedProjectionSpec), false);
    Check("guard-inmem-no-deletions-after-rejected-bulk", (await memRepo.CountAsync()) == 1, $"remaining={await memRepo.CountAsync()}");

    // EF Core RepositoryBase<Customer> fail-fast with 0 SQL and 0 deletions
    await using (var db = new AuditDbContext(options))
    {
        var repo = new CustomerRepository(db);
        await AssertThrowsZeroSqlAsync("guard-ef-first-named-entity-post", () => repo.FirstOrDefaultAsync(namedEntityPost), nameof(NamedEntityPostSpec), true);
        await AssertThrowsZeroSqlAsync("guard-ef-count-upcast-proj-post", () => repo.CountAsync((ISpecification<Customer>)namedProjPost), nameof(NamedProjectionPostSpec), true);
        await AssertThrowsZeroSqlAsync("guard-ef-count-reimpl-proj-post", () => repo.CountAsync((ISpecification<Customer>)reimplProjPost), nameof(ReimplementedProjectionPostSpec), true);
        await AssertThrowsZeroSqlAsync("guard-ef-count-dual-proj-post", () => repo.CountAsync((ISpecification<Customer>)dualProjPost), nameof(DoubleProjectionPostSpec), true);
        await AssertThrowsZeroSqlAsync("guard-ef-any-custom-post", () => repo.AnyAsync((ISpecification<Customer>)customProjPost), nameof(CustomProjectionPostSpec), true);
        await AssertThrowsZeroSqlAsync("guard-ef-any-hybrid-post", () => repo.AnyAsync((ISpecification<Customer>)hybridProjPost), nameof(HybridProjectionPostSpec), true);
        await AssertThrowsZeroSqlAsync("guard-ef-execdelete-hybrid-nopost", () => repo.ExecuteDeleteAsync((ISpecification<Customer>)hybridProjNoPost), nameof(HybridProjectionPostSpec), true);
        await AssertThrowsZeroSqlAsync("guard-ef-deleterange-named-proj", () => repo.DeleteRangeAsync((ISpecification<Customer>)namedProjOk), nameof(NamedProjectionSpec), true);

        // Cross-entity specs succeed on Customer queries and bulk ops
        Check("guard-ef-cross-custom-count-ok", (await repo.CountAsync((ISpecification<Customer>)crossCustom)) == 3, "cross-custom count=3");
        Check("guard-ef-cross-hybrid-any-ok", await repo.AnyAsync((ISpecification<Customer>)crossHybrid), "cross-hybrid any=true");

        var deleted = await repo.ExecuteDeleteAsync((ISpecification<Customer>)crossHybrid);
        Check("guard-ef-cross-hybrid-execdelete-ok", deleted == 3, $"deleted={deleted}");
    }

    // Re-seed and verify CrossEntityCustomSpec works on DeleteRangeAsync too
    await ResetAndSeedAsync();
    await using (var db = new AuditDbContext(options))
    {
        var repo = new CustomerRepository(db);
        await repo.DeleteRangeAsync((ISpecification<Customer>)crossCustom);
        var remaining = await db.Customers.CountAsync();
        Check("guard-ef-cross-custom-deleterange-ok", remaining == 0, $"remaining={remaining}");
    }
}

async Task VerifyGroupedInMemoryParityAsync()
{
    await ResetAndSeedAsync();

    await using var db = new AuditDbContext(options);
    var seededOrders = await db.Orders.AsNoTracking().ToListAsync();
    var efRepo = new OrderRepository(db);
    var memRepo = new InMemoryRepository<Order>(seededOrders);
    var emptyMemRepo = new InMemoryRepository<Order>([]);
    var pageFilter = new PagingFilter { Page = 1, PageSize = 10 };

    async Task CompareGroupedAsync<TResult>(string label, ISpecification<Order, TResult> spec, int expectedCount, bool expectedAny, bool checkPaged = true)
    {
        var efCount = await efRepo.CountAsync(spec);
        var memCount = await memRepo.CountAsync(spec);
        var efAny = await efRepo.AnyAsync(spec);
        var memAny = await memRepo.AnyAsync(spec);

        Check($"{label}-count", efCount == expectedCount && memCount == expectedCount, $"ef={efCount}, mem={memCount}, expected={expectedCount}");
        Check($"{label}-any", efAny == expectedAny && memAny == expectedAny, $"ef={efAny}, mem={memAny}, expected={expectedAny}");

        if (checkPaged)
        {
            var efPage = await efRepo.PagedListAsync(spec, pageFilter);
            var memPage = await memRepo.PagedListAsync(spec, pageFilter);
            Check($"{label}-paged-total",
                efPage.Pagination.TotalItems == expectedCount && memPage.Pagination.TotalItems == expectedCount,
                $"efTotal={efPage.Pagination.TotalItems}, memTotal={memPage.Pagination.TotalItems}");
        }
    }

    // 1. Plain GroupBy (4 categories: Books, Games, Music, Archive)
    var allGroups = Specification.For<Order, string>(q => q.GroupBy(o => o.Category).Select(g => g.Key));
    await CompareGroupedAsync("grouped-all", allGroups, expectedCount: 4, expectedAny: true);

    // 2. Single Having (North categories with Count >= 2: Books, Games -> 2 groups)
    var singleHaving = Specification.For<Order, string>(q =>
        q.Where(o => o.Region == "North")
         .GroupBy(o => o.Category)
         .Having(g => g.Count() >= 2)
         .Select(g => g.Key));
    await CompareGroupedAsync("grouped-single-having", singleHaving, expectedCount: 2, expectedAny: true);

    // 3. Multiple Having (Count >= 2 AND Sum >= 35 -> only Games -> 1 group)
    var multiHaving = Specification.For<Order, string>(q =>
        q.Where(o => o.Region == "North")
         .GroupBy(o => o.Category)
         .Having(g => g.Count() >= 2)
         .Having(g => g.Sum(x => x.Amount) >= 35)
         .Select(g => g.Key));
    await CompareGroupedAsync("grouped-multi-having", multiHaving, expectedCount: 1, expectedAny: true);

    // 4. Having eliminating all groups (0 groups, Any=false)
    var noneHaving = Specification.For<Order, string>(q =>
        q.GroupBy(o => o.Category)
         .Having(g => g.Count() > 100)
         .Select(g => g.Key));
    await CompareGroupedAsync("grouped-having-none", noneHaving, expectedCount: 0, expectedAny: false);

    // 5. Distinct GroupBy where Books (2) and Games (2) project to identical Count()=2, and Music (1) & Archive (1) project to 1 -> 2 distinct values!
    var distinctGrouped = Specification.For<Order, int>(q =>
        q.GroupBy(o => o.Category)
         .Select(g => g.Count())
         .Distinct());
    await CompareGroupedAsync("grouped-distinct-colliding", distinctGrouped, expectedCount: 2, expectedAny: true);

    // 6. Distinct GroupBy + Having (North, Count >= 2 -> Books(2) & Games(2) both project 2 -> 1 distinct value!)
    var distinctHaving = Specification.For<Order, int>(q =>
        q.Where(o => o.Region == "North")
         .GroupBy(o => o.Category)
         .Having(g => g.Count() >= 2)
         .Select(g => g.Count())
         .Distinct());
    await CompareGroupedAsync("grouped-distinct-having", distinctHaving, expectedCount: 1, expectedAny: true);

    // 7. Grouped spec with Skip/Take (ignored by CountAsync and AnyAsync; not passed to PagedListAsync)
    var pagedGroup = Specification.For<Order, string>(q =>
        q.GroupBy(o => o.Category)
         .OrderBy(g => g.Key)
         .Select(g => g.Key)
         .Skip(1)
         .Take(1));
    await CompareGroupedAsync("grouped-skip-take-ignored", pagedGroup, expectedCount: 4, expectedAny: true, checkPaged: false);

    // 8. Empty source
    Check("grouped-empty-count", (await emptyMemRepo.CountAsync(allGroups)) == 0, "empty count=0");
    Check("grouped-empty-any", !(await emptyMemRepo.AnyAsync(allGroups)), "empty any=false");
    Check("grouped-empty-distinct-count", (await emptyMemRepo.CountAsync(distinctGrouped)) == 0, "empty distinct count=0");
    Check("grouped-empty-paged", (await emptyMemRepo.PagedListAsync(allGroups, pageFilter)).Pagination.TotalItems == 0, "empty paged=0");

    // 9. Throwing Select selector not invoked on non-distinct CountAsync and all AnyAsync calls
    var throwingGrouped = Specification.For<Order, int>(q =>
        q.GroupBy(o => o.Category)
         .Select(g => 10 / (g.Count() - g.Count())));
    var throwingDistinctGrouped = Specification.For<Order, int>(q =>
        q.GroupBy(o => o.Category)
         .Select(g => 10 / (g.Count() - g.Count()))
         .Distinct());

    Check("grouped-nondistinct-count-skips-selector", (await memRepo.CountAsync(throwingGrouped)) == 4, "count=4 without running selector");
    Check("grouped-nondistinct-any-skips-selector", await memRepo.AnyAsync(throwingGrouped), "any=true without running selector");
    Check("grouped-distinct-any-skips-selector", await memRepo.AnyAsync(throwingDistinctGrouped), "distinct any=true without running selector");

    // 10. Failure paths: missing Select, entity OrderBy + GroupBy, entity Skip/Take + GroupBy (0 enumerations)
    var missingSelect = new Specification<Order, string>();
    missingSelect.Query.GroupBy(o => o.Category);

    var entityOrderGroup = new Specification<Order, string>();
    entityOrderGroup.Query.OrderBy(o => o.Id);
    entityOrderGroup.Query.GroupBy(o => o.Category).Select(g => g.Key);

    var entityTakeGroup = new Specification<Order, string>();
    entityTakeGroup.Query.Take(1);
    entityTakeGroup.Query.GroupBy(o => o.Category).Select(g => g.Key);

    async Task AssertGroupedInvalidAsync<TException>(string label, Func<Task> action) where TException : Exception
    {
        try
        {
            await action();
            Check(label, false, $"did not throw {typeof(TException).Name}");
        }
        catch (TException ex)
        {
            Check(label, true, ex.GetType().Name);
        }
    }

    await AssertGroupedInvalidAsync<SelectorNotFoundException>("grouped-invalid-missing-select-count", () => memRepo.CountAsync(missingSelect));
    await AssertGroupedInvalidAsync<SelectorNotFoundException>("grouped-invalid-missing-select-any", () => memRepo.AnyAsync(missingSelect));
    await AssertGroupedInvalidAsync<NotSupportedException>("grouped-invalid-entity-orderby-count", () => memRepo.CountAsync(entityOrderGroup));
    await AssertGroupedInvalidAsync<NotSupportedException>("grouped-invalid-entity-take-any", () => memRepo.AnyAsync(entityTakeGroup));

    // Also verify 0 enumerations on EvaluatePaged for missing Select
    var countingOrders = new CountingEnumerable<Order>(seededOrders);
    try
    {
        _ = InMemorySpecificationEvaluator.Default.EvaluatePaged(countingOrders, missingSelect, pageFilter);
        Check("grouped-invalid-zero-enum", false, "did not throw");
    }
    catch (SelectorNotFoundException)
    {
        Check("grouped-invalid-zero-enum", countingOrders.EnumerationCount == 0, $"enumerations={countingOrders.EnumerationCount}");
    }
}

sealed class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string City { get; set; } = "";
}

sealed class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

sealed class Order
{
    public int Id { get; set; }
    public string Region { get; set; } = "";
    public string Category { get; set; } = "";
    public int Amount { get; set; }
}

sealed class AuditDbContext(DbContextOptions<AuditDbContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
}

sealed class CustomerRepository(AuditDbContext db) : RepositoryBase<Customer>(db);
sealed class OrderRepository(AuditDbContext db) : RepositoryBase<Order>(db);

sealed class SqlCountingInterceptor : DbCommandInterceptor
{
    public int CommandCount { get; private set; }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        CommandCount++;
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        CommandCount++;
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        CommandCount++;
        return base.NonQueryExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        CommandCount++;
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }
}

sealed class CountingEnumerable<T>(IEnumerable<T> inner) : IEnumerable<T>
{
    public int EnumerationCount { get; private set; }

    public IEnumerator<T> GetEnumerator()
    {
        EnumerationCount++;
        return inner.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

sealed class NamedEntitySpec : Specification<Customer>
{
    public NamedEntitySpec()
    {
        Query.Where(c => c.Name != "");
    }
}

sealed class NamedEntityPostSpec : Specification<Customer>
{
    public NamedEntityPostSpec()
    {
        Query.OrderBy(c => c.Id).PostProcessingAction(items => items.Reverse());
    }
}

sealed class NamedProjectionSpec : Specification<Customer, string>
{
    public NamedProjectionSpec()
    {
        Query.Select(c => c.Name);
    }
}

sealed class NamedProjectionPostSpec : Specification<Customer, string>
{
    public NamedProjectionPostSpec()
    {
        Query.OrderBy(c => c.Id).Select(c => c.Name);
        Query.PostProcessingAction(items => items.Reverse());
    }
}

sealed class ReimplementedProjectionPostSpec : Specification<Customer, string>, ISpecification<Customer, string>
{
    public ReimplementedProjectionPostSpec()
    {
        Query.Select(c => c.Name);
    }

    Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Customer, string>.PostProcessingAction
        => items => items.Reverse();
}

sealed class DoubleProjectionPostSpec : Specification<Customer, string>, ISpecification<Customer, int>
{
    public DoubleProjectionPostSpec()
    {
        Query.Select(c => c.Name);
    }

    Expression<Func<Customer, int>>? ISpecification<Customer, int>.Selector => c => c.Id;
    Expression<Func<Customer, IEnumerable<int>>>? ISpecification<Customer, int>.SelectorMany => null;
    Func<IEnumerable<int>, IEnumerable<int>>? ISpecification<Customer, int>.PostProcessingAction => items => items.Reverse();
    IEnumerable<int> ISpecification<Customer, int>.Evaluate(IEnumerable<Customer> entities) => entities.Select(c => c.Id);
    IEnumerable<OrderExpressionInfo<int>> ISpecification<Customer, int>.ResultOrderExpressions => [];
    int ISpecification<Customer, int>.ResultSkip => -1;
    int ISpecification<Customer, int>.ResultTake => -1;
    bool ISpecification<Customer, int>.IsGrouped => false;
    PagedResult<int> ISpecification<Customer, int>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<int> ISpecification<Customer, int>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

sealed class CustomProjectionPostSpec : ISpecification<Customer, string>
{
    public Expression<Func<Customer, string>>? Selector => c => c.Name;
    public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
    public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => items => items.Reverse();
    Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
    public IEnumerable<string> QueryTags => [];
    public int Take => -1;
    public int Skip => -1;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public bool AsSplitQuery => false;
    public bool AsNoTracking => false;
    public bool AsTracking => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => entities;
    IEnumerable<string> ISpecification<Customer, string>.Evaluate(IEnumerable<Customer> entities) => entities.Select(c => c.Name);
    public bool IsSatisfiedBy(Customer entity) => true;
    public bool IsDistinct => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    PagedResult<string> ISpecification<Customer, string>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<string> ISpecification<Customer, string>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

sealed class CrossEntityCustomSpec(bool isDistinct, bool hasProductPostProcessing) : ISpecification<Customer>, ISpecification<Product, string>
{
    Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
    public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => hasProductPostProcessing ? items => items.Reverse() : null;
    Func<IEnumerable<Product>, IEnumerable<Product>>? ISpecification<Product>.PostProcessingAction => null;
    public Expression<Func<Product, string>>? Selector => p => p.Name;
    public Expression<Func<Product, IEnumerable<string>>>? SelectorMany => null;
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
    public IEnumerable<string> QueryTags => [];
    public int Take => -1;
    public int Skip => -1;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public bool AsSplitQuery => false;
    public bool AsNoTracking => false;
    public bool AsTracking => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    IEnumerable<WhereExpressionInfo<Product>> ISpecification<Product>.WhereExpressions => [];
    IEnumerable<OrderExpressionInfo<Product>> ISpecification<Product>.OrderExpressions => [];
    IEnumerable<IncludeExpressionInfo<Product>> ISpecification<Product>.IncludeExpressions => [];
    IEnumerable<SearchExpressionInfo<Product>> ISpecification<Product>.SearchCriterias => [];
    public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => entities;
    IEnumerable<Product> ISpecification<Product>.Evaluate(IEnumerable<Product> entities) => entities;
    IEnumerable<string> ISpecification<Product, string>.Evaluate(IEnumerable<Product> entities) => entities.Select(p => p.Name);
    public bool IsSatisfiedBy(Customer entity) => true;
    bool ISpecification<Product>.IsSatisfiedBy(Product entity) => true;
    public bool IsDistinct => isDistinct;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    PagedResult<string> ISpecification<Product, string>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<string> ISpecification<Product, string>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

sealed class HybridProjectionPostSpec : Specification<Customer>, ISpecification<Customer, string>
{
    private readonly bool _hasProjectionPostProcessing;

    public HybridProjectionPostSpec(bool isDistinct, bool hasProjectionPostProcessing)
    {
        _hasProjectionPostProcessing = hasProjectionPostProcessing;
        if (isDistinct)
        {
            Query.Distinct();
        }
    }

    public Expression<Func<Customer, string>>? Selector => c => c.Name;
    public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
    Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Customer, string>.PostProcessingAction
        => _hasProjectionPostProcessing ? items => items.Reverse() : null;
    IEnumerable<string> ISpecification<Customer, string>.Evaluate(IEnumerable<Customer> entities) => entities.Select(c => c.Name);
    public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    PagedResult<string> ISpecification<Customer, string>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<string> ISpecification<Customer, string>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

sealed class CrossEntityHybridSpec : Specification<Customer>, ISpecification<Product, string>
{
    private readonly bool _hasProductPostProcessing;

    public CrossEntityHybridSpec(bool isDistinct, bool hasProductPostProcessing)
    {
        _hasProductPostProcessing = hasProductPostProcessing;
        if (isDistinct)
        {
            Query.Distinct();
        }
    }

    public Expression<Func<Product, string>>? Selector => p => p.Name;
    public Expression<Func<Product, IEnumerable<string>>>? SelectorMany => null;
    Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Product, string>.PostProcessingAction
        => _hasProductPostProcessing ? items => items.Reverse() : null;
    Func<IEnumerable<Product>, IEnumerable<Product>>? ISpecification<Product>.PostProcessingAction => null;
    IEnumerable<WhereExpressionInfo<Product>> ISpecification<Product>.WhereExpressions => [];
    IEnumerable<OrderExpressionInfo<Product>> ISpecification<Product>.OrderExpressions => [];
    IEnumerable<IncludeExpressionInfo<Product>> ISpecification<Product>.IncludeExpressions => [];
    IEnumerable<SearchExpressionInfo<Product>> ISpecification<Product>.SearchCriterias => [];
    IEnumerable<Product> ISpecification<Product>.Evaluate(IEnumerable<Product> entities) => entities;
    IEnumerable<string> ISpecification<Product, string>.Evaluate(IEnumerable<Product> entities) => entities.Select(p => p.Name);
    bool ISpecification<Product>.IsSatisfiedBy(Product entity) => true;
    public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    PagedResult<string> ISpecification<Product, string>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<string> ISpecification<Product, string>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}
