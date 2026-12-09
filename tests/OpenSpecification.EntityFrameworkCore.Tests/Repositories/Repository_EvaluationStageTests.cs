using System.Data.Common;
using System.Threading;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification.Paging;

namespace Tests.Repositories;

[Collection("SharedCollection")]
public class Repository_EvaluationStageTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly TestFactory _factory = factory;

    [Fact]
    public async Task RepositoryBase_ApplySpecificationOverride_ObservesExactStagesAcrossOperations()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Alpha-1", No = 1 },
            new() { Name = "Alpha-2", No = 2 },
            new() { Name = "Beta-1", No = 3 },
        ]);

        var repo = new StageTrackingRepository(DbContext);
        var spec = new Specification<Country>();
        spec.Query.OrderBy(c => c.No);

        var list = await repo.ListAsync(spec);
        var count = await repo.CountAsync(spec);
        var any = await repo.AnyAsync(spec);
        var page = await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 1 });
        var projectionInputCount = await repo.InvokeApply(spec, SpecificationEvaluationStage.ProjectionInput).CountAsync();

        list.Select(c => c.Name).Should().Equal("Alpha-1", "Alpha-2");
        count.Should().Be(2);
        any.Should().BeTrue();
        page.Pagination.TotalItems.Should().Be(2);
        page.Items.Select(c => c.Name).Should().Equal("Alpha-1");
        projectionInputCount.Should().Be(2);

        repo.ObservedStages.Should().Equal(
            SpecificationEvaluationStage.Full,
            SpecificationEvaluationStage.CriteriaOnly,
            SpecificationEvaluationStage.CriteriaOnly,
            SpecificationEvaluationStage.CriteriaOnly,
            SpecificationEvaluationStage.Full,
            SpecificationEvaluationStage.ProjectionInput);
    }

    [Fact]
    public async Task ContextFactoryRepository_ApplySpecificationOverride_ObservesExactStagesAcrossOperations()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Alpha-1", No = 1 },
            new() { Name = "Alpha-2", No = 2 },
            new() { Name = "Beta-1", No = 3 },
        ]);

        var contextFactory = new SimpleContextFactory(_factory.DbContextOptions);
        var repo = new StageTrackingFactoryRepository(contextFactory);
        var spec = new Specification<Country>();
        spec.Query.OrderBy(c => c.No);

        var list = await repo.ListAsync(spec);
        var count = await repo.CountAsync(spec);
        var any = await repo.AnyAsync(spec);
        var page = await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 1 });
        var projectionInputCount = await repo.InvokeApplyCountAsync(spec, SpecificationEvaluationStage.ProjectionInput);

        list.Select(c => c.Name).Should().Equal("Alpha-1", "Alpha-2");
        count.Should().Be(2);
        any.Should().BeTrue();
        page.Pagination.TotalItems.Should().Be(2);
        page.Items.Select(c => c.Name).Should().Equal("Alpha-1");
        projectionInputCount.Should().Be(2);

        repo.ObservedStages.Should().Equal(
            SpecificationEvaluationStage.Full,
            SpecificationEvaluationStage.CriteriaOnly,
            SpecificationEvaluationStage.CriteriaOnly,
            SpecificationEvaluationStage.CriteriaOnly,
            SpecificationEvaluationStage.Full,
            SpecificationEvaluationStage.ProjectionInput);
    }

    [Fact]
    public async Task ApplySpecification_ThrowsArgumentOutOfRangeExceptionWithZeroSql_GivenInvalidStage()
    {
        var capture = new SqlCaptureInterceptor();
        var options = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions)
            .AddInterceptors(capture)
            .Options;

        await using var db = new TestDbContext(options);
        var repo = new StageTrackingRepository(db);
        var factoryRepo = new StageTrackingFactoryRepository(new SimpleContextFactory(options));
        var spec = new Specification<Country>();
        const SpecificationEvaluationStage badStage = (SpecificationEvaluationStage)99;

        var repoAct = () => _ = repo.InvokeApply(spec, badStage);
        repoAct.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("stage");

        var factoryAct = async () => _ = await factoryRepo.InvokeApplyCountAsync(spec, badStage);
        await factoryAct.Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("stage");

        // Even when a custom ISpecificationEvaluator runs SQL before delegating, ApplySpecification validates stage eagerly.
        var countingRepo = new CountingEvaluatorRepository(db);
        var countingFactoryRepo = new CountingEvaluatorFactoryRepository(new SimpleContextFactory(options));

        var countingRepoAct = () => _ = countingRepo.InvokeApply(spec, badStage);
        countingRepoAct.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("stage");

        var countingFactoryAct = () => _ = countingFactoryRepo.InvokeApply(spec, db, badStage);
        countingFactoryAct.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("stage");

        capture.Commands.Should().BeEmpty();
    }

    [Fact]
    public void ApplySpecification_ProjectedOverload_ThrowsArgumentNullExceptionBeforeInvokingEvaluator_GivenNullSpecification()
    {
        var evaluator = new SpySpecificationEvaluator();
        var repo = new SpyEvaluatorRepository(DbContext, evaluator);
        var factoryRepo = new SpyEvaluatorFactoryRepository(new SimpleContextFactory(_factory.DbContextOptions), evaluator);

        var repoAct = () => _ = repo.InvokeApplyProjected<string>(null!);
        repoAct.Should().Throw<ArgumentNullException>().WithParameterName("specification");

        var factoryAct = () => _ = factoryRepo.InvokeApplyProjected<string>(null!, DbContext);
        factoryAct.Should().Throw<ArgumentNullException>().WithParameterName("specification");

        evaluator.ProjectionCalls.Should().Be(0);
    }

    private sealed class SpySpecificationEvaluator : ISpecificationEvaluator
    {
        public int ProjectionCalls { get; private set; }

        public IQueryable<TResult> GetQuery<T, TResult>(IQueryable<T> inputQuery, ISpecification<T, TResult> specification) where T : class
        {
            ProjectionCalls++;
            throw new InvalidOperationException("Evaluator must not be called for null specification.");
        }

        public IQueryable<T> GetQuery<T>(IQueryable<T> inputQuery, ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full) where T : class
            => inputQuery;
    }

    private sealed class SpyEvaluatorRepository(TestDbContext context, ISpecificationEvaluator evaluator)
        : RepositoryBase<Country>(context, evaluator)
    {
        public IQueryable<TResult> InvokeApplyProjected<TResult>(ISpecification<Country, TResult> spec)
            => ApplySpecification(spec);
    }

    private sealed class SpyEvaluatorFactoryRepository(IDbContextFactory<TestDbContext> factory, ISpecificationEvaluator evaluator)
        : ContextFactoryRepositoryBase<Country, TestDbContext>(factory, evaluator)
    {
        public IQueryable<TResult> InvokeApplyProjected<TResult>(ISpecification<Country, TResult> spec, TestDbContext dbContext)
            => ApplySpecification(spec, dbContext);
    }

    private sealed class CountingEvaluator : SpecificationEvaluator
    {
        public override IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
        {
            _ = query.Count();
            return base.GetQuery(query, specification, stage);
        }
    }

    private sealed class CountingEvaluatorRepository(TestDbContext context)
        : RepositoryBase<Country>(context, new CountingEvaluator())
    {
        public IQueryable<Country> InvokeApply(ISpecification<Country> spec, SpecificationEvaluationStage stage)
            => ApplySpecification(spec, stage);
    }

    private sealed class CountingEvaluatorFactoryRepository(IDbContextFactory<TestDbContext> factory)
        : ContextFactoryRepositoryBase<Country, TestDbContext>(factory, new CountingEvaluator())
    {
        public IQueryable<Country> InvokeApply(ISpecification<Country> spec, TestDbContext dbContext, SpecificationEvaluationStage stage)
            => ApplySpecification(spec, dbContext, stage);
    }

    private sealed class SimpleContextFactory(DbContextOptions<TestDbContext> options) : IDbContextFactory<TestDbContext>
    {
        public TestDbContext CreateDbContext() => new(options);
    }

    private sealed class StageTrackingRepository(TestDbContext context) : RepositoryBase<Country>(context)
    {
        public List<SpecificationEvaluationStage> ObservedStages { get; } = [];

        public IQueryable<Country> InvokeApply(ISpecification<Country> spec, SpecificationEvaluationStage stage)
            => ApplySpecification(spec, stage);

        protected override IQueryable<Country> ApplySpecification(ISpecification<Country> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
        {
            ObservedStages.Add(stage);
            return SpecificationEvaluator.GetQuery(
                DbContext.Set<Country>().Where(c => c.Name != null && c.Name.StartsWith("Alpha")),
                specification,
                stage);
        }
    }

    private sealed class StageTrackingFactoryRepository(IDbContextFactory<TestDbContext> factory)
        : ContextFactoryRepositoryBase<Country, TestDbContext>(factory)
    {
        private readonly IDbContextFactory<TestDbContext> _factory = factory;
        public List<SpecificationEvaluationStage> ObservedStages { get; } = [];

        public async Task<int> InvokeApplyCountAsync(ISpecification<Country> spec, SpecificationEvaluationStage stage)
        {
            await using var db = _factory.CreateDbContext();
            return await ApplySpecification(spec, db, stage).CountAsync();
        }

        protected override IQueryable<Country> ApplySpecification(ISpecification<Country> specification, TestDbContext dbContext, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
        {
            ObservedStages.Add(stage);
            return base.ApplySpecification(specification, dbContext, stage)
                .Where(c => c.Name != null && c.Name.StartsWith("Alpha"));
        }
    }

    private sealed class SqlCaptureInterceptor : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Commands.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
        {
            Commands.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }
}
