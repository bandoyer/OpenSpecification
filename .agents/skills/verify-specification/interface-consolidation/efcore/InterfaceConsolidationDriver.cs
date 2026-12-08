// Self-checking EF Core verification driver for #84 (v11 interface consolidation):
// - ISpecification<T> carries IsDistinct and IgnoredQueryFilters; ISpecification<T, TResult> carries
//   ResultOrderExpressions and IsGrouped, read here only through the interfaces.
// - Hand-written ISpecification<T> / ISpecification<T, TResult> classes drive Distinct, named query filters and
//   post-projection ordering through RepositoryBase<T>, ContextFactoryRepositoryBaseOfT, the DbSet extensions and
//   in-memory evaluation, matching the same queries built with Specification<T>.
// - Projection CountAsync<TResult> / AnyAsync<TResult> on IReadRepositoryBase<T> (and the factory repository and the
//   DbSet extensions) count what PagedListAsync<TResult> reports as TotalItems.
// - PagedListAsync through IReadRepositoryBase<T>, ExecuteDeleteAsync through IRepositoryBase<T>, and EvaluatePaged
//   through ISpecification<T>, ISpecification<T, TResult> and IInMemorySpecificationEvaluator.
// - The failure paths throw before any SQL, and reflection shows the v11 interface shapes.
using System.Data.Common;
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
    InitialCatalog = "VerifySpecificationInterfaceConsolidationEFCore",
};

var sql = new SqlCaptureInterceptor();
var options = new DbContextOptionsBuilder<AtlasContext>()
    .UseSqlServer(builder.ConnectionString)
    .AddInterceptors(sql)
    .Options;

var failures = new List<string>();

await using (var setup = new AtlasContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
}

try
{
    await SeedAsync();
    VerifyInterfaceMetadata();
    await VerifyCustomSpecificationsAsync();
    await VerifyProjectionCountsAsync();
    await VerifyFailuresAsync();
    VerifyEvaluatePaged();
    await VerifyInterfaceRepositoryCallsAsync();
    VerifyReflection();
}
finally
{
    await using var teardown = new AtlasContext(options);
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

Console.WriteLine("interface-consolidation: ALL PASS");
return 0;

void Check(string label, string actual, string expected)
{
    var pass = string.Equals(actual, expected, StringComparison.Ordinal);
    Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {label}: {actual}");
    if (!pass)
    {
        failures.Add($"{label}: expected '{expected}', got '{actual}'");
    }
}

static string Join<TItem>(IEnumerable<TItem> items) => string.Join(", ", items);

static List<Country> SeedCountries() =>
[
    new() { Id = 1, Name = "Albania", Continent = "Europe", TenantId = 1, Cities = [new() { Id = 1, Name = "Tirana" }, new() { Id = 2, Name = "Durres" }] },
    new() { Id = 2, Name = "Andorra", Continent = "Europe", TenantId = 1, Cities = [new() { Id = 3, Name = "Andorra la Vella" }] },
    new() { Id = 3, Name = "Brazil", Continent = "South America", TenantId = 1, Cities = [new() { Id = 4, Name = "Rio de Janeiro" }, new() { Id = 5, Name = "Sao Paulo" }, new() { Id = 6, Name = "Brasilia" }] },
    new() { Id = 4, Name = "Chile", Continent = "South America", TenantId = 1, Cities = [new() { Id = 7, Name = "Santiago" }] },
    new() { Id = 5, Name = "Egypt", Continent = "Africa", TenantId = 1, Cities = [] },
    new() { Id = 6, Name = "Kenya", Continent = "Africa", TenantId = 1, Cities = [new() { Id = 8, Name = "Nairobi" }] },
    new() { Id = 7, Name = "Fiji", Continent = "Oceania", TenantId = 1, Cities = [new() { Id = 9, Name = "Suva" }] },
    // Hidden by the named "Tenant" query filter.
    new() { Id = 8, Name = "Zanzibar", Continent = "Africa", TenantId = 2, Cities = [new() { Id = 10, Name = "Stone Town" }] },
];

async Task SeedAsync()
{
    await using var db = new AtlasContext(options);
    await db.Cities.IgnoreQueryFilters().ExecuteDeleteAsync();
    await db.Countries.IgnoreQueryFilters().ExecuteDeleteAsync();
    db.Countries.AddRange(SeedCountries());
    await db.SaveChangesAsync();
}

async Task<int> AllCountryRowsAsync()
{
    await using var db = new AtlasContext(options);
    return await db.Countries.IgnoreQueryFilters().CountAsync();
}

// Criterion 2: builder output read only through the interfaces.
void VerifyInterfaceMetadata()
{
    var distinctSpec = new Specification<Country>();
    distinctSpec.Query.Distinct().IgnoreQueryFilters("Tenant");
    ISpecification<Country> entity = distinctSpec;
    Check("metadata-isdistinct", entity.IsDistinct.ToString(), "True");
    Check("metadata-ignored-filters", $"[{Join(entity.IgnoredQueryFilters)}]", "[Tenant]");

    var orderedSpec = new Specification<Country, string>();
    orderedSpec.Query.Select(c => c.Name).OrderBy(n => n.Length).ThenByDescending(n => n);
    ISpecification<Country, string> ordered = orderedSpec;
    Check(
        "metadata-result-orderings",
        Join(ordered.ResultOrderExpressions.Select(o => $"{o.OrderType} keyed {o.KeySelector.ReturnType.Name}")),
        "OrderBy keyed Int32, ThenByDescending keyed String");
    Check("metadata-isgrouped-select", ordered.IsGrouped.ToString(), "False");

    var groupedSpec = new Specification<Country, string>();
    groupedSpec.Query.GroupBy(c => c.Continent).Select(g => g.Key);
    ISpecification<Country, string> grouped = groupedSpec;
    Check("metadata-isgrouped-groupby", grouped.IsGrouped.ToString(), "True");

    ISpecification<Country, string> plain = new Specification<Country, string>();
    Check(
        "metadata-plain",
        $"IsDistinct {plain.IsDistinct}, {plain.IgnoredQueryFilters.Count()} ignored filters, {plain.ResultOrderExpressions.Count()} result orderings",
        "IsDistinct False, 0 ignored filters, 0 result orderings");
}

// Criterion 3: hand-written specifications drive every evaluator like builder-made ones.
async Task VerifyCustomSpecificationsAsync()
{
    var customDistinct = new CustomSpec<Country, string> { Selector = c => c.Continent, Distinct = true };
    var builtDistinct = new Specification<Country, string>();
    builtDistinct.Query.Select(c => c.Continent).Distinct();

    var customNamed = new CustomSpec<Country> { IgnoredKeys = ["Tenant"] };
    var builtNamed = new Specification<Country>();
    builtNamed.Query.IgnoreQueryFilters("Tenant");

    var customOrdered = new CustomSpec<Country, string> { Selector = c => c.Name };
    customOrdered.ResultOrders.Add(OrderExpressionInfo<string>.Create(n => n.Length, OrderTypeEnum.OrderBy));
    customOrdered.ResultOrders.Add(OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.ThenByDescending));
    var builtOrdered = new Specification<Country, string>();
    builtOrdered.Query.Select(c => c.Name).OrderBy(n => n.Length).ThenByDescending(n => n);

    var factory = new CountingFactory(options);
    var inMemory = SeedCountries();

    await using var db = new AtlasContext(options);
    var repo = new CountryRepository(db);
    var factoryRepo = new CountryFactoryRepository(factory);

    // Distinct: SQL row order is unspecified, so the values are sorted before comparing.
    static string Sorted(IEnumerable<string> values) => Join(values.OrderBy(v => v, StringComparer.Ordinal));
    var expectedDistinct = "Africa, Europe, Oceania, South America";
    Check("custom-distinct-repository", Sorted(await repo.ListAsync(customDistinct)), expectedDistinct);
    Check("custom-distinct-factory", Sorted(await factoryRepo.ListAsync(customDistinct)), expectedDistinct);
    Check("custom-distinct-dbset", Sorted(await db.Countries.ToListAsync(customDistinct)), expectedDistinct);
    Check("custom-distinct-inmemory", Sorted(InMemorySpecificationEvaluator.Default.Evaluate(inMemory, customDistinct)), expectedDistinct);
    Check("built-distinct-repository", Sorted(await repo.ListAsync(builtDistinct)), expectedDistinct);

    static string Ids(IEnumerable<Country> countries) => Join(countries.Select(c => c.Id).Order());
    var expectedNamed = "1, 2, 3, 4, 5, 6, 7, 8";
    Check("custom-named-filter-repository", Ids(await repo.ListAsync(customNamed)), expectedNamed);
    Check("custom-named-filter-factory", Ids(await factoryRepo.ListAsync(customNamed)), expectedNamed);
    Check("custom-named-filter-dbset", Ids(await db.Countries.ToListAsync(customNamed)), expectedNamed);
    Check("built-named-filter-repository", Ids(await repo.ListAsync(builtNamed)), expectedNamed);
    Check(
        "custom-named-filter-inmemory-matches-built",
        Ids(InMemorySpecificationEvaluator.Default.Evaluate(inMemory, customNamed)),
        Ids(builtNamed.Evaluate(inMemory)));

    var expectedOrdered = "Fiji, Kenya, Egypt, Chile, Brazil, Andorra, Albania";
    Check("custom-result-order-repository", Join(await repo.ListAsync(customOrdered)), expectedOrdered);
    Check("custom-result-order-factory", Join(await factoryRepo.ListAsync(customOrdered)), expectedOrdered);
    Check("custom-result-order-dbset", Join(await db.Countries.ToListAsync(customOrdered)), expectedOrdered);
    Check("built-result-order-repository", Join(await repo.ListAsync(builtOrdered)), expectedOrdered);
    // In memory there is no query filter, so Zanzibar (8 letters) joins the ordering.
    Check(
        "custom-result-order-inmemory",
        Join(InMemorySpecificationEvaluator.Default.Evaluate(inMemory, customOrdered)),
        "Fiji, Kenya, Egypt, Chile, Brazil, Andorra, Albania, Zanzibar");
    Check(
        "custom-result-order-inmemory-matches-built",
        Join(InMemorySpecificationEvaluator.Default.Evaluate(inMemory, customOrdered)),
        Join(builtOrdered.Evaluate(inMemory)));
    Check("custom-factory-contexts", $"{factory.Created} made, {factory.Disposed} disposed", "3 made, 3 disposed");
}

// Criteria 4 and 5: projection counts equal PagedListAsync's TotalItems and ListAsync's row count.
async Task VerifyProjectionCountsAsync()
{
    var selectSpec = new Specification<Country, string>();
    selectSpec.Query.Select(c => c.Name);

    var selectManySpec = new Specification<Country, string>();
    selectManySpec.Query.SelectMany(c => c.Cities.Select(city => city.Name));

    var distinctSpec = new Specification<Country, string>();
    distinctSpec.Query.Select(c => c.Continent).Distinct();

    var havingSpec = new Specification<Country, string>();
    havingSpec.Query.GroupBy(c => c.Continent).Having(g => g.Count() >= 2).Select(g => g.Key);

    var distinctGroupSpec = new Specification<Country, int>();
    distinctGroupSpec.Query.GroupBy(c => c.Continent).Select(g => g.Count()).Distinct();

    var factory = new CountingFactory(options);
    await using var db = new AtlasContext(options);
    var concrete = new CountryRepository(db);
    IReadRepositoryBase<Country> repo = concrete;
    IReadRepositoryBase<Country> factoryRepo = new CountryFactoryRepository(factory);
    var firstPage = new PagingFilter { Page = 1, PageSize = 1 };

    async Task Shape<TResult>(string name, Specification<Country, TResult> spec, string expected)
    {
        var count = await repo.CountAsync(spec);
        var any = await repo.AnyAsync(spec);
        var total = (await repo.PagedListAsync(spec, firstPage)).Pagination.TotalItems;
        var rows = (await repo.ListAsync(spec)).Count;
        Check($"count-{name}", $"count {count}, TotalItems {total}, ListAsync rows {rows}, any {any}", expected);

        var factoryCount = await factoryRepo.CountAsync(spec);
        var factoryAny = await factoryRepo.AnyAsync(spec);
        var dbSetCount = await db.Countries.CountAsync(spec);
        var dbSetAny = await db.Countries.AnyAsync(spec);
        Check($"count-{name}-factory-and-dbset", $"factory {factoryCount}/{factoryAny}, dbset {dbSetCount}/{dbSetAny}", $"factory {count}/{any}, dbset {count}/{any}");
    }

    await Shape("select", selectSpec, "count 7, TotalItems 7, ListAsync rows 7, any True");
    await Shape("selectmany", selectManySpec, "count 9, TotalItems 9, ListAsync rows 9, any True");
    await Shape("distinct-select", distinctSpec, "count 4, TotalItems 4, ListAsync rows 4, any True");
    await Shape("groupby-having", havingSpec, "count 3, TotalItems 3, ListAsync rows 3, any True");
    await Shape("distinct-groupby", distinctGroupSpec, "count 2, TotalItems 2, ListAsync rows 2, any True");

    var takeSpec = new Specification<Country, string>();
    takeSpec.Query.Select(c => c.Name).Take(2);
    Check("count-select-take-ignored", $"count {await repo.CountAsync(takeSpec)}, ListAsync rows {(await repo.ListAsync(takeSpec)).Count}", "count 7, ListAsync rows 2");

    var noneSpec = new Specification<Country, string>();
    noneSpec.Query.Where(c => c.Name == "Atlantis").Select(c => c.Name);
    Check("any-no-match", $"count {await repo.CountAsync(noneSpec)}, any {await repo.AnyAsync(noneSpec)}", "count 0, any False");

    var havingNoneSpec = new Specification<Country, string>();
    havingNoneSpec.Query.GroupBy(c => c.Continent).Having(g => g.Count() >= 10).Select(g => g.Key);
    Check("any-having-removes-every-group", $"count {await repo.CountAsync(havingNoneSpec)}, any {await repo.AnyAsync(havingNoneSpec)}", "count 0, any False");

    var positionalSpec = new Specification<Country, ContinentRow>();
    positionalSpec.Query.Select(c => new ContinentRow(c.Continent)).Distinct();
    Check("count-distinct-positional-record", $"{await repo.CountAsync(positionalSpec)} on {Environment.Version.Major}", $"4 on {Environment.Version.Major}");

    // Criterion 5 (branch half): the same call binds to the projection overload; the cast keeps the entity count.
    Check("count-selectmany-binds-projection-overload", (await concrete.CountAsync(selectManySpec)).ToString(), "9");
    Check("count-selectmany-cast-to-entity-spec", (await concrete.CountAsync((ISpecification<Country>)selectManySpec)).ToString(), "7");
    Check("count-factory-contexts", $"{factory.Created} made, {factory.Disposed} disposed", "10 made, 10 disposed");
}

// Criterion 8 and Scope's failure drives: each throws before any SQL and leaves the rows as they were.
async Task VerifyFailuresAsync()
{
    var before = await AllCountryRowsAsync();
    var factory = new CountingFactory(options);
    await using var db = new AtlasContext(options);
    var repo = new CountryRepository(db);
    var factoryRepo = new CountryFactoryRepository(factory);

    async Task Fails<TException>(string label, Func<Task> act) where TException : Exception
    {
        sql.Clear();
        var createdBefore = factory.Created;
        string outcome;
        try
        {
            await act();
            outcome = "no exception";
        }
        catch (TException ex)
        {
            outcome = $"{typeof(TException).Name}: {ex.Message}";
        }
        catch (Exception ex)
        {
            outcome = $"unexpected {ex.GetType().Name}: {ex.Message}";
        }

        // Read the call's SQL count before AllCountryRowsAsync sends its own query.
        var commands = sql.Commands.Count;
        var contexts = factory.Created - createdBefore;
        var rows = await AllCountryRowsAsync();
        var pass = outcome.StartsWith(typeof(TException).Name + ":", StringComparison.Ordinal)
            && commands == 0 && contexts == 0 && rows == before;
        Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {label}: {outcome} | {commands} SQL commands | {contexts} contexts | {rows} rows");
        if (!pass)
        {
            failures.Add($"{label}: {outcome}, sql={commands}, contexts={contexts}, rows={rows} (expected {before})");
        }
    }

    var customGrouped = new CustomSpec<Country, string> { Selector = c => c.Name, IsGrouped = true };
    await Fails<NotSupportedException>("failure-custom-isgrouped-listasync", () => repo.ListAsync(customGrouped));
    await Fails<NotSupportedException>("failure-custom-isgrouped-countasync", () => repo.CountAsync(customGrouped));
    await Fails<NotSupportedException>("failure-custom-isgrouped-inmemory", () => Task.FromResult(InMemorySpecificationEvaluator.Default.Evaluate(SeedCountries(), customGrouped).ToList()));

    var projectionAction = new Specification<Country, string>();
    projectionAction.Query.Select(c => c.Name).PostProcessingAction(names => names);
    var entityAction = new Specification<Country, string>();
    ((Specification<Country>)entityAction).Query.PostProcessingAction(countries => countries);
    entityAction.Query.Select(c => c.Name);

    foreach (var (kind, spec) in new[] { ("projection", projectionAction), ("entity", entityAction) })
    {
        await Fails<NotSupportedException>($"failure-postprocessing-{kind}-countasync-repository", () => repo.CountAsync(spec));
        await Fails<NotSupportedException>($"failure-postprocessing-{kind}-anyasync-repository", () => repo.AnyAsync(spec));
        await Fails<NotSupportedException>($"failure-postprocessing-{kind}-countasync-factory", () => factoryRepo.CountAsync(spec));
        await Fails<NotSupportedException>($"failure-postprocessing-{kind}-anyasync-factory", () => factoryRepo.AnyAsync(spec));
        await Fails<NotSupportedException>($"failure-postprocessing-{kind}-countasync-dbset", () => db.Countries.CountAsync(spec));
        await Fails<NotSupportedException>($"failure-postprocessing-{kind}-anyasync-dbset", () => db.Countries.AnyAsync(spec));
    }

    var projectionForDelete = new Specification<Country, string>();
    projectionForDelete.Query.Where(c => c.Continent == "Europe").Select(c => c.Name);
    IRepositoryBase<Country> writeRepo = repo;
    IRepositoryBase<Country> writeFactoryRepo = factoryRepo;
    await Fails<NotSupportedException>("failure-executedelete-projection-repository", () => writeRepo.ExecuteDeleteAsync(projectionForDelete));
    await Fails<NotSupportedException>("failure-executedelete-projection-factory", () => writeFactoryRepo.ExecuteDeleteAsync(projectionForDelete));

    await Fails<ArgumentNullException>("failure-null-countasync", () => repo.CountAsync<string>(null!));
    await Fails<ArgumentNullException>("failure-null-anyasync", () => repo.AnyAsync<string>(null!));
    await Fails<ArgumentNullException>("failure-null-countasync-factory", () => factoryRepo.CountAsync<string>(null!));

    var orderedTwice = new CustomSpec<Country, string> { Selector = c => c.Name };
    orderedTwice.Orders.Add(OrderExpressionInfo<Country>.Create(c => c.Id, OrderTypeEnum.OrderBy));
    orderedTwice.ResultOrders.Add(OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.OrderBy));
    await Fails<NotSupportedException>("failure-result-order-with-entity-orderby", () => repo.ListAsync(orderedTwice));

    Check("failure-factory-contexts", $"{factory.Created} made, {factory.Disposed} disposed", "0 made, 0 disposed");
}

// Criterion 7: EvaluatePaged through the interfaces, and a custom IInMemorySpecificationEvaluator.
void VerifyEvaluatePaged()
{
    var countries = SeedCountries();
    var filter = new PagingFilter { Page = 2, PageSize = 3 };
    var settings = new PaginationSettings(3, 50);
    static string Page<TItem>(PagedResult<TItem> page) => $"[{Join(page.Items)}] page {page.Pagination.Page} of {page.Pagination.TotalPages}, {page.Pagination.TotalItems} items";

    var entitySpec = new Specification<Country, string>();
    entitySpec.Query.Select(c => c.Name).OrderBy(n => n);
    var namesSpec = new Specification<Country>();
    namesSpec.Query.OrderBy(c => c.Name);

    var expectedEntity = Page(namesSpec.EvaluatePaged(countries, filter));
    ISpecification<Country> entityInterface = namesSpec;
    IInMemorySpecificationEvaluator evaluator = InMemorySpecificationEvaluator.Default;
    Check("evaluatepaged-ispecification", Page(entityInterface.EvaluatePaged(countries, filter)), expectedEntity);
    Check("evaluatepaged-ispecification-settings", Page(entityInterface.EvaluatePaged(countries, filter, settings)), expectedEntity);
    Check("evaluatepaged-evaluator", Page(evaluator.EvaluatePaged(countries, entityInterface, filter)), expectedEntity);
    Check("evaluatepaged-evaluator-settings", Page(evaluator.EvaluatePaged(countries, entityInterface, filter, settings)), expectedEntity);
    Check("evaluatepaged-entity-page", Page(entityInterface.EvaluatePaged(countries, filter)).Split(']')[0] + "]", "[Chile, Egypt, Fiji]");

    var expectedProjection = Page(entitySpec.EvaluatePaged(countries, filter));
    ISpecification<Country, string> projectionInterface = entitySpec;
    Check("evaluatepaged-ispecification-projection", Page(projectionInterface.EvaluatePaged(countries, filter)), expectedProjection);
    Check("evaluatepaged-ispecification-projection-settings", Page(projectionInterface.EvaluatePaged(countries, filter, settings)), expectedProjection);
    Check("evaluatepaged-evaluator-projection", Page(evaluator.EvaluatePaged(countries, projectionInterface, filter)), expectedProjection);
    Check("evaluatepaged-evaluator-projection-settings", Page(evaluator.EvaluatePaged(countries, projectionInterface, filter, settings)), expectedProjection);
    Check("evaluatepaged-projection-page", expectedProjection, "[Chile, Egypt, Fiji] page 2 of 3, 8 items");

    var marker = new MarkerEvaluator();
    var marked = new MarkedSpecification(marker);
    marked.Query.OrderBy(c => c.Name);
    string outcome;
    try
    {
        outcome = $"{Page(marked.EvaluatePaged(countries, filter))}, marker {marker.Calls}";
    }
    catch (NotSupportedException ex)
    {
        outcome = $"NotSupportedException: {ex.Message}";
    }
    Check("evaluatepaged-custom-evaluator", outcome, "[Chile, Egypt, Fiji] page 2 of 3, 8 items, marker 1");
}

// Criterion 6: PagedListAsync through IReadRepositoryBase<T>, ExecuteDeleteAsync through IRepositoryBase<T>.
async Task VerifyInterfaceRepositoryCallsAsync()
{
    await SeedAsync();
    var factory = new CountingFactory(options);
    var filter = new PagingFilter { Page = 2, PageSize = 3 };
    static string Page<TItem>(PagedResult<TItem> page) => $"[{string.Join(", ", page.Items)}] page {page.Pagination.Page} of {page.Pagination.TotalPages}, {page.Pagination.TotalItems} items";

    var entitySpec = new Specification<Country>();
    entitySpec.Query.OrderBy(c => c.Name);
    var projectionSpec = new Specification<Country, string>();
    projectionSpec.Query.Select(c => c.Name).OrderBy(n => n);

    await using (var db = new AtlasContext(options))
    {
        var concrete = new CountryRepository(db);
        IReadRepositoryBase<Country> repo = concrete;
        var factoryConcrete = new CountryFactoryRepository(factory);
        IReadRepositoryBase<Country> factoryRepo = factoryConcrete;

        static string Names(PagedResult<Country> page) => Page(new PagedResult<string>(page.Items.Select(c => c.Name).ToList(), page.Pagination));
        var expected = "[Chile, Egypt, Fiji] page 2 of 3, 7 items";
        Check("paged-entity-interface", Names(await repo.PagedListAsync(entitySpec, filter)), expected);
        Check("paged-entity-class", Names(await concrete.PagedListAsync(entitySpec, filter)), expected);
        Check("paged-entity-factory-interface", Names(await factoryRepo.PagedListAsync(entitySpec, filter)), Names(await factoryConcrete.PagedListAsync(entitySpec, filter)));
        Check("paged-projection-interface", Page(await repo.PagedListAsync(projectionSpec, filter)), expected);
        Check("paged-projection-class", Page(await concrete.PagedListAsync(projectionSpec, filter)), expected);
        Check("paged-projection-factory-interface", Page(await factoryRepo.PagedListAsync(projectionSpec, filter)), Page(await factoryConcrete.PagedListAsync(projectionSpec, filter)));

        var oceania = new Specification<Country>();
        oceania.Query.Where(c => c.Continent == "Oceania");
        IRepositoryBase<Country> writeRepo = concrete;
        Check("executedelete-interface-repository", (await writeRepo.ExecuteDeleteAsync(oceania)).ToString(), "1");
    }

    // The factory repository deletes the two visible African countries; the filtered-out Zanzibar stays.
    var africa = new Specification<Country>();
    africa.Query.Where(c => c.Continent == "Africa");
    IRepositoryBase<Country> writeFactoryRepo = new CountryFactoryRepository(factory);
    Check("executedelete-interface-factory", (await writeFactoryRepo.ExecuteDeleteAsync(africa)).ToString(), "2");

    await using (var fresh = new AtlasContext(options))
    {
        var remaining = await fresh.Countries.IgnoreQueryFilters().OrderBy(c => c.Id).Select(c => c.Name).ToListAsync();
        Check("executedelete-fresh-context", Join(remaining), "Albania, Andorra, Brazil, Chile, Zanzibar");
    }

    Check("interface-calls-factory-contexts", $"{factory.Created} made, {factory.Disposed} disposed", "5 made, 5 disposed");
    await SeedAsync();
}

// Criterion 9: the v11 interface shapes.
void VerifyReflection()
{
    var core = typeof(ISpecification<>).Assembly;
    Check(
        "reflection-removed-types",
        Join(new[] { "IDistinctSpecification", "IIgnoredQueryFiltersSpecification", "ResultOrderStep" }
            .Select(name => $"{name} {(core.GetTypes().Any(t => t.Name == name || t.Name.StartsWith(name + "`", StringComparison.Ordinal)) ? "present" : "absent")}")),
        "IDistinctSpecification absent, IIgnoredQueryFiltersSpecification absent, ResultOrderStep absent");

    static string Surface(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var properties = type.GetProperties(flags).Select(p => p.Name);
        var methods = type.GetMethods(flags)
            .Where(m => !m.IsSpecialName)
            .Select(m => $"{m.Name}({string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name))})");
        return Join(properties.Concat(methods).Order(StringComparer.Ordinal));
    }

    static string Expected(params string[] members) => Join(members.Order(StringComparer.Ordinal));

    Check("reflection-ispecification", Surface(typeof(ISpecification<>)), Expected(
        "Items", "WhereExpressions", "OrderExpressions", "IncludeExpressions", "IncludeStrings", "SearchCriterias",
        "Take", "Skip", "PostProcessingAction", "QueryTags", "AsTracking", "AsNoTracking", "AsSplitQuery",
        "AsNoTrackingWithIdentityResolution", "IgnoreQueryFilters", "IgnoreAutoIncludes", "IsDistinct",
        "IgnoredQueryFilters", "Evaluate(IEnumerable`1)", "IsSatisfiedBy(T)",
        "EvaluatePaged(IEnumerable`1,IPagingFilter)", "EvaluatePaged(IEnumerable`1,IPagingFilter,PaginationSettings)"));
    Check("reflection-ispecification-projection", Surface(typeof(ISpecification<,>)), Expected(
        "Selector", "SelectorMany", "PostProcessingAction", "ResultOrderExpressions", "IsGrouped",
        "Evaluate(IEnumerable`1)", "EvaluatePaged(IEnumerable`1,IPagingFilter)",
        "EvaluatePaged(IEnumerable`1,IPagingFilter,PaginationSettings)"));
    Check("reflection-iinmemoryspecificationevaluator", Surface(typeof(IInMemorySpecificationEvaluator)), Expected(
        "Evaluate(IEnumerable`1,ISpecification`2)", "Evaluate(IEnumerable`1,ISpecification`1)",
        "EvaluatePaged(IEnumerable`1,ISpecification`2,IPagingFilter)",
        "EvaluatePaged(IEnumerable`1,ISpecification`2,IPagingFilter,PaginationSettings)",
        "EvaluatePaged(IEnumerable`1,ISpecification`1,IPagingFilter)",
        "EvaluatePaged(IEnumerable`1,ISpecification`1,IPagingFilter,PaginationSettings)"));
    Check("reflection-ireadrepositorybase", Surface(typeof(IReadRepositoryBase<>)), Expected(
        "GetByIdAsync(TId,CancellationToken)",
        "FirstOrDefaultAsync(ISpecification`1,CancellationToken)", "FirstOrDefaultAsync(ISpecification`2,CancellationToken)",
        "SingleOrDefaultAsync(ISpecification`1,CancellationToken)", "SingleOrDefaultAsync(ISpecification`2,CancellationToken)",
        "ListAsync(CancellationToken)", "ListAsync(ISpecification`1,CancellationToken)", "ListAsync(ISpecification`2,CancellationToken)",
        "CountAsync(ISpecification`1,CancellationToken)", "CountAsync(CancellationToken)", "CountAsync(ISpecification`2,CancellationToken)",
        "AnyAsync(ISpecification`1,CancellationToken)", "AnyAsync(CancellationToken)", "AnyAsync(ISpecification`2,CancellationToken)",
        "PagedListAsync(ISpecification`1,IPagingFilter,CancellationToken)", "PagedListAsync(ISpecification`2,IPagingFilter,CancellationToken)",
        "AsAsyncEnumerable(ISpecification`1)", "AsAsyncEnumerable(ISpecification`2)"));
    Check("reflection-irepositorybase", Surface(typeof(IRepositoryBase<>)), Expected(
        "AddAsync(T,CancellationToken)", "AddRangeAsync(IEnumerable`1,CancellationToken)",
        "UpdateAsync(T,CancellationToken)", "UpdateRangeAsync(IEnumerable`1,CancellationToken)",
        "DeleteAsync(T,CancellationToken)", "DeleteRangeAsync(IEnumerable`1,CancellationToken)",
        "DeleteRangeAsync(ISpecification`1,CancellationToken)", "ExecuteDeleteAsync(ISpecification`1,CancellationToken)"));
}

public sealed record ContinentRow(string Continent);

public sealed class Country
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Continent { get; set; } = "";
    public int TenantId { get; set; }
    public List<City> Cities { get; set; } = [];
    public override string ToString() => Name;
}

public sealed class City
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int CountryId { get; set; }
}

public sealed class AtlasContext(DbContextOptions<AtlasContext> options) : DbContext(options)
{
    public DbSet<Country> Countries => Set<Country>();
    public DbSet<City> Cities => Set<City>();

    public Action? OnDisposed { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Country>().Property(c => c.Id).ValueGeneratedNever();
        modelBuilder.Entity<Country>().HasQueryFilter("Tenant", c => c.TenantId == 1);
        modelBuilder.Entity<City>().Property(c => c.Id).ValueGeneratedNever();
    }

    public override void Dispose()
    {
        base.Dispose();
        Disposed();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Disposed();
    }

    private void Disposed()
    {
        OnDisposed?.Invoke();
        OnDisposed = null;
    }
}

public sealed class CountingFactory(DbContextOptions<AtlasContext> options) : IDbContextFactory<AtlasContext>
{
    public int Created { get; private set; }
    public int Disposed { get; private set; }

    public AtlasContext CreateDbContext()
    {
        Created++;
        return new AtlasContext(options) { OnDisposed = () => Disposed++ };
    }
}

public sealed class CountryRepository(AtlasContext context) : RepositoryBase<Country>(context);

public sealed class CountryFactoryRepository(IDbContextFactory<AtlasContext> factory)
    : ContextFactoryRepositoryBaseOfT<Country, AtlasContext>(factory);

// A hand-written specification, not derived from Specification<T>.
public class CustomSpec<T> : ISpecification<T>
{
    public List<OrderExpressionInfo<T>> Orders { get; } = [];
    public bool Distinct { get; init; }
    public string[] IgnoredKeys { get; init; } = [];

    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<T>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<T>> OrderExpressions => Orders;
    public IEnumerable<IncludeExpressionInfo<T>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<T>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public Func<IEnumerable<T>, IEnumerable<T>>? PostProcessingAction => null;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public bool IsDistinct => Distinct;
    public IEnumerable<string> IgnoredQueryFilters => IgnoredKeys;

    public IEnumerable<T> Evaluate(IEnumerable<T> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    public PagedResult<T> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public PagedResult<T> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
    public bool IsSatisfiedBy(T entity) => true;
}

public class CustomSpec<T, TResult> : CustomSpec<T>, ISpecification<T, TResult>
{
    public List<OrderExpressionInfo<TResult>> ResultOrders { get; } = [];

    public Expression<Func<T, TResult>>? Selector { get; init; }
    public Expression<Func<T, IEnumerable<TResult>>>? SelectorMany => null;
    Func<IEnumerable<TResult>, IEnumerable<TResult>>? ISpecification<T, TResult>.PostProcessingAction => null;
    public IEnumerable<OrderExpressionInfo<TResult>> ResultOrderExpressions => ResultOrders;
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped { get; init; }

    public new IEnumerable<TResult> Evaluate(IEnumerable<T> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    public new PagedResult<TResult> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public new PagedResult<TResult> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
}

// An in-memory evaluator that doesn't derive from InMemorySpecificationEvaluator.
public sealed class MarkerEvaluator : IInMemorySpecificationEvaluator
{
    public int Calls { get; private set; }

    public IEnumerable<TResult> Evaluate<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification)
        => InMemorySpecificationEvaluator.Default.Evaluate(source, specification);

    public IEnumerable<T> Evaluate<T>(IEnumerable<T> source, ISpecification<T> specification)
        => InMemorySpecificationEvaluator.Default.Evaluate(source, specification);

    public PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter)
    { Calls++; return InMemorySpecificationEvaluator.Default.EvaluatePaged(source, specification, filter); }

    public PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter, PaginationSettings settings)
    { Calls++; return InMemorySpecificationEvaluator.Default.EvaluatePaged(source, specification, filter, settings); }

    public PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter)
    { Calls++; return InMemorySpecificationEvaluator.Default.EvaluatePaged(source, specification, filter); }

    public PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter, PaginationSettings settings)
    { Calls++; return InMemorySpecificationEvaluator.Default.EvaluatePaged(source, specification, filter, settings); }
}

public sealed class MarkedSpecification(IInMemorySpecificationEvaluator evaluator) : Specification<Country>
{
    protected override IInMemorySpecificationEvaluator Evaluator => evaluator;
}

public sealed class SqlCaptureInterceptor : DbCommandInterceptor
{
    public List<string> Commands { get; } = [];

    public void Clear() => Commands.Clear();

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Commands.Add(command.CommandText);
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Commands.Add(command.CommandText);
        return base.NonQueryExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Commands.Add(command.CommandText);
        return base.ScalarExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }
}
