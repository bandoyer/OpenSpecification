using OpenSpecification.Paging;
using System.Data.Common;
using System.Linq.Expressions;
using System.Threading;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Tests.Repositories;

[Collection("SharedCollection")]
public class Repository_BulkOperationsTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly TestFactory _factory = factory;

    private async Task<List<Country>> ReadAllCountriesFreshAsync()
    {
        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        return await fresh.Countries.IgnoreQueryFilters().OrderBy(x => x.No).ThenBy(x => x.Name).ToListAsync();
    }

    [Fact]
    public async Task ExecuteDeleteAsync_DeletesMatchingRowsWithoutTrackingOrSaveChanges()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "DeleteMe", No = 1 },
            new() { Name = "DeleteMe", No = 2 },
            new() { Name = "KeepMe", No = 3 },
        ]);

        var repo = new TrackingRepository<Country>(DbContext);
        var spec = new Specification<Country>();
        spec.Query.Where(x => x.Name == "DeleteMe");

        var affected = await repo.ExecuteDeleteAsync(spec);

        affected.Should().Be(2);
        DbContext.ChangeTracker.Entries().Should().BeEmpty();
        repo.SaveChangesCalls.Should().Be(0);
        (await ReadAllCountriesFreshAsync()).Select(x => x.Name).Should().Equal("KeepMe");
    }

    [Fact]
    public async Task ExecuteDeleteAsync_ReturnsZero_WhenNoRowsMatch()
    {
        await SeedAsync(new Country { Name = "KeepMe", No = 1 });
        var repo = new Repository<Country>(DbContext);
        var spec = new Specification<Country>();
        spec.Query.Where(x => x.Name == "Missing");

        var affected = await repo.ExecuteDeleteAsync(spec);

        affected.Should().Be(0);
        (await ReadAllCountriesFreshAsync()).Select(x => x.Name).Should().Equal("KeepMe");
    }

    [Fact]
    public async Task ExecuteDeleteAsync_AppliesSearchOrderBySkipTakeDistinctAndToleratesInclude()
    {
        var c1 = new Country { Name = "Match-1", No = 1 };
        var c2 = new Country { Name = "Match-2", No = 2 };
        var c3 = new Country { Name = "Match-3", No = 3 };
        var c4 = new Country { Name = "Other-4", No = 4 };
        await SeedRangeAsync<Country>([c1, c2, c3, c4]);
        await SeedAsync(new Company { Name = "Co", CountryId = c2.Id });

        var repo = new Repository<Country>(DbContext);
        var spec = new Specification<Country>();
        spec.Query
            .Search(x => x.Name!, "Match-%")
            .Distinct()
            .OrderBy(x => x.No)
            .Skip(1)
            .Take(1);

        var affected = await repo.ExecuteDeleteAsync(spec);

        affected.Should().Be(1);
        (await ReadAllCountriesFreshAsync()).Select(x => x.Name).Should().Equal("Match-1", "Match-3", "Other-4");

        var companyRepo = new Repository<Company>(DbContext);
        await SeedAsync(new Company { Name = "WithInclude", CountryId = c1.Id });
        var includeSpec = new Specification<Company>();
        includeSpec.Query.Where(x => x.Name == "WithInclude").Include(x => x.Country);

        var deletedCompanies = await companyRepo.ExecuteDeleteAsync(includeSpec);
        deletedCompanies.Should().Be(1);
    }

    [Fact]
    public async Task ExecuteDeleteAsync_HonorsIgnoreQueryFilters()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Active", No = 1, IsDeleted = false },
            new() { Name = "SoftDeleted", No = 2, IsDeleted = true },
        ]);

        var repo = new Repository<Country>(DbContext);
        var spec = new Specification<Country>();
        spec.Query.IgnoreQueryFilters().Where(x => x.IsDeleted);

        var affected = await repo.ExecuteDeleteAsync(spec);

        affected.Should().Be(1);
        (await ReadAllCountriesFreshAsync()).Select(x => x.Name).Should().Equal("Active");
    }

    [Fact]
    public async Task ExecuteDeleteAsync_EmitsTagWithInSqlAndRejectsPostProcessingAction()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Tagged", No = 1 },
            new() { Name = "Other", No = 2 },
        ]);

        var interceptor = new SqlCaptureInterceptor();
        var options = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions)
            .AddInterceptors(interceptor)
            .Options;
        await using var taggedContext = new TestDbContext(options);
        var repo = new Repository<Country>(taggedContext);

        var postSpec = new Specification<Country>();
        postSpec.Query
            .Where(x => x.Name == "Tagged")
            .PostProcessingAction(items => []);
        await repo.Invoking(r => r.ExecuteDeleteAsync(postSpec)).Should().ThrowAsync<NotSupportedException>();
        interceptor.Commands.Should().BeEmpty();

        var spec = new Specification<Country>();
        spec.Query
            .Where(x => x.Name == "Tagged")
            .TagWith("bulk-delete-sql-tag");

        var affected = await repo.ExecuteDeleteAsync(spec);

        affected.Should().Be(1);
        interceptor.Commands.Should().Contain(sql => sql.Contains("bulk-delete-sql-tag", StringComparison.Ordinal));
        (await ReadAllCountriesFreshAsync()).Select(x => x.Name).Should().Equal("Other");
    }

    [Fact]
    public async Task ExecuteUpdateAsync_UpdatesMatchingRowsWithStatementLambdaWithoutTrackingOrSaveChanges()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Target", No = 10 },
            new() { Name = "Untouched", No = 20 },
        ]);

        var repo = new TrackingRepository<Country>(DbContext);
        var spec = new Specification<Country>();
        spec.Query.Where(x => x.Name == "Target");
        var rename = true;

        var affected = await repo.ExecuteUpdateAsync(spec, s =>
        {
            s.SetProperty(x => x.No, x => x.No + 5);
            if (rename)
            {
                s.SetProperty(x => x.Name, "Updated");
            }
        });

        affected.Should().Be(1);
        DbContext.ChangeTracker.Entries().Should().BeEmpty();
        repo.SaveChangesCalls.Should().Be(0);
        var rows = await ReadAllCountriesFreshAsync();
        rows.Select(x => (x.Name, x.No)).Should().Equal(("Updated", 15), ("Untouched", 20));
    }

    [Fact]
    public async Task ExecuteUpdateAsync_ReturnsZero_WhenNoRowsMatch()
    {
        await SeedAsync(new Country { Name = "Keep", No = 1 });
        var repo = new Repository<Country>(DbContext);
        var spec = new Specification<Country>();
        spec.Query.Where(x => x.Name == "Missing");

        var affected = await repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.No, 99));

        affected.Should().Be(0);
        (await ReadAllCountriesFreshAsync()).Single().No.Should().Be(1);
    }

    [Fact]
    public async Task ExecuteUpdateAsync_AppliesTagWithAndRejectsPostProcessingAction()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Tagged", No = 1 },
            new() { Name = "Other", No = 2 },
        ]);

        var repo = new Repository<Country>(DbContext);
        var postSpec = new Specification<Country>();
        postSpec.Query
            .Where(x => x.Name == "Tagged")
            .PostProcessingAction(items => []);
        await repo.Invoking(r => r.ExecuteUpdateAsync(postSpec, s => s.SetProperty(x => x.No, 42)))
            .Should().ThrowAsync<NotSupportedException>();

        var spec = new Specification<Country>();
        spec.Query
            .Where(x => x.Name == "Tagged")
            .TagWith("bulk-update-sql-tag");

        // Confirm QueryTagEvaluator attached the tag on the specification query itself (EF Core 10.0.x drops tags
        // during UpdateExpression SQL generation in dotnet/efcore#36908, whereas ExecuteDelete emits them in SQL).
        DbContext.Countries.WithSpecification(spec).ToQueryString().Should().Contain("bulk-update-sql-tag");

        var affected = await repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.No, 42));

        affected.Should().Be(1);
        (await ReadAllCountriesFreshAsync()).Select(x => (x.Name, x.No)).Should().Equal(("Other", 2), ("Tagged", 42));
    }

    [Fact]
    public async Task ExecuteUpdateAsync_AppliesSearchOrderBySkipTakeIgnoreQueryFiltersAndToleratesInclude()
    {
        var c1 = new Country { Name = "Batch-1", No = 1, IsDeleted = false };
        var c2 = new Country { Name = "Batch-2", No = 2, IsDeleted = false };
        var c3 = new Country { Name = "Batch-3", No = 3, IsDeleted = false };
        var c4 = new Country { Name = "Deleted-4", No = 4, IsDeleted = true };
        await SeedRangeAsync<Country>([c1, c2, c3, c4]);
        await SeedAsync(new Company { Name = "Co", CountryId = c1.Id });

        var repo = new Repository<Country>(DbContext);

        var batchSpec = new Specification<Country>();
        batchSpec.Query
            .Search(x => x.Name!, "Batch-%")
            .OrderBy(x => x.No)
            .Skip(1)
            .Take(2);

        var batchUpdated = await repo.ExecuteUpdateAsync(batchSpec, s => s.SetProperty(x => x.No, x => x.No + 100));

        batchUpdated.Should().Be(2);

        var softDeletedSpec = new Specification<Country>();
        softDeletedSpec.Query.IgnoreQueryFilters().Where(x => x.IsDeleted);
        var restored = await repo.ExecuteUpdateAsync(softDeletedSpec, s => s.SetProperty(x => x.IsDeleted, false));
        restored.Should().Be(1);

        var companyRepo = new Repository<Company>(DbContext);
        var includeSpec = new Specification<Company>();
        includeSpec.Query.Where(x => x.Name == "Co").Include(x => x.Country);
        var updatedCompany = await companyRepo.ExecuteUpdateAsync(includeSpec, s => s.SetProperty(x => x.Name, "Co-Updated"));
        updatedCompany.Should().Be(1);

        var rows = await ReadAllCountriesFreshAsync();
        rows.Select(x => (x.Name, x.No, x.IsDeleted)).Should().Equal(
            ("Batch-1", 1, false),
            ("Deleted-4", 4, false),
            ("Batch-2", 102, false),
            ("Batch-3", 103, false));
    }

    [Fact]
    public async Task ExecuteDeleteAndUpdate_BypassAutoSaveChangesFalse_HonorApplySpecificationOverride_AndEnlistInTransactions()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Mutable-1", No = 1 },
            new() { Name = "Protected", No = 2 },
        ]);

        var repo = new DeferredExcludingProtectedRepository(DbContext);
        var allSpec = new Specification<Country>();

        var updated = await repo.ExecuteUpdateAsync(allSpec, s => s.SetProperty(x => x.No, x => x.No + 10));
        updated.Should().Be(1);
        repo.SaveChangesCalls.Should().Be(0);
        (await ReadAllCountriesFreshAsync()).Select(x => (x.Name, x.No)).Should().Equal(("Protected", 2), ("Mutable-1", 11));

        await using (var tx = await DbContext.Database.BeginTransactionAsync())
        {
            var txUpdated = await repo.ExecuteUpdateAsync(allSpec, s => s.SetProperty(x => x.No, 999));
            var txDeleted = await repo.ExecuteDeleteAsync(allSpec);
            txUpdated.Should().Be(1);
            txDeleted.Should().Be(1);
            await tx.RollbackAsync();
        }

        (await ReadAllCountriesFreshAsync()).Select(x => (x.Name, x.No)).Should().Equal(("Protected", 2), ("Mutable-1", 11));

        var deleted = await repo.ExecuteDeleteAsync(allSpec);
        deleted.Should().Be(1);
        repo.SaveChangesCalls.Should().Be(0);
        (await ReadAllCountriesFreshAsync()).Select(x => x.Name).Should().Equal("Protected");
    }

    [Fact]
    public async Task ExecuteDeleteAndUpdate_RespectCustomSpecificationEvaluator()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "A", No = 1 },
            new() { Name = "B", No = 2 },
        ]);

        var evaluator = new RecordingEvaluator();
        var repo = new CustomEvaluatorRepository(DbContext, evaluator);
        var spec = new Specification<Country>();
        spec.Query.Where(x => x.Name == "A");

        await repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.No, 10));
        await repo.ExecuteDeleteAsync(spec);

        evaluator.Calls.Should().Be(2);
        (await ReadAllCountriesFreshAsync()).Select(x => x.Name).Should().Equal("B");
    }

    [Fact]
    public async Task ExecuteDeleteAndUpdate_ThrowArgumentNullException_GivenNullArguments()
    {
        await SeedAsync(new Country { Name = "Keep", No = 1 });
        var repo = new Repository<Country>(DbContext);
        var spec = new Specification<Country>();

        var deleteNull = () => repo.ExecuteDeleteAsync(null!);
        var updateSpecNull = () => repo.ExecuteUpdateAsync(null!, s => s.SetProperty(x => x.No, 2));
        var updateSettersNull = () => repo.ExecuteUpdateAsync(spec, null!);

        await deleteNull.Should().ThrowAsync<ArgumentNullException>().WithParameterName("specification");
        await updateSpecNull.Should().ThrowAsync<ArgumentNullException>().WithParameterName("specification");
        await updateSettersNull.Should().ThrowAsync<ArgumentNullException>().WithParameterName("setPropertyCalls");
        (await ReadAllCountriesFreshAsync()).Select(x => (x.Name, x.No)).Should().Equal(("Keep", 1));
    }

    [Fact]
    public async Task ExecuteDeleteAndUpdate_ObserveCancellationToken()
    {
        await SeedAsync(new Country { Name = "Keep", No = 1 });
        var repo = new Repository<Country>(DbContext);
        var spec = new Specification<Country>();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var del = () => repo.ExecuteDeleteAsync(spec, cts.Token);
        var upd = () => repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.No, 2), cts.Token);

        await del.Should().ThrowAsync<OperationCanceledException>();
        await upd.Should().ThrowAsync<OperationCanceledException>();
        (await ReadAllCountriesFreshAsync()).Select(x => (x.Name, x.No)).Should().Equal(("Keep", 1));
    }

    [Fact]
    public async Task ExecuteDeleteAndUpdate_ThrowNotSupportedException_GivenProjectionSpecifications()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Low", No = 1 },
            new() { Name = "High", No = 2 },
        ]);

        var repo = new Repository<Country>(DbContext);

        var groupedSpec = new Specification<Country, Country>();
        groupedSpec.Query.GroupBy(c => c.Id).Having(g => g.Count() > 1).Select(g => g.First());

        var resultOrderedSpec = new Specification<Country, Country>();
        resultOrderedSpec.Query.Select(c => c).OrderByDescending(c => c.No).Take(1);

        var selectSpec = new Specification<Country, string?>();
        selectSpec.Query.Where(c => c.No == 1).Select(c => c.Name);

        var customProjectionSpec = new CustomProjectionCountrySpec();

        foreach (ISpecification<Country> spec in new ISpecification<Country>[] { groupedSpec, resultOrderedSpec, selectSpec, customProjectionSpec })
        {
            var del = () => repo.ExecuteDeleteAsync(spec);
            var upd = () => repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.No, 99));

            await del.Should().ThrowAsync<NotSupportedException>();
            await upd.Should().ThrowAsync<NotSupportedException>();
        }

        (await ReadAllCountriesFreshAsync()).Select(x => (x.Name, x.No)).Should().Equal(("Low", 1), ("High", 2));
    }

    [Fact]
    public async Task ExecuteDeleteAndUpdate_AllowEntitySpecification_WhenObjectAlsoImplementsProjectionForOtherEntity()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Target", No = 1 },
            new() { Name = "Keep", No = 2 },
        ]);

        var repo = new Repository<Country>(DbContext);
        var spec = new CrossEntitySpec();
        spec.Query.Where(x => x.No == 1);

        var updated = await repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Name, "Changed"));
        updated.Should().Be(1);
        (await ReadAllCountriesFreshAsync()).Select(x => x.Name).Should().Equal("Changed", "Keep");

        var deleted = await repo.ExecuteDeleteAsync(spec);
        deleted.Should().Be(1);
        (await ReadAllCountriesFreshAsync()).Select(x => x.Name).Should().Equal("Keep");
    }

    private sealed class CrossEntitySpec : Specification<Country>, ISpecification<Company, string?>
    {
        public Expression<Func<Company, string?>>? Selector => x => x.Name;
        public Expression<Func<Company, IEnumerable<string?>>>? SelectorMany => null;
        Func<IEnumerable<string?>, IEnumerable<string?>>? ISpecification<Company, string?>.PostProcessingAction => null;
        IEnumerable<string?> ISpecification<Company, string?>.Evaluate(IEnumerable<Company> entities) => entities.Select(x => x.Name);
        IEnumerable<WhereExpressionInfo<Company>> ISpecification<Company>.WhereExpressions => [];
        IEnumerable<OrderExpressionInfo<Company>> ISpecification<Company>.OrderExpressions => [];
        IEnumerable<IncludeExpressionInfo<Company>> ISpecification<Company>.IncludeExpressions => [];
        IEnumerable<SearchExpressionInfo<Company>> ISpecification<Company>.SearchCriterias => [];
        Func<IEnumerable<Company>, IEnumerable<Company>>? ISpecification<Company>.PostProcessingAction => null;
        IEnumerable<Company> ISpecification<Company>.Evaluate(IEnumerable<Company> entities) => entities;
        bool ISpecification<Company>.IsSatisfiedBy(Company entity) => true;
        PagedResult<Company> ISpecification<Company>.EvaluatePaged(IEnumerable<Company> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<Company> ISpecification<Company>.EvaluatePaged(IEnumerable<Company> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
        public IEnumerable<OrderExpressionInfo<string?>> ResultOrderExpressions => [];
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        PagedResult<string?> ISpecification<Company, string?>.EvaluatePaged(IEnumerable<Company> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<string?> ISpecification<Company, string?>.EvaluatePaged(IEnumerable<Company> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class CustomProjectionCountrySpec : Specification<Country>, ISpecification<Country, string?>
    {
        public Expression<Func<Country, string?>>? Selector => x => x.Name;
        public Expression<Func<Country, IEnumerable<string?>>>? SelectorMany => null;
        public new Func<IEnumerable<string?>, IEnumerable<string?>>? PostProcessingAction => null;
        public new IEnumerable<string?> Evaluate(IEnumerable<Country> entities) => entities.Select(x => x.Name);
        public IEnumerable<OrderExpressionInfo<string?>> ResultOrderExpressions => [];
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        PagedResult<string?> ISpecification<Country, string?>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<string?> ISpecification<Country, string?>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class TrackingRepository<T>(TestDbContext context) : RepositoryBase<T>(context) where T : class
    {
        public int SaveChangesCalls { get; private set; }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveChangesCalls++;
            return base.SaveChangesAsync(cancellationToken);
        }
    }

    private sealed class DeferredExcludingProtectedRepository(TestDbContext context) : RepositoryBase<Country>(context)
    {
        public int SaveChangesCalls { get; private set; }
        protected override bool AutoSaveChanges => false;

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveChangesCalls++;
            return base.SaveChangesAsync(cancellationToken);
        }

        protected override IQueryable<Country> ApplySpecification(ISpecification<Country> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
            => base.ApplySpecification(specification, stage).Where(x => x.Name != "Protected");
    }

    private sealed class CustomEvaluatorRepository(TestDbContext context, ISpecificationEvaluator evaluator)
        : RepositoryBase<Country>(context, evaluator);

    private sealed class RecordingEvaluator : SpecificationEvaluator
    {
        public int Calls { get; private set; }

        public override IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
        {
            Calls++;
            return base.GetQuery(query, specification, stage);
        }
    }

    private sealed class SqlCaptureInterceptor : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            Commands.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }
}
