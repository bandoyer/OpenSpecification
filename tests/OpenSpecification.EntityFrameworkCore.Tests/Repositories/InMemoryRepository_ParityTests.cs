using OpenSpecification.Paging;
using OpenSpecification.Testing;

namespace Tests.Repositories;

// #134: the same specifications give the same results through EF Core's RepositoryBase<T> on SQL Server and through
// InMemoryRepository<T> seeded with the rows the database holds. Names are lower case and No values distinct, so
// SQL Server's case-insensitive collation and in-memory ordinal comparison order them alike.
[Collection("SharedCollection")]
public class InMemoryRepository_ParityTests(TestFactory factory) : IntegrationTest(factory)
{
    private static readonly string[] Names = ["oslo", "bergen", "tirana", "durres", "trondheim", "vlore", "alta", "bodo"];

    private async Task<(Repository<Country> Ef, InMemoryRepository<Country> Memory)> CountriesAsync()
    {
        await SeedRangeAsync(Names.Select((name, i) => new Country { Name = name, No = (i * 7) % 11 }).ToArray());
        var rows = await DbContext.Countries.AsNoTracking().ToListAsync();
        return (new Repository<Country>(DbContext), new InMemoryRepository<Country>(rows));
    }

    private static Specification<Country> Entities(Action<ISpecificationBuilder<Country>> build)
    {
        var spec = new Specification<Country>();
        build(spec.Query);
        return spec;
    }

    private static Specification<Country, string> Projection(Action<ISpecificationBuilder<Country, string>> build)
    {
        var spec = new Specification<Country, string>();
        build(spec.Query);
        return spec;
    }

    private static string Show(IEnumerable<Country> countries) => string.Join(",", countries.Select(c => $"{c.Id}:{c.Name}"));

    [Fact]
    public async Task EntityQueries_Match()
    {
        var (ef, memory) = await CountriesAsync();
        var specs = new[]
        {
            Entities(q => q.Where(c => c.No > 2).OrderByDescending(c => c.No).Skip(1).Take(3)),
            Entities(q => q.Search(c => c.Name, "%r%").OrderBy(c => c.Name)),
            Entities(q => q.OrderBy(c => c.Name)),
        };

        foreach (var spec in specs)
        {
            var expected = Show(await ef.ListAsync(spec));
            expected.Should().NotBeEmpty();
            Show(await memory.ListAsync(spec)).Should().Be(expected);
            (await memory.CountAsync(spec)).Should().Be(await ef.CountAsync(spec));
            (await memory.AnyAsync(spec)).Should().Be(await ef.AnyAsync(spec));
            (await memory.FirstOrDefaultAsync(spec))!.Id.Should().Be((await ef.FirstOrDefaultAsync(spec))!.Id);
        }

        var one = Entities(q => q.Where(c => c.Name == "tirana"));
        (await memory.SingleOrDefaultAsync(one))!.Id.Should().Be((await ef.SingleOrDefaultAsync(one))!.Id);
        await FluentActions.Awaiting(() => memory.SingleOrDefaultAsync(Entities(q => q.Where(c => c.No > 2))))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task ProjectionQueries_Match()
    {
        var (ef, memory) = await CountriesAsync();
        var specs = new[]
        {
            Projection(q => q.Where(c => c.No < 9).Select(c => c.Name!).OrderBy(n => n)),
            Projection(q => q.Select(c => c.Name!.Substring(0, 1)).Distinct().OrderByDescending(n => n)),
            Projection(q => q.Select(c => c.Name!).OrderBy(n => n.Length).ThenByDescending(n => n)),
            Projection(q => q.GroupBy(c => c.Name!.Length).Having(g => g.Count() > 1).Select(g => g.Key + ":" + g.Count()).OrderBy(s => s)),
            Projection(q => q.GroupBy(c => c.No % 2).Select(g => g.Key == 0 ? "even" : "odd").Distinct().OrderBy(s => s)),
            Projection(q => q.Where(c => c.No > 2).Skip(1).Take(2).Select(c => c.Name!)),
        };

        foreach (var spec in specs)
        {
            var expected = await ef.ListAsync(spec);
            expected.Should().NotBeEmpty();
            (await memory.ListAsync(spec)).Should().Equal(expected);
            (await memory.CountAsync(spec)).Should().Be(await ef.CountAsync(spec));
            (await memory.AnyAsync(spec)).Should().Be(await ef.AnyAsync(spec));
        }

        var postProcessed = Projection(q => q.Select(c => c.Name!).OrderBy(n => n).PostProcessingAction(names => names.Reverse()));
        (await memory.ListAsync(postProcessed)).Should().Equal(await ef.ListAsync(postProcessed)).And.HaveCount(Names.Length);
    }

    [Fact]
    public async Task PagedQueries_Match()
    {
        var (ef, memory) = await CountriesAsync();
        var entities = Entities(q => q.OrderBy(c => c.No));
        var names = Projection(q => q.Select(c => c.Name!).OrderBy(n => n));

        foreach (var filter in new[] { new PagingFilter { Page = 1, PageSize = 3 }, new PagingFilter { Page = 99, PageSize = 3 } })
        {
            var efPage = await ef.PagedListAsync(entities, filter);
            efPage.Items.Should().NotBeEmpty();
            var memoryPage = await memory.PagedListAsync(entities, filter);
            Show(memoryPage.Items).Should().Be(Show(efPage.Items));
            memoryPage.Pagination.Should().BeEquivalentTo(efPage.Pagination);

            var efNames = await ef.PagedListAsync(names, filter);
            var memoryNames = await memory.PagedListAsync(names, filter);
            memoryNames.Items.Should().Equal(efNames.Items);
            memoryNames.Pagination.Should().BeEquivalentTo(efNames.Pagination);
        }
    }

    [Fact]
    public async Task AsAsyncEnumerable_Matches()
    {
        var (ef, memory) = await CountriesAsync();
        var entities = Entities(q => q.Where(c => c.No > 4).OrderBy(c => c.Name));
        var names = Projection(q => q.Where(c => c.No > 4).Select(c => c.Name!).OrderByDescending(n => n));

        Show(await memory.AsAsyncEnumerable(entities).ToListAsync()).Should().Be(Show(await ef.AsAsyncEnumerable(entities).ToListAsync())).And.NotBeEmpty();
        (await memory.AsAsyncEnumerable(names).ToListAsync()).Should().Equal(await ef.AsAsyncEnumerable(names).ToListAsync()).And.NotBeEmpty();
    }

    [Fact]
    public async Task SelectMany_Matches()
    {
        await SeedAsync(new Company
        {
            Name = "acme",
            Country = new Country { Name = "norway" },
            Stores =
            [
                new Store { Name = "oslo", Products = [new Product { Name = "anvil" }, new Product { Name = "rope" }] },
                new Store { Name = "bergen", Products = [new Product { Name = "rope" }] },
                new Store { Name = "alta" },
            ],
        });
        var stores = await DbContext.Stores.AsNoTracking().Include(s => s.Products).ToListAsync();
        var ef = new Repository<Store>(DbContext);
        var memory = new InMemoryRepository<Store>(stores);
        var products = new Specification<Store, string>();
        products.Query.SelectMany(s => s.Products.Select(p => p.Name!)).OrderBy(n => n);
        var distinctProducts = new Specification<Store, string>();
        distinctProducts.Query.SelectMany(s => s.Products.Select(p => p.Name!)).Distinct().OrderBy(n => n);

        (await ef.ListAsync(products)).Should().Equal("anvil", "rope", "rope");
        (await memory.ListAsync(products)).Should().Equal(await ef.ListAsync(products));
        (await memory.CountAsync(products)).Should().Be(await ef.CountAsync(products));
        (await memory.ListAsync(distinctProducts)).Should().Equal(await ef.ListAsync(distinctProducts));
        (await memory.CountAsync(distinctProducts)).Should().Be(await ef.CountAsync(distinctProducts));
    }
}
