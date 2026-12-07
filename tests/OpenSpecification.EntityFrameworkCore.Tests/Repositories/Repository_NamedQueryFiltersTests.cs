using Microsoft.Data.SqlClient;
using OpenSpecification.Paging;

namespace Tests.Repositories;

[Collection("SharedCollection")]
public class Repository_NamedQueryFiltersTests(TestFactory factory) : IntegrationTest(factory)
{
    private const string NamedFiltersDatabase = "SpecificationTestDB_EFCore_NamedQueryFilters";

    [Fact]
    public async Task IgnoresSelectedNamedFilters_AcrossRepositoriesDbSetProjectionsAndPaging()
    {
        var options = CreateNamedFiltersOptions();
        await using var setup = new NamedFiltersDbContext(options);
        await setup.Database.EnsureDeletedAsync();
        await setup.Database.EnsureCreatedAsync();

        try
        {
            // Tenant 1: 3 active + 2 deleted = 5 rows; Tenant 2: 1 active + 1 deleted = 2 rows; Total = 7 rows.
            setup.TenantItems.AddRange(
                new TenantItem { Code = "T1-A1", Category = "Alpha", TenantId = 1, IsDeleted = false, Tags = [new() { Label = "t1-a1" }] },
                new TenantItem { Code = "T1-A2", Category = "Alpha", TenantId = 1, IsDeleted = false, Tags = [new() { Label = "t1-a2" }] },
                new TenantItem { Code = "T1-A3", Category = "Beta",  TenantId = 1, IsDeleted = false, Tags = [new() { Label = "t1-a3" }] },
                new TenantItem { Code = "T1-D1", Category = "Beta",  TenantId = 1, IsDeleted = true,  Tags = [new() { Label = "t1-d1" }] },
                new TenantItem { Code = "T1-D2", Category = "Gamma", TenantId = 1, IsDeleted = true,  Tags = [new() { Label = "t1-d2" }] },
                new TenantItem { Code = "T2-A1", Category = "Alpha", TenantId = 2, IsDeleted = false, Tags = [new() { Label = "t2-a1" }] },
                new TenantItem { Code = "T2-D1", Category = "Delta", TenantId = 2, IsDeleted = true,  Tags = [new() { Label = "t2-d1" }] });
            await setup.SaveChangesAsync();

            await using var db = new NamedFiltersDbContext(options);
            var repo = new TenantItemRepository(db);
            var factoryRepo = new TenantItemFactoryRepository(new NamedFiltersContextFactory(options));

            // Default applies both filters (Tenant 1 active = 3)
            var defaultSpec = new Specification<TenantItem>();
            defaultSpec.Query.OrderBy(x => x.Code);
            (await repo.ListAsync(defaultSpec)).Select(x => x.Code)
                .Should().Equal("T1-A1", "T1-A2", "T1-A3");

            // Ignore only SoftDelete -> keeps MultiTenant active (Tenant 1 all = 5)
            var softDeleteSpec = new Specification<TenantItem>();
            softDeleteSpec.Query.IgnoreQueryFilters("SoftDelete").OrderBy(x => x.Code);

            (await repo.ListAsync(softDeleteSpec)).Select(x => x.Code)
                .Should().Equal("T1-A1", "T1-A2", "T1-A3", "T1-D1", "T1-D2");
            (await repo.CountAsync(softDeleteSpec)).Should().Be(5);

            var deletedSingleSpec = new SingleDeletedTenantItemSpec("T1-D1");
            (await repo.AnyAsync(deletedSingleSpec)).Should().BeTrue();
            (await repo.FirstOrDefaultAsync(deletedSingleSpec))!.Code.Should().Be("T1-D1");
            (await repo.SingleOrDefaultAsync(deletedSingleSpec))!.Code.Should().Be("T1-D1");

            var streamed = new List<string>();
            await foreach (var item in repo.AsAsyncEnumerable(softDeleteSpec))
            {
                streamed.Add(item.Code);
            }
            streamed.Should().Equal("T1-A1", "T1-A2", "T1-A3", "T1-D1", "T1-D2");

            // Multi-page PagedListAsync & ContextFactoryRepositoryBaseOfT & DbSetExtensions
            var p1 = await repo.PagedListAsync(softDeleteSpec, new PagingFilter { Page = 1, PageSize = 2 });
            var p2 = await repo.PagedListAsync(softDeleteSpec, new PagingFilter { Page = 2, PageSize = 2 });
            var p3 = await repo.PagedListAsync(softDeleteSpec, new PagingFilter { Page = 3, PageSize = 2 });
            p1.Pagination.TotalItems.Should().Be(5);
            p1.Pagination.TotalPages.Should().Be(3);
            p1.Items.Select(x => x.Code).Should().Equal("T1-A1", "T1-A2");
            p2.Items.Select(x => x.Code).Should().Equal("T1-A3", "T1-D1");
            p3.Items.Select(x => x.Code).Should().Equal("T1-D2");

            (await factoryRepo.ListAsync(softDeleteSpec)).Should().HaveCount(5);
            (await factoryRepo.PagedListAsync(softDeleteSpec, new PagingFilter { Page = 2, PageSize = 2 }))
                .Items.Select(x => x.Code).Should().Equal("T1-A3", "T1-D1");

            (await db.TenantItems.WithSpecification(softDeleteSpec).CountAsync()).Should().Be(5);
            (await db.TenantItems.ToListAsync(softDeleteSpec)).Should().HaveCount(5);
            (await db.TenantItems.CountAsync(softDeleteSpec)).Should().Be(5);
            (await db.TenantItems.ToPagedListAsync(softDeleteSpec, new PagingFilter { Page = 1, PageSize = 2 }))
                .Pagination.TotalItems.Should().Be(5);

            // Projections: Select, SelectMany, GroupBy, Distinct, WithProjectionOf
            var selectSpec = new Specification<TenantItem, string>();
            selectSpec.Query.IgnoreQueryFilters("SoftDelete").OrderBy(x => x.Code).Select(x => x.Code);
            (await repo.ListAsync(selectSpec)).Should().Equal("T1-A1", "T1-A2", "T1-A3", "T1-D1", "T1-D2");

            var selectManySpec = new Specification<TenantItem, string>();
            selectManySpec.Query.IgnoreQueryFilters("SoftDelete").SelectMany(x => x.Tags.Select(t => t.Label));
            (await repo.ListAsync(selectManySpec)).Should().BeEquivalentTo(["t1-a1", "t1-a2", "t1-a3", "t1-d1", "t1-d2"]);

            var groupSpec = new Specification<TenantItem, string>();
            groupSpec.Query
                .IgnoreQueryFilters("SoftDelete")
                .GroupBy(x => x.Category)
                .OrderBy(g => g.Key)
                .Select(g => $"{g.Key}:{g.Count()}");
            (await repo.ListAsync(groupSpec)).Should().Equal("Alpha:2", "Beta:2", "Gamma:1");

            var distinctSpec = new Specification<TenantItem, string>();
            distinctSpec.Query
                .IgnoreQueryFilters("SoftDelete")
                .Select(x => x.Category)
                .Distinct()
                .OrderBy(x => x);
            (await repo.ListAsync(distinctSpec)).Should().Equal("Alpha", "Beta", "Gamma");

            var projOnly = new Specification<TenantItem, string>();
            projOnly.Query.Select(x => x.Code);
            var combined = softDeleteSpec.WithProjectionOf(projOnly);
            (await repo.ListAsync(combined)).Should().Equal("T1-A1", "T1-A2", "T1-A3", "T1-D1", "T1-D2");

            // Chained, multi-key, and parameterless precedence -> all 7 rows
            var chainedSpec = new Specification<TenantItem>();
            chainedSpec.Query.IgnoreQueryFilters("SoftDelete").IgnoreQueryFilters("MultiTenant");
            (await repo.CountAsync(chainedSpec)).Should().Be(7);

            var multiKeySpec = new Specification<TenantItem>();
            multiKeySpec.Query.IgnoreQueryFilters("SoftDelete", "MultiTenant");
            (await repo.CountAsync(multiKeySpec)).Should().Be(7);

            var namedThenAll = new Specification<TenantItem>();
            namedThenAll.Query.IgnoreQueryFilters("SoftDelete").IgnoreQueryFilters();
            (await repo.CountAsync(namedThenAll)).Should().Be(7);

            var allThenNamed = new Specification<TenantItem>();
            allThenNamed.Query.IgnoreQueryFilters().IgnoreQueryFilters("SoftDelete");
            (await repo.CountAsync(allThenNamed)).Should().Be(7);

            // Unknown / wrong-case keys keep both filters active
            var unknownSpec = new Specification<TenantItem>();
            unknownSpec.Query.IgnoreQueryFilters("Unknown");
            (await repo.CountAsync(unknownSpec)).Should().Be(3);

            var wrongCaseSpec = new Specification<TenantItem>();
            wrongCaseSpec.Query.IgnoreQueryFilters("softdelete");
            (await repo.CountAsync(wrongCaseSpec)).Should().Be(3);

            // Custom IIgnoredQueryFiltersSpecification
            var customSpec = new CustomNamedFiltersSpec(["SoftDelete"]);
            (await db.TenantItems.WithSpecification(customSpec).CountAsync()).Should().Be(5);
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await setup.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task UnnamedCountryFilter_RemainsActiveWhenIgnoringNamedFilterKey()
    {
        DbContext.Countries.AddRange(
            new Country { No = 1, Name = "Active", IsDeleted = false },
            new Country { No = 2, Name = "Deleted", IsDeleted = true });
        await DbContext.SaveChangesAsync();

        var repo = new Repository<Country>(DbContext);
        var namedSpec = new Specification<Country>();
        namedSpec.Query.IgnoreQueryFilters("SoftDelete");

        var results = await repo.ListAsync(namedSpec);

        results.Should().ContainSingle().Which.Name.Should().Be("Active");
    }

    private DbContextOptions<NamedFiltersDbContext> CreateNamedFiltersOptions()
    {
        var csb = new SqlConnectionStringBuilder(DbContext.Database.GetConnectionString())
        {
            InitialCatalog = NamedFiltersDatabase,
        };

        return new DbContextOptionsBuilder<NamedFiltersDbContext>()
            .UseSqlServer(csb.ToString())
            .Options;
    }

    private sealed class TenantItem
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public string Category { get; set; } = "";
        public int TenantId { get; set; }
        public bool IsDeleted { get; set; }
        public List<TenantItemTag> Tags { get; set; } = [];
    }

    private sealed class TenantItemTag
    {
        public int Id { get; set; }
        public string Label { get; set; } = "";
        public int TenantItemId { get; set; }
    }

    private sealed class NamedFiltersDbContext(DbContextOptions<NamedFiltersDbContext> options) : DbContext(options)
    {
        public int CurrentTenantId { get; } = 1;
        public DbSet<TenantItem> TenantItems => Set<TenantItem>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<TenantItem>()
                .HasQueryFilter("SoftDelete", x => !x.IsDeleted)
                .HasQueryFilter("MultiTenant", x => x.TenantId == CurrentTenantId);
        }
    }

    private sealed class SingleDeletedTenantItemSpec : Specification<TenantItem>
    {
        public SingleDeletedTenantItemSpec(string code)
        {
            Query.Where(x => x.Code == code).IgnoreQueryFilters("SoftDelete");
        }
    }

    private sealed class TenantItemRepository(NamedFiltersDbContext dbContext) : RepositoryBase<TenantItem>(dbContext);

    private sealed class NamedFiltersContextFactory(DbContextOptions<NamedFiltersDbContext> options) : IDbContextFactory<NamedFiltersDbContext>
    {
        public NamedFiltersDbContext CreateDbContext() => new(options);
    }

    private sealed class TenantItemFactoryRepository(IDbContextFactory<NamedFiltersDbContext> dbContextFactory)
        : ContextFactoryRepositoryBaseOfT<TenantItem, NamedFiltersDbContext>(dbContextFactory);

    private sealed class CustomNamedFiltersSpec(IEnumerable<string> keys) : ISpecification<TenantItem>
    {
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<TenantItem>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<TenantItem>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<TenantItem>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<TenantItem>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => -1;
        public Func<IEnumerable<TenantItem>, IEnumerable<TenantItem>>? PostProcessingAction => null;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => keys;
        public IEnumerable<TenantItem> Evaluate(IEnumerable<TenantItem> entities) => entities;
        public bool IsSatisfiedBy(TenantItem entity) => true;
        public bool IsDistinct => false;
        public PagedResult<TenantItem> EvaluatePaged(IEnumerable<TenantItem> entities, IPagingFilter filter) => throw new NotImplementedException();
        public PagedResult<TenantItem> EvaluatePaged(IEnumerable<TenantItem> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }
}
