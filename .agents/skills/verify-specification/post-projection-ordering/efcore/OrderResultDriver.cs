// Drives #95's v11 staged projection builders (IProjectedSpecificationBuilder<T, TResult> and
// IOrderedProjectedSpecificationBuilder<T, TResult>) and post-projection ordering (OrderBy/ThenBy on
// IProjectedSpecificationBuilder<T, TResult> and IGroupedResultSpecificationBuilder<T, TResult>) through EF Core
// and In-Memory: natural LINQ-order Select and SelectMany (with and without Distinct()), pre-projection Distinct and
// PostProcessingAction compatibility, grouped post-select ordering (1-arg, 2-arg, post-group Distinct), identity
// projections with Include/IncludeString/WithProjectionOf, deterministic SQL ordering and Skip/Take,
// PagedListAsync/ToPagedListAsync on page 1 and page 2+, WithProjectionOf cloning, atomic null guards, per-builder
// chain discarding, cross-stage duplicate Skip/Take, conflict fail-fast (0 SQL), and v11 contract checks.
using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

const string Catalog = "VerifySpecificationOrderResultEFCore";

var server = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER");
if (string.IsNullOrEmpty(server))
{
    Console.Error.WriteLine("SPECIFICATION_TEST_SQL_SERVER is unset; verify run sets it.");
    return 2;
}

var sqlLog = new SqlCaptureInterceptor();
var connectionString = new SqlConnectionStringBuilder(server) { InitialCatalog = Catalog }.ToString();
var options = new DbContextOptionsBuilder<OrderResultContext>()
    .UseSqlServer(connectionString)
    .AddInterceptors(sqlLog)
    .Options;

await using (var db = new OrderResultContext(options))
{
    await db.Database.EnsureDeletedAsync();
    await db.Database.EnsureCreatedAsync();

    var alpha = new Company { Name = "Alpha" };
    var beta = new Company { Name = "Beta" };
    db.Companies.AddRange(alpha, beta);
    await db.SaveChangesAsync();

    var products = new List<Product>
    {
        new() { Name = "P01", Category = "Cat-2", Price = 30m, CompanyId = alpha.Id, Tags = [new() { Label = "Tag-C", Priority = 2 }, new() { Label = "Tag-A", Priority = 1 }] },
        new() { Name = "P02", Category = "Cat-1", Price = 10m, CompanyId = alpha.Id, Tags = [new() { Label = "Tag-B", Priority = 2 }, new() { Label = "Tag-A", Priority = 1 }] },
        new() { Name = "P03", Category = "Cat-2", Price = 30m, CompanyId = alpha.Id, Tags = [new() { Label = "Tag-D", Priority = 1 }] },
        new() { Name = "P04", Category = "Cat-3", Price = 20m, CompanyId = alpha.Id, Tags = [new() { Label = "Tag-B", Priority = 2 }, new() { Label = "Tag-E", Priority = 3 }] },
        new() { Name = "P05", Category = "Cat-1", Price = 40m, CompanyId = beta.Id,  Tags = [new() { Label = "Tag-A", Priority = 1 }] },
        new() { Name = "P06", Category = "Cat-4", Price = 20m, CompanyId = beta.Id,  Tags = [new() { Label = "Tag-E", Priority = 3 }] },
        new() { Name = "P07", Category = "Cat-3", Price = 50m, CompanyId = beta.Id,  Tags = [new() { Label = "Tag-C", Priority = 2 }] },
    };
    db.Products.AddRange(products);
    await db.SaveChangesAsync();
}

try
{
    await OrderResultDriver.Run(options, sqlLog);
}
finally
{
    SqlConnection.ClearAllPools();
    await using var db = new OrderResultContext(options);
    await db.Database.EnsureDeletedAsync();
}

return 0;

static class OrderResultDriver
{
    public static async Task Run(DbContextOptions<OrderResultContext> options, SqlCaptureInterceptor sqlLog)
    {
        RunContractSurface();
        await RunSelectOrderResult(options, sqlLog);
        await RunIncludedIdentityProjection(options);
        await RunSelectManyOrderResult(options);
        await RunGroupedPostSelectOrder(options);
        await RunValidationAndConflicts(options, sqlLog);
    }

    private static void RunContractSurface()
    {
        var projType = typeof(IProjectedSpecificationBuilder<Product, ProductDto>);
        var ordProjType = typeof(IOrderedProjectedSpecificationBuilder<Product, ProductDto>);
        var ordGroupResultType = typeof(IOrderedGroupedResultSpecificationBuilder<Product, GroupSummaryDto>);

        var projOk = projType.IsPublic
            && !typeof(ISpecificationBuilder<Product, ProductDto>).IsAssignableFrom(projType)
            && !typeof(ISpecificationBuilder<Product>).IsAssignableFrom(projType)
            && projType.GetProperty("Specification")?.PropertyType == typeof(Specification<Product, ProductDto>);
        var ordProjOk = ordProjType.IsPublic
            && projType.IsAssignableFrom(ordProjType);
        var ordGroupResultOk = ordGroupResultType.IsPublic
            && typeof(IGroupedResultSpecificationBuilder<Product, GroupSummaryDto>).IsAssignableFrom(ordGroupResultType);

        var extMethods = typeof(SpecificationBuilderExtensions).GetMethods();
        var selectMethods = extMethods
            .Where(m => m.Name is "Select" or "SelectMany"
                && m.GetParameters()[0].ParameterType.IsGenericType
                && m.GetParameters()[0].ParameterType.GetGenericTypeDefinition() == typeof(ISpecificationBuilder<,>))
            .ToList();
        var selectStaged = selectMethods.Count == 2
            && selectMethods.All(m => m.ReturnType.IsGenericType
                && m.ReturnType.GetGenericTypeDefinition() == typeof(IProjectedSpecificationBuilder<,>));

        var legacyRemoved = typeof(SpecificationBuilderExtensions).Assembly.GetType("OpenSpecification.IOrderedResultSpecificationBuilder`2") is null
            && extMethods.All(m => m.Name is not ("OrderByResult" or "OrderByResultDescending" or "ThenByResult" or "ThenByResultDescending"));

        var preProjCompat = new[] { "Distinct", "Skip", "Take", "PostProcessingAction" }
            .All(name => extMethods.Any(m => m.Name == name
                && m.GetParameters()[0].ParameterType.IsGenericType
                && m.GetParameters()[0].ParameterType.GetGenericTypeDefinition() == typeof(ISpecificationBuilder<,>)));

        Console.WriteLine($"contract-surface: proj={projOk}; ordProj={ordProjOk}; ordGroupResult={ordGroupResultOk}; selectStaged={selectStaged}; legacyRemoved={legacyRemoved}; preProjCompat={preProjCompat}");
    }

    private static async Task RunSelectOrderResult(DbContextOptions<OrderResultContext> options, SqlCaptureInterceptor sqlLog)
    {
        await using var db = new OrderResultContext(options);
        var repo = new ProductRepository(db);
        var factoryRepo = new ProductFactoryRepository(new SimpleContextFactory(options));
        var memSource = await db.Products.Include(p => p.Company).Include(p => p.Tags).AsNoTracking().ToListAsync();

        // Non-distinct Select + OrderByDescending + ThenBy + Skip/Take + PostProcessingAction in natural LINQ order
        var selectSpec = new Specification<Product, ProductDto>();
        selectSpec.Query
            .Select(p => new ProductDto { Name = p.Name, Category = p.Category, Price = p.Price })
            .OrderByDescending(d => d.Price)
            .ThenBy(d => d.Name)
            .Skip(1)
            .Take(3)
            .PostProcessingAction(items => items.Select(d => new ProductDto { Name = "*" + d.Name, Category = d.Category, Price = d.Price }));

        var selectList = await repo.ListAsync(selectSpec);
        var selectDbSet = await db.Products.ToListAsync(selectSpec);
        var selectEnum = (await db.Products.ToEnumerableAsync(selectSpec)).ToList();
        var selectFirst = await repo.FirstOrDefaultAsync(selectSpec);
        var selectStream = new List<string>();
        await foreach (var item in repo.AsAsyncEnumerable(selectSpec))
        {
            selectStream.Add(item.Name);
        }

        var selectMem = selectSpec.Evaluate(memSource).ToList();

        var singleSpec = new Specification<Product, string>();
        singleSpec.Query
            .Where(p => p.Category == "Cat-4")
            .Select(p => p.Category)
            .Distinct()
            .OrderBy(c => c);
        var singleRes = await repo.SingleOrDefaultAsync(singleSpec);

        // Distinct scalar Select + OrderByDescending + Skip/Take in natural LINQ order
        sqlLog.Clear();
        var distinctScalarSpec = new Specification<Product, string>();
        distinctScalarSpec.Query
            .Select(p => p.Category)
            .Distinct()
            .OrderByDescending(c => c)
            .Skip(1)
            .Take(2);
        var distinctScalar = await repo.ListAsync(distinctScalarSpec);
        var distinctScalarSql = sqlLog.LastSql ?? "";
        var distinctSqlOrdered = distinctScalarSql.Contains("DISTINCT", StringComparison.OrdinalIgnoreCase)
            && distinctScalarSql.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase)
            && !distinctScalarSql.Contains("ORDER BY (SELECT 1)", StringComparison.OrdinalIgnoreCase);
        var distinctScalarMem = distinctScalarSpec.Evaluate(memSource).ToList();

        // Distinct DTO Select + OrderBy + ThenByDescending + PagedListAsync (page 1, 2, 3)
        var distinctDtoPageSpec = new Specification<Product, CategoryPriceDto>();
        distinctDtoPageSpec.Query
            .Select(p => new CategoryPriceDto { Category = p.Category, Price = p.Price })
            .Distinct()
            .OrderBy(d => d.Price)
            .ThenByDescending(d => d.Category);

        var page1 = await repo.PagedListAsync(distinctDtoPageSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var page2 = await repo.PagedListAsync(distinctDtoPageSpec, new PagingFilter { Page = 2, PageSize = 2 });
        var factoryPage2 = await factoryRepo.PagedListAsync(distinctDtoPageSpec, new PagingFilter { Page = 2, PageSize = 2 });
        var dbSetPage3 = await db.Products.ToPagedListAsync(distinctDtoPageSpec, new PagingFilter { Page = 3, PageSize = 2 });
        var withSpecCount = await db.Products.WithSpecification(distinctDtoPageSpec).CountAsync();

        // Pre-projection Distinct + PostProcessingAction compatibility before Select
        var preProjSpec = new Specification<Product, string>();
        preProjSpec.Query
            .Distinct()
            .PostProcessingAction(items => items.Select(c => "#" + c))
            .Select(p => p.Category)
            .OrderBy(c => c);
        var preProjList = await repo.ListAsync(preProjSpec);
        var preProjMem = preProjSpec.Evaluate(memSource).ToList();
        var preProjOk = preProjList.SequenceEqual(["#Cat-1", "#Cat-2", "#Cat-3", "#Cat-4"])
            && preProjMem.SequenceEqual(preProjList);

        // Conditional post-projection Distinct(false)/Skip(..., false)/Take(..., false) are no-ops
        var condNoOpSpec = new Specification<Product, string>();
        condNoOpSpec.Query
            .Where(p => p.Company!.Name == "Alpha")
            .Select(p => p.Category)
            .Distinct(false)
            .OrderBy(c => c)
            .Skip(2, false)
            .Take(1, false);
        var condNoOpList = await repo.ListAsync(condNoOpSpec);
        var condNoOpOk = condNoOpList.SequenceEqual(["Cat-1", "Cat-2", "Cat-2", "Cat-3"]);

        // WithProjectionOf clones result ordering without mutating either input spec
        var baseFilter = new Specification<Product>();
        baseFilter.Query.Where(p => p.Company!.Name == "Alpha");
        var projSpec = new Specification<Product, string>();
        projSpec.Query.Select(p => p.Category).Distinct().OrderBy(c => c);
        var composed = baseFilter.WithProjectionOf(projSpec);
        var composedList = await repo.ListAsync(composed);

        var surfacesMatch = selectList.Select(x => x.Name).SequenceEqual(selectDbSet.Select(x => x.Name))
            && selectList.Select(x => x.Name).SequenceEqual(selectEnum.Select(x => x.Name))
            && selectList.Select(x => x.Name).SequenceEqual(selectMem.Select(x => x.Name))
            && selectFirst?.Name == "P05"
            && selectStream.SequenceEqual(["P05", "P01", "P03"])
            && singleRes == "Cat-4"
            && preProjOk
            && condNoOpOk;

        var pagesMatch = page1.Pagination.TotalItems == 6
            && page1.Items.Select(x => $"{x.Category}:{x.Price:0}").SequenceEqual(["Cat-1:10", "Cat-4:20"])
            && page2.Items.Select(x => $"{x.Category}:{x.Price:0}").SequenceEqual(["Cat-3:20", "Cat-2:30"])
            && factoryPage2.Items.Select(x => $"{x.Category}:{x.Price:0}").SequenceEqual(["Cat-3:20", "Cat-2:30"])
            && dbSetPage3.Items.Select(x => $"{x.Category}:{x.Price:0}").SequenceEqual(["Cat-1:40", "Cat-3:50"])
            && withSpecCount == 6;

        Console.WriteLine($"select-order-result: select=[{string.Join(",", selectList.Select(x => x.Name))}]; surfacesMatch={surfacesMatch}; distinctScalar=[{string.Join(",", distinctScalar)}]; distinctMemMatch={distinctScalar.SequenceEqual(distinctScalarMem)}; distinctSqlOrdered={distinctSqlOrdered}; pagesMatch={pagesMatch}; composed=[{string.Join(",", composedList)}]");
    }

    private static async Task RunIncludedIdentityProjection(DbContextOptions<OrderResultContext> options)
    {
        // Use fresh contexts with AsNoTracking so Company can only be populated by Include/IncludeString.
        await using var db1 = new OrderResultContext(options);
        var repo1 = new ProductRepository(db1);
        var directSpec = new Specification<Product, Product>();
        directSpec.Query
            .AsNoTracking()
            .Include(p => p.Company)
            .Select(p => p)
            .OrderBy(p => p.Name);
        var directPage1 = await repo1.PagedListAsync(directSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var directPage2 = await repo1.PagedListAsync(directSpec, new PagingFilter { Page = 2, PageSize = 2 });

        await using var db2 = new OrderResultContext(options);
        var repo2 = new ProductRepository(db2);
        var stringIncludeSpec = new Specification<Product, Product>();
        stringIncludeSpec.Query
            .AsNoTracking()
            .Include(nameof(Product.Company))
            .Select(p => p)
            .OrderByDescending(p => p.Name)
            .Take(2);
        var stringList = await repo2.ListAsync(stringIncludeSpec);

        await using var db3 = new OrderResultContext(options);
        var repo3 = new ProductRepository(db3);
        var baseInclude = new Specification<Product>();
        baseInclude.Query.AsNoTracking().Include(p => p.Company);
        var identityProj = new Specification<Product, Product>();
        identityProj.Query.Select(p => p).OrderBy(p => p.Name);
        var composedSpec = baseInclude.WithProjectionOf(identityProj);
        var composedPage1 = await repo3.PagedListAsync(composedSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var composedPage2 = await db3.Products.ToPagedListAsync(composedSpec, new PagingFilter { Page = 2, PageSize = 2 });

        var directOk = directPage1.Pagination.TotalItems == 7
            && directPage1.Items.Select(p => $"{p.Name}:{p.Company?.Name ?? "null"}").SequenceEqual(["P01:Alpha", "P02:Alpha"])
            && directPage2.Items.Select(p => $"{p.Name}:{p.Company?.Name ?? "null"}").SequenceEqual(["P03:Alpha", "P04:Alpha"]);
        var stringOk = stringList.Select(p => $"{p.Name}:{p.Company?.Name ?? "null"}").SequenceEqual(["P07:Beta", "P06:Beta"]);
        var composedOk = composedPage1.Pagination.TotalItems == 7
            && composedPage1.Items.Select(p => $"{p.Name}:{p.Company?.Name ?? "null"}").SequenceEqual(["P01:Alpha", "P02:Alpha"])
            && composedPage2.Items.Select(p => $"{p.Name}:{p.Company?.Name ?? "null"}").SequenceEqual(["P03:Alpha", "P04:Alpha"]);

        Console.WriteLine($"included-identity-projection: directOk={directOk}; stringIncludeOk={stringOk}; withProjectionOfOk={composedOk}");
    }

    private static async Task RunSelectManyOrderResult(DbContextOptions<OrderResultContext> options)
    {
        await using var db = new OrderResultContext(options);
        var repo = new ProductRepository(db);
        var factoryRepo = new ProductFactoryRepository(new SimpleContextFactory(options));
        var memSource = await db.Products.Include(p => p.Tags).AsNoTracking().ToListAsync();

        // Non-distinct SelectMany + OrderBy + ThenByDescending + Skip/Take
        var flatSpec = new Specification<Product, TagDto>();
        flatSpec.Query
            .SelectMany(p => p.Tags.Select(t => new TagDto { Label = t.Label, Priority = t.Priority }))
            .OrderBy(t => t.Priority)
            .ThenByDescending(t => t.Label)
            .Skip(2)
            .Take(3);
        var flatList = await repo.ListAsync(flatSpec);
        var flatMem = flatSpec.Evaluate(memSource).ToList();

        // Non-distinct SelectMany PagedListAsync (page 1 & page 2)
        var flatPageSpec = new Specification<Product, TagDto>();
        flatPageSpec.Query
            .SelectMany(p => p.Tags.Select(t => new TagDto { Label = t.Label, Priority = t.Priority }))
            .OrderBy(t => t.Priority)
            .ThenBy(t => t.Label);
        var flatP1 = await repo.PagedListAsync(flatPageSpec, new PagingFilter { Page = 1, PageSize = 4 });
        var flatP2 = await factoryRepo.PagedListAsync(flatPageSpec, new PagingFilter { Page = 2, PageSize = 4 });

        // Distinct SelectMany + OrderByDescending + PagedListAsync (page 1 & page 2)
        var distinctManySpec = new Specification<Product, string>();
        distinctManySpec.Query
            .SelectMany(p => p.Tags.Select(t => t.Label))
            .Distinct()
            .OrderByDescending(l => l);
        var distP1 = await repo.PagedListAsync(distinctManySpec, new PagingFilter { Page = 1, PageSize = 2 });
        var distP2 = await db.Products.ToPagedListAsync(distinctManySpec, new PagingFilter { Page = 2, PageSize = 2 });
        var distMem = distinctManySpec.Evaluate(memSource).ToList();

        var flatMatch = flatList.Select(x => $"{x.Priority}:{x.Label}").SequenceEqual(flatMem.Select(x => $"{x.Priority}:{x.Label}"))
            && flatP1.Pagination.TotalItems == 10
            && flatP1.Items.Select(x => $"{x.Priority}:{x.Label}").SequenceEqual(["1:Tag-A", "1:Tag-A", "1:Tag-A", "1:Tag-D"])
            && flatP2.Items.Select(x => $"{x.Priority}:{x.Label}").SequenceEqual(["2:Tag-B", "2:Tag-B", "2:Tag-C", "2:Tag-C"]);

        var distMatch = distP1.Pagination.TotalItems == 5
            && distP1.Items.SequenceEqual(["Tag-E", "Tag-D"])
            && distP2.Items.SequenceEqual(["Tag-C", "Tag-B"])
            && distMem.SequenceEqual(["Tag-E", "Tag-D", "Tag-C", "Tag-B", "Tag-A"]);

        Console.WriteLine($"selectmany-order-result: flatSlice=[{string.Join(",", flatList.Select(x => $"{x.Priority}:{x.Label}"))}]; flatMatch={flatMatch}; distinctP1=[{string.Join(",", distP1.Items)}]; distinctP2=[{string.Join(",", distP2.Items)}]; distMatch={distMatch}");
    }

    private static async Task RunGroupedPostSelectOrder(DbContextOptions<OrderResultContext> options)
    {
        await using var db = new OrderResultContext(options);
        var repo = new ProductRepository(db);
        var memSource = await db.Products.AsNoTracking().ToListAsync();

        // 1-arg GroupBy(...).Select(...).OrderByDescending(...).ThenBy(...).Skip(1).Take(2)
        var stagedSpec = new Specification<Product, GroupSummaryDto>();
        stagedSpec.Query
            .GroupBy(p => p.Category)
            .Select(g => new GroupSummaryDto { Category = g.Key, TotalPrice = g.Sum(x => x.Price), Count = g.Count() })
            .OrderByDescending(r => r.TotalPrice)
            .ThenBy(r => r.Category)
            .Skip(1)
            .Take(2);
        var stagedList = await repo.ListAsync(stagedSpec);
        var stagedMem = stagedSpec.Evaluate(memSource).ToList();

        // GroupBy + Distinct + post-select OrderBy + PagedListAsync (page 1 & page 2)
        var groupDistinctSpec = new Specification<Product, int>();
        groupDistinctSpec.Query
            .GroupBy(p => p.Category)
            .Select(g => g.Count())
            .Distinct()
            .OrderByDescending(c => c);
        var gdP1 = await repo.PagedListAsync(groupDistinctSpec, new PagingFilter { Page = 1, PageSize = 1 });
        var gdP2 = await db.Products.ToPagedListAsync(groupDistinctSpec, new PagingFilter { Page = 2, PageSize = 1 });
        var gdMem = groupDistinctSpec.Evaluate(memSource).ToList();

        // 2-arg GroupBy(key, result).OrderBy(...).ThenBy(...) + PagedListAsync (page 1 & page 2)
        var shorthandSpec = new Specification<Product, GroupSummaryDto>();
        shorthandSpec.Query
            .GroupBy(
                p => p.Category,
                g => new GroupSummaryDto { Category = g.Key, TotalPrice = g.Sum(x => x.Price), Count = g.Count() })
            .OrderBy(r => r.Count)
            .ThenByDescending(r => r.TotalPrice);
        var shP1 = await repo.PagedListAsync(shorthandSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var shP2 = await repo.PagedListAsync(shorthandSpec, new PagingFilter { Page = 2, PageSize = 2 });
        var shMem = shorthandSpec.Evaluate(memSource).ToList();

        var stagedMatch = stagedList.Select(x => $"{x.Category}:{x.TotalPrice:0}").SequenceEqual(["Cat-2:60", "Cat-1:50"])
            && stagedMem.Select(x => $"{x.Category}:{x.TotalPrice:0}").SequenceEqual(["Cat-2:60", "Cat-1:50"]);
        var gdMatch = gdP1.Pagination.TotalItems == 2 && gdP1.Items.SequenceEqual([2]) && gdP2.Items.SequenceEqual([1]) && gdMem.SequenceEqual([2, 1]);
        var shMatch = shP1.Pagination.TotalItems == 4
            && shP1.Items.Select(x => x.Category).SequenceEqual(["Cat-4", "Cat-3"])
            && shP2.Items.Select(x => x.Category).SequenceEqual(["Cat-2", "Cat-1"])
            && shMem.Select(x => x.Category).SequenceEqual(["Cat-4", "Cat-3", "Cat-2", "Cat-1"]);

        Console.WriteLine($"grouped-post-select-order: stagedMatch={stagedMatch}; distinctPagedMatch={gdMatch}; shorthandPagedMatch={shMatch}");
    }

    private static async Task RunValidationAndConflicts(DbContextOptions<OrderResultContext> options, SqlCaptureInterceptor sqlLog)
    {
        await using var db = new OrderResultContext(options);
        var repo = new ProductRepository(db);
        var memSource = await db.Products.AsNoTracking().ToListAsync();

        // Atomic null guards on Select, SelectMany, and IProjectedSpecificationBuilder / IOrderedProjectedSpecificationBuilder
        ISpecificationBuilder<Product, string> nullSpecBuilder = null!;
        IProjectedSpecificationBuilder<Product, string> nullProjBuilder = null!;
        IOrderedProjectedSpecificationBuilder<Product, string> nullOrdProjBuilder = null!;

        var nullSpec = new Specification<Product, string>();
        var nullGuards = ThrowsArgNull(() => nullSpecBuilder.Select(p => p.Category), "builder")
            && ThrowsArgNull(() => nullSpecBuilder.SelectMany(p => p.Tags.Select(t => t.Label)), "builder")
            && ThrowsArgNull(() => nullSpec.Query.Select(null!), "selector")
            && ThrowsArgNull(() => nullSpec.Query.SelectMany(null!), "selector")
            && ThrowsArgNull(() => nullProjBuilder.Distinct(), "builder")
            && ThrowsArgNull(() => nullProjBuilder.Skip(1), "builder")
            && ThrowsArgNull(() => nullProjBuilder.Take(1), "builder")
            && ThrowsArgNull(() => nullProjBuilder.PostProcessingAction(x => x), "builder")
            && ThrowsArgNull(() => nullProjBuilder.OrderBy(c => c), "builder")
            && ThrowsArgNull(() => nullProjBuilder.OrderByDescending(c => c), "builder")
            && ThrowsArgNull(() => nullOrdProjBuilder.ThenBy(c => c), "builder")
            && ThrowsArgNull(() => nullOrdProjBuilder.ThenByDescending(c => c), "builder");

        var projectedForNull = nullSpec.Query.Select(p => p.Category);
        nullGuards = nullGuards
            && ThrowsArgNull(() => projectedForNull.OrderBy<Product, string, string>(null!), "keySelector")
            && ThrowsArgNull(() => projectedForNull.OrderByDescending<Product, string, string>(null!), "keySelector");

        // Inactive null key selectors must not throw
        var inactiveNullOk = true;
        try
        {
            projectedForNull.OrderBy<Product, string, string>(null!, false)
                .ThenBy<Product, string, string>(null!, true)
                .ThenByDescending<Product, string, string>(null!, true);
        }
        catch
        {
            inactiveNullOk = false;
        }

        // Spec remains usable after failed null calls (atomic non-mutation)
        projectedForNull.Distinct().OrderBy(c => c);
        var afterNullOk = (await repo.ListAsync(nullSpec)).SequenceEqual(["Cat-1", "Cat-2", "Cat-3", "Cat-4"]);

        // Conditional chain discarding & independent branched/sibling handle isolation
        var discardSpec = new Specification<Product, CategoryPriceDto>();
        discardSpec.Query
            .Select(p => new CategoryPriceDto { Category = p.Category, Price = p.Price })
            .Distinct()
            .OrderBy(d => d.Category, false)
            .ThenBy(d => d.Price) // must be discarded
            .OrderByDescending(d => d.Price, true)
            .ThenBy(d => d.Category, false)
            .ThenByDescending(d => d.Category); // must be discarded
        var discardMem = discardSpec.Evaluate(memSource).Select(x => x.Price).ToList();

        var branchSpec = new Specification<Product, CategoryPriceDto>();
        var activeHandle = branchSpec.Query
            .Select(p => new CategoryPriceDto { Category = p.Category, Price = p.Price })
            .Distinct()
            .OrderBy(d => d.Price);
        _ = activeHandle.ThenBy(d => d.Category, false); // discarded branch must not poison activeHandle
        activeHandle.ThenByDescending(d => d.Category);
        var branchMem = branchSpec.Evaluate(memSource).Select(x => $"{x.Category}:{x.Price:0}").ToList();
        var discardOk = discardMem.SequenceEqual([50m, 40m, 30m, 20m, 20m, 10m])
            && branchMem.SequenceEqual(["Cat-1:10", "Cat-4:20", "Cat-3:20", "Cat-2:30", "Cat-1:40", "Cat-3:50"]);

        // Cross-stage duplicate Skip / Take throws at builder time
        var dupSkipSpec = new Specification<Product, string>();
        var dupSkipThrows = Throws<DuplicateSkipException>(() => dupSkipSpec.Query.Skip(1).Select(p => p.Category).Skip(2));
        var dupTakeSpec = new Specification<Product, string>();
        var dupTakeThrows = Throws<DuplicateTakeException>(() => dupTakeSpec.Query.Take(1).Select(p => p.Category).Take(2));
        var dupSlice = dupSkipThrows && dupTakeThrows;

        // DuplicateOrderChainException (0 SQL)
        sqlLog.Clear();
        var dupSpec = new Specification<Product, string>();
        dupSpec.Query.Select(p => p.Category).OrderBy(c => c).OrderByDescending(c => c);
        var dupThrows = await ThrowsAsync<DuplicateOrderChainException>(() => repo.ListAsync(dupSpec));

        // Entity OrderBy + active post-projection OrderBy conflict (0 SQL) and updated message
        var entityConflictSpec = new Specification<Product, string>();
        entityConflictSpec.Query.OrderBy(p => p.Name).Select(p => p.Category).OrderBy(c => c);
        var entityConflictMsg = await CatchMessageAsync<NotSupportedException>(() => repo.ListAsync(entityConflictSpec));
        var entityConflictThrows = entityConflictMsg is not null
            && !entityConflictMsg.Contains("OrderByResult", StringComparison.Ordinal);

        // Group OrderBy + active post-select OrderBy conflict (0 SQL)
        var groupConflictSpec = new Specification<Product, string>();
        groupConflictSpec.Query.GroupBy(p => p.Category).OrderBy(g => g.Key).Select(g => g.Key).OrderByDescending(c => c);
        var groupConflictThrows = await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(groupConflictSpec));

        var conflictSql = sqlLog.Count;

        // Inactive entity OrderBy(..., false) + active post-projection OrderBy succeeds
        var inactiveEntitySpec = new Specification<Product, string>();
        inactiveEntitySpec.Query.OrderBy(p => p.Name, false).Select(p => p.Category).Distinct().OrderBy(c => c);
        var inactiveEntityOk = (await repo.ListAsync(inactiveEntitySpec)).SequenceEqual(["Cat-1", "Cat-2", "Cat-3", "Cat-4"]);

        // Active entity OrderBy + inactive post-projection OrderBy(..., false) succeeds
        var inactiveResultSpec = new Specification<Product, string>();
        inactiveResultSpec.Query.OrderBy(p => p.Name).Select(p => p.Name).OrderBy(c => c, false).Take(2);
        var inactiveResultOk = (await repo.ListAsync(inactiveResultSpec)).SequenceEqual(["P01", "P02"]);

        Console.WriteLine($"validation-and-conflicts: nullAtomic={nullGuards && inactiveNullOk && afterNullOk}; discard={discardOk}; dupSlice={dupSlice}; dup={dupThrows}; entityConflict={entityConflictThrows}; groupConflict={groupConflictThrows}; conflictSql={conflictSql}; inactiveOk={inactiveEntityOk && inactiveResultOk}");
    }

    private static bool ThrowsArgNull(Action action, string paramName)
    {
        try
        {
            action();
            return false;
        }
        catch (ArgumentNullException ex)
        {
            return ex.ParamName == paramName;
        }
    }

    private static bool Throws<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException)
        {
            return true;
        }
    }

    private static async Task<bool> ThrowsAsync<TException>(Func<Task> action) where TException : Exception
        => await CatchMessageAsync<TException>(action) is not null;

    private static async Task<string?> CatchMessageAsync<TException>(Func<Task> action) where TException : Exception
    {
        try
        {
            await action();
            return null;
        }
        catch (TException ex)
        {
            return ex.Message;
        }
    }
}

sealed class OrderResultContext(DbContextOptions<OrderResultContext> options) : DbContext(options)
{
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductTag> ProductTags => Set<ProductTag>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>().Property(p => p.Price).HasPrecision(18, 2);
    }
}

sealed class SimpleContextFactory(DbContextOptions<OrderResultContext> options) : IDbContextFactory<OrderResultContext>
{
    public OrderResultContext CreateDbContext() => new(options);
}

sealed class ProductRepository(OrderResultContext dbContext) : RepositoryBase<Product>(dbContext);
sealed class ProductFactoryRepository(IDbContextFactory<OrderResultContext> factory) : ContextFactoryRepositoryBaseOfT<Product, OrderResultContext>(factory);

sealed class Company
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

sealed class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public decimal Price { get; set; }
    public int CompanyId { get; set; }
    public Company? Company { get; set; }
    public List<ProductTag> Tags { get; set; } = [];
}

sealed class ProductTag
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string Label { get; set; } = "";
    public int Priority { get; set; }
}

sealed record ProductDto
{
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    public decimal Price { get; init; }
}

sealed record CategoryPriceDto
{
    public string Category { get; init; } = "";
    public decimal Price { get; init; }
}

sealed record TagDto
{
    public string Label { get; init; } = "";
    public int Priority { get; init; }
}

sealed record GroupSummaryDto
{
    public string Category { get; init; } = "";
    public decimal TotalPrice { get; init; }
    public int Count { get; init; }
}

sealed class SqlCaptureInterceptor : DbCommandInterceptor
{
    private readonly List<string> _commands = [];
    public int Count => _commands.Count;
    public string? LastSql => _commands.Count > 0 ? _commands[^1] : null;
    public void Clear() => _commands.Clear();

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        _commands.Add(command.CommandText);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        _commands.Add(command.CommandText);
        return new ValueTask<InterceptionResult<DbDataReader>>(result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        _commands.Add(command.CommandText);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        _commands.Add(command.CommandText);
        return new ValueTask<InterceptionResult<object>>(result);
    }
}
