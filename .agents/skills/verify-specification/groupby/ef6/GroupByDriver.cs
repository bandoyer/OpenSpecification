// Drives #99, #100, #101, and #96's GroupBy support through the EF6 provider and In-Memory evaluator:
// single-key and composite-key grouped projections, 2-argument GroupBy(keySelector, resultSelector) shorthand,
// Having, strongly typed OrderBy/ThenBy, group Skip/Take, post-group Distinct, grouped PagedListAsync/ToPagedListAsync (and EF6 fail-fast guards),
// PostProcessingAction (list-only), EnableCache/WithCacheKey, builder/evaluator conflict validation,
// WithProjectionOf cloning, custom evaluator inheritance, IsSatisfiedBy/upcast criteria-only behavior,
// and 10.x contract checks.
using System.Data.Entity;
using System.Data.SqlClient;
using System.Globalization;
using System.Linq.Expressions;
using OpenSpecification;
using OpenSpecification.EntityFramework6;
using OpenSpecification.Paging;

const string Catalog = "VerifySpecificationGroupByEF6";

var server = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER");
if (string.IsNullOrEmpty(server))
{
    Console.Error.WriteLine("SPECIFICATION_TEST_SQL_SERVER is unset; verify run sets it.");
    return 2;
}

var connectionString = new SqlConnectionStringBuilder(server) { InitialCatalog = Catalog }.ToString();

Database.SetInitializer<GroupByContext>(null);
using (var db = new GroupByContext(connectionString))
{
    if (db.Database.Exists()) db.Database.Delete();
    db.Database.Create();

    var alpha = new Company { Name = "Alpha" };
    var beta = new Company { Name = "Beta" };
    db.Companies.AddRange([alpha, beta]);
    await db.SaveChangesAsync();

    db.Products.AddRange([
        new Product { Name = "P01", Category = "Cat-1", Price = 10, CompanyId = alpha.Id },
        new Product { Name = "P02", Category = "Cat-1", Price = 30, CompanyId = alpha.Id },
        new Product { Name = "P03", Category = "Cat-2", Price = 20, CompanyId = alpha.Id },
        new Product { Name = "P04", Category = "Cat-2", Price = 40, CompanyId = alpha.Id },
        new Product { Name = "P05", Category = "Cat-1", Price = 50, CompanyId = beta.Id },
        new Product { Name = "P06", Category = "Cat-2", Price = 60, CompanyId = beta.Id },
        new Product { Name = "P07", Category = "Cat-2", Price = 80, CompanyId = beta.Id },
    ]);
    await db.SaveChangesAsync();
}

try
{
    await GroupByDriver.Run(connectionString);
}
finally
{
    SqlConnection.ClearAllPools();
    using var db = new GroupByContext(connectionString);
    if (db.Database.Exists()) db.Database.Delete();
}

return 0;

static class GroupByDriver
{
    public static async Task Run(string connectionString)
    {
        RunContractSurface();
        await RunSingleAndCompositeGroups(connectionString);
        await RunHavingAndOrdering(connectionString);
        await RunSkipTakeDistinctAndPaging(connectionString);
        await RunPostProcessingAndCache(connectionString);
        await RunValidationAndConflicts(connectionString);
        await RunCompositionAndCustomEvaluators(connectionString);
        await RunShorthandOverload(connectionString);
    }

    private static void RunContractSurface()
    {
        var groupedPublic = typeof(IGroupedSpecificationBuilder<,,>).IsPublic;
        var orderedPublic = typeof(IOrderedGroupedSpecificationBuilder<,,>).IsPublic;
        var orderedInheritsGrouped = typeof(IGroupedSpecificationBuilder<Product, string, string>).IsAssignableFrom(typeof(IOrderedGroupedSpecificationBuilder<Product, string, string>));
        var groupedResultPublic = typeof(IGroupedResultSpecificationBuilder<,>).IsPublic;
        var dupExPublic = typeof(DuplicateGroupByException).IsPublic;
        var isolated = !typeof(ISpecificationBuilder<Product, string>).IsAssignableFrom(typeof(IGroupedSpecificationBuilder<Product, string, string>))
            && !typeof(ISpecificationBuilder<Product, string>).IsAssignableFrom(typeof(IOrderedGroupedSpecificationBuilder<Product, string, string>))
            && !typeof(ISpecificationBuilder<Product, string>).IsAssignableFrom(typeof(IGroupedResultSpecificationBuilder<Product, string>));
        var ifacesUntouched = typeof(ISpecification<Product>).GetMembers().All(m => !m.Name.Contains("GroupBy", StringComparison.OrdinalIgnoreCase))
            && typeof(ISpecification<Product, string>).GetMembers().All(m => !m.Name.Contains("GroupBy", StringComparison.OrdinalIgnoreCase))
            && typeof(IReadRepositoryBase<Product>).GetMembers().All(m => !m.Name.Contains("GroupBy", StringComparison.OrdinalIgnoreCase));
        var selectVoid = typeof(SpecificationBuilderExtensions)
            .GetMethods()
            .Where(m => m.Name is "Select" or "SelectMany" && m.GetParameters()[0].ParameterType.GetGenericTypeDefinition() == typeof(ISpecificationBuilder<,>))
            .All(m => m.ReturnType == typeof(void));

        Console.WriteLine($"contract-surface: grouped={groupedPublic}; ordered={orderedPublic}/{orderedInheritsGrouped}; result={groupedResultPublic}; dupEx={dupExPublic}; isolated={isolated}; ifacesUntouched={ifacesUntouched}; selectVoid={selectVoid}");
    }

    private static async Task RunSingleAndCompositeGroups(string connectionString)
    {
        var allCatSpec = new Specification<Product, CategorySummary>();
        allCatSpec.Query
            .Search(p => p.Category, "Cat-%")
            .AsNoTracking()
            .GroupBy(p => p.Category)
            .Select(g => new CategorySummary
            {
                Category = g.Key,
                Count = g.Count(),
                Sum = g.Sum(p => p.Price),
                Min = g.Min(p => p.Price),
                Max = g.Max(p => p.Price),
                Avg = g.Average(p => p.Price),
            });

        var alphaFilteredSpec = new Specification<Product, CategorySummary>();
        alphaFilteredSpec.Query
            .Where(p => p.Company.Name == "Alpha")
            .AsNoTracking()
            .GroupBy(p => p.Category)
            .Select(g => new CategorySummary
            {
                Category = g.Key,
                Count = g.Count(),
                Sum = g.Sum(p => p.Price),
                Min = g.Min(p => p.Price),
                Max = g.Max(p => p.Price),
                Avg = g.Average(p => p.Price),
            });

        var singleGroupSpec = new SingleResultSpecification<Product, CategorySummary>();
        singleGroupSpec.Query
            .Where(p => p.Company.Name == "Beta" && p.Category == "Cat-1")
            .GroupBy(p => p.Category)
            .Select(g => new CategorySummary { Category = g.Key, Count = g.Count(), Sum = g.Sum(p => p.Price) });

        var anonCompositeSpec = new Specification<Product, CompositeSummary>();
        anonCompositeSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .Select(g => new CompositeSummary { CompanyName = g.Key.CompanyName, Category = g.Key.Category, Count = g.Count(), Sum = g.Sum(p => p.Price) });

        var dtoCompositeSpec = new Specification<Product, CompositeSummary>();
        dtoCompositeSpec.Query
            .GroupBy(p => new CompositeKey { CompanyName = p.Company.Name, Category = p.Category })
            .Select(g => new CompositeSummary { CompanyName = g.Key.CompanyName, Category = g.Key.Category, Count = g.Count(), Sum = g.Sum(p => p.Price) });

        var emptyKeySpec = new Specification<Product, CategorySummary>();
        emptyKeySpec.Query
            .Where(p => p.Id < 0)
            .GroupBy(p => p.Category)
            .Select(g => new CategorySummary { Category = g.Key, Count = g.Count() });

        var emptyConstSpec = new Specification<Product, int>();
        emptyConstSpec.Query
            .Where(p => p.Id < 0)
            .GroupBy(_ => 1)
            .Select(g => g.Count());

        using var db = new GroupByContext(connectionString);
        var repo = new ProductRepository(db);

        var repoList = (await repo.ListAsync(allCatSpec)).OrderBy(x => x.Category, StringComparer.Ordinal).ToList();
        var dbSetList = (await db.Products.ToListAsync(allCatSpec)).OrderBy(x => x.Category, StringComparer.Ordinal).ToList();
        var dbSetEnum = (await db.Products.ToEnumerableAsync(allCatSpec)).OrderBy(x => x.Category, StringComparer.Ordinal).ToList();
        var withSpecList = (await db.Products.WithSpecification(allCatSpec).ToListAsync()).OrderBy(x => x.Category, StringComparer.Ordinal).ToList();
        var first = await repo.FirstOrDefaultAsync(singleGroupSpec);
        var single = await repo.SingleOrDefaultAsync(singleGroupSpec);

        var alphaList = (await repo.ListAsync(alphaFilteredSpec)).OrderBy(x => x.Category, StringComparer.Ordinal).ToList();
        var anonList = (await repo.ListAsync(anonCompositeSpec)).OrderBy(x => x.CompanyName, StringComparer.Ordinal).ThenBy(x => x.Category, StringComparer.Ordinal).ToList();
        var dtoList = (await repo.ListAsync(dtoCompositeSpec)).OrderBy(x => x.CompanyName, StringComparer.Ordinal).ThenBy(x => x.Category, StringComparer.Ordinal).ToList();

        var emptyKeyCount = (await repo.ListAsync(emptyKeySpec)).Count;
        var emptyConstCount = (await repo.ListAsync(emptyConstSpec)).Count;

        var activeEntities = await db.Products.Include(p => p.Company).AsNoTracking().ToListAsync();
        var memAll = allCatSpec.Evaluate(activeEntities).OrderBy(x => x.Category, StringComparer.Ordinal).ToList();
        var memAnon = anonCompositeSpec.Evaluate(activeEntities).OrderBy(x => x.CompanyName, StringComparer.Ordinal).ThenBy(x => x.Category, StringComparer.Ordinal).ToList();
        var memDto = dtoCompositeSpec.Evaluate(activeEntities).OrderBy(x => x.CompanyName, StringComparer.Ordinal).ThenBy(x => x.Category, StringComparer.Ordinal).ToList();
        var memEmptyKey = emptyKeySpec.Evaluate(activeEntities).Count();
        var memEmptyConst = emptyConstSpec.Evaluate(activeEntities).Count();

        var singleStr = string.Join(",", repoList.Select(FormatCat));
        var surfacesMatch = singleStr == string.Join(",", dbSetList.Select(FormatCat))
            && singleStr == string.Join(",", dbSetEnum.Select(FormatCat))
            && singleStr == string.Join(",", withSpecList.Select(FormatCat))
            && singleStr == string.Join(",", memAll.Select(FormatCat));

        var anonStr = string.Join(",", anonList.Select(FormatComp));
        var dtoStr = string.Join(",", dtoList.Select(FormatComp));
        var compositeMatch = anonStr == dtoStr
            && anonStr == string.Join(",", memAnon.Select(FormatComp))
            && anonStr == string.Join(",", memDto.Select(FormatComp));

        Console.WriteLine($"groupby-single-and-composite: single=[{singleStr}]; surfacesMatch={surfacesMatch}; filtered=[{string.Join(",", alphaList.Select(x => $"{x.Category}:{x.Count}/{x.Sum}"))}]; first={first?.Category}:{first?.Sum}; singleRes={single?.Category}:{single?.Sum}; composite=[{anonStr}]; compositeMatch={compositeMatch}; empty={emptyKeyCount}/{emptyConstCount}/{memEmptyKey}/{memEmptyConst}");
    }

    private static async Task RunHavingAndOrdering(string connectionString)
    {
        var havingAndSpec = new Specification<Product, CompositeSummary>();
        havingAndSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .Having(g => g.Count() >= 2)
            .Having(g => g.Count() > 99, condition: false)
            .Having(g => g.Sum(p => p.Price) >= 50)
            .OrderByDescending(g => g.Sum(p => p.Price))
            .Select(g => new CompositeSummary
            {
                CompanyName = g.Key.CompanyName,
                Category = g.Key.Category,
                Count = g.Count(),
                Sum = g.Sum(p => p.Price),
            });

        var orderThenHavingSpec = new Specification<Product, CompositeSummary>();
        orderThenHavingSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .OrderByDescending(g => g.Sum(p => p.Price))
            .Having(g => g.Count() >= 2)
            .Having(g => g.Sum(p => p.Price) >= 50)
            .Select(g => new CompositeSummary
            {
                CompanyName = g.Key.CompanyName,
                Category = g.Key.Category,
                Count = g.Count(),
                Sum = g.Sum(p => p.Price),
            });

        var unprojectedAggOrderSpec = new Specification<Product, string>();
        unprojectedAggOrderSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key.CompanyName)
            .ThenByDescending(g => g.Sum(p => p.Price))
            .Select(g => g.Key.CompanyName + "/" + g.Key.Category);

        var avgOrderSpec = new Specification<Product, string>();
        avgOrderSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .OrderBy(g => g.Average(p => p.Price))
            .Select(g => g.Key.CompanyName + "/" + g.Key.Category);

        var maxOrderSpec = new Specification<Product, string>();
        maxOrderSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .OrderByDescending(g => g.Max(p => p.Price))
            .Select(g => g.Key.CompanyName + "/" + g.Key.Category);

        var discardedPrimarySpec = new Specification<Product, string>();
        discardedPrimarySpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .OrderBy(g => g.Key.Category, condition: false)
            .ThenByDescending(g => g.Sum(p => p.Price))
            .OrderByDescending(g => g.Sum(p => p.Price), condition: true)
            .ThenBy(g => g.Key.CompanyName)
            .Select(g => g.Key.CompanyName + "/" + g.Key.Category);

        var nestedDiscardAndSavedHandleSpec = new Specification<Product, string>();
        var activeOrdHandle = nestedDiscardAndSavedHandleSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .OrderByDescending(g => g.Count());
        activeOrdHandle
            .ThenBy(g => g.Key.CompanyName, condition: false)
            .ThenByDescending(g => g.Sum(p => p.Price));
        activeOrdHandle
            .ThenBy(g => g.Sum(p => p.Price))
            .Select(g => g.Key.CompanyName + "/" + g.Key.Category);

        var emptyHavingOrderSpec = new Specification<Product, string>();
        emptyHavingOrderSpec.Query
            .Where(p => p.Id < 0)
            .GroupBy(p => p.Category)
            .Having(g => g.Count() > 0)
            .OrderByDescending(g => g.Sum(p => p.Price))
            .ThenBy(g => g.Key)
            .Select(g => g.Key);

        var dupOrderDirectSpec = new Specification<Product, string>();
        dupOrderDirectSpec.Query
            .GroupBy(p => p.Category)
            .OrderBy(g => g.Key)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key);

        var dupOrderAcrossHavingSpec = new Specification<Product, string>();
        dupOrderAcrossHavingSpec.Query
            .GroupBy(p => p.Category)
            .OrderBy(g => g.Key)
            .Having(g => g.Count() > 0)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key);

        var oneActiveOneFalseOrderSpec = new Specification<Product, string>();
        oneActiveOneFalseOrderSpec.Query
            .GroupBy(p => p.Category)
            .OrderBy(g => g.Key, condition: true)
            .OrderByDescending(g => g.Count(), condition: false)
            .Select(g => g.Key);

        var nullGuardsOk = Throws<ArgumentNullException>(() =>
        {
            var s = new Specification<Product, string>();
            s.Query.GroupBy(p => p.Category).Having(null!);
        }) && Throws<ArgumentNullException>(() =>
        {
            var s = new Specification<Product, string>();
            s.Query.GroupBy(p => p.Category).OrderBy<Product, string, string, string>(null!);
        });
        var inactiveNullSpec = new Specification<Product, string>();
        inactiveNullSpec.Query
            .GroupBy(p => p.Category)
            .Having(null!, condition: false)
            .OrderBy<Product, string, string, string>(null!, condition: false)
            .Select(g => g.Key);

        var cloneSource = new Specification<Product>();
        var cloneTemplate = new Specification<Product, string>();
        var templateGrouped = cloneTemplate.Query
            .GroupBy(p => p.Category)
            .Having(g => g.Count() >= 1);
        templateGrouped.OrderBy(g => g.Key).Select(g => g.Key);

        var clonedSpec = cloneSource.WithProjectionOf(cloneTemplate);
        templateGrouped.Having(g => g.Count() >= 4);
        templateGrouped.OrderByDescending(g => g.Count());

        using var db = new GroupByContext(connectionString);
        var activeEntities = await db.Products.Include(p => p.Company).AsNoTracking().ToListAsync();

        var sqlCommands = new List<string>();
        db.Database.Log = msg => { if (msg.Contains("SELECT", StringComparison.OrdinalIgnoreCase)) sqlCommands.Add(msg); };
        var repo = new ProductRepository(db);

        var havingList = await repo.ListAsync(havingAndSpec);
        var orderThenHavingList = await repo.ListAsync(orderThenHavingSpec);
        var havingMem = havingAndSpec.Evaluate(activeEntities).ToList();

        var aggList = await repo.ListAsync(unprojectedAggOrderSpec);
        var aggDbSetList = await db.Products.ToListAsync(unprojectedAggOrderSpec);
        var aggDbSetEnum = (await db.Products.ToEnumerableAsync(unprojectedAggOrderSpec)).ToList();
        var aggWithSpec = await db.Products.WithSpecification(unprojectedAggOrderSpec).ToListAsync();
        var aggFirst = await repo.FirstOrDefaultAsync(unprojectedAggOrderSpec);
        var aggMem = unprojectedAggOrderSpec.Evaluate(activeEntities).ToList();

        var avgList = await repo.ListAsync(avgOrderSpec);
        var avgMem = avgOrderSpec.Evaluate(activeEntities).ToList();
        var maxList = await repo.ListAsync(maxOrderSpec);
        var maxMem = maxOrderSpec.Evaluate(activeEntities).ToList();

        var discardedPrimaryList = await repo.ListAsync(discardedPrimarySpec);
        var discardedPrimaryMem = discardedPrimarySpec.Evaluate(activeEntities).ToList();
        var nestedDiscardList = await repo.ListAsync(nestedDiscardAndSavedHandleSpec);
        var nestedDiscardMem = nestedDiscardAndSavedHandleSpec.Evaluate(activeEntities).ToList();
        var emptyCountSql = (await repo.ListAsync(emptyHavingOrderSpec)).Count;
        var emptyCountMem = emptyHavingOrderSpec.Evaluate(activeEntities).Count();
        var oneActiveOrderList = await repo.ListAsync(oneActiveOneFalseOrderSpec);
        var inactiveNullCount = (await repo.ListAsync(inactiveNullSpec)).Count;

        sqlCommands.Clear();
        var dupOrderOk = Throws<DuplicateOrderChainException>(() => dupOrderDirectSpec.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<DuplicateOrderChainException>(() => repo.ListAsync(dupOrderDirectSpec))
            && await ThrowsAsync<DuplicateOrderChainException>(() => db.Products.ToListAsync(dupOrderDirectSpec))
            && Throws<DuplicateOrderChainException>(() => dupOrderAcrossHavingSpec.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<DuplicateOrderChainException>(() => repo.ListAsync(dupOrderAcrossHavingSpec));
        var dupOrderSql = sqlCommands.Count;

        var clonedSql = await repo.ListAsync(clonedSpec);
        var clonedMem = clonedSpec.Evaluate(activeEntities).ToList();
        var templateNowDup = Throws<DuplicateOrderChainException>(() => cloneTemplate.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<DuplicateOrderChainException>(() => repo.ListAsync(cloneTemplate));

        var havingStr = string.Join(",", havingList.Select(FormatComp));
        var havingMatch = havingStr == string.Join(",", orderThenHavingList.Select(FormatComp))
            && havingStr == string.Join(",", havingMem.Select(FormatComp));
        var aggStr = string.Join(",", aggList);
        var aggSurfacesMatch = aggStr == string.Join(",", aggDbSetList)
            && aggStr == string.Join(",", aggDbSetEnum)
            && aggStr == string.Join(",", aggWithSpec)
            && aggStr == string.Join(",", aggMem)
            && aggFirst == "Alpha/Cat-2";
        var avgMaxMatch = avgList.SequenceEqual(avgMem) && maxList.SequenceEqual(maxMem);
        var chainIsolationMatch = discardedPrimaryList.SequenceEqual(discardedPrimaryMem)
            && nestedDiscardList.SequenceEqual(nestedDiscardMem);
        var cloneNoLeak = clonedSql.SequenceEqual(["Cat-1", "Cat-2"])
            && clonedMem.SequenceEqual(["Cat-1", "Cat-2"])
            && templateNowDup;

        Console.WriteLine($"having-and-ordering: having=[{havingStr}]; havingMatch={havingMatch}; aggOrder=[{aggStr}]; aggSurfacesMatch={aggSurfacesMatch}; avg=[{string.Join(",", avgList)}]; max=[{string.Join(",", maxList)}]; avgMaxMatch={avgMaxMatch}; discardedPrimary=[{string.Join(",", discardedPrimaryList)}]; nestedDiscard=[{string.Join(",", nestedDiscardList)}]; chainIsolationMatch={chainIsolationMatch}; empty={emptyCountSql}/{emptyCountMem}; dupOrder={dupOrderOk}/sql={dupOrderSql}; oneActive=[{string.Join(",", oneActiveOrderList)}]; nullGuards={nullGuardsOk}/inactiveCount={inactiveNullCount}; cloneNoLeak={cloneNoLeak}");
    }

    private static async Task RunSkipTakeDistinctAndPaging(string connectionString)
    {
        var preSelectSliceSpec = new Specification<Product, string>();
        preSelectSliceSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .OrderByDescending(g => g.Sum(p => p.Price))
            .Skip(99, condition: false)
            .Take(0, condition: false)
            .Skip(1)
            .Take(2)
            .Select(g => g.Key.CompanyName + "/" + g.Key.Category);

        var postSelectSliceSpec = new Specification<Product, string>();
        postSelectSliceSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .OrderByDescending(g => g.Sum(p => p.Price))
            .Select(g => g.Key.CompanyName + "/" + g.Key.Category)
            .Skip(99, condition: false)
            .Take(0, condition: false)
            .Skip(1)
            .Take(2);

        var skipZeroSpec = new Specification<Product, string>();
        skipZeroSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .OrderByDescending(g => g.Sum(p => p.Price))
            .Skip(0)
            .Select(g => g.Key.CompanyName + "/" + g.Key.Category);

        var takeZeroSpec = new Specification<Product, string>();
        takeZeroSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .OrderByDescending(g => g.Sum(p => p.Price))
            .Select(g => g.Key.CompanyName + "/" + g.Key.Category)
            .Take(0);

        var dupSliceGuardsOk = Throws<DuplicateSkipException>(() =>
        {
            var s = new Specification<Product, string>();
            s.Query.GroupBy(p => p.Category).Skip(1).Skip(2);
        }) && Throws<DuplicateSkipException>(() =>
        {
            var s = new Specification<Product, string>();
            s.Query.GroupBy(p => p.Category).Skip(1).Select(g => g.Key).Skip(2);
        }) && Throws<DuplicateSkipException>(() =>
        {
            var s = new Specification<Product, string>();
            s.Query.GroupBy(p => p.Category).Select(g => g.Key).Skip(1).Skip(2);
        }) && Throws<DuplicateTakeException>(() =>
        {
            var s = new Specification<Product, string>();
            s.Query.GroupBy(p => p.Category).Take(2).Take(1);
        }) && Throws<DuplicateTakeException>(() =>
        {
            var s = new Specification<Product, string>();
            s.Query.GroupBy(p => p.Category).Take(2).Select(g => g.Key).Take(1);
        }) && Throws<DuplicateTakeException>(() =>
        {
            var s = new Specification<Product, string>();
            s.Query.GroupBy(p => p.Category).Select(g => g.Key).Take(2).Take(1);
        });

        var nullGuardsOk = Throws<ArgumentNullException>(() => ((IGroupedSpecificationBuilder<Product, string, string>)null!).Skip(1))
            && Throws<ArgumentNullException>(() => ((IGroupedSpecificationBuilder<Product, string, string>)null!).Take(1))
            && Throws<ArgumentNullException>(() => ((IGroupedResultSpecificationBuilder<Product, string>)null!).Skip(1))
            && Throws<ArgumentNullException>(() => ((IGroupedResultSpecificationBuilder<Product, string>)null!).Take(1))
            && Throws<ArgumentNullException>(() => ((IGroupedResultSpecificationBuilder<Product, string>)null!).Distinct());

        var postDistinctSpec = new Specification<Product, int>();
        postDistinctSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .Select(g => g.Count())
            .Distinct();

        var preDistinctSpec = new Specification<Product, int>();
        preDistinctSpec.Query
            .Distinct()
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .Select(g => g.Count());

        var distinctFalseSpec = new Specification<Product, int>();
        distinctFalseSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .Select(g => g.Count())
            .Distinct(condition: false);

        var distinctBeforeTakeSpec = new Specification<Product, int>();
        distinctBeforeTakeSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .Select(g => g.Count())
            .Distinct()
            .Take(3);

        var orderDistinctPostSpec = new Specification<Product, int>();
        orderDistinctPostSpec.Query
            .GroupBy(p => p.Category)
            .OrderBy(g => g.Key)
            .Select(g => g.Count())
            .Distinct();

        var orderDistinctPreSpec = new Specification<Product, int>();
        orderDistinctPreSpec.Query
            .Distinct()
            .GroupBy(p => p.Category)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Count());

        var inactiveOrderDistinctSpec = new Specification<Product, int>();
        inactiveOrderDistinctSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .OrderBy(g => g.Key.Category, condition: false)
            .Select(g => g.Count())
            .Distinct();

        var orderedPagedSpec = new Specification<Product, string>();
        orderedPagedSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .OrderByDescending(g => g.Sum(p => p.Price))
            .Select(g => g.Key.CompanyName + "/" + g.Key.Category)
            .PostProcessingAction(items => items.Reverse());

        var havingPagedSpec = new Specification<Product, string>();
        havingPagedSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .Having(g => g.Sum(p => p.Price) >= 50)
            .OrderByDescending(g => g.Sum(p => p.Price))
            .Select(g => g.Key.CompanyName + "/" + g.Key.Category);

        var emptyPagedSpec = new Specification<Product, string>();
        emptyPagedSpec.Query
            .Where(p => p.Id < 0)
            .GroupBy(p => p.Category)
            .OrderBy(g => g.Key)
            .Select(g => g.Key);

        var unorderedPagedSpec = new Specification<Product, string>();
        unorderedPagedSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .Select(g => g.Key.CompanyName + "/" + g.Key.Category);

        var inactiveOrderPagedSpec = new Specification<Product, string>();
        inactiveOrderPagedSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .OrderBy(g => g.Key.Category, condition: false)
            .Select(g => g.Key.CompanyName + "/" + g.Key.Category);

        var cloneSource = new Specification<Product>();
        var cloneSliceTemplate = new Specification<Product, string>();
        var cloneSliceResult = cloneSliceTemplate.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .OrderByDescending(g => g.Sum(p => p.Price))
            .Skip(1)
            .Select(g => g.Key.CompanyName + "/" + g.Key.Category);
        var clonedSlice = cloneSource.WithProjectionOf(cloneSliceTemplate);
        cloneSliceResult.Take(1);

        var cloneDistinctTemplate = new Specification<Product, int>();
        cloneDistinctTemplate.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category })
            .Select(g => g.Count())
            .Distinct();
        var clonedDistinct = cloneSource.WithProjectionOf(cloneDistinctTemplate);

        using var db = new GroupByContext(connectionString);
        var activeEntities = await db.Products.Include(p => p.Company).AsNoTracking().ToListAsync();

        var sqlCommands = new List<string>();
        db.Database.Log = msg => { if (msg.Contains("SELECT", StringComparison.OrdinalIgnoreCase)) sqlCommands.Add(msg); };
        var repo = new ProductRepository(db);
        var tenantAlphaRepo = new TenantAlphaProductRepository(db);
        var smallPageRepo = new SmallPageProductRepository(db);

        var preSliceSql = await repo.ListAsync(preSelectSliceSpec);
        var postSliceSql = await repo.ListAsync(postSelectSliceSpec);
        var preSliceMem = preSelectSliceSpec.Evaluate(activeEntities).ToList();
        var postSliceMem = postSelectSliceSpec.Evaluate(activeEntities).ToList();
        var sliceMatch = preSliceSql.SequenceEqual(["Alpha/Cat-2", "Beta/Cat-1"])
            && postSliceSql.SequenceEqual(preSliceSql)
            && preSliceMem.SequenceEqual(preSliceSql)
            && postSliceMem.SequenceEqual(preSliceSql);

        sqlCommands.Clear();
        var skipZeroSql = await repo.ListAsync(skipZeroSpec);
        var skipZeroNoOffset = sqlCommands.All(c => !c.Contains("OFFSET", StringComparison.OrdinalIgnoreCase) && !c.Contains("ROW_NUMBER", StringComparison.OrdinalIgnoreCase));
        var skipZeroOk = skipZeroSql.Count == 4 && skipZeroNoOffset;
        var takeZeroOk = (await repo.ListAsync(takeZeroSpec)).Count == 0 && !takeZeroSpec.Evaluate(activeEntities).Any();

        var postDistinctSql = (await repo.ListAsync(postDistinctSpec)).OrderBy(x => x).ToList();
        var preDistinctSql = (await repo.ListAsync(preDistinctSpec)).OrderBy(x => x).ToList();
        var postDistinctMem = postDistinctSpec.Evaluate(activeEntities).OrderBy(x => x).ToList();
        var preDistinctMem = preDistinctSpec.Evaluate(activeEntities).OrderBy(x => x).ToList();
        var distinctFalseCount = (await repo.ListAsync(distinctFalseSpec)).Count;
        var distinctTakeSql = (await repo.ListAsync(distinctBeforeTakeSpec)).Count;
        var distinctTakeMem = distinctBeforeTakeSpec.Evaluate(activeEntities).Count();
        var inactiveOrderDistinctSql = (await repo.ListAsync(inactiveOrderDistinctSpec)).OrderBy(x => x).ToList();
        var distinctOk = postDistinctSpec.IsDistinct
            && !distinctFalseSpec.IsDistinct
            && postDistinctSql.SequenceEqual([1, 2])
            && preDistinctSql.SequenceEqual([1, 2])
            && postDistinctMem.SequenceEqual([1, 2])
            && preDistinctMem.SequenceEqual([1, 2])
            && distinctFalseCount == 4
            && distinctTakeSql == 2 && distinctTakeMem == 2
            && inactiveOrderDistinctSql.SequenceEqual([1, 2]);

        sqlCommands.Clear();
        var orderDistinctBlocked = Throws<NotSupportedException>(() => orderDistinctPostSpec.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(orderDistinctPostSpec))
            && await ThrowsAsync<NotSupportedException>(() => db.Products.ToListAsync(orderDistinctPostSpec))
            && Throws<NotSupportedException>(() => orderDistinctPreSpec.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(orderDistinctPreSpec));
        var ensurePageableOk = await ThrowsArgSpecAsync(() => repo.PagedListAsync(preSelectSliceSpec, new PagingFilter { Page = 1, PageSize = 2 }))
            && await ThrowsArgSpecAsync(() => repo.PagedListAsync(postSelectSliceSpec, new PagingFilter { Page = 1, PageSize = 2 }))
            && await ThrowsArgSpecAsync(() => db.Products.ToPagedListAsync(takeZeroSpec, new PagingFilter { Page = 1, PageSize = 2 }));
        var ef6UnsupportedPagingBlocked = await ThrowsAsync<NotSupportedException>(() => repo.PagedListAsync(unorderedPagedSpec, new PagingFilter { Page = 1, PageSize = 2 }))
            && await ThrowsAsync<NotSupportedException>(() => repo.PagedListAsync(unorderedPagedSpec, new PagingFilter { Page = 2, PageSize = 2 }))
            && await ThrowsAsync<NotSupportedException>(() => db.Products.ToPagedListAsync(inactiveOrderPagedSpec, new PagingFilter { Page = 1, PageSize = 2 }))
            && await ThrowsAsync<NotSupportedException>(() => repo.PagedListAsync(postDistinctSpec, new PagingFilter { Page = 1, PageSize = 2 }))
            && await ThrowsAsync<NotSupportedException>(() => repo.PagedListAsync(postDistinctSpec, new PagingFilter { Page = 2, PageSize = 2 }))
            && await ThrowsAsync<NotSupportedException>(() => db.Products.ToPagedListAsync(preDistinctSpec, new PagingFilter { Page = 1, PageSize = 2 }));
        var blockedSqlCount = sqlCommands.Count;

        var skipZeroPaged = await repo.PagedListAsync(skipZeroSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var skipZeroPageableOk = skipZeroPaged.Pagination.TotalItems == 4 && skipZeroPaged.Items.Count == 2;

        var p1 = await repo.PagedListAsync(orderedPagedSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var p2 = await repo.PagedListAsync(orderedPagedSpec, new PagingFilter { Page = 2, PageSize = 2 });
        var pClamped = await repo.PagedListAsync(orderedPagedSpec, new PagingFilter { Page = 99, PageSize = 2 });
        var p2DbSet = await db.Products.ToPagedListAsync(orderedPagedSpec, new PagingFilter { Page = 2, PageSize = 2 });
        var pHaving = await repo.PagedListAsync(havingPagedSpec, new PagingFilter { Page = 2, PageSize = 2 });
        var pEmpty = await repo.PagedListAsync(emptyPagedSpec, new PagingFilter { Page = 2, PageSize = 2 });
        var pTenant1 = await tenantAlphaRepo.PagedListAsync(orderedPagedSpec, new PagingFilter { Page = 1, PageSize = 1 });
        var pTenant2 = await tenantAlphaRepo.PagedListAsync(orderedPagedSpec, new PagingFilter { Page = 2, PageSize = 1 });
        var pSmall = await smallPageRepo.PagedListAsync(orderedPagedSpec, new PagingFilter { Page = 1 });

        var orderedPagingOk = p1.Items.SequenceEqual(["Beta/Cat-2", "Alpha/Cat-2"])
            && p1.Pagination is { Page: 1, PageSize: 2, TotalItems: 4, TotalPages: 2, HasPrevious: false, HasNext: true }
            && p2.Items.SequenceEqual(["Beta/Cat-1", "Alpha/Cat-1"])
            && p2.Pagination is { Page: 2, PageSize: 2, TotalItems: 4, TotalPages: 2, HasPrevious: true, HasNext: false }
            && pClamped.Items.SequenceEqual(["Beta/Cat-1", "Alpha/Cat-1"])
            && pClamped.Pagination.Page == 2
            && p2DbSet.Items.SequenceEqual(p2.Items) && p2DbSet.Pagination.TotalItems == 4
            && pHaving.Items.SequenceEqual(["Beta/Cat-1"]) && pHaving.Pagination is { TotalItems: 3, TotalPages: 2 }
            && pEmpty.Items.Count == 0 && pEmpty.Pagination is { Page: 1, TotalItems: 0, TotalPages: 1 }
            && pTenant1.Items.SequenceEqual(["Alpha/Cat-2"]) && pTenant1.Pagination is { TotalItems: 2, TotalPages: 2 }
            && pTenant2.Items.SequenceEqual(["Alpha/Cat-1"]) && pTenant2.Pagination is { TotalItems: 2, TotalPages: 2 }
            && pSmall.Pagination is { PageSize: 2, TotalItems: 4, TotalPages: 2 };

        var clonedSliceSql = await repo.ListAsync(clonedSlice);
        var clonedSliceMem = clonedSlice.Evaluate(activeEntities).ToList();
        var templateSliceSql = await repo.ListAsync(cloneSliceTemplate);
        var clonedDistinctSql = (await repo.ListAsync(clonedDistinct)).OrderBy(x => x).ToList();
        var cloneOk = clonedSliceSql.SequenceEqual(["Alpha/Cat-2", "Beta/Cat-1", "Alpha/Cat-1"])
            && clonedSliceMem.SequenceEqual(clonedSliceSql)
            && templateSliceSql.SequenceEqual(["Alpha/Cat-2"])
            && clonedDistinct.IsDistinct
            && clonedDistinctSql.SequenceEqual([1, 2]);

        Console.WriteLine($"skip-take-distinct-paging: slice=[{string.Join(",", preSliceSql)}]/match={sliceMatch}; skip0={skipZeroOk}; take0={takeZeroOk}; dupGuards={dupSliceGuardsOk}; nullGuards={nullGuardsOk}; distinct={distinctOk}; orderDistinctBlocked={orderDistinctBlocked}; ensurePageable={ensurePageableOk}/skip0Pageable={skipZeroPageableOk}; ef6UnsupportedBlocked={ef6UnsupportedPagingBlocked}/blockedSql={blockedSqlCount}; orderedPaging={orderedPagingOk}; clone={cloneOk}");
    }

    private static async Task RunPostProcessingAndCache(string connectionString)
    {
        var spec = new SingleResultSpecification<Product, string>();
        spec.Query
            .Where(p => p.Company.Name == "Beta" && p.Category == "Cat-1")
            .GroupBy(p => p.Category)
            .Select(g => g.Key)
            .PostProcessingAction(items => items.Select(x => $"POST:{x}"))
            .EnableCache("GroupedCat", "Beta", 1);

        var condCacheFalse = new Specification<Product, string>();
        condCacheFalse.Query
            .GroupBy(p => p.Category)
            .Select(g => g.Key)
            .EnableCache("Ignored", false, "X")
            .WithCacheKey("AlsoIgnored", false);

        var withKeySpec = new Specification<Product, string>();
        withKeySpec.Query
            .GroupBy(p => p.Category)
            .Select(g => g.Key)
            .WithCacheKey("CustomKey");

        var emptyKeyThrows = Throws<ArgumentException>(() =>
        {
            var s = new Specification<Product, string>();
            s.Query.GroupBy(p => p.Category).Select(g => g.Key).EnableCache("");
        }) && Throws<ArgumentException>(() =>
        {
            var s = new Specification<Product, string>();
            s.Query.GroupBy(p => p.Category).Select(g => g.Key).WithCacheKey("");
        });

        using var db = new GroupByContext(connectionString);
        var repo = new ProductRepository(db);
        var activeEntities = await db.Products.Include(p => p.Company).AsNoTracking().ToListAsync();

        var listItem = (await repo.ListAsync(spec)).Single();
        var dbSetListItem = (await db.Products.ToListAsync(spec)).Single();
        var dbSetEnumItem = (await db.Products.ToEnumerableAsync(spec)).Single();
        var memItem = spec.Evaluate(activeEntities).Single();
        var firstItem = await repo.FirstOrDefaultAsync(spec);
        var singleItem = await repo.SingleOrDefaultAsync(spec);

        Console.WriteLine($"postprocessing-and-cache: list={listItem}; dbSetList={dbSetListItem}; dbSetEnum={dbSetEnumItem}; mem={memItem}; first={firstItem}; single={singleItem}; cache={spec.CacheKey}/{spec.CacheEnabled}; withKey={withKeySpec.CacheKey}; condFalse={condCacheFalse.CacheEnabled}; emptyThrows={emptyKeyThrows}");
    }

    private static async Task RunValidationAndConflicts(string connectionString)
    {
        var dupSpec = new Specification<Product, string>();
        dupSpec.Query.GroupBy(p => p.Category).Select(g => g.Key);
        var dupThrew = false;
        try
        {
            dupSpec.Query.GroupBy(p => p.Name);
        }
        catch (DuplicateGroupByException)
        {
            dupThrew = true;
        }

        var missingSelectSpec = new Specification<Product, string>();
        missingSelectSpec.Query.GroupBy(p => p.Category);

        var mixedSelectFirstSpec = new Specification<Product, string>();
        mixedSelectFirstSpec.Query.Select(p => p.Category);
        mixedSelectFirstSpec.Query.GroupBy(p => p.Category).Select(g => g.Key);

        var mixedSelectManySpec = new Specification<Product, string>();
        mixedSelectManySpec.Query.GroupBy(p => p.Category);
        mixedSelectManySpec.Query.SelectMany(p => new[] { p.Category });

        var preOrderSpec = new Specification<Product, string>();
        preOrderSpec.Query.OrderBy(p => p.Name).GroupBy(p => p.Category).Select(g => g.Key);

        var preSkipSpec = new Specification<Product, string>();
        preSkipSpec.Query.Skip(1).GroupBy(p => p.Category).Select(g => g.Key);

        var preTakeSpec = new Specification<Product, string>();
        preTakeSpec.Query.Take(1).GroupBy(p => p.Category).Select(g => g.Key);

        var includeIgnoredSpec = new Specification<Product, string>();
        includeIgnoredSpec.Query.Include(p => p.Company).Include("Company").GroupBy(p => p.Category).Select(g => g.Key);

        using var db = new GroupByContext(connectionString);
        var activeEntities = await db.Products.Include(p => p.Company).AsNoTracking().ToListAsync();

        var sqlCommands = new List<string>();
        db.Database.Log = msg => { if (msg.Contains("SELECT", StringComparison.OrdinalIgnoreCase)) sqlCommands.Add(msg); };
        var repo = new ProductRepository(db);

        var dupUnmutated = dupSpec.Evaluate(activeEntities).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(["Cat-1", "Cat-2"]);

        sqlCommands.Clear();
        var missingSelectOk = Throws<SelectorNotFoundException>(() => missingSelectSpec.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<SelectorNotFoundException>(() => repo.ListAsync(missingSelectSpec))
            && await ThrowsAsync<SelectorNotFoundException>(() => db.Products.ToListAsync(missingSelectSpec));

        var concurrentOk = Throws<ConcurrentSelectorsException>(() => mixedSelectFirstSpec.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<ConcurrentSelectorsException>(() => repo.ListAsync(mixedSelectFirstSpec))
            && Throws<ConcurrentSelectorsException>(() => mixedSelectManySpec.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<ConcurrentSelectorsException>(() => repo.ListAsync(mixedSelectManySpec));

        var preOrderOk = Throws<NotSupportedException>(() => preOrderSpec.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(preOrderSpec));

        var prePagingOk = Throws<NotSupportedException>(() => preSkipSpec.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(preSkipSpec))
            && Throws<NotSupportedException>(() => preTakeSpec.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(preTakeSpec));

        var conflictSqlCount = sqlCommands.Count;

        var includeIgnoredOk = (await repo.ListAsync(includeIgnoredSpec)).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(["Cat-1", "Cat-2"])
            && includeIgnoredSpec.Evaluate(activeEntities).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(["Cat-1", "Cat-2"]);

        Console.WriteLine($"validation-and-conflicts: dup={dupThrew}/{dupUnmutated}; missingSelect={missingSelectOk}; concurrent={concurrentOk}; preOrder={preOrderOk}; prePaging={prePagingOk}; conflictSql={conflictSqlCount}; includeIgnored={includeIgnoredOk}");
    }

    private static async Task RunCompositionAndCustomEvaluators(string connectionString)
    {
        var sourceWithInclude = new Specification<Product>();
        sourceWithInclude.Query.Where(p => p.Company.Name == "Alpha").Include(p => p.Company).Include("Company");

        var sourceWithOrder = new Specification<Product>();
        sourceWithOrder.Query.Where(p => p.Company.Name == "Alpha").OrderBy(p => p.Name);

        var sourceWithSkip = new Specification<Product>();
        sourceWithSkip.Query.Where(p => p.Company.Name == "Alpha").Skip(1);

        var groupedTemplate = new Specification<Product, string>();
        var groupedBuilder = groupedTemplate.Query.GroupBy(p => p.Category);
        groupedBuilder.Select(g => g.Key);

        var composed = sourceWithInclude.WithProjectionOf(groupedTemplate);
        groupedBuilder.Select(g => $"MUTATED:{g.Key}");

        var composedOrder = sourceWithOrder.WithProjectionOf(groupedTemplate);
        var composedSkip = sourceWithSkip.WithProjectionOf(groupedTemplate);

        using var db = new GroupByContext(connectionString);
        var activeEntities = await db.Products.Include(p => p.Company).AsNoTracking().ToListAsync();

        var sqlCommands = new List<string>();
        db.Database.Log = msg => { if (msg.Contains("SELECT", StringComparison.OrdinalIgnoreCase)) sqlCommands.Add(msg); };
        var repo = new ProductRepository(db);
        var customRepo = new CustomEvaluatorProductRepository(db);

        var composedSql = (await repo.ListAsync(composed)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var composedMem = composed.Evaluate(activeEntities).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var templateMutated = groupedTemplate.Evaluate(activeEntities).OrderBy(x => x, StringComparer.Ordinal).ToList();

        var composedConflictsOk = Throws<NotSupportedException>(() => composedOrder.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(composedOrder))
            && Throws<NotSupportedException>(() => composedSkip.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(composedSkip));

        var customEfList = (await customRepo.ListAsync(composed)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var customMemEval = new CustomInMemoryEvaluator();
        var customMemList = customMemEval.Evaluate(activeEntities, composed).OrderBy(x => x, StringComparer.Ordinal).ToList();

        sqlCommands.Clear();
        var upcastCount = await repo.CountAsync((ISpecification<Product>)composed);
        var upcastAny = await repo.AnyAsync((ISpecification<Product>)composed);
        var upcastHasGroupBy = sqlCommands.Any(c => c.Contains("GROUP BY", StringComparison.OrdinalIgnoreCase));

        var alphaProduct = new Product { Name = "X", Category = "Cat-1", Price = 10, Company = new Company { Name = "Alpha" } };
        var betaProduct = new Product { Name = "Y", Category = "Cat-1", Price = 10, Company = new Company { Name = "Beta" } };
        var satisfied = composed.IsSatisfiedBy(alphaProduct) && !composed.IsSatisfiedBy(betaProduct);

        Console.WriteLine($"composition-and-custom-evaluator: composed=[{string.Join(",", composedSql)}]; noLeak={composedSql.SequenceEqual(["Cat-1", "Cat-2"]) && composedMem.SequenceEqual(["Cat-1", "Cat-2"]) && templateMutated.SequenceEqual(["MUTATED:Cat-1", "MUTATED:Cat-2"])}; composedConflicts={composedConflictsOk}; customEf=[{string.Join(",", customEfList)}]; customMem=[{string.Join(",", customMemList)}]; upcast={upcastCount}/{upcastAny}/hasGroupBy={upcastHasGroupBy}; isSatisfiedBy={satisfied}");
    }

    private static async Task RunShorthandOverload(string connectionString)
    {
        var allCatSpec = new Specification<Product, CategorySummary>();
        allCatSpec.Query
            .Where(p => p.Price >= 10)
            .GroupBy(
                p => p.Category,
                g => new CategorySummary
                {
                    Category = g.Key,
                    Count = g.Count(),
                    Sum = g.Sum(p => p.Price),
                    Min = g.Min(p => p.Price),
                    Max = g.Max(p => p.Price),
                    Avg = g.Average(p => p.Price),
                });

        var singleGroupSpec = new SingleResultSpecification<Product, CategorySummary>();
        singleGroupSpec.Query
            .Where(p => p.Company.Name == "Beta" && p.Category == "Cat-1")
            .GroupBy(
                p => p.Category,
                g => new CategorySummary { Category = g.Key, Count = g.Count(), Sum = g.Sum(p => p.Price) });

        var anonCompositeSpec = new Specification<Product, CompositeSummary>();
        anonCompositeSpec.Query
            .GroupBy(
                p => new { CompanyName = p.Company.Name, p.Category },
                g => new CompositeSummary { CompanyName = g.Key.CompanyName, Category = g.Key.Category, Count = g.Count(), Sum = g.Sum(p => p.Price) });

        var dtoCompositeSpec = new Specification<Product, CompositeSummary>();
        dtoCompositeSpec.Query
            .GroupBy(
                p => new CompositeKey { CompanyName = p.Company.Name, Category = p.Category },
                g => new CompositeSummary { CompanyName = g.Key.CompanyName, Category = g.Key.Category, Count = g.Count(), Sum = g.Sum(p => p.Price) });

        var distinctOnlySpec = new Specification<Product, int>();
        var distinctResultBuilder = distinctOnlySpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category }, g => g.Count())
            .Distinct();

        var distinctTakeSpec = new Specification<Product, int>();
        distinctTakeSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category }, g => g.Count())
            .Distinct()
            .Take(2);

        var skipZeroSpec = new Specification<Product, int>();
        skipZeroSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category }, g => g.Count())
            .Skip(0);

        var ef6PositiveSkipSpec = new Specification<Product, int>();
        ef6PositiveSkipSpec.Query
            .GroupBy(p => new { CompanyName = p.Company.Name, p.Category }, g => g.Count())
            .Skip(1);

        var postCacheSpec = new SingleResultSpecification<Product, string>();
        var postCacheBuilder = postCacheSpec.Query
            .Where(p => p.Company.Name == "Beta" && p.Category == "Cat-1")
            .GroupBy(p => p.Category, g => g.Key)
            .PostProcessingAction(items => items.Select(x => $"POST:{x}"))
            .EnableCache("ShorthandCat", "Beta", 1);

        var withKeySpec = new Specification<Product, string>();
        withKeySpec.Query
            .GroupBy(p => p.Category, g => g.Key)
            .WithCacheKey("ShorthandKey");

        var sourceAlpha = new Specification<Product>();
        sourceAlpha.Query.Where(p => p.Company.Name == "Alpha");
        var templateSpec = new Specification<Product, CategorySummary>();
        templateSpec.Query.GroupBy(
            p => p.Category,
            g => new CategorySummary { Category = g.Key, Count = g.Count(), Sum = g.Sum(p => p.Price) });
        var composedSpec = sourceAlpha.WithProjectionOf(templateSpec);

        // Atomic null-argument checks: none may mutate GroupByPlan, so subsequent valid GroupBy succeeds.
        var nullBuilderOk = ThrowsArgNull("builder", () =>
            ((ISpecificationBuilder<Product, string>)null!).GroupBy(p => p.Category, g => g.Key));

        var reuseAfterNullKey = new Specification<Product, string>();
        var nullKeyOk = ThrowsArgNull("keySelector", () =>
            reuseAfterNullKey.Query.GroupBy<Product, string, string>(null!, g => g.Key));
        reuseAfterNullKey.Query.GroupBy(p => p.Category, g => g.Key);

        var reuseAfterNullResult = new Specification<Product, string>();
        Expression<Func<IGrouping<string, Product>, string>>? nullResultExpr = null;
        var nullResultOk = ThrowsArgNull("resultSelector", () =>
            reuseAfterNullResult.Query.GroupBy(p => p.Category, nullResultExpr!));
        reuseAfterNullResult.Query.GroupBy(p => p.Category, g => g.Key);

        // Duplicate GroupBy across 2-arg/2-arg, 1-arg/2-arg, and 2-arg/1-arg preserves first plan.
        var dup22 = new Specification<Product, string>();
        dup22.Query.GroupBy(p => p.Category, g => g.Key);
        var dup22Threw = Throws<DuplicateGroupByException>(() => dup22.Query.GroupBy(p => p.Name, g => g.Key));

        var dup12 = new Specification<Product, string>();
        dup12.Query.GroupBy(p => p.Category).Select(g => g.Key);
        var dup12Threw = Throws<DuplicateGroupByException>(() => dup12.Query.GroupBy(p => p.Name, g => g.Key));

        var dup21 = new Specification<Product, string>();
        dup21.Query.GroupBy(p => p.Category, g => g.Key);
        var dup21Threw = Throws<DuplicateGroupByException>(() => dup21.Query.GroupBy(p => p.Name));

        // Fail-fast conflicts and ignored Include.
        var mixedSelectSpec = new Specification<Product, string>();
        mixedSelectSpec.Query.Select(p => p.Category);
        mixedSelectSpec.Query.GroupBy(p => p.Category, g => g.Key);

        var mixedSelectManySpec = new Specification<Product, string>();
        mixedSelectManySpec.Query.GroupBy(p => p.Category, g => g.Key);
        mixedSelectManySpec.Query.SelectMany(p => new[] { p.Category });

        var preOrderSpec = new Specification<Product, string>();
        preOrderSpec.Query.OrderBy(p => p.Name).GroupBy(p => p.Category, g => g.Key);

        var preSkipSpec = new Specification<Product, string>();
        preSkipSpec.Query.Skip(1).GroupBy(p => p.Category, g => g.Key);

        var preTakeSpec = new Specification<Product, string>();
        preTakeSpec.Query.Take(1).GroupBy(p => p.Category, g => g.Key);

        var includeIgnoredSpec = new Specification<Product, string>();
        includeIgnoredSpec.Query.Include(p => p.Company).Include("Company").GroupBy(p => p.Category, g => g.Key);

        using var db = new GroupByContext(connectionString);
        var activeEntities = await db.Products.Include(p => p.Company).AsNoTracking().ToListAsync();

        var sqlCommands = new List<string>();
        db.Database.Log = msg => { if (msg.Contains("SELECT", StringComparison.OrdinalIgnoreCase)) sqlCommands.Add(msg); };
        var repo = new ProductRepository(db);

        var repoList = (await repo.ListAsync(allCatSpec)).OrderBy(x => x.Category, StringComparer.Ordinal).ToList();
        var dbSetList = (await db.Products.ToListAsync(allCatSpec)).OrderBy(x => x.Category, StringComparer.Ordinal).ToList();
        var dbSetEnum = (await db.Products.ToEnumerableAsync(allCatSpec)).OrderBy(x => x.Category, StringComparer.Ordinal).ToList();
        var withSpecList = (await db.Products.WithSpecification(allCatSpec).ToListAsync()).OrderBy(x => x.Category, StringComparer.Ordinal).ToList();
        var memAll = allCatSpec.Evaluate(activeEntities).OrderBy(x => x.Category, StringComparer.Ordinal).ToList();

        var first = await repo.FirstOrDefaultAsync(singleGroupSpec);
        var single = await repo.SingleOrDefaultAsync(singleGroupSpec);

        var anonList = (await repo.ListAsync(anonCompositeSpec)).OrderBy(x => x.CompanyName, StringComparer.Ordinal).ThenBy(x => x.Category, StringComparer.Ordinal).ToList();
        var dtoList = (await repo.ListAsync(dtoCompositeSpec)).OrderBy(x => x.CompanyName, StringComparer.Ordinal).ThenBy(x => x.Category, StringComparer.Ordinal).ToList();
        var memAnon = anonCompositeSpec.Evaluate(activeEntities).OrderBy(x => x.CompanyName, StringComparer.Ordinal).ThenBy(x => x.Category, StringComparer.Ordinal).ToList();
        var memDto = dtoCompositeSpec.Evaluate(activeEntities).OrderBy(x => x.CompanyName, StringComparer.Ordinal).ThenBy(x => x.Category, StringComparer.Ordinal).ToList();

        var postChainOk = distinctResultBuilder.Specification == distinctOnlySpec
            && postCacheBuilder.Specification == postCacheSpec
            && postCacheBuilder is not ISpecificationBuilder<Product, string>
            && postCacheBuilder is not IGroupedSpecificationBuilder<Product, string, string>
            && (await repo.ListAsync(distinctOnlySpec)).OrderBy(x => x).SequenceEqual([1, 2])
            && (await repo.ListAsync(distinctTakeSpec)).Count == 2
            && distinctTakeSpec.Evaluate(activeEntities).Count() == 2
            && (await repo.ListAsync(skipZeroSpec)).Count == 4
            && ef6PositiveSkipSpec.Evaluate(activeEntities).Count() == 3
            && (await repo.ListAsync(postCacheSpec)).Single() == "POST:Cat-1"
            && (await repo.FirstOrDefaultAsync(postCacheSpec)) == "Cat-1"
            && (await repo.SingleOrDefaultAsync(postCacheSpec)) == "Cat-1"
            && postCacheSpec.CacheKey == "ShorthandCat-Beta-1" && postCacheSpec.CacheEnabled
            && withKeySpec.CacheKey == "ShorthandKey" && withKeySpec.CacheEnabled;

        var composedSql = (await repo.ListAsync(composedSpec)).OrderBy(x => x.Category, StringComparer.Ordinal).ToList();
        var composedMem = composedSpec.Evaluate(activeEntities).OrderBy(x => x.Category, StringComparer.Ordinal).ToList();
        var composedOk = composedSql.Select(x => $"{x.Category}:{x.Sum}").SequenceEqual(["Cat-1:40", "Cat-2:60"])
            && composedMem.Select(x => $"{x.Category}:{x.Sum}").SequenceEqual(["Cat-1:40", "Cat-2:60"]);

        var nullAtomicOk = nullBuilderOk && nullKeyOk && nullResultOk
            && (await repo.ListAsync(reuseAfterNullKey)).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(["Cat-1", "Cat-2"])
            && (await repo.ListAsync(reuseAfterNullResult)).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(["Cat-1", "Cat-2"]);

        var dupOk = dup22Threw && dup12Threw && dup21Threw
            && dup22.Evaluate(activeEntities).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(["Cat-1", "Cat-2"])
            && dup12.Evaluate(activeEntities).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(["Cat-1", "Cat-2"])
            && dup21.Evaluate(activeEntities).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(["Cat-1", "Cat-2"]);

        sqlCommands.Clear();
        var conflictsOk = Throws<ConcurrentSelectorsException>(() => mixedSelectSpec.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<ConcurrentSelectorsException>(() => repo.ListAsync(mixedSelectSpec))
            && Throws<ConcurrentSelectorsException>(() => mixedSelectManySpec.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<ConcurrentSelectorsException>(() => repo.ListAsync(mixedSelectManySpec))
            && Throws<NotSupportedException>(() => preOrderSpec.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(preOrderSpec))
            && Throws<NotSupportedException>(() => preSkipSpec.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(preSkipSpec))
            && Throws<NotSupportedException>(() => preTakeSpec.Evaluate(activeEntities).ToList())
            && await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(preTakeSpec))
            && await ThrowsAsync<NotSupportedException>(() => repo.PagedListAsync(allCatSpec, new PagingFilter { Page = 1, PageSize = 2 }))
            && await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(ef6PositiveSkipSpec))
            && await ThrowsAsync<NotSupportedException>(() => db.Products.ToListAsync(ef6PositiveSkipSpec));
        var conflictSqlCount = sqlCommands.Count;

        var includeIgnoredOk = (await repo.ListAsync(includeIgnoredSpec)).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(["Cat-1", "Cat-2"])
            && includeIgnoredSpec.Evaluate(activeEntities).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(["Cat-1", "Cat-2"]);

        var singleStr = string.Join(",", repoList.Select(FormatCat));
        var surfacesMatch = singleStr == string.Join(",", dbSetList.Select(FormatCat))
            && singleStr == string.Join(",", dbSetEnum.Select(FormatCat))
            && singleStr == string.Join(",", withSpecList.Select(FormatCat))
            && singleStr == string.Join(",", memAll.Select(FormatCat));

        var anonStr = string.Join(",", anonList.Select(FormatComp));
        var compositeMatch = anonStr == string.Join(",", dtoList.Select(FormatComp))
            && anonStr == string.Join(",", memAnon.Select(FormatComp))
            && anonStr == string.Join(",", memDto.Select(FormatComp));

        Console.WriteLine($"groupby-shorthand: single=[{singleStr}]; surfacesMatch={surfacesMatch}; first={first?.Category}:{first?.Sum}; singleRes={single?.Category}:{single?.Sum}; composite=[{anonStr}]; compositeMatch={compositeMatch}; postChain={postChainOk}; composed={composedOk}; nullAtomic={nullAtomicOk}; dup={dupOk}; conflicts={conflictsOk}/sql={conflictSqlCount}; includeIgnored={includeIgnoredOk}");
    }

    private static string FormatCat(CategorySummary s)
        => string.Create(CultureInfo.InvariantCulture, $"{s.Category}:{s.Count}/{s.Sum}/{s.Min}/{s.Max}/{s.Avg:0}");

    private static string FormatComp(CompositeSummary s)
        => $"{s.CompanyName}/{s.Category}:{s.Count}/{s.Sum}";

    private static bool Throws<TEx>(Action action) where TEx : Exception
    {
        try { action(); return false; }
        catch (TEx) { return true; }
    }

    private static bool ThrowsArgNull(string paramName, Action action)
    {
        try { action(); return false; }
        catch (ArgumentNullException ex) { return ex.ParamName == paramName; }
    }

    private static async Task<bool> ThrowsAsync<TEx>(Func<Task> action) where TEx : Exception
    {
        try { await action(); return false; }
        catch (TEx) { return true; }
    }

    private static async Task<bool> ThrowsArgSpecAsync(Func<Task> action)
    {
        try { await action(); return false; }
        catch (ArgumentException ex) { return ex.ParamName == "specification"; }
    }
}

public class CategorySummary
{
    public string Category { get; set; } = "";
    public int Count { get; set; }
    public int Sum { get; set; }
    public int Min { get; set; }
    public int Max { get; set; }
    public double Avg { get; set; }
}

public record CompositeKey
{
    public string CompanyName { get; init; } = "";
    public string Category { get; init; } = "";
}

public class CompositeSummary
{
    public string CompanyName { get; set; } = "";
    public string Category { get; set; } = "";
    public int Count { get; set; }
    public int Sum { get; set; }
}

public class Company
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public List<Product> Products { get; set; } = [];
}

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public int Price { get; set; }
    public int CompanyId { get; set; }
    public Company Company { get; set; } = null!;
}

public class GroupByContext : DbContext
{
    public GroupByContext(string connectionString) : base(connectionString)
    {
        Configuration.LazyLoadingEnabled = false;
        Configuration.ProxyCreationEnabled = false;
    }

    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Product> Products => Set<Product>();
}

public class ProductRepository(DbContext dbContext) : RepositoryBase<Product>(dbContext);
public class SmallPageProductRepository(DbContext dbContext) : RepositoryBase<Product>(dbContext)
{
    protected override PaginationSettings PaginationSettings { get; } = new(2, 3);
}
public class TenantAlphaProductRepository(DbContext dbContext) : RepositoryBase<Product>(dbContext)
{
    protected override IQueryable<Product> ApplySpecification(ISpecification<Product> specification, bool evaluateCriteriaOnly = false)
        => SpecificationEvaluator.GetQuery(DbContext.Set<Product>().Where(p => p.Company.Name == "Alpha"), specification, evaluateCriteriaOnly);

    protected override IQueryable<TResult> ApplySpecification<TResult>(ISpecification<Product, TResult> specification)
        => SpecificationEvaluator.GetQuery(DbContext.Set<Product>().Where(p => p.Company.Name == "Alpha"), specification);
}
public class CustomEfSpecificationEvaluator() : SpecificationEvaluator([WhereEvaluator.Instance, SearchEvaluator.Instance, AsNoTrackingEvaluator.Instance]);
public class CustomEvaluatorProductRepository(DbContext dbContext) : RepositoryBase<Product>(dbContext, new CustomEfSpecificationEvaluator());
public class CustomInMemoryEvaluator() : InMemorySpecificationEvaluator([WhereEvaluator.Instance, SearchMemoryEvaluator.Instance]);
