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

    private sealed class DeferredCountryRepository(TestDbContext context) : RepositoryBase<Country>(context)
    {
        protected override bool AutoSaveChanges => false;
    }

    private async Task<(DeferredCountryRepository EfDeferred, Repository<Country> EfAuto, InMemoryRepository<Country> MemDeferred, InMemoryRepository<Country> MemAuto)>
        FreshStagingPairAsync()
    {
        await DbContext.Countries.IgnoreQueryFilters().ExecuteDeleteAsync();
        await SeedRangeAsync([
            new Country { Name = "oslo", No = 1 },
            new Country { Name = "bergen", No = 2 },
            new Country { Name = "tirana", No = 3 },
        ]);
        DbContext.ChangeTracker.Clear();
        var memRows1 = await DbContext.Countries.AsNoTracking().OrderBy(c => c.Id).ToListAsync();
        var memRows2 = memRows1.Select(c => new Country { Id = c.Id, Name = c.Name, No = c.No }).ToList();
        return (
            new DeferredCountryRepository(DbContext),
            new Repository<Country>(DbContext),
            new InMemoryRepository<Country>(memRows1) { AutoSaveChanges = false },
            new InMemoryRepository<Country>(memRows2));
    }

    [Fact]
    public async Task StagedWriteSequences_MatchEfCoreRepositoryBase()
    {
        // Add + Update = 1
        var (ef, _, mem, _) = await FreshStagingPairAsync();
        var efNew = new Country { Name = "bodo", No = 10 };
        var memNew = new Country { Id = 1000, Name = "bodo", No = 10 };
        await ef.AddAsync(efNew);
        efNew.Name = "bodo2";
        await ef.UpdateAsync(efNew);
        await mem.AddAsync(memNew);
        memNew.Name = "bodo2";
        await mem.UpdateAsync(memNew);
        (await mem.SaveChangesAsync()).Should().Be(await ef.SaveChangesAsync()).And.Be(1);
        (await mem.ListAsync()).Select(c => c.Name).OrderBy(n => n)
            .Should().Equal((await DbContext.Countries.AsNoTracking().Select(c => c.Name).ToListAsync()).OrderBy(n => n));

        // Add + Delete = 0
        (ef, _, mem, _) = await FreshStagingPairAsync();
        efNew = new Country { Name = "alta", No = 11 };
        memNew = new Country { Id = 1001, Name = "alta", No = 11 };
        await ef.AddAsync(efNew);
        await ef.DeleteAsync(efNew);
        await mem.AddAsync(memNew);
        await mem.DeleteAsync(memNew);
        (await mem.SaveChangesAsync()).Should().Be(await ef.SaveChangesAsync()).And.Be(0);

        // Add + Update + Delete = 0
        (ef, _, mem, _) = await FreshStagingPairAsync();
        efNew = new Country { Name = "moss", No = 12 };
        memNew = new Country { Id = 1002, Name = "moss", No = 12 };
        await ef.AddAsync(efNew);
        efNew.Name = "moss2";
        await ef.UpdateAsync(efNew);
        await ef.DeleteAsync(efNew);
        await mem.AddAsync(memNew);
        memNew.Name = "moss2";
        await mem.UpdateAsync(memNew);
        await mem.DeleteAsync(memNew);
        (await mem.SaveChangesAsync()).Should().Be(await ef.SaveChangesAsync()).And.Be(0);

        // Add + Add (same instance) = 1
        (ef, _, mem, _) = await FreshStagingPairAsync();
        efNew = new Country { Name = "narvik", No = 13 };
        memNew = new Country { Id = 1003, Name = "narvik", No = 13 };
        await ef.AddAsync(efNew);
        await ef.AddAsync(efNew);
        await mem.AddAsync(memNew);
        await mem.AddAsync(memNew);
        (await mem.SaveChangesAsync()).Should().Be(await ef.SaveChangesAsync()).And.Be(1);

        // Delete + Delete = 1
        (ef, _, mem, _) = await FreshStagingPairAsync();
        var efFirst = (await ef.FirstOrDefaultAsync(Entities(q => q.Where(c => c.Name == "oslo"))))!;
        var memFirst = (await mem.FirstOrDefaultAsync(Entities(q => q.Where(c => c.Name == "oslo"))))!;
        await ef.DeleteAsync(efFirst);
        await ef.DeleteAsync(efFirst);
        await mem.DeleteAsync(memFirst);
        await mem.DeleteAsync(memFirst);
        (await mem.SaveChangesAsync()).Should().Be(await ef.SaveChangesAsync()).And.Be(1);

        // DeleteRangeAsync([e, e]) with AutoSaveChanges = true -> 1
        var (_, efAuto, _, memAuto) = await FreshStagingPairAsync();
        efFirst = (await efAuto.FirstOrDefaultAsync(Entities(q => q.Where(c => c.Name == "oslo"))))!;
        memFirst = (await memAuto.FirstOrDefaultAsync(Entities(q => q.Where(c => c.Name == "oslo"))))!;
        (await memAuto.DeleteRangeAsync([memFirst, memFirst]))
            .Should().Be(await efAuto.DeleteRangeAsync([efFirst, efFirst])).And.Be(1);

        // Delete + overlapping DeleteRangeAsync(spec) = 2
        (ef, _, mem, _) = await FreshStagingPairAsync();
        efFirst = (await ef.FirstOrDefaultAsync(Entities(q => q.Where(c => c.Name == "oslo"))))!;
        memFirst = (await mem.FirstOrDefaultAsync(Entities(q => q.Where(c => c.Name == "oslo"))))!;
        var overlapSpec = Entities(q => q.Where(c => c.No <= 2));
        await ef.DeleteAsync(efFirst);
        await ef.DeleteRangeAsync(overlapSpec);
        await mem.DeleteAsync(memFirst);
        await mem.DeleteRangeAsync(overlapSpec);
        (await mem.SaveChangesAsync()).Should().Be(await ef.SaveChangesAsync()).And.Be(2);

        // Update + Update = 1
        (ef, _, mem, _) = await FreshStagingPairAsync();
        efFirst = (await ef.FirstOrDefaultAsync(Entities(q => q.Where(c => c.Name == "oslo"))))!;
        memFirst = (await mem.FirstOrDefaultAsync(Entities(q => q.Where(c => c.Name == "oslo"))))!;
        efFirst.Name = "oslo-1";
        await ef.UpdateAsync(efFirst);
        efFirst.Name = "oslo-2";
        await ef.UpdateAsync(efFirst);
        memFirst.Name = "oslo-1";
        await mem.UpdateAsync(memFirst);
        memFirst.Name = "oslo-2";
        await mem.UpdateAsync(memFirst);
        (await mem.SaveChangesAsync()).Should().Be(await ef.SaveChangesAsync()).And.Be(1);

        // Update + Delete = 1 (deleted)
        (ef, _, mem, _) = await FreshStagingPairAsync();
        efFirst = (await ef.FirstOrDefaultAsync(Entities(q => q.Where(c => c.Name == "oslo"))))!;
        memFirst = (await mem.FirstOrDefaultAsync(Entities(q => q.Where(c => c.Name == "oslo"))))!;
        efFirst.Name = "oslo-u";
        await ef.UpdateAsync(efFirst);
        await ef.DeleteAsync(efFirst);
        memFirst.Name = "oslo-u";
        await mem.UpdateAsync(memFirst);
        await mem.DeleteAsync(memFirst);
        (await mem.SaveChangesAsync()).Should().Be(await ef.SaveChangesAsync()).And.Be(1);
        (await mem.CountAsync()).Should().Be(await ef.CountAsync()).And.Be(2);

        // Delete + Update = 1 (stays deleted)
        (ef, _, mem, _) = await FreshStagingPairAsync();
        efFirst = (await ef.FirstOrDefaultAsync(Entities(q => q.Where(c => c.Name == "oslo"))))!;
        memFirst = (await mem.FirstOrDefaultAsync(Entities(q => q.Where(c => c.Name == "oslo"))))!;
        await ef.DeleteAsync(efFirst);
        efFirst.Name = "oslo-after-del";
        await ef.UpdateAsync(efFirst);
        await mem.DeleteAsync(memFirst);
        memFirst.Name = "oslo-after-del";
        await mem.UpdateAsync(memFirst);
        (await mem.SaveChangesAsync()).Should().Be(await ef.SaveChangesAsync()).And.Be(1);
        (await mem.CountAsync()).Should().Be(await ef.CountAsync()).And.Be(2);
    }

    [Fact]
    public async Task AsAsyncEnumerableCancellation_And_TaskContract_MatchEfCoreRepositoryBase()
    {
        var (ef, memory) = await CountriesAsync();
        var entitySpec = Entities(q => q.OrderBy(c => c.Name));
        var projSpec = Projection(q => q.Select(c => c.Name!).OrderBy(n => n));
        var canceled = new System.Threading.CancellationToken(true);

        // Pre-canceled AsAsyncEnumerable throws OperationCanceledException in both
        await FluentActions.Awaiting(async () =>
        {
            await foreach (var _ in ef.AsAsyncEnumerable(entitySpec).WithCancellation(canceled)) { }
        }).Should().ThrowAsync<OperationCanceledException>();
        await FluentActions.Awaiting(async () =>
        {
            await foreach (var _ in memory.AsAsyncEnumerable(entitySpec).WithCancellation(canceled)) { }
        }).Should().ThrowAsync<OperationCanceledException>();

        await FluentActions.Awaiting(async () =>
        {
            await foreach (var _ in ef.AsAsyncEnumerable(projSpec).WithCancellation(canceled)) { }
        }).Should().ThrowAsync<OperationCanceledException>();
        await FluentActions.Awaiting(async () =>
        {
            await foreach (var _ in memory.AsAsyncEnumerable(projSpec).WithCancellation(canceled)) { }
        }).Should().ThrowAsync<OperationCanceledException>();

        // Mid-stream cancellation throws after 1 item in both
        using var efCts = new System.Threading.CancellationTokenSource();
        var efSeen = 0;
        await FluentActions.Awaiting(async () =>
        {
            await foreach (var _ in ef.AsAsyncEnumerable(entitySpec).WithCancellation(efCts.Token))
            {
                efSeen++;
                efCts.Cancel();
            }
        }).Should().ThrowAsync<OperationCanceledException>();

        using var memCts = new System.Threading.CancellationTokenSource();
        var memSeen = 0;
        await FluentActions.Awaiting(async () =>
        {
            await foreach (var _ in memory.AsAsyncEnumerable(entitySpec).WithCancellation(memCts.Token))
            {
                memSeen++;
                memCts.Cancel();
            }
        }).Should().ThrowAsync<OperationCanceledException>();
        memSeen.Should().Be(efSeen).And.Be(1);

        // Both return canceled/faulted Tasks without synchronous throws
        var efCanceledTask = ef.ListAsync(canceled);
        var memCanceledTask = memory.ListAsync(canceled);
        memCanceledTask.IsCanceled.Should().Be(efCanceledTask.IsCanceled).And.BeTrue();
        await FluentActions.Awaiting(() => efCanceledTask).Should().ThrowAsync<OperationCanceledException>();
        await FluentActions.Awaiting(() => memCanceledTask).Should().ThrowAsync<OperationCanceledException>();

        var efFaultTask = ef.ListAsync((ISpecification<Country>)null!);
        var memFaultTask = memory.ListAsync((ISpecification<Country>)null!);
        memFaultTask.IsFaulted.Should().Be(efFaultTask.IsFaulted).And.BeTrue();
        await FluentActions.Awaiting(() => efFaultTask).Should().ThrowAsync<ArgumentNullException>();
        await FluentActions.Awaiting(() => memFaultTask).Should().ThrowAsync<ArgumentNullException>();
    }
}
