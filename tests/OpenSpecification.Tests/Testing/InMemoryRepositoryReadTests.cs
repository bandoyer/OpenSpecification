using System.Threading.Tasks;
using OpenSpecification.Paging;
using OpenSpecification.Testing;

namespace Tests.Testing;

// #134: InMemoryRepository<T> runs real specifications against the entities it holds, as EF Core's RepositoryBase<T>
// runs them against the database.
public class InMemoryRepositoryReadTests
{
    public sealed class City
    {
        public int Id { get; set; }
        public required string Name { get; set; }
        public required string Country { get; set; }
        public int Population { get; set; }
        public List<string> Districts { get; set; } = [];
    }

    internal static List<City> Cities() =>
    [
        new() { Id = 1, Name = "Oslo", Country = "Norway", Population = 700, Districts = ["Frogner", "Gamle Oslo"] },
        new() { Id = 2, Name = "Bergen", Country = "Norway", Population = 290, Districts = ["Fana"] },
        new() { Id = 3, Name = "Tirana", Country = "Albania", Population = 600, Districts = ["Blloku"] },
        new() { Id = 4, Name = "Durres", Country = "Albania", Population = 200 },
        new() { Id = 5, Name = "Trondheim", Country = "Norway", Population = 210, Districts = ["Fana"] },
    ];

    private static Specification<City> CitiesIn(string country, int skip = 0, int take = -1)
    {
        var spec = new Specification<City>();
        spec.Query.Where(c => c.Country == country).OrderBy(c => c.Name);
        if (skip > 0) spec.Query.Skip(skip);
        if (take >= 0) spec.Query.Take(take);
        return spec;
    }

    private static readonly InMemoryRepository<City> Repository = new(Cities());

    [Fact]
    public async Task ListAsync_ReturnsTheMatchingEntities_InTheSpecificationsOrder()
    {
        var result = await Repository.ListAsync(CitiesIn("Norway"));

        result.Select(c => c.Name).Should().Equal("Bergen", "Oslo", "Trondheim");
    }

    [Fact]
    public async Task ListAsync_AppliesSkipTakeAndSearch()
    {
        var spec = new Specification<City>();
        spec.Query.Search(c => c.Name, "%r%").OrderByDescending(c => c.Population).Skip(1).Take(2);

        var result = await Repository.ListAsync(spec);

        // Search matches Bergen, Tirana, Durres and Trondheim; by population that's Tirana, Bergen, Trondheim, Durres.
        result.Select(c => c.Name).Should().Equal("Bergen", "Trondheim");
    }

    [Fact]
    public async Task ListAsync_WithoutASpecification_ReturnsEveryEntity()
    {
        (await Repository.ListAsync()).Should().HaveCount(5);
        (await Repository.CountAsync()).Should().Be(5);
        (await Repository.AnyAsync()).Should().BeTrue();
        (await new InMemoryRepository<City>().AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task ListAsync_RunsSelectSelectManyAndDistinctProjections()
    {
        var names = new Specification<City, string>();
        names.Query.Where(c => c.Population > 250).Select(c => c.Name).OrderBy(n => n);

        var districts = new Specification<City, string>();
        districts.Query.SelectMany(c => c.Districts);

        var countries = new Specification<City, string>();
        countries.Query.Select(c => c.Country).Distinct().OrderBy(c => c);

        (await Repository.ListAsync(names)).Should().Equal("Bergen", "Oslo", "Tirana");
        (await Repository.ListAsync(districts)).Should().Equal("Frogner", "Gamle Oslo", "Fana", "Blloku", "Fana");
        (await Repository.ListAsync(countries)).Should().Equal("Albania", "Norway");
    }

    [Fact]
    public async Task ListAsync_RunsStagedProjectionOrdering()
    {
        var spec = new Specification<City, string>();
        spec.Query.Select(c => c.Name).OrderBy(n => n.Length).ThenByDescending(n => n);

        (await Repository.ListAsync(spec)).Should().Equal("Oslo", "Tirana", "Durres", "Bergen", "Trondheim");
    }

    [Fact]
    public async Task ListAsync_RunsGroupByWithHaving()
    {
        var spec = new Specification<City, string>();
        spec.Query.GroupBy(c => c.Country).Having(g => g.Count() > 2).Select(g => g.Key + ":" + g.Count());

        (await Repository.ListAsync(spec)).Should().Equal("Norway:3");
    }

    [Fact]
    public async Task ListAsync_AppliesTheProjectionPostProcessingAction()
    {
        var spec = new Specification<City, string>();
        spec.Query.Where(c => c.Country == "Albania").Select(c => c.Name).OrderBy(n => n).PostProcessingAction(names => names.Reverse());

        (await Repository.ListAsync(spec)).Should().Equal("Tirana", "Durres");
    }

    [Fact]
    public async Task FirstAndSingleOrDefaultAsync_ReturnTheMatchOrNull()
    {
        var oslo = new Specification<City>();
        oslo.Query.Where(c => c.Name == "Oslo");
        var nowhere = new Specification<City>();
        nowhere.Query.Where(c => c.Name == "Nowhere");
        var osloCountry = new Specification<City, string>();
        osloCountry.Query.Where(c => c.Name == "Oslo").Select(c => c.Country);

        (await Repository.FirstOrDefaultAsync(CitiesIn("Albania")))!.Name.Should().Be("Durres");
        (await Repository.FirstOrDefaultAsync(osloCountry)).Should().Be("Norway");
        (await Repository.SingleOrDefaultAsync(oslo))!.Id.Should().Be(1);
        (await Repository.SingleOrDefaultAsync(nowhere)).Should().BeNull();
        (await Repository.SingleOrDefaultAsync(osloCountry)).Should().Be("Norway");
    }

    [Fact]
    public async Task SingleOrDefaultAsync_Throws_WhenTwoEntitiesMatch()
    {
        await FluentActions.Awaiting(() => Repository.SingleOrDefaultAsync(CitiesIn("Albania")))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task CountAndAnyAsync_ReadTheCriteriaOnly_IgnoringSkipAndTake()
    {
        var paged = CitiesIn("Norway", skip: 5, take: 1);
        var projected = new Specification<City, string>();
        projected.Query.Where(c => c.Country == "Norway").Skip(5).Take(1).Select(c => c.Name);

        (await Repository.CountAsync(paged)).Should().Be(3);
        (await Repository.AnyAsync(paged)).Should().BeTrue();
        (await Repository.CountAsync(projected)).Should().Be(3);
        (await Repository.AnyAsync(projected)).Should().BeTrue();
    }

    [Fact]
    public async Task ProjectionCountAsync_CountsWhatPagedListAsyncReportsAsTotalItems()
    {
        var districts = new Specification<City, string>();
        districts.Query.SelectMany(c => c.Districts);
        var distinctDistricts = new Specification<City, string>();
        distinctDistricts.Query.SelectMany(c => c.Districts).Distinct();
        var groups = new Specification<City, string>();
        groups.Query.GroupBy(c => c.Country).Having(g => g.Count() > 2).Select(g => g.Key);
        var pagedGroups = new Specification<City, string>();
        pagedGroups.Query.GroupBy(c => c.Country).Select(g => g.Key).Take(1);
        var none = new Specification<City, string>();
        none.Query.Where(c => c.Country == "Nowhere").Select(c => c.Name);

        (await Repository.CountAsync(districts)).Should().Be(5);
        (await Repository.CountAsync(distinctDistricts)).Should().Be(4);
        (await Repository.CountAsync(groups)).Should().Be(1);
        (await Repository.CountAsync(pagedGroups)).Should().Be(2);
        (await Repository.AnyAsync(none)).Should().BeFalse();
        (await Repository.PagedListAsync(distinctDistricts, new PagingFilter { Page = 1, PageSize = 10 })).Pagination.TotalItems.Should().Be(4);
    }

    [Fact]
    public async Task ProjectionCountAndAnyAsync_DontRunASelectsSelector()
    {
        var throws = new Specification<City, int>();
        throws.Query.Select(c => 10 / (c.Population - c.Population));
        var distinctThrows = new Specification<City, int>();
        distinctThrows.Query.Select(c => 10 / (c.Population - c.Population)).Distinct();

        (await Repository.CountAsync(throws)).Should().Be(5);
        (await Repository.AnyAsync(throws)).Should().BeTrue();
        (await Repository.AnyAsync(distinctThrows)).Should().BeTrue();
    }

    [Fact]
    public async Task PagedListAsync_ReturnsTheRequestedPage_WithItsDetails()
    {
        var spec = new Specification<City>();
        spec.Query.OrderBy(c => c.Name);
        var names = new Specification<City, string>();
        names.Query.Select(c => c.Name).OrderBy(n => n);

        var page = await Repository.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 2 });
        var lastNames = await Repository.PagedListAsync(names, new PagingFilter { Page = 3, PageSize = 2 });

        page.Items.Select(c => c.Name).Should().Equal("Oslo", "Tirana");
        page.Pagination.TotalItems.Should().Be(5);
        page.Pagination.TotalPages.Should().Be(3);
        lastNames.Items.Should().Equal("Trondheim");
        lastNames.Pagination.HasNext.Should().BeFalse();
    }

    [Fact]
    public async Task PagedListAsync_UsesTheRepositorysPaginationSettings()
    {
        var repository = new InMemoryRepository<City>(Cities()) { PaginationSettings = new PaginationSettings(defaultPageSize: 2, pageSizeLimit: 3) };

        var page = await repository.PagedListAsync(new Specification<City>(), new PagingFilter { Page = 1, PageSize = 50 });
        var defaultPage = await repository.PagedListAsync(new Specification<City>(), new PagingFilter());

        page.Items.Should().HaveCount(3);
        defaultPage.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task AsAsyncEnumerable_StreamsEntitiesAndProjections()
    {
        var names = new Specification<City, string>();
        names.Query.Where(c => c.Country == "Albania").Select(c => c.Name).OrderBy(n => n);

        var cities = new List<string>();
        await foreach (var city in Repository.AsAsyncEnumerable(CitiesIn("Norway")))
        {
            cities.Add(city.Name);
        }

        var projected = new List<string>();
        await foreach (var name in Repository.AsAsyncEnumerable(names))
        {
            projected.Add(name);
        }

        cities.Should().Equal("Bergen", "Oslo", "Trondheim");
        projected.Should().Equal("Durres", "Tirana");
    }

    [Fact]
    public async Task Queries_UseThePassedEvaluator()
    {
        var evaluator = new CountingEvaluator();
        var repository = new InMemoryRepository<City>(Cities(), evaluator: evaluator);

        await repository.ListAsync(CitiesIn("Norway"));

        evaluator.Calls.Should().Be(1);
    }

    private sealed class CountingEvaluator : InMemorySpecificationEvaluator
    {
        public int Calls { get; private set; }

        public override IEnumerable<T> Evaluate<T>(IEnumerable<T> source, ISpecification<T> specification)
        {
            Calls++;
            return base.Evaluate(source, specification);
        }
    }
}
