using OpenSpecification.Paging;

namespace Tests.Repositories;

// Since #84, CountAsync<TResult> / AnyAsync<TResult>(ISpecification<T, TResult>) count what PagedListAsync<TResult>
// reports as TotalItems, through IReadRepositoryBase<T>, ContextFactoryRepositoryBaseOfT and the DbSet extensions.
[Collection("SharedCollection")]
public class Repository_ProjectionCountTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly RecordingContextFactory _contextFactory = new(factory.DbContextOptions);

    public record CityRow(string? City);

    // Companies (Omega is outside every spec's criteria):
    //   Alpha: Paris, Lyon | Beta: Paris | Gamma: (none) | Delta: Rome, Paris, Rome | Omega: Oslo
    private async Task SeedAsync()
    {
        var country = new Country { Name = "Atlantis" };
        await SeedRangeAsync(new List<object>
        {
            new Company { Name = "Alpha", Country = country, Stores = [new() { Name = "a1", City = "Paris" }, new() { Name = "a2", City = "Lyon" }] },
            new Company { Name = "Beta", Country = country, Stores = [new() { Name = "b1", City = "Paris" }] },
            new Company { Name = "Gamma", Country = country },
            new Company { Name = "Delta", Country = country, Stores = [new() { Name = "d1", City = "Rome" }, new() { Name = "d2", City = "Paris" }, new() { Name = "d3", City = "Rome" }] },
            new Company { Name = "Omega", Country = country, Stores = [new() { Name = "o1", City = "Oslo" }] },
        });
    }

    private static Specification<Company, string> CompanyNames()
    {
        var spec = new Specification<Company, string>();
        spec.Query.Where(c => c.Name != "Omega").Select(c => c.Name);
        return spec;
    }

    private static Specification<Company, string?> StoreCities(bool distinct = false)
    {
        var spec = new Specification<Company, string?>();
        spec.Query.Where(c => c.Name != "Omega").SelectMany(c => c.Stores.Select(s => s.City)).Distinct(distinct);
        return spec;
    }

    private static Specification<Store, string?> CitiesWithTwoStores(int minimum = 2)
    {
        var spec = new Specification<Store, string?>();
        spec.Query.GroupBy(s => s.City).Having(g => g.Count() >= minimum).Select(g => g.Key);
        return spec;
    }

    private static Specification<Store, int> DistinctStoresPerCity()
    {
        var spec = new Specification<Store, int>();
        spec.Query.GroupBy(s => s.City).Select(g => g.Count()).Distinct();
        return spec;
    }

    [Fact]
    public async Task CountAsyncAndAnyAsync_CountWhatPagedListAsyncReports_ForEachProjectionShape()
    {
        await SeedAsync();
        IReadRepositoryBase<Company> companies = new Repository<Company>(DbContext);
        IReadRepositoryBase<Store> stores = new Repository<Store>(DbContext);

        await ShouldCount(companies, CompanyNames(), 4);
        await ShouldCount(companies, StoreCities(), 6);
        await ShouldCount(companies, StoreCities(distinct: true), 3);
        await ShouldCount(stores, CitiesWithTwoStores(), 2);
        await ShouldCount(stores, DistinctStoresPerCity(), 3);

        // The entity overload stays reachable with a cast and counts entities.
        (await companies.CountAsync((ISpecification<Company>)StoreCities())).Should().Be(4);
        (await companies.AnyAsync((ISpecification<Company>)StoreCities())).Should().BeTrue();
    }

    [Fact]
    public async Task CountAsync_IgnoresTake_AsTheEntityOverloadDoes()
    {
        await SeedAsync();
        IReadRepositoryBase<Company> repo = new Repository<Company>(DbContext);
        var spec = CompanyNames();
        spec.Query.OrderBy(c => c.Name).Take(2);

        (await repo.CountAsync(spec)).Should().Be(4);
        (await repo.ListAsync(spec)).Should().HaveCount(2);
    }

    [Fact]
    public async Task AnyAsync_ReturnsFalse_GivenNoMatchOrNoSurvivingGroup()
    {
        await SeedAsync();
        IReadRepositoryBase<Company> companies = new Repository<Company>(DbContext);
        IReadRepositoryBase<Store> stores = new Repository<Store>(DbContext);
        var noMatch = new Specification<Company, string>();
        noMatch.Query.Where(c => c.Name == "Nope").Select(c => c.Name);

        (await companies.AnyAsync(noMatch)).Should().BeFalse();
        (await companies.CountAsync(noMatch)).Should().Be(0);
        (await stores.AnyAsync(CitiesWithTwoStores(minimum: 10))).Should().BeFalse();
        (await stores.CountAsync(CitiesWithTwoStores(minimum: 10))).Should().Be(0);
    }

    [Fact]
    public async Task ContextFactoryRepository_CountsTheSameAndDisposesEachContext()
    {
        await SeedAsync();
        IReadRepositoryBase<Company> companies = new ContextFactoryRepository<Company>(_contextFactory);
        IReadRepositoryBase<Store> stores = new ContextFactoryRepository<Store>(_contextFactory);

        await ShouldCount(companies, CompanyNames(), 4);
        await ShouldCount(companies, StoreCities(), 6);
        await ShouldCount(companies, StoreCities(distinct: true), 3);
        await ShouldCount(stores, CitiesWithTwoStores(), 2);
        await ShouldCount(stores, DistinctStoresPerCity(), 3);

        _contextFactory.Made.Should().NotBeEmpty().And.OnlyContain(c => c.IsDisposed);
    }

    [Fact]
    public async Task DbSetExtensions_CountTheSame()
    {
        await SeedAsync();

        (await DbContext.Companies.CountAsync(CompanyNames())).Should().Be(4);
        (await DbContext.Companies.CountAsync(StoreCities())).Should().Be(6);
        (await DbContext.Companies.CountAsync(StoreCities(distinct: true))).Should().Be(3);
        (await DbContext.Stores.CountAsync(CitiesWithTwoStores())).Should().Be(2);
        (await DbContext.Stores.CountAsync(DistinctStoresPerCity())).Should().Be(3);
        (await DbContext.Companies.AnyAsync(StoreCities())).Should().BeTrue();
        (await DbContext.Stores.AnyAsync(CitiesWithTwoStores(minimum: 10))).Should().BeFalse();
    }

    [Fact]
    public async Task CountAsync_CountsDistinctPositionalRecords()
    {
        await SeedAsync();
        IReadRepositoryBase<Store> repo = new Repository<Store>(DbContext);
        var spec = new Specification<Store, CityRow>();
        spec.Query.Select(s => new CityRow(s.City)).Distinct();

        await ShouldCount(repo, spec, 4);
        (await DbContext.Stores.CountAsync(spec)).Should().Be(4);
    }

    [Fact]
    public async Task CountAsyncAndAnyAsync_ThrowArgumentNullException_GivenNullSpecification()
    {
        IReadRepositoryBase<Company> repo = new Repository<Company>(DbContext);
        IReadRepositoryBase<Company> factoryRepo = new ContextFactoryRepository<Company>(_contextFactory);

        await FluentActions.Awaiting(() => repo.CountAsync((ISpecification<Company, string>)null!)).Should().ThrowAsync<ArgumentNullException>();
        await FluentActions.Awaiting(() => repo.AnyAsync((ISpecification<Company, string>)null!)).Should().ThrowAsync<ArgumentNullException>();
        await FluentActions.Awaiting(() => factoryRepo.CountAsync((ISpecification<Company, string>)null!)).Should().ThrowAsync<ArgumentNullException>();
        await FluentActions.Awaiting(() => factoryRepo.AnyAsync((ISpecification<Company, string>)null!)).Should().ThrowAsync<ArgumentNullException>();
        _contextFactory.Made.Should().BeEmpty();
    }

    private static async Task ShouldCount<T, TResult>(IReadRepositoryBase<T> repo, ISpecification<T, TResult> spec, int expected) where T : class
    {
        var page = await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 1 });
        var rows = await repo.ListAsync(spec);

        page.Pagination.TotalItems.Should().Be(expected);
        rows.Should().HaveCount(expected);
        (await repo.CountAsync(spec)).Should().Be(expected);
        (await repo.AnyAsync(spec)).Should().BeTrue();
    }

    private sealed class ContextFactoryRepository<T>(IDbContextFactory<TestDbContext> dbContextFactory)
        : ContextFactoryRepositoryBaseOfT<T, TestDbContext>(dbContextFactory) where T : class;
}
