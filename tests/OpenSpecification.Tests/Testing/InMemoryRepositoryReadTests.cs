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

    [Fact]
    public async Task AllReadMethods_ThrowOperationCanceledException_WithoutEvaluatingSpec_GivenCanceledToken()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var canceled = new System.Threading.CancellationToken(true);
        var filter = new PagingFilter { Page = 1, PageSize = 10 };
        var evaluated = false;
        Func<bool> markEvaluated = () =>
        {
            evaluated = true;
            return true;
        };

        var entitySpec = new Specification<City>();
        entitySpec.Query.Where(c => markEvaluated() && c.Country == "Norway");
        var projSpec = new Specification<City, string>();
        projSpec.Query.Where(c => markEvaluated() && c.Country == "Norway").Select(c => c.Name);

        var calls = new Func<Task>[]
        {
            () => repository.GetByIdAsync(1, canceled),
            () => repository.FirstOrDefaultAsync(entitySpec, canceled),
            () => repository.FirstOrDefaultAsync(projSpec, canceled),
            () => repository.SingleOrDefaultAsync(entitySpec, canceled),
            () => repository.SingleOrDefaultAsync(projSpec, canceled),
            () => repository.ListAsync(canceled),
            () => repository.ListAsync(entitySpec, canceled),
            () => repository.ListAsync(projSpec, canceled),
            () => repository.CountAsync(canceled),
            () => repository.CountAsync(entitySpec, canceled),
            () => repository.CountAsync(projSpec, canceled),
            () => repository.AnyAsync(canceled),
            () => repository.AnyAsync(entitySpec, canceled),
            () => repository.AnyAsync(projSpec, canceled),
            () => repository.PagedListAsync(entitySpec, filter, canceled),
            () => repository.PagedListAsync(projSpec, filter, canceled),
        };

        foreach (var call in calls)
        {
            await FluentActions.Awaiting(call).Should().ThrowAsync<OperationCanceledException>();
        }

        evaluated.Should().BeFalse();
    }

    [Fact]
    public async Task PagedListAsync_ValidatesPageabilityOnce_WithPagedListAsyncOperationName_AndPreservesCustomEvaluatorOverride()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var filter = new PagingFilter { Page = 1, PageSize = 10 };

        var entityProbe = new CountingPostProcessingSpec();
        var projProbe = new CountingProjectedPostProcessingSpec();
        var entityPage = await repository.PagedListAsync(entityProbe, filter);
        var projPage = await repository.PagedListAsync(projProbe, filter);

        entityPage.Items.Should().HaveCount(5);
        entityProbe.PostProcessingReads.Should().Be(1);
        projPage.Items.Should().HaveCount(5);
        projProbe.PostProcessingReads.Should().Be(1);

        var postProcessed = new Specification<City>();
        postProcessed.Query.PostProcessingAction(xs => xs);
        (await FluentActions.Awaiting(() => repository.PagedListAsync(postProcessed, filter))
            .Should().ThrowAsync<NotSupportedException>())
            .WithMessage("*PagedListAsync*");

        var customEvaluator = new CountingEvaluator();
        var customRepo = new InMemoryRepository<City>(Cities(), evaluator: customEvaluator);
        _ = await customRepo.PagedListAsync(new Specification<City>(), filter);
        _ = await customRepo.PagedListAsync(Specification.For<City, string>(q => q.Select(c => c.Name)), filter);
        customEvaluator.EntityPagedCalls.Should().Be(1);
        customEvaluator.ProjectedPagedCalls.Should().Be(1);
    }

    [Fact]
    public async Task AsAsyncEnumerable_ThrowsOperationCanceledException_OnPreCanceledToken_WithoutEvaluatingSpec()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var canceled = new System.Threading.CancellationToken(true);
        var evals = 0;
        Func<bool> mark = () =>
        {
            evals++;
            return true;
        };

        var entitySpec = Specification.For<City>(q => q.Where(c => mark() && c.Country == "Norway"));
        var projSpec = Specification.For<City, string>(q => q.Where(c => mark() && c.Country == "Norway").Select(c => c.Name));

        var entityStream = repository.AsAsyncEnumerable(entitySpec);
        var projStream = repository.AsAsyncEnumerable(projSpec);

        await FluentActions.Awaiting(async () =>
        {
            await foreach (var _ in entityStream.WithCancellation(canceled))
            {
            }
        }).Should().ThrowAsync<OperationCanceledException>();

        await FluentActions.Awaiting(async () =>
        {
            await foreach (var _ in projStream.WithCancellation(canceled))
            {
            }
        }).Should().ThrowAsync<OperationCanceledException>();

        evals.Should().Be(0);
    }

    [Fact]
    public async Task AsAsyncEnumerable_ThrowsOperationCanceledException_OnMidStreamCancellation()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var entitySpec = Specification.For<City>(q => q.OrderBy(c => c.Id));
        var projSpec = Specification.For<City, string>(q => q.OrderBy(c => c.Id).Select(c => c.Name));

        using var entityCts = new System.Threading.CancellationTokenSource();
        var seenEntities = new List<string>();
        await FluentActions.Awaiting(async () =>
        {
            await foreach (var city in repository.AsAsyncEnumerable(entitySpec).WithCancellation(entityCts.Token))
            {
                seenEntities.Add(city.Name);
                entityCts.Cancel();
            }
        }).Should().ThrowAsync<OperationCanceledException>();
        seenEntities.Should().Equal("Oslo");

        using var projCts = new System.Threading.CancellationTokenSource();
        var seenNames = new List<string>();
        await FluentActions.Awaiting(async () =>
        {
            await foreach (var name in repository.AsAsyncEnumerable(projSpec).WithCancellation(projCts.Token))
            {
                seenNames.Add(name);
                projCts.Cancel();
            }
        }).Should().ThrowAsync<OperationCanceledException>();
        seenNames.Should().Equal("Oslo");
    }

    [Fact]
    public async Task AsAsyncEnumerable_ValidatesEagerly_SnapshotsSavedAtCallTime_AndSupportsReEnumeration()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var postEntity = Specification.For<City>(q => q.PostProcessingAction(xs => xs));
        var postProj = Specification.For<City, string>(q => q.Select(c => c.Name).PostProcessingAction(xs => xs));
        var missingSelector = new Specification<City, string>();

        FluentActions.Invoking(() => repository.AsAsyncEnumerable((ISpecification<City>)null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("specification");
        FluentActions.Invoking(() => repository.AsAsyncEnumerable((ISpecification<City, string>)null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("specification");
        FluentActions.Invoking(() => repository.AsAsyncEnumerable(postEntity))
            .Should().Throw<NotSupportedException>();
        FluentActions.Invoking(() => repository.AsAsyncEnumerable(postProj))
            .Should().Throw<NotSupportedException>();
        FluentActions.Invoking(() => repository.AsAsyncEnumerable(missingSelector))
            .Should().Throw<SelectorNotFoundException>();

        var stream = repository.AsAsyncEnumerable(CitiesIn("Norway"));
        await repository.AddAsync(new City { Id = 99, Name = "Stavanger", Country = "Norway" });

        var firstPass = new List<string>();
        await foreach (var city in stream)
        {
            firstPass.Add(city.Name);
        }

        var secondPass = new List<string>();
        await foreach (var city in stream)
        {
            secondPass.Add(city.Name);
        }

        firstPass.Should().Equal("Bergen", "Oslo", "Trondheim");
        secondPass.Should().Equal("Bergen", "Oslo", "Trondheim");

        await FluentActions.Awaiting(async () =>
        {
            await foreach (var _ in stream.WithCancellation(new System.Threading.CancellationToken(true)))
            {
            }
        }).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task AllReadMethods_ReturnCanceledTask_WithoutSyncThrow_AndWithoutEvaluatingSpec()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var canceled = new System.Threading.CancellationToken(true);
        var filter = new PagingFilter { Page = 1, PageSize = 10 };
        var evals = 0;
        Func<bool> mark = () =>
        {
            evals++;
            return true;
        };

        var entitySpec = Specification.For<City>(q => q.Where(c => mark() && c.Country == "Norway"));
        var projSpec = Specification.For<City, string>(q => q.Where(c => mark() && c.Country == "Norway").Select(c => c.Name));

        var calls = new Func<Task>[]
        {
            () => repository.GetByIdAsync(1, canceled),
            () => repository.FirstOrDefaultAsync(entitySpec, canceled),
            () => repository.FirstOrDefaultAsync(projSpec, canceled),
            () => repository.SingleOrDefaultAsync(entitySpec, canceled),
            () => repository.SingleOrDefaultAsync(projSpec, canceled),
            () => repository.ListAsync(canceled),
            () => repository.ListAsync(entitySpec, canceled),
            () => repository.ListAsync(projSpec, canceled),
            () => repository.CountAsync(canceled),
            () => repository.CountAsync(entitySpec, canceled),
            () => repository.CountAsync(projSpec, canceled),
            () => repository.AnyAsync(canceled),
            () => repository.AnyAsync(entitySpec, canceled),
            () => repository.AnyAsync(projSpec, canceled),
            () => repository.PagedListAsync(entitySpec, filter, canceled),
            () => repository.PagedListAsync(projSpec, filter, canceled),
        };

        foreach (var call in calls)
        {
            var task = call();
            task.IsCanceled.Should().BeTrue();
            task.IsFaulted.Should().BeFalse();
            await FluentActions.Awaiting(() => task).Should().ThrowAsync<OperationCanceledException>();
        }

        evals.Should().Be(0);
    }

    [Fact]
    public async Task AllReadMethods_ReturnFaultedTask_WithoutSyncThrow_OnValidationAndEvaluationErrors()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var keyless = new InMemoryRepository<InMemoryRepositoryWriteTests.Tag>([new() { Code = "a1" }]);
        var filter = new PagingFilter { Page = 1, PageSize = 10 };
        var postEntity = Specification.For<City>(q => q.PostProcessingAction(xs => xs));
        var postProj = Specification.For<City, string>(q => q.Select(c => c.Name).PostProcessingAction(xs => xs));
        var entityPostOnProj = new Specification<City, string>();
        ((Specification<City>)entityPostOnProj).Query.PostProcessingAction(xs => xs);
        entityPostOnProj.Query.Select(c => c.Name);
        var twoEntities = CitiesIn("Norway");
        var twoProjected = Specification.For<City, string>(q => q.Where(c => c.Country == "Norway").Select(c => c.Name));
        var takenEntity = CitiesIn("Norway", take: 1);
        var takenProj = Specification.For<City, string>(q => q.Take(1).Select(c => c.Name));

        var cases = new (Func<Task> Call, Type ExpectedException)[]
        {
            (() => keyless.GetByIdAsync("a1"), typeof(InvalidOperationException)),
            (() => repository.FirstOrDefaultAsync((ISpecification<City>)null!), typeof(ArgumentNullException)),
            (() => repository.FirstOrDefaultAsync(postEntity), typeof(NotSupportedException)),
            (() => repository.FirstOrDefaultAsync(postProj), typeof(NotSupportedException)),
            (() => repository.SingleOrDefaultAsync((ISpecification<City>)null!), typeof(ArgumentNullException)),
            (() => repository.SingleOrDefaultAsync(twoEntities), typeof(InvalidOperationException)),
            (() => repository.SingleOrDefaultAsync(twoProjected), typeof(InvalidOperationException)),
            (() => repository.ListAsync((ISpecification<City>)null!), typeof(ArgumentNullException)),
            (() => repository.ListAsync((ISpecification<City, string>)null!), typeof(ArgumentNullException)),
            (() => repository.ListAsync(entityPostOnProj), typeof(NotSupportedException)),
            (() => repository.CountAsync((ISpecification<City>)null!), typeof(ArgumentNullException)),
            (() => repository.CountAsync(postEntity), typeof(NotSupportedException)),
            (() => repository.CountAsync(postProj), typeof(NotSupportedException)),
            (() => repository.AnyAsync((ISpecification<City>)null!), typeof(ArgumentNullException)),
            (() => repository.AnyAsync(postEntity), typeof(NotSupportedException)),
            (() => repository.AnyAsync(postProj), typeof(NotSupportedException)),
            (() => repository.PagedListAsync(takenEntity, filter), typeof(ArgumentException)),
            (() => repository.PagedListAsync(takenProj, filter), typeof(ArgumentException)),
        };

        foreach (var (call, expectedException) in cases)
        {
            var task = call();
            task.IsFaulted.Should().BeTrue();
            task.Exception!.InnerException.Should().BeOfType(expectedException);
            await FluentActions.Awaiting(() => task).Should().ThrowAsync<Exception>();
        }
    }

    [Fact]
    public async Task TaskWhenAll_ComposesFaultedAndCanceledInMemoryRepositoryTasks_WithoutSyncThrow()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var canceled = new System.Threading.CancellationToken(true);
        var missing = new City { Id = 999, Name = "Nowhere", Country = "None" };

        var combined = Task.WhenAll(
            repository.ListAsync(canceled),
            repository.UpdateAsync(missing));

        combined.IsFaulted.Should().BeTrue();
        await FluentActions.Awaiting(() => combined).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsNull_WhenIdIsNull_EvenIfStoredEntityHasNullKey()
    {
        var repository = new InMemoryRepository<InMemoryRepositoryWriteTests.Draft>([
            new() { Id = null, Name = "null-id" },
            new() { Id = "k1", Name = "real" },
        ]);

        (await repository.GetByIdAsync<string>(null!)).Should().BeNull();
        (await repository.GetByIdAsync("k1"))!.Name.Should().Be("real");

        var zeroIdRepo = new InMemoryRepository<City>([new() { Id = 0, Name = "Zero", Country = "Norway" }]);
        (await zeroIdRepo.GetByIdAsync(0))!.Name.Should().Be("Zero");

        var keyless = new InMemoryRepository<InMemoryRepositoryWriteTests.Tag>([new() { Code = "a1" }]);
        var keylessTask = keyless.GetByIdAsync<string>(null!);
        keylessTask.IsFaulted.Should().BeTrue();
        await FluentActions.Awaiting(() => keylessTask).Should().ThrowAsync<InvalidOperationException>().WithMessage("*keySelector*");
    }

    private sealed class CustomQuotaCanceledException(string message) : OperationCanceledException(message);

    [Fact]
    public async Task Cancellation_PreservesExactOperationCanceledExceptionType_Subclasses_AndCallerTokens()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var canceled = new System.Threading.CancellationToken(true);

        // Exact System.OperationCanceledException (not TaskCanceledException) matching v12.0.0 & EF Core RepositoryBase<T>.
        await Assert.ThrowsAsync<OperationCanceledException>(() => repository.ListAsync(canceled));
        await Assert.ThrowsAsync<OperationCanceledException>(() => repository.GetByIdAsync(1, canceled));
        await Assert.ThrowsAsync<OperationCanceledException>(() => repository.AddAsync(new City { Id = 10, Name = "X", Country = "Y" }, canceled));
        await Assert.ThrowsAsync<OperationCanceledException>(() => repository.AddRangeAsync([new City { Id = 11, Name = "Y", Country = "Z" }], canceled));
        await Assert.ThrowsAsync<OperationCanceledException>(() => repository.SaveChangesAsync(canceled));
        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in repository.AsAsyncEnumerable(CitiesIn("Norway")).WithCancellation(canceled))
            {
            }
        });

        // Custom OperationCanceledException subclass thrown by a user keySelector is preserved intact on a canceled Task.
        var customKeyRepo = new InMemoryRepository<City>(Cities(), keySelector: _ => throw new CustomQuotaCanceledException("quota exceeded"));
        var keyTask = customKeyRepo.GetByIdAsync(1);
        keyTask.IsCanceled.Should().BeTrue();
        var caughtCustom = await Assert.ThrowsAsync<CustomQuotaCanceledException>(() => keyTask);
        caughtCustom.Message.Should().Be("quota exceeded");

        // Uncanceled token carried by an iterator's OperationCanceledException in AddRangeAsync is preserved intact.
        using var uncanceledSource = new System.Threading.CancellationTokenSource();
        var originalError = new OperationCanceledException("source stopped", uncanceledSource.Token);
        IEnumerable<City> ThrowingSequence()
        {
            yield return new City { Id = 20, Name = "A", Country = "B" };
            throw originalError;
        }

        var addRangeTask = repository.AddRangeAsync(ThrowingSequence());
        addRangeTask.IsCanceled.Should().BeTrue();
        var caughtIteratorError = await Assert.ThrowsAsync<OperationCanceledException>(() => addRangeTask);
        caughtIteratorError.Should().BeSameAs(originalError);
        caughtIteratorError.CancellationToken.Should().Be(uncanceledSource.Token);
    }

    private sealed class CountingPostProcessingSpec : Specification<City>, ISpecification<City>
    {
        public int PostProcessingReads { get; private set; }
        Func<IEnumerable<City>, IEnumerable<City>>? ISpecification<City>.PostProcessingAction
        {
            get
            {
                PostProcessingReads++;
                return null;
            }
        }
    }

    private sealed class CountingProjectedPostProcessingSpec : Specification<City, string>, ISpecification<City>
    {
        public CountingProjectedPostProcessingSpec() => Query.Select(c => c.Name);
        public int PostProcessingReads { get; private set; }
        Func<IEnumerable<City>, IEnumerable<City>>? ISpecification<City>.PostProcessingAction
        {
            get
            {
                PostProcessingReads++;
                return null;
            }
        }
    }

    private sealed class CountingEvaluator : InMemorySpecificationEvaluator
    {
        public int Calls { get; private set; }
        public int EntityPagedCalls { get; private set; }
        public int ProjectedPagedCalls { get; private set; }

        public override IEnumerable<T> Evaluate<T>(IEnumerable<T> source, ISpecification<T> specification)
        {
            Calls++;
            return base.Evaluate(source, specification);
        }

        public override PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter, PaginationSettings settings)
        {
            EntityPagedCalls++;
            return base.EvaluatePaged(source, specification, filter, settings);
        }

        public override PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter, PaginationSettings settings)
        {
            ProjectedPagedCalls++;
            return base.EvaluatePaged(source, specification, filter, settings);
        }
    }
}
