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
    public void InMemoryRepository_IsARepositoryAndAUnitOfWork()
    {
        var repository = new InMemoryRepository<City>();

        repository.Should().BeAssignableTo<IRepositoryBase<City>>().And.BeAssignableTo<IUnitOfWork>();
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
}
