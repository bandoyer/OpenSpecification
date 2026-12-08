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
    public async Task GroupedCountAnyAndPagedListAsync_HandleDistinctHavingSkipTakeEmptyAndRepeatedCalls()
    {
        // Add a third country with 2 cities so Albania (2) and Sweden (2) collide when projecting g.Count().
        var cities = Cities();
        cities.Add(new() { Id = 6, Name = "Stockholm", Country = "Sweden", Population = 980 });
        cities.Add(new() { Id = 7, Name = "Gothenburg", Country = "Sweden", Population = 590 });
        var repo = new InMemoryRepository<City>(cities);
        var emptyRepo = new InMemoryRepository<City>();
        var filter = new PagingFilter { Page = 1, PageSize = 10 };

        var allGroups = Specification.For<City, string>(q => q.GroupBy(c => c.Country).Select(g => g.Key));
        var multiHaving = Specification.For<City, string>(q =>
            q.GroupBy(c => c.Country)
             .Having(g => g.Count() >= 2)
             .Having(g => g.Sum(c => c.Population) >= 1000)
             .Select(g => g.Key));
        var noneHaving = Specification.For<City, string>(q =>
            q.GroupBy(c => c.Country)
             .Having(g => g.Count() > 10)
             .Select(g => g.Key));
        var distinctCounts = Specification.For<City, int>(q =>
            q.GroupBy(c => c.Country)
             .Select(g => g.Count())
             .Distinct());
        var distinctHavingCounts = Specification.For<City, int>(q =>
            q.GroupBy(c => c.Country)
             .Having(g => g.Count() == 2)
             .Select(g => g.Count())
             .Distinct());
        var pagedGroups = Specification.For<City, string>(q =>
            q.GroupBy(c => c.Country)
             .OrderBy(g => g.Key)
             .Select(g => g.Key)
             .Skip(1)
             .Take(1));

        // Repeat twice to exercise cached compiled delegates across calls.
        for (var i = 0; i < 2; i++)
        {
            (await repo.CountAsync(allGroups)).Should().Be(3);
            (await repo.AnyAsync(allGroups)).Should().BeTrue();
            (await repo.PagedListAsync(allGroups, filter)).Pagination.TotalItems.Should().Be(3);

            // Norway sum=1200, Sweden sum=1570, Albania sum=800 -> 2 surviving groups.
            (await repo.CountAsync(multiHaving)).Should().Be(2);
            (await repo.AnyAsync(multiHaving)).Should().BeTrue();
            (await repo.PagedListAsync(multiHaving, filter)).Pagination.TotalItems.Should().Be(2);

            (await repo.CountAsync(noneHaving)).Should().Be(0);
            (await repo.AnyAsync(noneHaving)).Should().BeFalse();
            (await repo.PagedListAsync(noneHaving, filter)).Pagination.TotalItems.Should().Be(0);

            // Group counts are Norway=3, Albania=2, Sweden=2 -> 2 distinct projected counts.
            (await repo.CountAsync(distinctCounts)).Should().Be(2);
            (await repo.AnyAsync(distinctCounts)).Should().BeTrue();
            (await repo.PagedListAsync(distinctCounts, filter)).Pagination.TotalItems.Should().Be(2);

            // Albania=2 and Sweden=2 both project to 2 -> 1 distinct projected value.
            (await repo.CountAsync(distinctHavingCounts)).Should().Be(1);
            (await repo.AnyAsync(distinctHavingCounts)).Should().BeTrue();
            (await repo.PagedListAsync(distinctHavingCounts, filter)).Pagination.TotalItems.Should().Be(1);

            // Group Skip/Take are ignored by CountAsync and AnyAsync.
            (await repo.CountAsync(pagedGroups)).Should().Be(3);
            (await repo.AnyAsync(pagedGroups)).Should().BeTrue();

            // Empty repository returns 0 / false.
            (await emptyRepo.CountAsync(allGroups)).Should().Be(0);
            (await emptyRepo.AnyAsync(allGroups)).Should().BeFalse();
            (await emptyRepo.CountAsync(distinctCounts)).Should().Be(0);
            (await emptyRepo.AnyAsync(distinctCounts)).Should().BeFalse();
            (await emptyRepo.PagedListAsync(distinctCounts, filter)).Pagination.TotalItems.Should().Be(0);
        }
    }

    [Fact]
    public async Task GroupedCountAndAnyAsync_DontRunResultSelectorForNonDistinctCountOrAny()
    {
        var throws = Specification.For<City, int>(q =>
            q.GroupBy(c => c.Country)
             .Having(g => g.Count() >= 2)
             .Select(g => 10 / (g.Count() - g.Count())));
        var distinctThrows = Specification.For<City, int>(q =>
            q.GroupBy(c => c.Country)
             .Select(g => 10 / (g.Count() - g.Count()))
             .Distinct());

        (await Repository.CountAsync(throws)).Should().Be(2);
        (await Repository.AnyAsync(throws)).Should().BeTrue();
        (await Repository.AnyAsync(distinctThrows)).Should().BeTrue();
    }

    [Fact]
    public async Task GroupedCountAndAnyAsync_FailFastOnInvalidGroupedSpecifications()
    {
        var missingSelect = new Specification<City, string>();
        missingSelect.Query.GroupBy(c => c.Country);

        var entityOrderGroup = new Specification<City, string>();
        entityOrderGroup.Query.OrderBy(c => c.Id);
        entityOrderGroup.Query.GroupBy(c => c.Country).Select(g => g.Key);

        var entitySkipGroup = new Specification<City, string>();
        entitySkipGroup.Query.Skip(1);
        entitySkipGroup.Query.GroupBy(c => c.Country).Select(g => g.Key);

        await FluentActions.Awaiting(() => Repository.CountAsync(missingSelect)).Should().ThrowAsync<SelectorNotFoundException>();
        await FluentActions.Awaiting(() => Repository.AnyAsync(missingSelect)).Should().ThrowAsync<SelectorNotFoundException>();
        await FluentActions.Awaiting(() => Repository.CountAsync(entityOrderGroup)).Should().ThrowAsync<NotSupportedException>();
        await FluentActions.Awaiting(() => Repository.AnyAsync(entitySkipGroup)).Should().ThrowAsync<NotSupportedException>();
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
