using System.Data.Common;
using System.Threading;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification.Paging;

namespace Tests.Repositories;

// Specification.For builds plain Specification<T> / Specification<T, TResult> instances, so each query here runs once with
// a named subclass and once inline, and the two results must agree.
[Collection("SharedCollection")]
public class Repository_InlineSpecificationTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly TestFactory _factory = factory;

    public record NoCount(int No, int Count);

    private sealed class CountriesFromB : Specification<Country>
    {
        public CountriesFromB()
        {
            Query.Where(x => x.Name!.StartsWith("b"))
                .OrderByDescending(x => x.No)
                .ThenBy(x => x.Name)
                .Skip(1)
                .Take(2);
        }
    }

    private static Specification<Country> InlineCountriesFromB() => Specification.For<Country>(q => q
        .Where(x => x.Name!.StartsWith("b"))
        .OrderByDescending(x => x.No)
        .ThenBy(x => x.Name)
        .Skip(1)
        .Take(2));

    private sealed class NamesFromB : Specification<Country, string?>
    {
        public NamesFromB()
        {
            Query.Where(x => x.Name!.StartsWith("b"))
                .Select(x => x.Name)
                .OrderByDescending(x => x);
        }
    }

    private static Specification<Country, string?> InlineNamesFromB() => Specification.For<Country, string?>(q => q
        .Where(x => x.Name!.StartsWith("b"))
        .Select(x => x.Name)
        .OrderByDescending(x => x));

    private sealed class CountsByNo : Specification<Country, NoCount>
    {
        public CountsByNo()
        {
            Query.GroupBy(x => x.No)
                .Select(g => new NoCount(g.Key, g.Count()));
        }
    }

    private static Specification<Country, NoCount> InlineCountsByNo() => Specification.For<Country, NoCount>(q => q
        .GroupBy(x => x.No)
        .Select(g => new NoCount(g.Key, g.Count())));

    private sealed class OnlyName : Specification<Country>
    {
        public OnlyName(string name) => Query.Where(x => x.Name == name);
    }

    private sealed class ContextFactoryRepository(IDbContextFactory<TestDbContext> dbContextFactory)
        : ContextFactoryRepositoryBaseOfT<Country, TestDbContext>(dbContextFactory);

    private sealed class SqlCounter : DbCommandInterceptor
    {
        public int Commands { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands++;
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private Task SeedCountriesAsync() => SeedRangeAsync<Country>(
    [
        new() { Name = "a", No = 1 },
        new() { Name = "b1", No = 2 },
        new() { Name = "b2", No = 2 },
        new() { Name = "b3", No = 3 },
        new() { Name = "b4", No = 4 },
        new() { Name = "c", No = 4 },
    ]);

    [Fact]
    public async Task RepositoryBase_ReturnsTheNamedSpecificationsResults_GivenInlineSpecifications()
    {
        await SeedCountriesAsync();
        var repo = new Repository<Country>(DbContext);
        var page = new PagingFilter { Page = 2, PageSize = 2 };

        var namedList = await repo.ListAsync(new CountriesFromB());
        namedList.Should().NotBeEmpty();
        (await repo.ListAsync(InlineCountriesFromB())).Should().Equal(namedList);

        (await repo.FirstOrDefaultAsync(InlineCountriesFromB())).Should().Be(await repo.FirstOrDefaultAsync(new CountriesFromB()));
        (await repo.SingleOrDefaultAsync(Specification.For<Country>(q => q.Where(x => x.Name == "a"))))
            .Should().Be(await repo.SingleOrDefaultAsync(new OnlyName("a"))).And.NotBeNull();
        (await repo.CountAsync(InlineCountriesFromB())).Should().Be(await repo.CountAsync(new CountriesFromB())).And.Be(4);
        (await repo.AnyAsync(InlineCountriesFromB())).Should().Be(await repo.AnyAsync(new CountriesFromB())).And.BeTrue();

        var namedNames = await repo.ListAsync(new NamesFromB());
        namedNames.Should().Equal("b4", "b3", "b2", "b1");
        (await repo.ListAsync(InlineNamesFromB())).Should().Equal(namedNames);

        var namedPage = await repo.PagedListAsync(new NamesFromB(), page);
        var inlinePage = await repo.PagedListAsync(InlineNamesFromB(), page);
        inlinePage.Items.Should().Equal(namedPage.Items).And.Equal("b2", "b1");
        inlinePage.Pagination.Should().BeEquivalentTo(namedPage.Pagination);

        var namedGroups = await repo.ListAsync(new CountsByNo());
        namedGroups.Should().NotBeEmpty();
        (await repo.ListAsync(InlineCountsByNo())).Should().BeEquivalentTo(namedGroups);

        var streamed = new List<Country>();
        await foreach (var country in repo.AsAsyncEnumerable(InlineCountriesFromB()))
        {
            streamed.Add(country);
        }
        streamed.Should().Equal(namedList);
    }

    [Fact]
    public async Task ContextFactoryRepository_ReturnsTheNamedSpecificationsResults_GivenInlineSpecifications()
    {
        await SeedCountriesAsync();
        var repo = new ContextFactoryRepository(new RecordingContextFactory(_factory.DbContextOptions));

        var namedList = await repo.ListAsync(new CountriesFromB());
        namedList.Should().NotBeEmpty();
        (await repo.ListAsync(InlineCountriesFromB())).Should().Equal(namedList);
        (await repo.FirstOrDefaultAsync(InlineCountriesFromB())).Should().Be(namedList[0]);
        (await repo.ListAsync(InlineNamesFromB())).Should().Equal("b4", "b3", "b2", "b1");
    }

    [Fact]
    public async Task DbSetExtensions_ReturnTheNamedSpecificationsResults_GivenInlineSpecifications()
    {
        await SeedCountriesAsync();

        var namedList = await DbContext.Countries.ToListAsync(new CountriesFromB());
        namedList.Should().NotBeEmpty();
        (await DbContext.Countries.ToListAsync(InlineCountriesFromB())).Should().Equal(namedList);
        (await DbContext.Countries.WithSpecification(InlineCountriesFromB()).ToListAsync()).Should().Equal(namedList);
        (await DbContext.Countries.WithSpecification(InlineNamesFromB()).ToListAsync()).Should().Equal("b4", "b3", "b2", "b1");
    }

    [Fact]
    public async Task CountAsync_ThrowsNotSupportedExceptionNamingTheSpecificationWithNoSql_GivenInlinePostProcessingAction()
    {
        await SeedCountriesAsync();
        var counter = new SqlCounter();
        var options = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions).AddInterceptors(counter).Options;
        await using var context = new TestDbContext(options);
        var repo = new Repository<Country>(context);
        var spec = Specification.For<Country>(q => q.PostProcessingAction(x => x.Reverse()));

        var sut = () => repo.CountAsync(spec);

        await sut.Should().ThrowAsync<NotSupportedException>().WithMessage("Specification 'Specification<Country>'*");
        counter.Commands.Should().Be(0);
    }

    [Fact]
    public async Task ListAsync_ThrowsSelectorNotFoundException_GivenInlineProjectionWithoutSelect()
    {
        await SeedCountriesAsync();
        var repo = new Repository<Country>(DbContext);

        var sut = () => repo.ListAsync(Specification.For<Country, string?>(q => q.Where(x => x.No > 1)));

        await sut.Should().ThrowAsync<SelectorNotFoundException>();
    }
}
