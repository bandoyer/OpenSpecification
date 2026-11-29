// Drives #93's post-projection ordering through the EF6 provider and In-Memory evaluator: Select and SelectMany (with
// and without Distinct()), grouped post-select ordering (1-arg, 2-arg, post-group Distinct, and shared
// Query.OrderByResult), value-type TOrderKey translation without boxing, Skip(n > 0) and PagedListAsync/ToPagedListAsync
// on page 1 and page 2+ for ordered SelectMany/Distinct/GroupBy, up-front NotSupportedException (0 SQL) for unordered
// EF6 paging, conflict fail-fast (0 SQL), and 10.x contract checks.
using System.Data.Entity;
using System.Data.SqlClient;
using OpenSpecification;
using OpenSpecification.EntityFramework6;
using OpenSpecification.Paging;

const string Catalog = "VerifySpecificationOrderResultEF6";

var server = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER");
if (string.IsNullOrEmpty(server))
{
    Console.Error.WriteLine("SPECIFICATION_TEST_SQL_SERVER is unset; verify run sets it.");
    return 2;
}

var connectionString = new SqlConnectionStringBuilder(server) { InitialCatalog = Catalog }.ToString();

Database.SetInitializer<OrderResultContext>(null);
using (var db = new OrderResultContext(connectionString))
{
    if (db.Database.Exists()) db.Database.Delete();
    db.Database.Create();

    var alpha = new Company { Name = "Alpha" };
    var beta = new Company { Name = "Beta" };
    db.Companies.AddRange([alpha, beta]);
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
    await OrderResultDriver.Run(connectionString);
}
finally
{
    SqlConnection.ClearAllPools();
    using var db = new OrderResultContext(connectionString);
    if (db.Database.Exists()) db.Database.Delete();
}

return 0;

static class OrderResultDriver
{
    public static async Task Run(string connectionString)
    {
        RunContractSurface();
        await RunSelectOrderResult(connectionString);
        await RunIncludedIdentityProjection(connectionString);
        await RunSelectManyOrderResult(connectionString);
        await RunGroupedPostSelectOrder(connectionString);
        await RunValidationAndConflicts(connectionString);
        await RunUnorderedPagingRefused(connectionString);
    }

    private static void RunContractSurface()
    {
        var ordResultType = typeof(IOrderedResultSpecificationBuilder<Product, ProductDto>);
        var ordGroupResultType = typeof(IOrderedGroupedResultSpecificationBuilder<Product, GroupSummaryDto>);
        var ordResultOk = ordResultType.IsPublic && typeof(ISpecificationBuilder<Product, ProductDto>).IsAssignableFrom(ordResultType);
        var ordGroupResultOk = ordGroupResultType.IsPublic && typeof(IGroupedResultSpecificationBuilder<Product, GroupSummaryDto>).IsAssignableFrom(ordGroupResultType);
        var ifacesUntouched = typeof(ISpecification<Product>).GetMethods().All(m => !m.Name.Contains("OrderByResult"))
            && typeof(ISpecification<Product, ProductDto>).GetProperties().All(p => !p.Name.Contains("ResultOrder"))
            && typeof(IReadRepositoryBase<Product>).GetMethods().All(m => !m.Name.Contains("OrderByResult"));
        var selectVoid = typeof(SpecificationBuilderExtensions).GetMethods()
            .Where(m => m.Name is "Select" or "SelectMany" && m.GetParameters()[0].ParameterType.GetGenericTypeDefinition() == typeof(ISpecificationBuilder<,>))
            .All(m => m.ReturnType == typeof(void));

        Console.WriteLine($"contract-surface: ordResult={ordResultOk}; ordGroupResult={ordGroupResultOk}; ifacesUntouched={ifacesUntouched}; selectVoid={selectVoid}");
    }

    private static async Task RunSelectOrderResult(string connectionString)
    {
        using var db = new OrderResultContext(connectionString);
        var repo = new ProductRepository(db);
        var sqlCommands = new List<string>();
        db.Database.Log = msg => { if (msg.Contains("SELECT", StringComparison.OrdinalIgnoreCase)) sqlCommands.Add(msg); };
        var memSource = await db.Products.Include(p => p.Company).Include(p => p.Tags).AsNoTracking().ToListAsync();

        var selectSpec = new Specification<Product, ProductDto>();
        selectSpec.Query
            .OrderByResultDescending(d => d.Price)
            .ThenByResult(d => d.Name)
            .Skip(1)
            .Take(3)
            .PostProcessingAction(items => items.Select(d => new ProductDto { Name = "*" + d.Name, Category = d.Category, Price = d.Price }))
            .Select(p => new ProductDto { Name = p.Name, Category = p.Category, Price = p.Price });

        var selectList = await repo.ListAsync(selectSpec);
        var selectDbSet = await db.Products.ToListAsync(selectSpec);
        var selectEnum = (await db.Products.ToEnumerableAsync(selectSpec)).ToList();
        var selectFirst = await repo.FirstOrDefaultAsync(selectSpec);
        var selectMem = selectSpec.Evaluate(memSource).ToList();

        var singleSpec = new SingleResultSpecification<Product, string>();
        singleSpec.Query
            .Where(p => p.Category == "Cat-4")
            .Distinct()
            .OrderByResult(c => c)
            .Select(p => p.Category);
        var singleRes = await repo.SingleOrDefaultAsync(singleSpec);

        // Distinct scalar Select + OrderByResult + Skip(1)/Take(2) on EF6!
        sqlCommands.Clear();
        var distinctScalarSpec = new Specification<Product, string>();
        distinctScalarSpec.Query
            .Distinct()
            .OrderByResultDescending(c => c)
            .Skip(1)
            .Take(2)
            .Select(p => p.Category);
        var distinctScalar = await repo.ListAsync(distinctScalarSpec);
        var distinctSql = sqlCommands.LastOrDefault() ?? "";
        var distinctSqlOrdered = distinctSql.Contains("DISTINCT", StringComparison.OrdinalIgnoreCase)
            && distinctSql.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase);
        var distinctScalarMem = distinctScalarSpec.Evaluate(memSource).ToList();

        // Distinct DTO Select + OrderByResult + ThenByResult + EF6 PagedListAsync (page 1, 2, 3)!
        var distinctDtoPageSpec = new Specification<Product, CategoryPriceDto>();
        distinctDtoPageSpec.Query
            .Distinct()
            .OrderByResult(d => d.Price)
            .ThenByResultDescending(d => d.Category)
            .Select(p => new CategoryPriceDto { Category = p.Category, Price = p.Price });

        var page1 = await repo.PagedListAsync(distinctDtoPageSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var page2 = await repo.PagedListAsync(distinctDtoPageSpec, new PagingFilter { Page = 2, PageSize = 2 });
        var dbSetPage3 = await db.Products.ToPagedListAsync(distinctDtoPageSpec, new PagingFilter { Page = 3, PageSize = 2 });
        var withSpecCount = await db.Products.WithSpecification(distinctDtoPageSpec).CountAsync();

        var baseFilter = new Specification<Product>();
        baseFilter.Query.Where(p => p.Company.Name == "Alpha");
        var projSpec = new Specification<Product, string>();
        projSpec.Query.Distinct().OrderByResult(c => c).Select(p => p.Category);
        var composed = baseFilter.WithProjectionOf(projSpec);
        var composedList = await repo.ListAsync(composed);

        var surfacesMatch = selectList.Select(x => x.Name).SequenceEqual(selectDbSet.Select(x => x.Name))
            && selectList.Select(x => x.Name).SequenceEqual(selectEnum.Select(x => x.Name))
            && selectList.Select(x => x.Name).SequenceEqual(selectMem.Select(x => x.Name))
            && selectFirst?.Name == "P05"
            && singleRes == "Cat-4";

        var pagesMatch = page1.Pagination.TotalItems == 6
            && page1.Items.Select(x => $"{x.Category}:{x.Price:0}").SequenceEqual(["Cat-1:10", "Cat-4:20"])
            && page2.Items.Select(x => $"{x.Category}:{x.Price:0}").SequenceEqual(["Cat-3:20", "Cat-2:30"])
            && dbSetPage3.Items.Select(x => $"{x.Category}:{x.Price:0}").SequenceEqual(["Cat-1:40", "Cat-3:50"])
            && withSpecCount == 6;

        Console.WriteLine($"select-order-result: select=[{string.Join(",", selectList.Select(x => x.Name))}]; surfacesMatch={surfacesMatch}; distinctScalar=[{string.Join(",", distinctScalar)}]; distinctMemMatch={distinctScalar.SequenceEqual(distinctScalarMem)}; distinctSqlOrdered={distinctSqlOrdered}; pagesMatch={pagesMatch}; composed=[{string.Join(",", composedList)}]");
    }

    private static async Task RunIncludedIdentityProjection(string connectionString)
    {
        // Disable EF6 lazy loading on fresh contexts so Company can only be populated by Include/IncludeString.
        using var db1 = new OrderResultContext(connectionString);
        db1.Configuration.LazyLoadingEnabled = false;
        db1.Configuration.ProxyCreationEnabled = false;
        var repo1 = new ProductRepository(db1);
        var directSpec = new Specification<Product, Product>();
        directSpec.Query
            .AsNoTracking()
            .Include(p => p.Company)
            .OrderByResult(p => p.Name)
            .Select(p => p);
        var directPage1 = await repo1.PagedListAsync(directSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var directPage2 = await repo1.PagedListAsync(directSpec, new PagingFilter { Page = 2, PageSize = 2 });

        using var db2 = new OrderResultContext(connectionString);
        db2.Configuration.LazyLoadingEnabled = false;
        db2.Configuration.ProxyCreationEnabled = false;
        var repo2 = new ProductRepository(db2);
        var stringIncludeSpec = new Specification<Product, Product>();
        stringIncludeSpec.Query
            .AsNoTracking()
            .Include(nameof(Product.Company))
            .OrderByResultDescending(p => p.Name)
            .Take(2)
            .Select(p => p);
        var stringList = await repo2.ListAsync(stringIncludeSpec);

        using var db3 = new OrderResultContext(connectionString);
        db3.Configuration.LazyLoadingEnabled = false;
        db3.Configuration.ProxyCreationEnabled = false;
        var repo3 = new ProductRepository(db3);
        var baseInclude = new Specification<Product>();
        baseInclude.Query.AsNoTracking().Include(p => p.Company);
        var identityProj = new Specification<Product, Product>();
        identityProj.Query.OrderByResult(p => p.Name).Select(p => p);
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

    private static async Task RunSelectManyOrderResult(string connectionString)
    {
        using var db = new OrderResultContext(connectionString);
        var repo = new ProductRepository(db);
        var memSource = await db.Products.Include(p => p.Tags).AsNoTracking().ToListAsync();

        var flatSpec = new Specification<Product, TagDto>();
        flatSpec.Query
            .OrderByResult(t => t.Priority)
            .ThenByResultDescending(t => t.Label)
            .Skip(2)
            .Take(3)
            .SelectMany(p => p.Tags.Select(t => new TagDto { Label = t.Label, Priority = t.Priority }));
        var flatList = await repo.ListAsync(flatSpec);
        var flatMem = flatSpec.Evaluate(memSource).ToList();

        // EF6 PagedListAsync on ordered SelectMany (page 1 & page 2)!
        var flatPageSpec = new Specification<Product, TagDto>();
        flatPageSpec.Query
            .OrderByResult(t => t.Priority)
            .ThenByResult(t => t.Label)
            .SelectMany(p => p.Tags.Select(t => new TagDto { Label = t.Label, Priority = t.Priority }));
        var flatP1 = await repo.PagedListAsync(flatPageSpec, new PagingFilter { Page = 1, PageSize = 4 });
        var flatP2 = await db.Products.ToPagedListAsync(flatPageSpec, new PagingFilter { Page = 2, PageSize = 4 });

        // EF6 PagedListAsync on ordered Distinct SelectMany (page 1 & page 2)!
        var distinctManySpec = new Specification<Product, string>();
        distinctManySpec.Query
            .Distinct()
            .OrderByResultDescending(l => l)
            .SelectMany(p => p.Tags.Select(t => t.Label));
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

    private static async Task RunGroupedPostSelectOrder(string connectionString)
    {
        using var db = new OrderResultContext(connectionString);
        var repo = new ProductRepository(db);
        var memSource = await db.Products.AsNoTracking().ToListAsync();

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

        // EF6 PagedListAsync on GroupBy + Distinct + post-select OrderBy!
        var groupDistinctSpec = new Specification<Product, int>();
        groupDistinctSpec.Query
            .GroupBy(p => p.Category)
            .Select(g => g.Count())
            .Distinct()
            .OrderByDescending(c => c);
        var gdP1 = await repo.PagedListAsync(groupDistinctSpec, new PagingFilter { Page = 1, PageSize = 1 });
        var gdP2 = await db.Products.ToPagedListAsync(groupDistinctSpec, new PagingFilter { Page = 2, PageSize = 1 });
        var gdMem = groupDistinctSpec.Evaluate(memSource).ToList();

        // EF6 PagedListAsync on 2-arg GroupBy(key, result) + post-select OrderBy!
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

        var sharedSpec = new Specification<Product, string>();
        sharedSpec.Query
            .OrderByResultDescending(c => c)
            .GroupBy(p => p.Category)
            .Select(g => g.Key);
        var sharedList = await repo.ListAsync(sharedSpec);
        var sharedMem = sharedSpec.Evaluate(memSource).ToList();

        var stagedMatch = stagedList.Select(x => $"{x.Category}:{x.TotalPrice:0}").SequenceEqual(["Cat-2:60", "Cat-1:50"])
            && stagedMem.Select(x => $"{x.Category}:{x.TotalPrice:0}").SequenceEqual(["Cat-2:60", "Cat-1:50"]);
        var gdMatch = gdP1.Pagination.TotalItems == 2 && gdP1.Items.SequenceEqual([2]) && gdP2.Items.SequenceEqual([1]) && gdMem.SequenceEqual([2, 1]);
        var shMatch = shP1.Pagination.TotalItems == 4
            && shP1.Items.Select(x => x.Category).SequenceEqual(["Cat-4", "Cat-3"])
            && shP2.Items.Select(x => x.Category).SequenceEqual(["Cat-2", "Cat-1"])
            && shMem.Select(x => x.Category).SequenceEqual(["Cat-4", "Cat-3", "Cat-2", "Cat-1"]);
        var sharedMatch = sharedList.SequenceEqual(["Cat-4", "Cat-3", "Cat-2", "Cat-1"]) && sharedMem.SequenceEqual(sharedList);

        Console.WriteLine($"grouped-post-select-order: stagedMatch={stagedMatch}; distinctPagedMatch={gdMatch}; shorthandPagedMatch={shMatch}; sharedMatch={sharedMatch}");
    }

    private static async Task RunValidationAndConflicts(string connectionString)
    {
        using var db = new OrderResultContext(connectionString);
        var repo = new ProductRepository(db);
        var sqlCommands = new List<string>();
        db.Database.Log = msg => { if (msg.Contains("SELECT", StringComparison.OrdinalIgnoreCase)) sqlCommands.Add(msg); };
        var memSource = await db.Products.AsNoTracking().ToListAsync();

        var nullSpec = new Specification<Product, string>();
        var nullKeyThrows = false;
        try { nullSpec.Query.OrderByResult<Product, string, string>(null!); }
        catch (ArgumentNullException ex) when (ex.ParamName == "keySelector") { nullKeyThrows = true; }
        nullSpec.Query.Distinct().OrderByResult(c => c).Select(p => p.Category);
        var afterNullOk = (await repo.ListAsync(nullSpec)).SequenceEqual(["Cat-1", "Cat-2", "Cat-3", "Cat-4"]);

        var discardSpec = new Specification<Product, CategoryPriceDto>();
        discardSpec.Query
            .Distinct()
            .OrderByResult(d => d.Category, false)
            .ThenByResult(d => d.Price)
            .OrderByResultDescending(d => d.Price, true)
            .ThenByResult(d => d.Category, false)
            .ThenByResultDescending(d => d.Category)
            .Select(p => new CategoryPriceDto { Category = p.Category, Price = p.Price });
        var discardOk = discardSpec.Evaluate(memSource).Select(x => x.Price).SequenceEqual([50m, 40m, 30m, 20m, 20m, 10m]);

        sqlCommands.Clear();
        var dupSpec = new Specification<Product, string>();
        dupSpec.Query.OrderByResult(c => c).OrderByResultDescending(c => c).Select(p => p.Category);
        var dupThrows = await ThrowsAsync<DuplicateOrderChainException>(() => repo.ListAsync(dupSpec));

        var entityConflictSpec = new Specification<Product, string>();
        entityConflictSpec.Query.OrderBy(p => p.Name).OrderByResult(c => c).Select(p => p.Category);
        var entityConflictThrows = await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(entityConflictSpec));

        var groupConflictSpec = new Specification<Product, string>();
        groupConflictSpec.Query.GroupBy(p => p.Category).OrderBy(g => g.Key).Select(g => g.Key).OrderByDescending(c => c);
        var groupConflictThrows = await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(groupConflictSpec));

        var conflictSql = sqlCommands.Count;

        var inactiveEntitySpec = new Specification<Product, string>();
        inactiveEntitySpec.Query.OrderBy(p => p.Name, false).Distinct().OrderByResult(c => c).Select(p => p.Category);
        var inactiveEntityOk = (await repo.ListAsync(inactiveEntitySpec)).SequenceEqual(["Cat-1", "Cat-2", "Cat-3", "Cat-4"]);

        var inactiveResultSpec = new Specification<Product, string>();
        inactiveResultSpec.Query.OrderBy(p => p.Name).OrderByResult(c => c, false).Take(2).Select(p => p.Name);
        var inactiveResultOk = (await repo.ListAsync(inactiveResultSpec)).SequenceEqual(["P01", "P02"]);

        Console.WriteLine($"validation-and-conflicts: nullAtomic={nullKeyThrows && afterNullOk}; discard={discardOk}; dup={dupThrows}; entityConflict={entityConflictThrows}; groupConflict={groupConflictThrows}; conflictSql={conflictSql}; inactiveOk={inactiveEntityOk && inactiveResultOk}");
    }

    private static async Task RunUnorderedPagingRefused(string connectionString)
    {
        using var db = new OrderResultContext(connectionString);
        var repo = new ProductRepository(db);
        var sqlCommands = new List<string>();
        db.Database.Log = msg => { if (msg.Contains("SELECT", StringComparison.OrdinalIgnoreCase)) sqlCommands.Add(msg); };

        var unorderedSelectMany = new Specification<Product, string>();
        unorderedSelectMany.Query.OrderByResult(l => l, false).SelectMany(p => p.Tags.Select(t => t.Label));

        var unorderedDistinct = new Specification<Product, string>();
        unorderedDistinct.Query.Distinct().OrderByResult(c => c, false).Select(p => p.Category);

        var unorderedGroup = new Specification<Product, string>();
        unorderedGroup.Query.GroupBy(p => p.Category, g => g.Key).OrderBy(c => c, false);

        var unorderedGroupDistinct = new Specification<Product, int>();
        unorderedGroupDistinct.Query.GroupBy(p => p.Category).Select(g => g.Count()).Distinct().OrderBy(c => c, false);

        var p1 = new PagingFilter { Page = 1, PageSize = 2 };
        var p2 = new PagingFilter { Page = 2, PageSize = 2 };

        var manyRefused = await ThrowsAsync<NotSupportedException>(() => repo.PagedListAsync(unorderedSelectMany, p1))
            && await ThrowsAsync<NotSupportedException>(() => db.Products.ToPagedListAsync(unorderedSelectMany, p2));
        var distinctRefused = await ThrowsAsync<NotSupportedException>(() => repo.PagedListAsync(unorderedDistinct, p1))
            && await ThrowsAsync<NotSupportedException>(() => db.Products.ToPagedListAsync(unorderedDistinct, p2));
        var groupRefused = await ThrowsAsync<NotSupportedException>(() => repo.PagedListAsync(unorderedGroup, p1))
            && await ThrowsAsync<NotSupportedException>(() => db.Products.ToPagedListAsync(unorderedGroup, p2));
        var groupDistinctRefused = await ThrowsAsync<NotSupportedException>(() => repo.PagedListAsync(unorderedGroupDistinct, p1))
            && await ThrowsAsync<NotSupportedException>(() => db.Products.ToPagedListAsync(unorderedGroupDistinct, p2));

        Console.WriteLine($"ef6-unordered-paging-refused: selectMany={manyRefused}; distinct={distinctRefused}; group={groupRefused}; groupDistinct={groupDistinctRefused}; sqlCommands={sqlCommands.Count}");
    }

    private static async Task<bool> ThrowsAsync<TException>(Func<Task> action) where TException : Exception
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
}

sealed class OrderResultContext(string connectionString) : DbContext(connectionString)
{
    public DbSet<Company> Companies { get; set; } = null!;
    public DbSet<Product> Products { get; set; } = null!;
    public DbSet<ProductTag> ProductTags { get; set; } = null!;
}

sealed class ProductRepository(OrderResultContext dbContext) : RepositoryBase<Product>(dbContext);

sealed class Company
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public decimal Price { get; set; }
    public int CompanyId { get; set; }
    public virtual Company Company { get; set; } = null!;
    public virtual List<ProductTag> Tags { get; set; } = [];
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
