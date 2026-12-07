using OpenSpecification.Paging;

namespace Tests.Repositories;

[Collection("SharedCollection")]
public class Repository_OrderResultTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly RecordingContextFactory _contextFactory = new(factory.DbContextOptions);

    private sealed class StoreDto
    {
        public string? Name { get; set; }
        public string? City { get; set; }
    }

    private sealed class CitySummaryDto
    {
        public string? City { get; set; }
        public int Count { get; set; }
    }

    private sealed class StoreFactoryRepository(IDbContextFactory<TestDbContext> factory)
        : ContextFactoryRepositoryBaseOfT<Store, TestDbContext>(factory);

    private sealed class CompanyFactoryRepository(IDbContextFactory<TestDbContext> factory)
        : ContextFactoryRepositoryBaseOfT<Company, TestDbContext>(factory);

    [Fact]
    public async Task SelectAndSelectDistinct_OrderByResultAndPaging_ProduceDeterministicResultsAcrossSurfaces()
    {
        await SeedCompanyStoresAsync();
        var repo = new Repository<Store>(DbContext);
        var factoryRepo = new StoreFactoryRepository(_contextFactory);

        // Non-distinct Select + OrderByResult + ThenByResultDescending + Skip/Take (with and without PostProcessingAction)
        var selectSpec = new Specification<Store, StoreDto>();
        selectSpec.Query
            .OrderByResult(d => d.City)
            .ThenByResultDescending(d => d.Name)
            .Skip(1)
            .Take(3)
            .Select(s => new StoreDto { Name = s.Name, City = s.City });

        var selectPostSpec = new Specification<Store, StoreDto>();
        selectPostSpec.Query
            .OrderByResult(d => d.City)
            .ThenByResultDescending(d => d.Name)
            .Skip(1)
            .Take(3)
            .PostProcessingAction(rows => rows.Select(r => new StoreDto { Name = "*" + r.Name, City = r.City }))
            .Select(s => new StoreDto { Name = s.Name, City = s.City });

        // Sorted (City ASC, Name DESC): Austin:S4, Austin:S2, Austin:S1, Dallas:S3, Denver:S7, Denver:S6, Denver:S5
        var selectList = await repo.ListAsync(selectPostSpec);
        var selectDbSet = await DbContext.Stores.ToListAsync(selectPostSpec);
        var selectFirst = await repo.FirstOrDefaultAsync(selectSpec);
        var selectStream = new List<string?>();
        await foreach (var item in factoryRepo.AsAsyncEnumerable(selectSpec))
        {
            selectStream.Add(item.Name);
        }

        selectList.Select(x => x.Name).Should().Equal("*S2", "*S1", "*S3");
        selectDbSet.Select(x => x.Name).Should().Equal("*S2", "*S1", "*S3");
        selectFirst!.Name.Should().Be("S2");
        selectStream.Should().Equal("S2", "S1", "S3");
        await repo.Invoking(r => r.FirstOrDefaultAsync(selectPostSpec)).Should().ThrowAsync<NotSupportedException>();
        factoryRepo.Invoking(r => _ = r.AsAsyncEnumerable(selectPostSpec)).Should().Throw<NotSupportedException>();

        // Distinct scalar Select + OrderByResultDescending + Skip/Take + PagedListAsync (page 1 & page 2)
        var distinctCitySpec = new Specification<Store, string?>();
        distinctCitySpec.Query
            .Distinct()
            .OrderByResultDescending(c => c)
            .Select(s => s.City);

        var sql = DbContext.Stores.WithSpecification(distinctCitySpec).ToQueryString();
        sql.Should().Contain("DISTINCT");
        sql.Should().Contain("ORDER BY");

        var page1 = await repo.PagedListAsync(distinctCitySpec, new PagingFilter { Page = 1, PageSize = 2 });
        var page2 = await factoryRepo.PagedListAsync(distinctCitySpec, new PagingFilter { Page = 2, PageSize = 2 });
        var dbSetPage2 = await DbContext.Stores.ToPagedListAsync(distinctCitySpec, new PagingFilter { Page = 2, PageSize = 2 });

        page1.Pagination.Should().BeEquivalentTo(new Pagination(1, 2, 3, 2, false, true));
        page1.Items.Should().Equal("Denver", "Dallas");
        page2.Items.Should().Equal("Austin");
        dbSetPage2.Items.Should().Equal("Austin");

        // WithProjectionOf clones result ordering
        var alphaFilter = new Specification<Store>();
        alphaFilter.Query.Where(s => s.Company!.Name == "Alpha");
        var composed = alphaFilter.WithProjectionOf(distinctCitySpec);
        (await repo.ListAsync(composed)).Should().Equal("Dallas", "Austin");
    }

    [Fact]
    public async Task SelectMany_WithAndWithoutDistinct_SupportsOrderByResultSkipTakeAndPaging()
    {
        await SeedCompanyStoresAsync();
        var repo = new Repository<Company>(DbContext);
        var factoryRepo = new CompanyFactoryRepository(_contextFactory);

        var flatSpec = new Specification<Company, StoreDto>();
        flatSpec.Query
            .OrderByResult(s => s.City)
            .ThenByResult(s => s.Name)
            .SelectMany(c => c.Stores.Select(s => new StoreDto { Name = s.Name, City = s.City }));

        var flatP1 = await repo.PagedListAsync(flatSpec, new PagingFilter { Page = 1, PageSize = 3 });
        var flatP2 = await factoryRepo.PagedListAsync(flatSpec, new PagingFilter { Page = 2, PageSize = 3 });
        flatP1.Pagination.TotalItems.Should().Be(7);
        flatP1.Items.Select(x => x.Name).Should().Equal("S1", "S2", "S4");
        flatP2.Items.Select(x => x.Name).Should().Equal("S3", "S5", "S6");

        var distinctManySpec = new Specification<Company, string?>();
        distinctManySpec.Query
            .Distinct()
            .OrderByResult(c => c)
            .SelectMany(c => c.Stores.Select(s => s.City));

        var distP1 = await repo.PagedListAsync(distinctManySpec, new PagingFilter { Page = 1, PageSize = 2 });
        var distP2 = await DbContext.Companies.ToPagedListAsync(distinctManySpec, new PagingFilter { Page = 2, PageSize = 2 });
        distP1.Pagination.TotalItems.Should().Be(3);
        distP1.Items.Should().Equal("Austin", "Dallas");
        distP2.Items.Should().Equal("Denver");
    }

    [Fact]
    public async Task GroupedPostSelectOrderBy_WorksForStagedDistinctShorthandAndSharedOrderByResult()
    {
        await SeedCompanyStoresAsync();
        var repo = new Repository<Store>(DbContext);

        // 1-arg GroupBy + Select + post-select OrderByDescending + ThenBy + Skip/Take
        var stagedSpec = new Specification<Store, CitySummaryDto>();
        stagedSpec.Query
            .GroupBy(s => s.City)
            .Select(g => new CitySummaryDto { City = g.Key, Count = g.Count() })
            .OrderByDescending(r => r.Count)
            .ThenBy(r => r.City)
            .Skip(1)
            .Take(2);
        // Counts: Austin=3, Denver=3, Dallas=1 -> ordered: Austin(3), Denver(3), Dallas(1)
        (await repo.ListAsync(stagedSpec)).Select(x => x.City).Should().Equal("Denver", "Dallas");

        // GroupBy + Distinct + post-select OrderBy + PagedListAsync
        var distinctGroupSpec = new Specification<Store, int>();
        distinctGroupSpec.Query
            .GroupBy(s => s.City)
            .Select(g => g.Count())
            .Distinct()
            .OrderByDescending(c => c);
        var gdP1 = await repo.PagedListAsync(distinctGroupSpec, new PagingFilter { Page = 1, PageSize = 1 });
        var gdP2 = await DbContext.Stores.ToPagedListAsync(distinctGroupSpec, new PagingFilter { Page = 2, PageSize = 1 });
        gdP1.Pagination.TotalItems.Should().Be(2);
        gdP1.Items.Should().Equal(3);
        gdP2.Items.Should().Equal(1);

        // 2-arg GroupBy + post-select OrderBy + PagedListAsync
        var shorthandSpec = new Specification<Store, CitySummaryDto>();
        shorthandSpec.Query
            .GroupBy(s => s.City, g => new CitySummaryDto { City = g.Key, Count = g.Count() })
            .OrderBy(r => r.Count)
            .ThenByDescending(r => r.City);
        var shP1 = await repo.PagedListAsync(shorthandSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var shP2 = await repo.PagedListAsync(shorthandSpec, new PagingFilter { Page = 2, PageSize = 2 });
        shP1.Items.Select(x => x.City).Should().Equal("Dallas", "Denver");
        shP2.Items.Select(x => x.City).Should().Equal("Austin");

        // Shared Query.OrderByResult before GroupBy
        var sharedSpec = new Specification<Store, string?>();
        sharedSpec.Query
            .OrderByResultDescending(c => c)
            .GroupBy(s => s.City)
            .Select(g => g.Key);
        (await repo.ListAsync(sharedSpec)).Should().Equal("Denver", "Dallas", "Austin");
    }

    [Fact]
    public async Task ConflictsAndDuplicateChains_FailFastWithoutSendingSql()
    {
        await SeedCompanyStoresAsync();
        var repo = new Repository<Store>(DbContext);

        var entityConflict = new Specification<Store, string?>();
        entityConflict.Query.OrderBy(s => s.Name).OrderByResult(c => c).Select(s => s.City);

        var groupConflict = new Specification<Store, string?>();
        groupConflict.Query.GroupBy(s => s.City).OrderBy(g => g.Key).Select(g => g.Key).OrderByDescending(c => c);

        var dupResultOrder = new Specification<Store, string?>();
        dupResultOrder.Query.OrderByResult(c => c).OrderByResultDescending(c => c).Select(s => s.City);

        await FluentActions.Awaiting(() => repo.ListAsync(entityConflict)).Should().ThrowAsync<NotSupportedException>();
        await FluentActions.Awaiting(() => repo.ListAsync(groupConflict)).Should().ThrowAsync<NotSupportedException>();
        await FluentActions.Awaiting(() => repo.ListAsync(dupResultOrder)).Should().ThrowAsync<DuplicateOrderChainException>();
    }

    [Fact]
    public async Task OrderByResult_PreservesIncludeAndIncludeString_OnIdentityProjectionsAndAllowsIncludeOnDtoProjections()
    {
        await SeedCompanyStoresAsync();
        var repo = new Repository<Company>(DbContext);

        // Expression Include + AsNoTracking + WithProjectionOf + Select(c => c) + OrderByResult + PagedListAsync
        var sourceExpr = new Specification<Company>();
        sourceExpr.Query.AsNoTracking().Include(c => c.Country);

        var identityProj = new Specification<Company, Company>();
        identityProj.Query.OrderByResult(c => c.Name).Select(c => c);

        var paged = await repo.PagedListAsync(sourceExpr.WithProjectionOf(identityProj), new PagingFilter { Page = 1, PageSize = 2 });
        paged.Items.Select(c => c.Name).Should().Equal("Alpha", "Beta");
        paged.Items.Should().OnlyContain(c => c.Country != null && c.Country.Name == "US");

        // String Include + Distinct + OrderByResultDescending + Select(c => c) + ListAsync
        var sourceStr = new Specification<Company>();
        sourceStr.Query.AsNoTracking().Include(nameof(Company.Country));

        var distinctIdentityProj = new Specification<Company, Company>();
        distinctIdentityProj.Query.Distinct().OrderByResultDescending(c => c.Name).Select(c => c);

        var distinctList = await repo.ListAsync(sourceStr.WithProjectionOf(distinctIdentityProj));
        distinctList.Select(c => c.Name).Should().Equal("Beta", "Alpha");
        distinctList.Should().OnlyContain(c => c.Country != null && c.Country.Name == "US");

        // Include on a DTO projection with OrderByResult still executes cleanly
        var dtoProj = new Specification<Company, string?>();
        dtoProj.Query.OrderByResult(n => n).Select(c => c.Name);
        (await repo.ListAsync(sourceExpr.WithProjectionOf(dtoProj))).Should().Equal("Alpha", "Beta");
    }

    private async Task SeedCompanyStoresAsync()
    {
        var country = new Country { Name = "US", No = 1 };
        await SeedAsync(country);

        var alpha = new Company { Name = "Alpha", CountryId = country.Id };
        var beta = new Company { Name = "Beta", CountryId = country.Id };
        await SeedRangeAsync([alpha, beta]);

        await SeedRangeAsync([
            new Store { Name = "S1", City = "Austin", CompanyId = alpha.Id },
            new Store { Name = "S2", City = "Austin", CompanyId = alpha.Id },
            new Store { Name = "S3", City = "Dallas", CompanyId = alpha.Id },
            new Store { Name = "S4", City = "Austin", CompanyId = beta.Id },
            new Store { Name = "S5", City = "Denver", CompanyId = beta.Id },
            new Store { Name = "S6", City = "Denver", CompanyId = beta.Id },
            new Store { Name = "S7", City = "Denver", CompanyId = beta.Id },
        ]);
    }
}
