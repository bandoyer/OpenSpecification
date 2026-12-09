using System.Threading;

namespace Tests.Repositories;

[Collection("SharedCollection")]
public class ContextFactoryRepository_BulkOperationsTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly TestFactory _factory = factory;
    private readonly RecordingContextFactory _contextFactory = new(factory.DbContextOptions);

    private async Task<List<Country>> ReadAllCountriesFreshAsync()
    {
        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        return await fresh.Countries.IgnoreQueryFilters().OrderBy(x => x.No).ThenBy(x => x.Name).ToListAsync();
    }

    [Fact]
    public async Task ExecuteDeleteAsync_DeletesMatchingRowsHonoringPagingIgnoreQueryFiltersAndDisposesContext()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Batch-1", No = 1, IsDeleted = false },
            new() { Name = "Batch-2", No = 2, IsDeleted = false },
            new() { Name = "Batch-3", No = 3, IsDeleted = false },
            new() { Name = "SoftDeleted", No = 4, IsDeleted = true },
        ]);

        var repo = new FactoryRepository(_contextFactory);
        var spec = new Specification<Country>();
        spec.Query
            .Where(x => x.Name!.StartsWith("Batch-"))
            .OrderBy(x => x.No)
            .Skip(1)
            .Take(1);

        var affected = await repo.ExecuteDeleteAsync(spec);

        affected.Should().Be(1);
        _contextFactory.Made.Should().ContainSingle().Which.IsDisposed.Should().BeTrue();
        (await ReadAllCountriesFreshAsync()).Select(x => x.Name).Should().Equal("Batch-1", "Batch-3", "SoftDeleted");

        var purgeSpec = new Specification<Country>();
        purgeSpec.Query.IgnoreQueryFilters().Where(x => x.IsDeleted);
        var purged = await repo.ExecuteDeleteAsync(purgeSpec);

        purged.Should().Be(1);
        _contextFactory.Made.Should().HaveCount(2);
        _contextFactory.Made.Should().AllSatisfy(c => c.IsDisposed.Should().BeTrue());
        (await ReadAllCountriesFreshAsync()).Select(x => x.Name).Should().Equal("Batch-1", "Batch-3");
    }

    [Fact]
    public async Task ExecuteUpdateAsync_UpdatesMatchingRowsAndDisposesContext()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "A", No = 1 },
            new() { Name = "B", No = 2 },
            new() { Name = "C", No = 3 },
        ]);

        var repo = new FactoryRepository(_contextFactory);
        var spec = new Specification<Country>();
        spec.Query
            .OrderBy(x => x.No)
            .Skip(1)
            .Take(2);

        var affected = await repo.ExecuteUpdateAsync(spec, s =>
        {
            s.SetProperty(x => x.No, x => x.No + 50);
            s.SetProperty(x => x.Name, x => x.Name + "-Done");
        });

        affected.Should().Be(2);
        _contextFactory.Made.Should().ContainSingle().Which.IsDisposed.Should().BeTrue();
        (await ReadAllCountriesFreshAsync()).Select(x => (x.Name, x.No)).Should().Equal(
            ("A", 1),
            ("B-Done", 52),
            ("C-Done", 53));
    }

    [Fact]
    public async Task ExecuteDeleteAndUpdate_RespectApplySpecificationOverrideAndCustomEvaluator()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Mutable", No = 1 },
            new() { Name = "Protected", No = 2 },
        ]);

        var evaluator = new RecordingEvaluator();
        var repo = new ProtectedFactoryRepository(_contextFactory, evaluator);
        var allSpec = new Specification<Country>();

        var updated = await repo.ExecuteUpdateAsync(allSpec, s => s.SetProperty(x => x.No, 10));
        var deleted = await repo.ExecuteDeleteAsync(allSpec);

        updated.Should().Be(1);
        deleted.Should().Be(1);
        evaluator.Calls.Should().Be(2);
        _contextFactory.Made.Should().HaveCount(2);
        _contextFactory.Made.Should().AllSatisfy(c => c.IsDisposed.Should().BeTrue());
        (await ReadAllCountriesFreshAsync()).Select(x => (x.Name, x.No)).Should().Equal(("Protected", 2));
    }

    [Fact]
    public async Task ExecuteDeleteAndUpdate_ThrowBeforeCreatingContext_GivenNullArguments()
    {
        await SeedAsync(new Country { Name = "Keep", No = 1 });
        var repo = new FactoryRepository(_contextFactory);
        var spec = new Specification<Country>();

        var delNull = () => repo.ExecuteDeleteAsync(null!);
        var updSpecNull = () => repo.ExecuteUpdateAsync(null!, s => s.SetProperty(x => x.No, 2));
        var updSettersNull = () => repo.ExecuteUpdateAsync(spec, null!);

        await delNull.Should().ThrowAsync<ArgumentNullException>().WithParameterName("specification");
        await updSpecNull.Should().ThrowAsync<ArgumentNullException>().WithParameterName("specification");
        await updSettersNull.Should().ThrowAsync<ArgumentNullException>().WithParameterName("setPropertyCalls");
        _contextFactory.Made.Should().BeEmpty();
        (await ReadAllCountriesFreshAsync()).Select(x => (x.Name, x.No)).Should().Equal(("Keep", 1));
    }

    [Fact]
    public async Task ExecuteDeleteAndUpdate_ObserveCancellationTokenAndDisposeContext()
    {
        await SeedAsync(new Country { Name = "Keep", No = 1 });
        var repo = new FactoryRepository(_contextFactory);
        var spec = new Specification<Country>();
        using var preCanceled = new CancellationTokenSource();
        preCanceled.Cancel();

        var del = () => repo.ExecuteDeleteAsync(spec, preCanceled.Token);
        var upd = () => repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.No, 2), preCanceled.Token);

        await del.Should().ThrowAsync<OperationCanceledException>();
        await upd.Should().ThrowAsync<OperationCanceledException>();
        _contextFactory.Made.Should().BeEmpty();

        // Mid-operation cancellation after context creation still disposes every created context.
        using var midCanceled = new CancellationTokenSource();
        var cancelingRepo = new CancelingApplyFactoryRepository(_contextFactory, midCanceled);
        await FluentActions.Awaiting(() => cancelingRepo.ExecuteDeleteAsync(spec, midCanceled.Token))
            .Should().ThrowAsync<OperationCanceledException>();

        using var midCanceled2 = new CancellationTokenSource();
        var cancelingRepo2 = new CancelingApplyFactoryRepository(_contextFactory, midCanceled2);
        await FluentActions.Awaiting(() => cancelingRepo2.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.No, 2), midCanceled2.Token))
            .Should().ThrowAsync<OperationCanceledException>();

        _contextFactory.Made.Should().HaveCount(2);
        _contextFactory.Made.Should().AllSatisfy(c => c.IsDisposed.Should().BeTrue());
        (await ReadAllCountriesFreshAsync()).Select(x => (x.Name, x.No)).Should().Equal(("Keep", 1));
    }

    [Fact]
    public async Task ExecuteDeleteAndUpdate_ThrowNotSupportedBeforeCreatingContext_GivenProjectionSpecification()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Keep-A", No = 1 },
            new() { Name = "Keep-B", No = 2 },
        ]);

        var repo = new FactoryRepository(_contextFactory);
        var groupedSpec = new Specification<Country, Country>();
        groupedSpec.Query.GroupBy(c => c.Id).Having(g => g.Count() > 1).Select(g => g.First());

        var del = () => repo.ExecuteDeleteAsync(groupedSpec);
        var upd = () => repo.ExecuteUpdateAsync(groupedSpec, s => s.SetProperty(x => x.No, 99));

        await del.Should().ThrowAsync<NotSupportedException>();
        await upd.Should().ThrowAsync<NotSupportedException>();
        _contextFactory.Made.Should().BeEmpty();
        (await ReadAllCountriesFreshAsync()).Select(x => (x.Name, x.No)).Should().Equal(("Keep-A", 1), ("Keep-B", 2));
    }

    private sealed class FactoryRepository(IDbContextFactory<TestDbContext> dbContextFactory)
        : ContextFactoryRepositoryBase<Country, TestDbContext>(dbContextFactory);

    private sealed class CancelingApplyFactoryRepository(
        IDbContextFactory<TestDbContext> dbContextFactory,
        CancellationTokenSource cts)
        : ContextFactoryRepositoryBase<Country, TestDbContext>(dbContextFactory)
    {
        protected override IQueryable<Country> ApplySpecification(
            ISpecification<Country> specification,
            TestDbContext dbContext,
            SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
        {
            cts.Cancel();
            return base.ApplySpecification(specification, dbContext, stage);
        }
    }

    private sealed class ProtectedFactoryRepository(
        IDbContextFactory<TestDbContext> dbContextFactory,
        ISpecificationEvaluator evaluator)
        : ContextFactoryRepositoryBase<Country, TestDbContext>(dbContextFactory, evaluator)
    {
        protected override IQueryable<Country> ApplySpecification(
            ISpecification<Country> specification,
            TestDbContext dbContext,
            SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
            => base.ApplySpecification(specification, dbContext, stage).Where(x => x.Name != "Protected");
    }

    private sealed class RecordingEvaluator : SpecificationEvaluator
    {
        public int Calls { get; private set; }

        public override IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
        {
            Calls++;
            return base.GetQuery(query, specification, stage);
        }
    }
}
