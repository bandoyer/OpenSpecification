using System.Threading;

namespace Tests.Extensions;

[Collection("SharedCollection")]
public class Extensions_BulkOperations(TestFactory factory) : IntegrationTest(factory)
{
    private readonly TestFactory _factory = factory;

    private async Task<List<Country>> ReadAllCountriesFreshAsync()
    {
        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        return await fresh.Countries.IgnoreQueryFilters().OrderBy(x => x.No).ThenBy(x => x.Name).ToListAsync();
    }

    [Fact]
    public async Task ExecuteDeleteAsync_DeletesMatchingRowsWithFullSpecificationAndRejectsPostProcessing()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Item-1", No = 1, IsDeleted = false },
            new() { Name = "Item-2", No = 2, IsDeleted = false },
            new() { Name = "Item-3", No = 3, IsDeleted = false },
            new() { Name = "SoftDeleted", No = 4, IsDeleted = true },
        ]);

        var postSpec = new Specification<Country>();
        postSpec.Query
            .Where(x => x.Name!.StartsWith("Item-"))
            .PostProcessingAction(items => items);
        Func<Task> postAct = () => DbContext.Countries.ExecuteDeleteAsync(postSpec);
        await postAct.Should().ThrowAsync<NotSupportedException>();

        var spec = new Specification<Country>();
        spec.Query
            .Where(x => x.Name!.StartsWith("Item-"))
            .OrderBy(x => x.No)
            .Skip(1)
            .Take(1);

        var affected = await DbContext.Countries.ExecuteDeleteAsync(spec);

        affected.Should().Be(1);
        DbContext.ChangeTracker.Entries().Should().BeEmpty();
        (await ReadAllCountriesFreshAsync()).Select(x => x.Name).Should().Equal("Item-1", "Item-3", "SoftDeleted");

        var purgeSpec = new Specification<Country>();
        purgeSpec.Query.IgnoreQueryFilters().Where(x => x.IsDeleted);
        var purged = await DbContext.Countries.ExecuteDeleteAsync(purgeSpec);

        purged.Should().Be(1);
        (await ReadAllCountriesFreshAsync()).Select(x => x.Name).Should().Equal("Item-1", "Item-3");
    }

    [Fact]
    public async Task ExecuteUpdateAsync_UpdatesMatchingRowsWithFullSpecificationAndRejectsPostProcessing()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Item-1", No = 1, IsDeleted = false },
            new() { Name = "Item-2", No = 2, IsDeleted = false },
            new() { Name = "Item-3", No = 3, IsDeleted = false },
            new() { Name = "SoftDeleted", No = 4, IsDeleted = true },
        ]);

        var postSpec = new Specification<Country>();
        postSpec.Query
            .Where(x => x.Name!.StartsWith("Item-"))
            .PostProcessingAction(items => items);
        Func<Task> postAct = () => DbContext.Countries.ExecuteUpdateAsync(postSpec, s => s.SetProperty(x => x.No, 99));
        await postAct.Should().ThrowAsync<NotSupportedException>();

        var spec = new Specification<Country>();
        spec.Query
            .Where(x => x.Name!.StartsWith("Item-"))
            .OrderBy(x => x.No)
            .Skip(1)
            .Take(2);

        var affected = await DbContext.Countries.ExecuteUpdateAsync(spec, s =>
        {
            s.SetProperty(x => x.No, x => x.No + 10);
            s.SetProperty(x => x.Name, x => x.Name + "-Upd");
        });

        affected.Should().Be(2);
        DbContext.ChangeTracker.Entries().Should().BeEmpty();

        var restoreSpec = new Specification<Country>();
        restoreSpec.Query.IgnoreQueryFilters().Where(x => x.IsDeleted);
        var restored = await DbContext.Countries.ExecuteUpdateAsync(restoreSpec, s => s.SetProperty(x => x.IsDeleted, false));
        restored.Should().Be(1);

        (await ReadAllCountriesFreshAsync()).Select(x => (x.Name, x.No, x.IsDeleted)).Should().Equal(
            ("Item-1", 1, false),
            ("SoftDeleted", 4, false),
            ("Item-2-Upd", 12, false),
            ("Item-3-Upd", 13, false));
    }

    [Fact]
    public async Task ExecuteDeleteAsync_PreservesEfCoreBuiltInOverloads_GivenNoArgsOrCancellationToken()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "A", No = 1 },
            new() { Name = "B", No = 2 },
        ]);

        var deletedNoArg = await DbContext.Countries.ExecuteDeleteAsync();
        deletedNoArg.Should().Be(2);
        (await ReadAllCountriesFreshAsync()).Should().BeEmpty();

        await SeedRangeAsync<Country>([
            new() { Name = "C", No = 3 },
            new() { Name = "D", No = 4 },
        ]);

        var deletedWithCt = await DbContext.Countries.ExecuteDeleteAsync(CancellationToken.None);
        deletedWithCt.Should().Be(2);
        (await ReadAllCountriesFreshAsync()).Should().BeEmpty();
    }

    // A default or null argument binds to the specification overload ahead of EF Core's CancellationToken overload,
    // matching FirstOrDefaultAsync/CountAsync/AnyAsync in DbSetExtensions. The ! changes no binding.
    [Fact]
    public async Task ExecuteDeleteAsync_ThrowsArgumentNullException_GivenDefault()
    {
        await SeedAsync(new Country { Name = "Keep", No = 1 });

        Func<Task> act = () => DbContext.Countries.ExecuteDeleteAsync(default!);

        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("specification");
        (await ReadAllCountriesFreshAsync()).Select(x => x.Name).Should().Equal("Keep");
    }

    [Fact]
    public async Task ExecuteDeleteAndUpdate_ThrowArgumentNullException_GivenNullArguments()
    {
        await SeedAsync(new Country { Name = "Keep", No = 1 });
        var spec = new Specification<Country>();
        DbSet<Country> nullSet = null!;

        Func<Task> delNullSource = () => nullSet.ExecuteDeleteAsync(spec);
        Func<Task> delNullSpec = () => DbContext.Countries.ExecuteDeleteAsync(null!);
        Func<Task> updNullSource = () => nullSet.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.No, 2));
        Func<Task> updNullSpec = () => DbContext.Countries.ExecuteUpdateAsync(null!, s => s.SetProperty(x => x.No, 2));
        Func<Task> updNullSetters = () => DbContext.Countries.ExecuteUpdateAsync(spec, null!);

        await delNullSource.Should().ThrowAsync<ArgumentNullException>().WithParameterName("source");
        await delNullSpec.Should().ThrowAsync<ArgumentNullException>().WithParameterName("specification");
        await updNullSource.Should().ThrowAsync<ArgumentNullException>().WithParameterName("source");
        await updNullSpec.Should().ThrowAsync<ArgumentNullException>().WithParameterName("specification");
        await updNullSetters.Should().ThrowAsync<ArgumentNullException>().WithParameterName("setPropertyCalls");
        (await ReadAllCountriesFreshAsync()).Select(x => (x.Name, x.No)).Should().Equal(("Keep", 1));
    }

    [Fact]
    public async Task ExecuteDeleteAndUpdate_ObserveCancellationToken()
    {
        await SeedAsync(new Country { Name = "Keep", No = 1 });
        var spec = new Specification<Country>();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Func<Task> del = () => DbContext.Countries.ExecuteDeleteAsync(spec, cts.Token);
        Func<Task> upd = () => DbContext.Countries.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.No, 2), cts.Token);

        await del.Should().ThrowAsync<OperationCanceledException>();
        await upd.Should().ThrowAsync<OperationCanceledException>();
        (await ReadAllCountriesFreshAsync()).Select(x => (x.Name, x.No)).Should().Equal(("Keep", 1));
    }

    [Fact]
    public async Task ExecuteDeleteAndUpdate_ThrowNotSupportedException_GivenProjectionSpecification()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Keep-A", No = 1 },
            new() { Name = "Keep-B", No = 2 },
        ]);

        var groupedSpec = new Specification<Country, Country>();
        groupedSpec.Query.GroupBy(c => c.Id).Having(g => g.Count() > 1).Select(g => g.First());

        Func<Task> del = () => DbContext.Countries.ExecuteDeleteAsync(groupedSpec);
        Func<Task> upd = () => DbContext.Countries.ExecuteUpdateAsync(groupedSpec, s => s.SetProperty(x => x.No, 99));

        await del.Should().ThrowAsync<NotSupportedException>();
        await upd.Should().ThrowAsync<NotSupportedException>();
        (await ReadAllCountriesFreshAsync()).Select(x => (x.Name, x.No)).Should().Equal(("Keep-A", 1), ("Keep-B", 2));
    }
}
