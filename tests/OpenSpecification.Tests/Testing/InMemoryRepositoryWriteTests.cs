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
    public async Task ExecuteDeleteAsync_RemovesOneEntryPerMatch_WhenAnInstanceIsStoredTwice()
    {
        var tag = new Tag { Code = "a1" };
        var repository = new InMemoryRepository<Tag>([tag, tag]);
        var first = new Specification<Tag>();
        first.Query.Take(1);

        (await repository.ExecuteDeleteAsync(first)).Should().Be(1);

        (await repository.CountAsync()).Should().Be(1);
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

        // Duplicate seeded instances ([tag, tag]) delete both matching slots cleanly when spec matches both, then dedupe extra deletes.
        var tag = new Tag { Code = "a1" };
        var dupRepo = new InMemoryRepository<Tag>([tag, tag]) { AutoSaveChanges = false };
        await dupRepo.DeleteAsync(tag);
        await dupRepo.DeleteRangeAsync(new Specification<Tag>());
        (await dupRepo.SaveChangesAsync()).Should().Be(2);
        (await dupRepo.CountAsync()).Should().Be(0);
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
    public async Task StagedDelete_DoesNotFallBackToDifferentEntityWithDefaultKey_AndDeduplicatesRepeatedLimitedDeletes()
    {
        // Path 1: [a, b] both Id == 0; stage Delete(a), ExecuteDelete(a), then SaveChangesAsync must fault and keep b.
        var a1 = new City { Name = "a", Country = "Norway" };
        var b1 = new City { Name = "b", Country = "Norway" };
        var bulkOverlapRepo = new InMemoryRepository<City>([a1, b1]) { AutoSaveChanges = false };
        await bulkOverlapRepo.DeleteAsync(a1);
        (await bulkOverlapRepo.ExecuteDeleteAsync(Named("a"))).Should().Be(1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => bulkOverlapRepo.SaveChangesAsync());
        (await bulkOverlapRepo.ListAsync()).Should().ContainSingle().Which.Should().BeSameAs(b1);

        // Path 2: [b] with Id == 0; stage Add(a), Delete(a), Delete(a), then SaveChangesAsync must fault and keep b.
        var a2 = new City { Name = "a", Country = "Norway" };
        var b2 = new City { Name = "b", Country = "Norway" };
        var canceledAddRepo = new InMemoryRepository<City>([b2]) { AutoSaveChanges = false };
        await canceledAddRepo.AddAsync(a2);
        await canceledAddRepo.DeleteAsync(a2);
        await canceledAddRepo.DeleteAsync(a2);
        await Assert.ThrowsAsync<InvalidOperationException>(() => canceledAddRepo.SaveChangesAsync());
        (await canceledAddRepo.ListAsync()).Should().ContainSingle().Which.Should().BeSameAs(b2);

        // Path 3: [oslo] updated by detached key copy then deleted by original stored reference still resolves via OriginalEntity.
        var oslo = NewCity(1, "Oslo");
        var replaceThenDelete = new InMemoryRepository<City>([oslo]) { AutoSaveChanges = false };
        await replaceThenDelete.UpdateAsync(NewCity(1, "Oslo-v2"));
        await replaceThenDelete.DeleteAsync(oslo);
        (await replaceThenDelete.SaveChangesAsync()).Should().Be(1);
        (await replaceThenDelete.CountAsync()).Should().Be(0);

        // Path 4: [tag, tag] with repeated staged DeleteRangeAsync(Take(1)) targets the same first occurrence once.
        var tag = new Tag { Code = "a1" };
        var dupRepo = new InMemoryRepository<Tag>([tag, tag]) { AutoSaveChanges = false };
        var firstOnly = Specification.For<Tag>(q => q.Take(1));
        await dupRepo.DeleteRangeAsync(firstOnly);
        await dupRepo.DeleteRangeAsync(firstOnly);
        (await dupRepo.SaveChangesAsync()).Should().Be(1);
        (await dupRepo.ListAsync()).Should().ContainSingle().Which.Should().BeSameAs(tag);
    }

    [Fact]
    public async Task RowEntryIdentity_HandlesDisjointDuplicatePages_BulkOverlap_ReAddedDelete_ReplacedOriginal_AndReusedStub()
    {
        var a = new Tag { Code = "a" };
        var b = new Tag { Code = "b" };
        var first = Specification.For<Tag>(q => q.Take(1));
        var third = Specification.For<Tag>(q => q.Skip(2).Take(1));

        // GPT R2 #2: disjoint staged pages on [a, b, a] delete both distinct occurrences (save=2, rows=[b]).
        var disjointRepo = new InMemoryRepository<Tag>([a, b, a]) { AutoSaveChanges = false };
        await disjointRepo.DeleteRangeAsync(first);
        await disjointRepo.DeleteRangeAsync(third);
        (await disjointRepo.SaveChangesAsync()).Should().Be(2);
        (await disjointRepo.ListAsync()).Should().ContainSingle().Which.Should().BeSameAs(b);

        // Ordered duplicate pages on [a, b, a]: OrderBy(Code) orders [a(E0), a(E2), b(E1)], so Skip(1).Take(1) targets E2 and leaves E0 & E1.
        var orderedDupRepo = new InMemoryRepository<Tag>([a, b, a]) { AutoSaveChanges = false };
        var orderedFirst = Specification.For<Tag>(q => q.OrderBy(t => t.Code).Take(1));
        var orderedSecond = Specification.For<Tag>(q => q.OrderBy(t => t.Code).Skip(1).Take(1));
        await orderedDupRepo.DeleteRangeAsync(orderedFirst);
        await orderedDupRepo.DeleteRangeAsync(orderedSecond);
        (await orderedDupRepo.SaveChangesAsync()).Should().Be(2);
        (await orderedDupRepo.ListAsync()).Should().ContainSingle().Which.Should().BeSameAs(b);

        // GPT R2 #1: staged DeleteRangeAsync(Take(1)) + ExecuteDeleteAsync(Take(1)) on [a, b, a] faults and preserves [b, a].
        var bulkSameOccRepo = new InMemoryRepository<Tag>([a, b, a]) { AutoSaveChanges = false };
        await bulkSameOccRepo.DeleteRangeAsync(first);
        (await bulkSameOccRepo.ExecuteDeleteAsync(first)).Should().Be(1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => bulkSameOccRepo.SaveChangesAsync());
        (await bulkSameOccRepo.ListAsync()).Select(t => t.Code).Should().Equal("b", "a");

        // GPT R2 #3: staged Delete(a) + Add(a) + Delete(a) on [a] cancels the re-add (save=1, rows=[]).
        var readdRepo = new InMemoryRepository<Tag>([a]) { AutoSaveChanges = false };
        await readdRepo.DeleteAsync(a);
        await readdRepo.AddAsync(a);
        await readdRepo.DeleteAsync(a);
        (await readdRepo.SaveChangesAsync()).Should().Be(1);
        (await readdRepo.CountAsync()).Should().Be(0);

        // Claude R2 #1: live Entity match takes precedence over BoundEntry when old was replaced by key and also exists live.
        var old1 = NewCity(1, "old");
        var new1 = NewCity(1, "new");
        var replaceAddDelete = new InMemoryRepository<City>([old1]) { AutoSaveChanges = false };
        await replaceAddDelete.UpdateAsync(new1);
        await replaceAddDelete.AddAsync(old1);
        await replaceAddDelete.DeleteAsync(old1);
        (await replaceAddDelete.SaveChangesAsync()).Should().Be(1);
        (await replaceAddDelete.ListAsync()).Should().ContainSingle().Which.Should().BeSameAs(new1);

        var replaceAddUpdate = new InMemoryRepository<City>([old1]) { AutoSaveChanges = false };
        await replaceAddUpdate.UpdateAsync(new1);
        await replaceAddUpdate.AddAsync(old1);
        await replaceAddUpdate.UpdateAsync(old1);
        (await replaceAddUpdate.SaveChangesAsync()).Should().Be(2);
        (await replaceAddUpdate.ListAsync()).Select(c => c.Name).Should().Equal("new", "old");

        var replaceDupDelete = new InMemoryRepository<City>([old1, old1]) { AutoSaveChanges = false };
        await replaceDupDelete.UpdateAsync(new1);
        await replaceDupDelete.DeleteAsync(old1);
        (await replaceDupDelete.SaveChangesAsync()).Should().Be(2);
        (await replaceDupDelete.ListAsync()).Should().ContainSingle().Which.Should().BeSameAs(new1);

        // Claude R2 #2: detached stub cancelling an Added entity by key stays reusable for subsequent key matches in the same commit.
        var stub = NewCity(1, "stub");
        var reusedStubDel = new InMemoryRepository<City>() { AutoSaveChanges = false };
        await reusedStubDel.AddAsync(NewCity(1, "a1"));
        await reusedStubDel.DeleteAsync(stub);
        await reusedStubDel.AddAsync(NewCity(1, "a2"));
        await reusedStubDel.DeleteAsync(stub);
        (await reusedStubDel.SaveChangesAsync()).Should().Be(0);
        (await reusedStubDel.CountAsync()).Should().Be(0);

        var reusedStubUpd = new InMemoryRepository<City>() { AutoSaveChanges = false };
        await reusedStubUpd.AddAsync(NewCity(1, "a1"));
        await reusedStubUpd.DeleteAsync(stub);
        await reusedStubUpd.AddAsync(NewCity(1, "a2"));
        await reusedStubUpd.UpdateAsync(stub);
        (await reusedStubUpd.SaveChangesAsync()).Should().Be(1);
        (await reusedStubUpd.ListAsync()).Should().ContainSingle().Which.Should().BeSameAs(stub);

        // Large AddRangeAsync batch stays linear without quadratic blowup.
        var largeRepo = new InMemoryRepository<City>();
        var largeBatch = Enumerable.Range(1, 10_000).Select(i => NewCity(i, $"c{i}")).ToArray();
        await largeRepo.AddRangeAsync(largeBatch);
        (await largeRepo.CountAsync()).Should().Be(10_000);
    }

    [Fact]
    public async Task SpecDelete_PreservesVirtualDispatch_MidEvalCancellation_DetachedEvaluatorKeyMatch_ReplacedCancelledAdd_AndReadOnlyCollectionSource()
    {
        // R3-1: DeleteRangeAsync(ISpecification<T>) dispatches through virtual DeleteRangeAsync(IEnumerable<T>).
        foreach (var autoSave in new[] { true, false })
        {
            var guarded = new GuardedDeleteRangeRepository([NewCity(1, "keep"), NewCity(2, "Oslo"), NewCity(3, "Bergen")])
            {
                AutoSaveChanges = autoSave,
            };
            var returned = await guarded.DeleteRangeAsync(new Specification<City>());
            guarded.RangeCalls.Should().Be(1);
            if (autoSave)
            {
                returned.Should().Be(2);
            }
            else
            {
                returned.Should().Be(0);
                (await guarded.SaveChangesAsync()).Should().Be(2);
            }

            (await guarded.ListAsync()).Select(c => c.Name).Should().Equal("keep");
        }

        // R3-2: Cancellation triggered during predicate evaluation cancels DeleteRangeAsync(spec) and ExecuteDeleteAsync(spec) without mutating.
        foreach (var autoSave in new[] { true, false })
        {
            using var cts = new CancellationTokenSource();
            var cancelSpec = Specification.For<City>(q => q.Where(c => CancelAndMatch(cts, c)));
            var repo = new InMemoryRepository<City>([NewCity(1, "Oslo"), NewCity(2, "Bergen")]) { AutoSaveChanges = autoSave };
            var task = repo.DeleteRangeAsync(cancelSpec, cts.Token);
            task.Status.Should().Be(TaskStatus.Canceled);
            await Assert.ThrowsAsync<OperationCanceledException>(() => task);
            (await repo.SaveChangesAsync()).Should().Be(0);
            (await repo.ListAsync()).Select(c => c.Name).Should().Equal("Oslo", "Bergen");
        }

        {
            using var cts = new CancellationTokenSource();
            var cancelSpec = Specification.For<City>(q => q.Where(c => CancelAndMatch(cts, c)));
            var repo = new InMemoryRepository<City>([NewCity(1, "Oslo"), NewCity(2, "Bergen")]);
            var task = repo.ExecuteDeleteAsync(cancelSpec, cts.Token);
            task.Status.Should().Be(TaskStatus.Canceled);
            await Assert.ThrowsAsync<OperationCanceledException>(() => task);
            (await repo.ListAsync()).Select(c => c.Name).Should().Equal("Oslo", "Bergen");
        }

        // R3-3: Custom evaluator returning a detached entity copy with matching key still deletes by key.
        var byKeyRepo = new InMemoryRepository<City>([NewCity(1, "Oslo"), NewCity(2, "Bergen")], evaluator: new DetachedCopyEvaluator());
        (await byKeyRepo.DeleteRangeAsync(Specification.For<City>(q => q.Take(1)))).Should().Be(1);
        (await byKeyRepo.ListAsync()).Select(c => c.Name).Should().Equal("Bergen");

        // R3-4: Deleting the original of a key-replaced then cancelled Added entity (Id == 0) faults atomically instead of matching another pending Add.
        var kept = NewCity(1, "kept");
        var original = new City { Id = 0, Name = "a", Country = "Norway" };
        var replacement = new City { Id = 0, Name = "replacement", Country = "Norway" };
        var other = new City { Id = 0, Name = "b", Country = "Norway" };
        var cancelAddRepo = new InMemoryRepository<City>([kept]) { AutoSaveChanges = false };
        await cancelAddRepo.AddAsync(NewCity(2, "unrelated"));
        await cancelAddRepo.AddAsync(original);
        await cancelAddRepo.UpdateAsync(replacement);
        await cancelAddRepo.DeleteAsync(replacement);
        await cancelAddRepo.AddAsync(other);
        await cancelAddRepo.DeleteAsync(original);
        await Assert.ThrowsAsync<InvalidOperationException>(() => cancelAddRepo.SaveChangesAsync());
        (await cancelAddRepo.ListAsync()).Should().ContainSingle().Which.Should().BeSameAs(kept);

        // Reuse: query source implements ICollection<T> / IList<T> via ReadOnlyCollection<T> (matching v12.0.0).
        var collectionRepo = new InMemoryRepository<City>([NewCity(1, "Oslo"), NewCity(2, "Bergen")]);
        var sawCollection = false;
        var inspectSourceSpec = Specification.For<City>(q => q.PostProcessingAction(items =>
        {
            sawCollection = items is ICollection<City> { IsReadOnly: true } && items is IList<City>;
            return items;
        }));
        (await collectionRepo.ListAsync(inspectSourceSpec)).Should().HaveCount(2);
        sawCollection.Should().BeTrue();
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
