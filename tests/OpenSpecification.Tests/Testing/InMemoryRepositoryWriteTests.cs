using System.Threading;
using System.Threading.Tasks;
using OpenSpecification.Paging;
using OpenSpecification.Testing;
using static Tests.Testing.InMemoryRepositoryReadTests;

namespace Tests.Testing;

// #134: InMemoryRepository<T>'s writes, its unit of work, its key lookup, and the calls it refuses.
public class InMemoryRepositoryWriteTests
{
    private static Specification<City> Named(string name)
    {
        var spec = new Specification<City>();
        spec.Query.Where(c => c.Name == name);
        return spec;
    }

    private static City NewCity(int id, string name) => new() { Id = id, Name = name, Country = "Norway" };

    [Fact]
    public async Task Writes_SaveAtOnce_ByDefault()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var oslo = (await repository.GetByIdAsync(1))!;
        oslo.Population = 710;

        (await repository.AddAsync(NewCity(6, "Bodo"))).Name.Should().Be("Bodo");
        (await repository.AddRangeAsync([NewCity(7, "Alta"), NewCity(8, "Moss")])).Should().HaveCount(2);
        (await repository.UpdateAsync(oslo)).Should().Be(1);
        (await repository.DeleteAsync((await repository.GetByIdAsync(4))!)).Should().Be(1);
        (await repository.DeleteRangeAsync(Named("Moss"))).Should().Be(1);

        (await repository.ListAsync()).Select(c => c.Name).Should().Equal("Oslo", "Bergen", "Tirana", "Trondheim", "Bodo", "Alta");
        (await repository.GetByIdAsync(1))!.Population.Should().Be(710);
    }

    [Fact]
    public async Task UpdateAsync_ReplacesTheStoredEntityWithTheSameKey()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var detached = new City { Id = 2, Name = "Bergen", Country = "Norway", Population = 300 };

        (await repository.UpdateRangeAsync([detached])).Should().Be(1);

        (await repository.GetByIdAsync(2)).Should().BeSameAs(detached);
        (await repository.CountAsync()).Should().Be(5);
    }

    [Fact]
    public async Task Writes_WaitForSaveChangesAsync_WhenAutoSaveChangesIsOff()
    {
        var repository = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var bergen = new City { Id = 2, Name = "Bergen", Country = "Norway", Population = 300 };

        (await repository.AddAsync(NewCity(6, "Bodo"))).Name.Should().Be("Bodo");
        (await repository.UpdateAsync(bergen)).Should().Be(0);
        (await repository.DeleteRangeAsync(Named("Durres"))).Should().Be(0);

        (await repository.CountAsync()).Should().Be(5);
        (await repository.GetByIdAsync(6)).Should().BeNull();
        (await repository.GetByIdAsync(2))!.Population.Should().Be(290);
        (await repository.AnyAsync(Named("Durres"))).Should().BeTrue();

        (await repository.SaveChangesAsync()).Should().Be(3);

        (await repository.ListAsync()).Select(c => c.Name).Should().Equal("Oslo", "Bergen", "Tirana", "Trondheim", "Bodo");
        (await repository.GetByIdAsync(2)).Should().BeSameAs(bergen);
        (await repository.SaveChangesAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SaveChangesAsync_SavesNothing_WhenAStagedWriteFails()
    {
        var repository = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        await repository.AddAsync(NewCity(6, "Bodo"));
        await repository.DeleteAsync(NewCity(99, "Nowhere"));

        await FluentActions.Awaiting(() => repository.SaveChangesAsync()).Should().ThrowAsync<InvalidOperationException>();

        (await repository.CountAsync()).Should().Be(5);
    }

    [Fact]
    public async Task ExecuteDeleteAsync_DeletesAtOnce_EvenWhenAutoSaveChangesIsOff()
    {
        var repository = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var norway = new Specification<City>();
        norway.Query.Where(c => c.Country == "Norway").OrderBy(c => c.Name).Take(2);

        (await repository.ExecuteDeleteAsync(norway)).Should().Be(2);

        (await repository.ListAsync()).Select(c => c.Name).Should().Equal("Tirana", "Durres", "Trondheim");
    }

    [Fact]
    public async Task GetByIdAsync_FindsByIdByTypeNameIdOrByTheKeySelector()
    {
        var byTypeNameId = new InMemoryRepository<Country>([new Country { CountryId = "NO", Name = "Norway" }]);
        var bySelector = new InMemoryRepository<Tag>([new Tag { Code = "a1" }], keySelector: tag => tag.Code);

        (await new InMemoryRepository<City>(Cities()).GetByIdAsync(3))!.Name.Should().Be("Tirana");
        (await new InMemoryRepository<City>(Cities()).GetByIdAsync(42)).Should().BeNull();
        (await byTypeNameId.GetByIdAsync("NO"))!.Name.Should().Be("Norway");
        (await bySelector.GetByIdAsync("a1")).Should().NotBeNull();
    }

    [Fact]
    public async Task GetByIdAsync_Throws_WhenTheTypeHasNoKey()
    {
        var repository = new InMemoryRepository<Tag>([new Tag { Code = "a1" }]);

        (await FluentActions.Awaiting(() => repository.GetByIdAsync("a1")).Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("*keySelector*");
    }

    [Fact]
    public async Task UpdateAndDeleteAsync_Throw_ForAnEntityNeverAdded_AndChangeNothing()
    {
        var repository = new InMemoryRepository<City>(Cities());

        await FluentActions.Awaiting(() => repository.UpdateAsync(NewCity(99, "Nowhere"))).Should().ThrowAsync<InvalidOperationException>();
        var oslo = (await repository.GetByIdAsync(1))!;
        await FluentActions.Awaiting(() => repository.DeleteRangeAsync([oslo, NewCity(99, "Nowhere")]))
            .Should().ThrowAsync<InvalidOperationException>();

        (await repository.CountAsync()).Should().Be(5);
    }

    [Fact]
    public async Task UpdateAsync_FindsTheInstance_WhenTheTypeHasNoKey()
    {
        var tag = new Tag { Code = "a1" };
        var repository = new InMemoryRepository<Tag>([tag]);

        (await repository.UpdateAsync(tag)).Should().Be(1);
        await FluentActions.Awaiting(() => repository.DeleteAsync(new Tag { Code = "a1" })).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task UnsupportedCalls_ThrowNotSupportedException_NamingTheSpecification_AndChangeNothing()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var entity = new PostProcessedCities();
        var projected = new Specification<City, string>();
        projected.Query.Select(c => c.Name).PostProcessingAction(names => names);
        var filter = new PagingFilter { Page = 1, PageSize = 2 };

        var calls = new Func<Task>[]
        {
            () => repository.FirstOrDefaultAsync(entity),
            () => repository.SingleOrDefaultAsync(entity),
            () => repository.CountAsync(entity),
            () => repository.AnyAsync(entity),
            () => repository.PagedListAsync(entity, filter),
            () => repository.DeleteRangeAsync(entity),
            () => repository.ExecuteDeleteAsync(entity),
            () => Task.FromResult(repository.AsAsyncEnumerable(entity)),
            () => repository.FirstOrDefaultAsync(projected),
            () => repository.SingleOrDefaultAsync(projected),
            () => repository.CountAsync(projected),
            () => repository.AnyAsync(projected),
            () => repository.PagedListAsync(projected, filter),
            () => Task.FromResult(repository.AsAsyncEnumerable(projected)),
        };

        foreach (var call in calls)
        {
            (await FluentActions.Awaiting(call).Should().ThrowAsync<NotSupportedException>()).WithMessage("*PostProcessing*");
        }

        (await FluentActions.Awaiting(calls[0]).Should().ThrowAsync<NotSupportedException>()).WithMessage("*PostProcessedCities*");
        (await repository.CountAsync()).Should().Be(5);
    }

    [Fact]
    public async Task OtherInvalidCalls_Throw_AndChangeNothing()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var taken = new Specification<City>();
        taken.Query.Take(1);
        var projection = new Specification<City, string>();
        projection.Query.Where(c => c.Country == "Norway").Select(c => c.Name);

        await FluentActions.Awaiting(() => repository.PagedListAsync(taken, new PagingFilter())).Should().ThrowAsync<ArgumentException>();
        await FluentActions.Awaiting(() => repository.ExecuteDeleteAsync(projection)).Should().ThrowAsync<NotSupportedException>();
        await FluentActions.Awaiting(() => repository.ListAsync((ISpecification<City>)null!)).Should().ThrowAsync<ArgumentNullException>();
        await FluentActions.Awaiting(() => repository.CountAsync((ISpecification<City>)null!)).Should().ThrowAsync<ArgumentNullException>();
        await FluentActions.Awaiting(() => repository.ExecuteDeleteAsync(null!)).Should().ThrowAsync<ArgumentNullException>();

        (await repository.CountAsync()).Should().Be(5);
    }

    [Fact]
    public async Task ListAsync_LeavesTheStoreAlone_WhenAPostProcessingActionChangesTheListItIsGiven()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var clears = new Specification<City>();
        clears.Query.PostProcessingAction(cities =>
        {
            if (cities is IList<City> { IsReadOnly: false } list) list.Clear();
            return [];
        });

        (await repository.ListAsync(clears)).Should().BeEmpty();

        (await repository.CountAsync()).Should().Be(5);
    }

    [Fact]
    public async Task Writes_ThrowAndChangeNothing_GivenACanceledToken()
    {
        var canceled = new CancellationToken(true);
        var repository = new InMemoryRepository<City>(Cities());
        var staged = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        await staged.DeleteAsync((await staged.GetByIdAsync(1))!);

        await FluentActions.Awaiting(() => repository.ExecuteDeleteAsync(new Specification<City>(), canceled)).Should().ThrowAsync<OperationCanceledException>();
        await FluentActions.Awaiting(() => repository.AddAsync(NewCity(6, "Bodo"), canceled)).Should().ThrowAsync<OperationCanceledException>();
        await FluentActions.Awaiting(() => repository.DeleteRangeAsync(Named("Oslo"), canceled)).Should().ThrowAsync<OperationCanceledException>();
        await FluentActions.Awaiting(() => staged.SaveChangesAsync(canceled)).Should().ThrowAsync<OperationCanceledException>();

        (await repository.CountAsync()).Should().Be(5);
        (await staged.CountAsync()).Should().Be(5);
        (await staged.SaveChangesAsync()).Should().Be(1);
        (await staged.CountAsync()).Should().Be(4);
    }

    [Fact]
    public void Constructor_RejectsRepeatedObjectReferences()
    {
        var city = NewCity(1, "Oslo");
        var error = Assert.Throws<ArgumentException>("seed", () => new InMemoryRepository<City>([city, NewCity(2, "Bergen"), city]));
        error.Message.Should().Contain("distinct object instances");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddRangeAsync_RejectsAnAlreadySavedInstance_WithoutSavingOtherAdds(bool autoSave)
    {
        var city = NewCity(1, "Oslo");
        var repository = new InMemoryRepository<City>([city]) { AutoSaveChanges = autoSave };

        async Task AddAndSave()
        {
            await repository.AddRangeAsync([NewCity(2, "Bergen"), city]);
            if (!autoSave) await repository.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<InvalidOperationException>(AddAndSave);
        (await repository.ListAsync()).Should().ContainSingle().Which.Should().BeSameAs(city);
    }

    private sealed record Order(int Id);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeleteBySpecification_DistinguishesValueEqualInstances_AndEvaluatesOnce(bool immediate)
    {
        var first = new Order(0);
        var second = new Order(0);
        var evaluator = new LastMatchEvaluator();
        var repository = new InMemoryRepository<Order>([first, second], evaluator: evaluator) { AutoSaveChanges = false };
        var all = new Specification<Order>();

        if (immediate)
        {
            (await repository.ExecuteDeleteAsync(all)).Should().Be(1);
            (await repository.SaveChangesAsync()).Should().Be(0);
        }
        else
        {
            (await repository.DeleteRangeAsync(all)).Should().Be(0);
            (await repository.CountAsync()).Should().Be(2);
            (await repository.SaveChangesAsync()).Should().Be(1);
        }

        evaluator.Calls.Should().Be(1);
        (await repository.ListAsync()).Should().ContainSingle().Which.Should().BeSameAs(first);
    }

    private sealed class LastMatchEvaluator : InMemorySpecificationEvaluator
    {
        public int Calls { get; private set; }

        public override IEnumerable<T> Evaluate<T>(IEnumerable<T> source, ISpecification<T> specification)
        {
            Calls++;
            return base.Evaluate(source, specification).TakeLast(1);
        }
    }

    [Fact]
    public async Task UpdateAndDeleteAsync_DontMatchAnotherEntitysNullKey()
    {
        var repository = new InMemoryRepository<Draft>([new Draft { Name = "stored" }]);

        await FluentActions.Awaiting(() => repository.UpdateAsync(new Draft { Name = "new" })).Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Awaiting(() => repository.DeleteAsync(new Draft { Name = "new" })).Should().ThrowAsync<InvalidOperationException>();

        (await repository.ListAsync()).Should().ContainSingle().Which.Name.Should().Be("stored");
    }

    [Fact]
    public async Task RangeWritesAndTheSeed_RejectNullElements_AndChangeNothing()
    {
        var repository = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var oslo = (await repository.GetByIdAsync(1))!;

        FluentActions.Invoking(() => new InMemoryRepository<City>([oslo, null!])).Should().Throw<ArgumentNullException>();
        await FluentActions.Awaiting(() => repository.AddRangeAsync([NewCity(6, "Bodo"), null!])).Should().ThrowAsync<ArgumentNullException>();
        await FluentActions.Awaiting(() => repository.UpdateRangeAsync([oslo, null!])).Should().ThrowAsync<ArgumentNullException>();
        await FluentActions.Awaiting(() => repository.DeleteRangeAsync([oslo, null!])).Should().ThrowAsync<ArgumentNullException>();

        (await repository.SaveChangesAsync()).Should().Be(0);
        (await repository.CountAsync()).Should().Be(5);
    }

    [Fact]
    public async Task GetByIdAsync_UsesTheMostDerivedReadableId()
    {
        var hidden = new InMemoryRepository<HiddenId>([new HiddenId { Id = 42 }]);
        var writeOnly = new InMemoryRepository<WriteOnlyId>([new WriteOnlyId { WriteOnlyIdId = "k1" }]);

        (await hidden.GetByIdAsync(42)).Should().NotBeNull();
        (await writeOnly.GetByIdAsync("k1")).Should().NotBeNull();
    }

    [Fact]
    public async Task ConventionKey_MatchesCaseInsensitively_PreferringExactMatchAndIdOverTypeNameId()
    {
        var upperId = new InMemoryRepository<UpperIdEntity>([new UpperIdEntity { ID = 7, Name = "seven" }]);
        var lowerId = new InMemoryRepository<LowerIdEntity>([new LowerIdEntity { id = 8, Name = "eight" }]);
        var upperTypeId = new InMemoryRepository<UpperTypeIdEntity>([new UpperTypeIdEntity { UpperTypeIdEntityID = "K9", Name = "nine" }]);
        var bothId = new InMemoryRepository<BothCaseIdEntity>([new BothCaseIdEntity { Id = 1, ID = 2 }]);
        var bothTypeId = new InMemoryRepository<BothCaseTypeIdEntity>([new BothCaseTypeIdEntity { BothCaseTypeIdEntityId = "exact", BothCaseTypeIdEntityID = "ci" }]);
        var ciIdOverTypeId = new InMemoryRepository<LowerIdAndExactTypeIdEntity>([new LowerIdAndExactTypeIdEntity { id = 5, LowerIdAndExactTypeIdEntityId = 55 }]);

        (await upperId.GetByIdAsync(7))!.Name.Should().Be("seven");
        (await lowerId.GetByIdAsync(8))!.Name.Should().Be("eight");
        (await upperTypeId.GetByIdAsync("K9"))!.Name.Should().Be("nine");

        // Exact-case match wins when both exact and case-insensitive properties exist.
        (await bothId.GetByIdAsync(1)).Should().NotBeNull();
        (await bothId.GetByIdAsync(2)).Should().BeNull();
        (await bothTypeId.GetByIdAsync("exact")).Should().NotBeNull();
        (await bothTypeId.GetByIdAsync("ci")).Should().BeNull();

        // Case-insensitive Id beats <TypeName>Id, matching EF Core convention precedence.
        (await ciIdOverTypeId.GetByIdAsync(5)).Should().NotBeNull();
        (await ciIdOverTypeId.GetByIdAsync(55)).Should().BeNull();

        // Detached UpdateAsync / DeleteAsync also use the case-insensitive convention key.
        var updated = new UpperIdEntity { ID = 7, Name = "SEVEN" };
        (await upperId.UpdateAsync(updated)).Should().Be(1);
        (await upperId.GetByIdAsync(7))!.Name.Should().Be("SEVEN");
        (await upperId.DeleteAsync(new UpperIdEntity { ID = 7, Name = "x" })).Should().Be(1);
        (await upperId.CountAsync()).Should().Be(0);
    }

    public sealed class UpperIdEntity
    {
        public int ID { get; set; }
        public required string Name { get; set; }
    }

    public sealed class LowerIdEntity
    {
        public int id { get; set; }
        public required string Name { get; set; }
    }

    public sealed class UpperTypeIdEntity
    {
        public required string UpperTypeIdEntityID { get; set; }
        public required string Name { get; set; }
    }

    public sealed class BothCaseIdEntity
    {
        public int Id { get; set; }
        public int ID { get; set; }
    }

    public sealed class BothCaseTypeIdEntity
    {
        public required string BothCaseTypeIdEntityId { get; set; }
        public required string BothCaseTypeIdEntityID { get; set; }
    }

    public sealed class LowerIdAndExactTypeIdEntity
    {
        public int id { get; set; }
        public int LowerIdAndExactTypeIdEntityId { get; set; }
    }

    [Fact]
    public void InMemoryRepository_IsARepositoryAndAUnitOfWork()
    {
        var repository = new InMemoryRepository<City>();

        repository.Should().BeAssignableTo<IRepositoryBase<City>>().And.BeAssignableTo<IUnitOfWork>();
    }

    [Fact]
    public async Task DeleteRangeAsync_ThrowsNotSupportedException_GivenProjectionSpec_AndDeletesNothing()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var specs = new (ISpecification<City> Spec, string ExpectedName)[]
        {
            (new CitySelectSpec(), nameof(CitySelectSpec)),
            (new CitySelectManySpec(), nameof(CitySelectManySpec)),
            (new CityGroupBySpec(), nameof(CityGroupBySpec)),
            (new CustomProjectedCitySpec(), nameof(CustomProjectedCitySpec)),
        };

        foreach (var (spec, expectedName) in specs)
        {
            (await FluentActions.Awaiting(() => repository.DeleteRangeAsync(spec))
                .Should().ThrowAsync<NotSupportedException>())
                .WithMessage($"*{expectedName}*");
        }

        (await repository.CountAsync()).Should().Be(5);
    }

    [Fact]
    public async Task DeleteRangeAsync_PrefersPostProcessingActionError_OverProjectionError()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var spec = new PostProcessedCityProjectionSpec();

        (await FluentActions.Awaiting(() => repository.DeleteRangeAsync(spec))
            .Should().ThrowAsync<NotSupportedException>())
            .WithMessage("*PostProcessingAction*");

        (await repository.CountAsync()).Should().Be(5);
    }

    [Fact]
    public async Task DeleteRangeAsync_AcceptsCrossEntitySpec_ThatAlsoImplementsOtherProjection()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var spec = new CrossEntityCitySpec("Oslo");

        (await repository.DeleteRangeAsync(spec)).Should().Be(1);
        (await repository.CountAsync()).Should().Be(4);
    }

    [Fact]
    public async Task DeleteRangeAsync_ThrowsOperationCanceled_BeforeEvaluatingSpec_GivenCanceledToken()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var evaluated = false;
        Func<bool> markEvaluated = () =>
        {
            evaluated = true;
            return true;
        };
        var spec = new Specification<City>();
        spec.Query.Where(c => markEvaluated() && c.Name == "Oslo");

        await FluentActions.Awaiting(() => repository.DeleteRangeAsync(spec, new CancellationToken(true)))
            .Should().ThrowAsync<OperationCanceledException>();

        evaluated.Should().BeFalse();
        (await repository.CountAsync()).Should().Be(5);
    }

    [Fact]
    public async Task AddRangeAsync_EnumeratesDeferredSequenceOnce_ReturnsStoredInstances_AndThrowsOnNull()
    {
        var repository = new InMemoryRepository<City>();
        var enumerations = 0;
        var deferred = new[] { "Bodo", "Alta" }.Select((name, idx) =>
        {
            enumerations++;
            return NewCity(idx + 1, name);
        });

        var returned = await repository.AddRangeAsync(deferred);
        var firstPass = returned.ToList();
        var secondPass = returned.ToList();
        var stored = await repository.ListAsync();

        enumerations.Should().Be(2);
        firstPass.Should().HaveCount(2);
        firstPass[0].Should().BeSameAs(secondPass[0]).And.BeSameAs(stored[0]);
        firstPass[1].Should().BeSameAs(secondPass[1]).And.BeSameAs(stored[1]);

        (await FluentActions.Awaiting(() => repository.AddRangeAsync(null!))
            .Should().ThrowAsync<ArgumentNullException>())
            .WithParameterName("entities");
    }

    [Fact]
    public async Task AllWriteAndUnitOfWorkMethods_ReturnCanceledTask_WithoutSyncThrow_AndChangeNothing()
    {
        var canceled = new CancellationToken(true);
        var repository = new InMemoryRepository<City>(Cities());
        var staged = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var oslo = (await repository.GetByIdAsync(1))!;
        await staged.DeleteAsync((await staged.GetByIdAsync(1))!);
        var spec = Named("Oslo");

        var calls = new Func<Task>[]
        {
            () => repository.AddAsync(NewCity(6, "Bodo"), canceled),
            () => repository.AddRangeAsync([NewCity(7, "Alta")], canceled),
            () => repository.UpdateAsync(oslo, canceled),
            () => repository.UpdateRangeAsync([oslo], canceled),
            () => repository.DeleteAsync(oslo, canceled),
            () => repository.DeleteRangeAsync([oslo], canceled),
            () => repository.DeleteRangeAsync(spec, canceled),
            () => repository.ExecuteDeleteAsync(spec, canceled),
            () => staged.SaveChangesAsync(canceled),
        };

        foreach (var call in calls)
        {
            var task = call();
            task.IsCanceled.Should().BeTrue();
            task.IsFaulted.Should().BeFalse();
            await FluentActions.Awaiting(() => task).Should().ThrowAsync<OperationCanceledException>();
        }

        (await repository.CountAsync()).Should().Be(5);
        (await staged.CountAsync()).Should().Be(5);
    }

    [Fact]
    public async Task AllWriteAndUnitOfWorkMethods_ReturnFaultedTask_WithoutSyncThrow_OnInvalidInputsAndMissingEntities()
    {
        var repository = new InMemoryRepository<City>(Cities());
        var staged = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var missing = NewCity(99, "Nowhere");
        await staged.DeleteAsync(missing);
        var projSpec = new CitySelectSpec();

        var cases = new (Func<Task> Call, Type ExpectedException)[]
        {
            (() => repository.AddAsync(null!), typeof(ArgumentNullException)),
            (() => repository.AddRangeAsync(null!), typeof(ArgumentNullException)),
            (() => repository.AddRangeAsync([NewCity(6, "Bodo"), null!]), typeof(ArgumentNullException)),
            (() => repository.UpdateAsync(null!), typeof(ArgumentNullException)),
            (() => repository.UpdateAsync(missing), typeof(InvalidOperationException)),
            (() => repository.UpdateRangeAsync(null!), typeof(ArgumentNullException)),
            (() => repository.UpdateRangeAsync([missing, null!]), typeof(ArgumentNullException)),
            (() => repository.UpdateRangeAsync([missing]), typeof(InvalidOperationException)),
            (() => repository.DeleteAsync(null!), typeof(ArgumentNullException)),
            (() => repository.DeleteAsync(missing), typeof(InvalidOperationException)),
            (() => repository.DeleteRangeAsync((IEnumerable<City>)null!), typeof(ArgumentNullException)),
            (() => repository.DeleteRangeAsync([missing, null!]), typeof(ArgumentNullException)),
            (() => repository.DeleteRangeAsync([missing]), typeof(InvalidOperationException)),
            (() => repository.DeleteRangeAsync((ISpecification<City>)null!), typeof(ArgumentNullException)),
            (() => repository.DeleteRangeAsync(projSpec), typeof(NotSupportedException)),
            (() => repository.ExecuteDeleteAsync(null!), typeof(ArgumentNullException)),
            (() => repository.ExecuteDeleteAsync(projSpec), typeof(NotSupportedException)),
            (() => staged.SaveChangesAsync(), typeof(InvalidOperationException)),
        };

        foreach (var (call, expectedException) in cases)
        {
            var task = call();
            task.IsFaulted.Should().BeTrue();
            task.Exception!.InnerException.Should().BeOfType(expectedException);
            await FluentActions.Awaiting(() => task).Should().ThrowAsync<Exception>();
        }

        (await repository.CountAsync()).Should().Be(5);
        (await staged.CountAsync()).Should().Be(5);
    }

    [Fact]
    public async Task DeleteRangeAsync_DeduplicatesSameInstanceAndSameKey_WhenAutoSaveChangesIsTrue()
    {
        var repo1 = new InMemoryRepository<City>(Cities());
        var oslo = (await repo1.GetByIdAsync(1))!;
        (await repo1.DeleteRangeAsync([oslo, oslo])).Should().Be(1);
        (await repo1.CountAsync()).Should().Be(4);
        (await repo1.GetByIdAsync(1)).Should().BeNull();

        // A second separate DeleteAsync after AutoSaveChanges committed still throws (matching EF Core).
        await FluentActions.Awaiting(() => repo1.DeleteAsync(oslo)).Should().ThrowAsync<InvalidOperationException>();

        var repo2 = new InMemoryRepository<City>(Cities());
        var oslo2 = (await repo2.GetByIdAsync(1))!;
        (await repo2.DeleteRangeAsync([oslo2, new City { Id = 1, Name = "Oslo", Country = "Norway" }])).Should().Be(1);
        (await repo2.CountAsync()).Should().Be(4);
    }

    [Fact]
    public async Task DeleteAsync_IsIdempotentWithinDeferredBatch_WhenCalledTwiceOrOverlappingSpec()
    {
        var repoTwice = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var oslo = (await repoTwice.GetByIdAsync(1))!;
        (await repoTwice.DeleteAsync(oslo)).Should().Be(0);
        (await repoTwice.DeleteAsync(oslo)).Should().Be(0);
        (await repoTwice.SaveChangesAsync()).Should().Be(1);
        (await repoTwice.CountAsync()).Should().Be(4);

        var repoOverlapRef = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var osloRef = (await repoOverlapRef.GetByIdAsync(1))!;
        var norwaySpec = Specification.For<City>(q => q.Where(c => c.Country == "Norway"));
        await repoOverlapRef.DeleteAsync(osloRef);
        await repoOverlapRef.DeleteRangeAsync(norwaySpec);
        (await repoOverlapRef.SaveChangesAsync()).Should().Be(3);
        (await repoOverlapRef.CountAsync()).Should().Be(2);

        var repoOverlapDetached = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        await repoOverlapDetached.DeleteAsync(new City { Id = 1, Name = "Oslo", Country = "Norway" });
        await repoOverlapDetached.DeleteRangeAsync(norwaySpec);
        (await repoOverlapDetached.SaveChangesAsync()).Should().Be(3);
        (await repoOverlapDetached.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task SaveChangesAsync_CountsDistinctAffectedEntities_ForAddUpdateDeleteCombinations()
    {
        // Add + Update = 1
        var addUpdate = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var bodo = NewCity(6, "Bodo");
        await addUpdate.AddAsync(bodo);
        bodo.Name = "Bodo-v2";
        await addUpdate.UpdateAsync(bodo);
        (await addUpdate.SaveChangesAsync()).Should().Be(1);
        (await addUpdate.GetByIdAsync(6))!.Name.Should().Be("Bodo-v2");

        // Add + Delete = 0 (uncommitted add cancelled)
        var addDelete = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var alta = NewCity(7, "Alta");
        await addDelete.AddAsync(alta);
        await addDelete.DeleteAsync(alta);
        (await addDelete.SaveChangesAsync()).Should().Be(0);
        (await addDelete.GetByIdAsync(7)).Should().BeNull();
        (await addDelete.CountAsync()).Should().Be(5);

        // Add + Update + Delete = 0
        var addUpdDel = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var moss = NewCity(8, "Moss");
        await addUpdDel.AddAsync(moss);
        moss.Name = "Moss-v2";
        await addUpdDel.UpdateAsync(moss);
        await addUpdDel.DeleteAsync(moss);
        (await addUpdDel.SaveChangesAsync()).Should().Be(0);
        (await addUpdDel.CountAsync()).Should().Be(5);

        // Add + Delete + Add = 1
        var addDelAdd = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var narvik = NewCity(9, "Narvik");
        await addDelAdd.AddAsync(narvik);
        await addDelAdd.DeleteAsync(narvik);
        await addDelAdd.AddAsync(narvik);
        (await addDelAdd.SaveChangesAsync()).Should().Be(1);
        (await addDelAdd.GetByIdAsync(9)).Should().BeSameAs(narvik);

        // Add + Delete + Delete faults (never stored) and leaves store unchanged
        var addDelDel = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var tromso = NewCity(10, "Tromso");
        await addDelDel.AddAsync(tromso);
        await addDelDel.DeleteAsync(tromso);
        await addDelDel.DeleteAsync(tromso);
        await FluentActions.Awaiting(() => addDelDel.SaveChangesAsync()).Should().ThrowAsync<InvalidOperationException>();
        (await addDelDel.CountAsync()).Should().Be(5);

        // Add + Delete + Update faults (never stored)
        var addDelUpd = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var drammen = NewCity(11, "Drammen");
        await addDelUpd.AddAsync(drammen);
        await addDelUpd.DeleteAsync(drammen);
        await addDelUpd.UpdateAsync(drammen);
        await FluentActions.Awaiting(() => addDelUpd.SaveChangesAsync()).Should().ThrowAsync<InvalidOperationException>();
        (await addDelUpd.CountAsync()).Should().Be(5);

        // Add + Add same instance deduplicates to 1; distinct default-Id==0 instances keep count 2
        var addAddSame = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var stavanger = NewCity(12, "Stavanger");
        await addAddSame.AddAsync(stavanger);
        await addAddSame.AddAsync(stavanger);
        (await addAddSame.SaveChangesAsync()).Should().Be(1);
        (await addAddSame.CountAsync()).Should().Be(6);

        var distinctZeros = new InMemoryRepository<City>() { AutoSaveChanges = false };
        await distinctZeros.AddAsync(new City { Name = "Zero1", Country = "Norway" });
        await distinctZeros.AddAsync(new City { Name = "Zero2", Country = "Norway" });
        (await distinctZeros.SaveChangesAsync()).Should().Be(2);
        (await distinctZeros.CountAsync()).Should().Be(2);

        // Staged Delete followed by ExecuteDeleteAsync causes SaveChangesAsync to fail (matching EF Core concurrency error)
        var delThenExecDel = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var oslo = (await delThenExecDel.GetByIdAsync(1))!;
        await delThenExecDel.DeleteAsync(oslo);
        (await delThenExecDel.ExecuteDeleteAsync(Named("Oslo"))).Should().Be(1);
        await FluentActions.Awaiting(() => delThenExecDel.SaveChangesAsync()).Should().ThrowAsync<InvalidOperationException>();
        (await delThenExecDel.CountAsync()).Should().Be(4);
    }

    [Fact]
    public async Task UpdateAndDeleteCombinations_MatchEfCoreParity_WithinCommitBatch()
    {
        // Update + Update (deferred) = 1
        var updTwice = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var oslo = (await updTwice.GetByIdAsync(1))!;
        await updTwice.UpdateAsync(oslo);
        await updTwice.UpdateAsync(oslo);
        (await updTwice.SaveChangesAsync()).Should().Be(1);

        // UpdateRangeAsync([c1, c1]) (AutoSaveChanges = true) = 1
        var updRangeAuto = new InMemoryRepository<City>(Cities());
        var osloAuto = (await updRangeAuto.GetByIdAsync(1))!;
        (await updRangeAuto.UpdateRangeAsync([osloAuto, osloAuto])).Should().Be(1);

        // UpdateRangeAsync([detached1, detached2SameKey]) = 1 with latest instance stored
        var updDetached = new InMemoryRepository<City>(Cities());
        var v1 = new City { Id = 1, Name = "Oslo-v1", Country = "Norway" };
        var v2 = new City { Id = 1, Name = "Oslo-v2", Country = "Norway" };
        (await updDetached.UpdateRangeAsync([v1, v2])).Should().Be(1);
        (await updDetached.GetByIdAsync(1)).Should().BeSameAs(v2);

        // Update + Delete = 1 (removed)
        var updDel = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var bergen = (await updDel.GetByIdAsync(2))!;
        await updDel.UpdateAsync(bergen);
        await updDel.DeleteAsync(bergen);
        (await updDel.SaveChangesAsync()).Should().Be(1);
        (await updDel.GetByIdAsync(2)).Should().BeNull();
        (await updDel.CountAsync()).Should().Be(4);

        // Delete + Update = 1 (stays deleted, matching EF Core RepositoryBase<T>)
        var delUpd = new InMemoryRepository<City>(Cities()) { AutoSaveChanges = false };
        var tirana = (await delUpd.GetByIdAsync(3))!;
        await delUpd.DeleteAsync(tirana);
        await delUpd.UpdateAsync(tirana);
        (await delUpd.SaveChangesAsync()).Should().Be(1);
        (await delUpd.GetByIdAsync(3)).Should().BeNull();
        (await delUpd.CountAsync()).Should().Be(4);
    }

    [Fact]
    public async Task Constructor_ThrowsArgumentNullExceptionWithSeedParamName_WhenSeedContainsNull()
    {
        var oslo = NewCity(1, "Oslo");

        FluentActions.Invoking(() => new InMemoryRepository<City>([oslo, null!]))
            .Should().Throw<ArgumentNullException>()
            .WithParameterName("seed");

        var repository = new InMemoryRepository<City>(Cities());
        (await FluentActions.Awaiting(() => repository.AddRangeAsync([NewCity(6, "Bodo"), null!]))
            .Should().ThrowAsync<ArgumentNullException>())
            .WithParameterName("entities");
        (await FluentActions.Awaiting(() => repository.UpdateRangeAsync([oslo, null!]))
            .Should().ThrowAsync<ArgumentNullException>())
            .WithParameterName("entities");
        (await FluentActions.Awaiting(() => repository.DeleteRangeAsync([oslo, null!]))
            .Should().ThrowAsync<ArgumentNullException>())
            .WithParameterName("entities");
    }

    [Fact]
    public async Task ConventionKey_StripsGenericArity_ForGenericEntities_AndErrorMessages()
    {
        var boxRepo = new InMemoryRepository<GenericBox<string>>([new GenericBox<string> { GenericBoxId = 42, Value = "hi" }]);
        (await boxRepo.GetByIdAsync(42))!.Value.Should().Be("hi");
        (await boxRepo.UpdateAsync(new GenericBox<string> { GenericBoxId = 42, Value = "bye" })).Should().Be(1);
        (await boxRepo.GetByIdAsync(42))!.Value.Should().Be("bye");
        (await boxRepo.DeleteAsync(new GenericBox<string> { GenericBoxId = 42, Value = "x" })).Should().Be(1);
        (await boxRepo.CountAsync()).Should().Be(0);

        var pairRepo = new InMemoryRepository<GenericPair<int, string>>([new GenericPair<int, string> { GenericPairId = "p1", Left = 1, Right = "a" }]);
        (await pairRepo.GetByIdAsync("p1"))!.Right.Should().Be("a");

        var ciRepo = new InMemoryRepository<CaseInsensitiveGenericBox<int>>([new CaseInsensitiveGenericBox<int> { CaseInsensitiveGenericBoxID = 7 }]);
        (await ciRepo.GetByIdAsync(7)).Should().NotBeNull();

        var nestedRepo = new InMemoryRepository<OuterGeneric<int>.NestedGeneric<string>>([
            new OuterGeneric<int>.NestedGeneric<string> { NestedGenericId = "n1" },
        ]);
        (await nestedRepo.GetByIdAsync("n1")).Should().NotBeNull();

        var keylessGeneric = new InMemoryRepository<KeylessGenericBox<string>>([new KeylessGenericBox<string> { Label = "x" }]);
        var ex = (await FluentActions.Awaiting(() => keylessGeneric.GetByIdAsync(1))
            .Should().ThrowAsync<InvalidOperationException>()).Which;
        ex.Message.Should().Contain("'KeylessGenericBoxId'").And.NotContain("KeylessGenericBox`1Id");
    }

    [Fact]
    public async Task BulkDelete_RemovesAStagedTarget_WithoutRetargetingAnotherEntityWithTheSameKey()
    {
        var first = NewCity(0, "Oslo");
        var second = NewCity(0, "Bergen");
        var repository = new InMemoryRepository<City>([first, second]) { AutoSaveChanges = false };

        await repository.DeleteRangeAsync(Named("Oslo"));
        (await repository.ExecuteDeleteAsync(Named("Oslo"))).Should().Be(1);

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.SaveChangesAsync());
        (await repository.ListAsync()).Should().ContainSingle().Which.Should().BeSameAs(second);
    }

    [Fact]
    public async Task DeleteAsync_DoesNotMatchAnotherEntityByKeyAfterCancelingAnAdd()
    {
        var saved = NewCity(0, "Bergen");
        var added = NewCity(0, "Oslo");
        var repository = new InMemoryRepository<City>([saved]) { AutoSaveChanges = false };
        await repository.AddAsync(added);
        await repository.DeleteAsync(added);
        await repository.DeleteAsync(added);

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.SaveChangesAsync());
        (await repository.ListAsync()).Should().ContainSingle().Which.Should().BeSameAs(saved);
    }

    [Fact]
    public async Task DeleteAsync_CanTargetTheOriginalInstanceAfterADetachedUpdate()
    {
        var oslo = NewCity(1, "Oslo");
        var repository = new InMemoryRepository<City>([oslo]) { AutoSaveChanges = false };
        await repository.UpdateAsync(NewCity(1, "Oslo-v2"));
        await repository.DeleteAsync(oslo);

        (await repository.SaveChangesAsync()).Should().Be(1);
        (await repository.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DeleteAsync_CancelsAReaddedInstance()
    {
        var tag = new Tag { Code = "a" };
        var repository = new InMemoryRepository<Tag>([tag]) { AutoSaveChanges = false };
        await repository.DeleteAsync(tag);
        await repository.AddAsync(tag);
        await repository.DeleteAsync(tag);

        (await repository.SaveChangesAsync()).Should().Be(1);
        (await repository.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task AddRangeAsync_StoresAllDistinctInstancesInALargeBatch()
    {
        var repository = new InMemoryRepository<City>();
        var cities = Enumerable.Range(1, 10_000).Select(i => NewCity(i, $"c{i}"));
        await repository.AddRangeAsync(cities);
        (await repository.CountAsync()).Should().Be(10_000);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeleteRangeAsync_UsesTheVirtualEnumerableOverload(bool autoSave)
    {
        var guarded = new GuardedDeleteRangeRepository([NewCity(1, "keep"), NewCity(2, "Oslo"), NewCity(3, "Bergen")])
        {
            AutoSaveChanges = autoSave,
        };
        var returned = await guarded.DeleteRangeAsync(new Specification<City>());

        guarded.RangeCalls.Should().Be(1);
        returned.Should().Be(autoSave ? 2 : 0);
        (await guarded.SaveChangesAsync()).Should().Be(autoSave ? 0 : 2);
        (await guarded.ListAsync()).Select(c => c.Name).Should().Equal("keep");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task DeleteBySpecification_CancellationDuringEvaluationLeavesNoChanges(bool autoSave, bool immediate)
    {
        using var cts = new CancellationTokenSource();
        var cancelSpec = Specification.For<City>(q => q.Where(c => CancelAndMatch(cts, c)));
        var repo = new InMemoryRepository<City>([NewCity(1, "Oslo"), NewCity(2, "Bergen")]) { AutoSaveChanges = autoSave };
        var task = immediate ? repo.ExecuteDeleteAsync(cancelSpec, cts.Token) : repo.DeleteRangeAsync(cancelSpec, cts.Token);

        task.IsCanceled.Should().BeTrue();
        await Assert.ThrowsAsync<OperationCanceledException>(() => task);
        (await repo.SaveChangesAsync()).Should().Be(0);
        (await repo.ListAsync()).Select(c => c.Name).Should().Equal("Oslo", "Bergen");
    }

    [Fact]
    public async Task DeleteRangeAsync_ResolvesDetachedEvaluatorResultsByKey()
    {
        var repo = new InMemoryRepository<City>([NewCity(1, "Oslo"), NewCity(2, "Bergen")], evaluator: new DetachedCopyEvaluator());
        (await repo.DeleteRangeAsync(Specification.For<City>(q => q.Take(1)))).Should().Be(1);
        (await repo.ListAsync()).Select(c => c.Name).Should().Equal("Bergen");
    }

    private static bool CancelAndMatch(CancellationTokenSource cts, City _)
    {
        cts.Cancel();
        return true;
    }

    private sealed class GuardedDeleteRangeRepository(IEnumerable<City> seed) : InMemoryRepository<City>(seed)
    {
        public int RangeCalls { get; private set; }

        public override Task<int> DeleteRangeAsync(IEnumerable<City> entities, CancellationToken cancellationToken = default)
        {
            RangeCalls++;
            return base.DeleteRangeAsync(entities.Where(c => c.Name != "keep").ToList(), cancellationToken);
        }
    }

    private sealed class DetachedCopyEvaluator : InMemorySpecificationEvaluator
    {
        public override IEnumerable<T> Evaluate<T>(IEnumerable<T> source, ISpecification<T> specification)
            => base.Evaluate(source, specification).Select(item => item is City c
                ? (T)(object)new City { Id = c.Id, Name = c.Name, Country = c.Country }
                : item);
    }

    public sealed class GenericBox<T>
    {
        public int GenericBoxId { get; set; }
        public T? Value { get; set; }
    }

    public sealed class GenericPair<TLeft, TRight>
    {
        public required string GenericPairId { get; set; }
        public TLeft? Left { get; set; }
        public TRight? Right { get; set; }
    }

    public sealed class CaseInsensitiveGenericBox<T>
    {
        public int CaseInsensitiveGenericBoxID { get; set; }
    }

    public sealed class OuterGeneric<TOuter>
    {
        public sealed class NestedGeneric<TInner>
        {
            public required string NestedGenericId { get; set; }
        }
    }

    public sealed class KeylessGenericBox<T>
    {
        public required string Label { get; set; }
    }

    public sealed class Country
    {
        public required string CountryId { get; set; }
        public required string Name { get; set; }
    }

    public sealed class Tag
    {
        public required string Code { get; set; }
    }

    public sealed class Draft
    {
        public string? Id { get; set; }
        public required string Name { get; set; }
    }

    public class EntityBase
    {
        public object? Id { get; set; }
    }

    public sealed class HiddenId : EntityBase
    {
        public new int Id { get; set; }
    }

    public sealed class WriteOnlyId
    {
        public int Id { set { } }
        public required string WriteOnlyIdId { get; set; }
    }

    private sealed class PostProcessedCities : Specification<City>
    {
        public PostProcessedCities() => Query.PostProcessingAction(cities => cities);
    }

    private sealed class CitySelectSpec : Specification<City, string>
    {
        public CitySelectSpec() => Query.Where(c => c.Country == "Norway").Select(c => c.Name);
    }

    private sealed class CitySelectManySpec : Specification<City, char>
    {
        public CitySelectManySpec() => Query.Where(c => c.Country == "Norway").SelectMany(c => c.Name);
    }

    private sealed class CityGroupBySpec : Specification<City, string>
    {
        public CityGroupBySpec() => Query.GroupBy(c => c.Country).Select(g => g.Key);
    }

    private sealed class PostProcessedCityProjectionSpec : Specification<City, string>
    {
        public PostProcessedCityProjectionSpec()
            => Query.Where(c => c.Country == "Norway").Select(c => c.Name).PostProcessingAction(names => names);
    }

    private sealed class CustomProjectedCitySpec : ISpecification<City, string>
    {
        private readonly Specification<City, string> _inner = new CitySelectSpec();
        public System.Linq.Expressions.Expression<Func<City, string>>? Selector => _inner.Selector;
        public System.Linq.Expressions.Expression<Func<City, IEnumerable<string>>>? SelectorMany => _inner.SelectorMany;
        public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => _inner.PostProcessingAction;
        Func<IEnumerable<City>, IEnumerable<City>>? ISpecification<City>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => _inner.ResultOrderExpressions;
        public int ResultSkip => _inner.ResultSkip;
        public int ResultTake => _inner.ResultTake;
        public bool IsGrouped => _inner.IsGrouped;
        public Dictionary<string, object> Items => _inner.Items;
        public IEnumerable<WhereExpressionInfo<City>> WhereExpressions => _inner.WhereExpressions;
        public IEnumerable<OrderExpressionInfo<City>> OrderExpressions => _inner.OrderExpressions;
        public IEnumerable<IncludeExpressionInfo<City>> IncludeExpressions => _inner.IncludeExpressions;
        public IEnumerable<string> IncludeStrings => _inner.IncludeStrings;
        public IEnumerable<SearchExpressionInfo<City>> SearchCriterias => _inner.SearchCriterias;
        public int Take => _inner.Take;
        public int Skip => _inner.Skip;
        public bool IgnoreQueryFilters => _inner.IgnoreQueryFilters;
        public IEnumerable<string> IgnoredQueryFilters => _inner.IgnoredQueryFilters;
        public bool IgnoreAutoIncludes => _inner.IgnoreAutoIncludes;
        public bool AsSplitQuery => _inner.AsSplitQuery;
        public bool AsNoTracking => _inner.AsNoTracking;
        public bool AsTracking => _inner.AsTracking;
        public bool AsNoTrackingWithIdentityResolution => _inner.AsNoTrackingWithIdentityResolution;
        public bool IsDistinct => _inner.IsDistinct;
        public IEnumerable<string> QueryTags => _inner.QueryTags;
        public IEnumerable<string> Evaluate(IEnumerable<City> entities) => _inner.Evaluate(entities);
        IEnumerable<City> ISpecification<City>.Evaluate(IEnumerable<City> entities) => ((ISpecification<City>)_inner).Evaluate(entities);
        public bool IsSatisfiedBy(City entity) => _inner.IsSatisfiedBy(entity);
        public PagedResult<string> EvaluatePaged(IEnumerable<City> entities, IPagingFilter filter) => _inner.EvaluatePaged(entities, filter);
        public PagedResult<string> EvaluatePaged(IEnumerable<City> entities, IPagingFilter filter, PaginationSettings settings) => _inner.EvaluatePaged(entities, filter, settings);
        PagedResult<City> ISpecification<City>.EvaluatePaged(IEnumerable<City> entities, IPagingFilter filter) => ((ISpecification<City>)_inner).EvaluatePaged(entities, filter);
        PagedResult<City> ISpecification<City>.EvaluatePaged(IEnumerable<City> entities, IPagingFilter filter, PaginationSettings settings) => ((ISpecification<City>)_inner).EvaluatePaged(entities, filter, settings);
    }

    private sealed class CrossEntityCitySpec : Specification<City>, ISpecification<Country, string>
    {
        private readonly Specification<Country, string> _other = new();

        public CrossEntityCitySpec(string cityName)
        {
            Query.Where(c => c.Name == cityName);
            _other.Query.Select(c => c.Name);
        }

        System.Linq.Expressions.Expression<Func<Country, string>>? ISpecification<Country, string>.Selector => _other.Selector;
        System.Linq.Expressions.Expression<Func<Country, IEnumerable<string>>>? ISpecification<Country, string>.SelectorMany => _other.SelectorMany;
        Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Country, string>.PostProcessingAction => _other.PostProcessingAction;
        Func<IEnumerable<Country>, IEnumerable<Country>>? ISpecification<Country>.PostProcessingAction => null;
        IEnumerable<OrderExpressionInfo<string>> ISpecification<Country, string>.ResultOrderExpressions => _other.ResultOrderExpressions;
        int ISpecification<Country, string>.ResultSkip => _other.ResultSkip;
        int ISpecification<Country, string>.ResultTake => _other.ResultTake;
        bool ISpecification<Country, string>.IsGrouped => _other.IsGrouped;
        IEnumerable<WhereExpressionInfo<Country>> ISpecification<Country>.WhereExpressions => _other.WhereExpressions;
        IEnumerable<OrderExpressionInfo<Country>> ISpecification<Country>.OrderExpressions => _other.OrderExpressions;
        IEnumerable<IncludeExpressionInfo<Country>> ISpecification<Country>.IncludeExpressions => _other.IncludeExpressions;
        IEnumerable<SearchExpressionInfo<Country>> ISpecification<Country>.SearchCriterias => _other.SearchCriterias;
        IEnumerable<string> ISpecification<Country, string>.Evaluate(IEnumerable<Country> entities) => _other.Evaluate(entities);
        IEnumerable<Country> ISpecification<Country>.Evaluate(IEnumerable<Country> entities) => ((ISpecification<Country>)_other).Evaluate(entities);
        bool ISpecification<Country>.IsSatisfiedBy(Country entity) => _other.IsSatisfiedBy(entity);
        PagedResult<string> ISpecification<Country, string>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter) => _other.EvaluatePaged(entities, filter);
        PagedResult<string> ISpecification<Country, string>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings) => _other.EvaluatePaged(entities, filter, settings);
        PagedResult<Country> ISpecification<Country>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter) => ((ISpecification<Country>)_other).EvaluatePaged(entities, filter);
        PagedResult<Country> ISpecification<Country>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings) => ((ISpecification<Country>)_other).EvaluatePaged(entities, filter, settings);
    }
}
