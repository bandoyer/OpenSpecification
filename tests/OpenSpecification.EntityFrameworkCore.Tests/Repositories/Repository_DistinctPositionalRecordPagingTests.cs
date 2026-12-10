using System.Collections;
using System.Data.Common;
using System.Linq.Expressions;
using System.Threading;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Query;
using OpenSpecification.Paging;

namespace Tests.Repositories;

[Collection("SharedCollection")]
public class Repository_DistinctPositionalRecordPagingTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly IDbContextFactory<TestDbContext> _contextFactory = new RecordingContextFactory(factory.DbContextOptions);

    [Fact]
    public async Task PagedListAsync_CountsAndPagesDistinctPositionalRecordSelect_AcrossAllEntryPointsNullsAndEmpty()
    {
        await SeedStoresWithNullCitiesAsync();
        var repo = new Repository<Store>(DbContext);
        var factoryRepo = new StoreFactoryRepository(_contextFactory);
        var customRepo = new AlphaCompanyStoreRepository(DbContext);

        var spec = new Specification<Store, CityCompanyRecord>();
        spec.Query
            .Distinct()
            .Select(s => new CityCompanyRecord(s.City, s.CompanyId));

        var emptySpec = new Specification<Store, CityCompanyRecord>();
        emptySpec.Query
            .Where(s => s.Name == "NO-SUCH-STORE")
            .Distinct()
            .Select(s => new CityCompanyRecord(s.City, s.CompanyId));

        // 5 distinct pairs: (NYC, Alpha), (null, Alpha), (LA, Alpha), (NYC, Beta), (null, Beta)
        var p1 = await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 2 });
        var p2 = await repo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 2 });
        var clamped = await repo.PagedListAsync(spec, new PagingFilter { Page = 99, PageSize = 2 });
        var empty = await repo.PagedListAsync(emptySpec, new PagingFilter { Page = 1, PageSize = 2 });
        var factoryP1 = await factoryRepo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 2 });
        var dbSetP2 = await DbContext.Stores.ToPagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 2 });
        var customP1 = await customRepo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 2 });

        p1.Pagination.TotalItems.Should().Be(5);
        p1.Pagination.TotalPages.Should().Be(3);
        p1.Items.Should().HaveCount(2);
        p2.Pagination.Page.Should().Be(2);
        p2.Items.Should().HaveCount(2);
        clamped.Pagination.Page.Should().Be(3);
        clamped.Pagination.HasNext.Should().BeFalse();
        clamped.Items.Should().HaveCount(1);

        empty.Pagination.TotalItems.Should().Be(0);
        empty.Pagination.TotalPages.Should().Be(1);
        empty.Items.Should().BeEmpty();

        factoryP1.Pagination.TotalItems.Should().Be(5);
        dbSetP2.Pagination.TotalItems.Should().Be(5);
        dbSetP2.Items.Should().HaveCount(2);

        // Alpha has 3 distinct pairs: (NYC, Alpha), (null, Alpha), (LA, Alpha)
        customP1.Pagination.TotalItems.Should().Be(3);
        customP1.Pagination.TotalPages.Should().Be(2);
        customP1.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task PagedListAsync_CountsAndPagesDistinctPositionalRecordSelectManyAndGroupBy()
    {
        await SeedStoresWithNullCitiesAsync();
        var companyRepo = new Repository<Company>(DbContext);
        var companyFactoryRepo = new CompanyFactoryRepository(_contextFactory);
        var storeRepo = new Repository<Store>(DbContext);
        var storeFactoryRepo = new StoreFactoryRepository(_contextFactory);

        var smSpec = new Specification<Company, CityCompanyRecord>();
        smSpec.Query
            .Distinct()
            .SelectMany(c => c.Stores.Select(s => new CityCompanyRecord(s.City, c.Id)));

        var smP1 = await companyRepo.PagedListAsync(smSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var smP2 = await companyRepo.PagedListAsync(smSpec, new PagingFilter { Page = 2, PageSize = 2 });
        var smP3 = await companyRepo.PagedListAsync(smSpec, new PagingFilter { Page = 3, PageSize = 2 });
        var smFactory = await companyFactoryRepo.PagedListAsync(smSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var smDbSet = await DbContext.Companies.ToPagedListAsync(smSpec, new PagingFilter { Page = 3, PageSize = 2 });

        smP1.Pagination.TotalItems.Should().Be(5);
        smP1.Pagination.TotalPages.Should().Be(3);
        smP1.Items.Should().HaveCount(2);
        smP2.Items.Should().HaveCount(2);
        smP3.Items.Should().HaveCount(1);
        smP3.Pagination.HasNext.Should().BeFalse();
        smFactory.Pagination.TotalItems.Should().Be(5);
        smDbSet.Pagination.TotalItems.Should().Be(5);
        smDbSet.Items.Should().HaveCount(1);

        // Group by (City, CompanyId): counts are (NYC,Alpha)=2, (null,Alpha)=2, (LA,Alpha)=1, (NYC,Beta)=1, (null,Beta)=2
        // Bucket summary: (2, "multi"), (1, "single") -> 2 distinct summaries
        var gbSpec = new Specification<Store, BucketSummaryRecord>();
        gbSpec.Query
            .GroupBy(s => new { s.City, s.CompanyId })
            .Select(g => new BucketSummaryRecord(g.Count(), g.Count() > 1 ? "multi" : "single"))
            .Distinct();

        var gbP1 = await storeRepo.PagedListAsync(gbSpec, new PagingFilter { Page = 1, PageSize = 1 });
        var gbP2 = await storeRepo.PagedListAsync(gbSpec, new PagingFilter { Page = 2, PageSize = 1 });
        var gbFactory = await storeFactoryRepo.PagedListAsync(gbSpec, new PagingFilter { Page = 1, PageSize = 1 });
        var gbDbSet = await DbContext.Stores.ToPagedListAsync(gbSpec, new PagingFilter { Page = 2, PageSize = 1 });

        gbP1.Pagination.TotalItems.Should().Be(2);
        gbP1.Pagination.TotalPages.Should().Be(2);
        gbP1.Items.Should().HaveCount(1);
        gbP2.Items.Should().HaveCount(1);
        gbP2.Pagination.HasNext.Should().BeFalse();
        gbFactory.Pagination.TotalItems.Should().Be(2);
        gbDbSet.Pagination.TotalItems.Should().Be(2);
        gbDbSet.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task PagedListAsync_CountsAndPagesOtherParameterizedConstructorShapes()
    {
        await SeedStoresWithNullCitiesAsync();
        var repo = new Repository<Store>(DbContext);

        var structSpec = new Specification<Store, CityCompanyRecordStruct>();
        structSpec.Query.Distinct().Select(s => new CityCompanyRecordStruct(s.City, s.CompanyId));

        var classSpec = new Specification<Store, PlainCtorCityCompany>();
        classSpec.Query.Distinct().Select(s => new PlainCtorCityCompany(s.City, s.CompanyId));

        var mixedSpec = new Specification<Store, MixedCityCompanyRecord>();
        mixedSpec.Query.Distinct().Select(s => new MixedCityCompanyRecord(s.City) { CompanyId = s.CompanyId });

        var structPage = await repo.PagedListAsync(structSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var classPage = await repo.PagedListAsync(classSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var mixedPage = await repo.PagedListAsync(mixedSpec, new PagingFilter { Page = 1, PageSize = 2 });

        structPage.Pagination.TotalItems.Should().Be(5);
        structPage.Items.Should().HaveCount(2);
        classPage.Pagination.TotalItems.Should().Be(5);
        classPage.Items.Should().HaveCount(2);
        mixedPage.Pagination.TotalItems.Should().Be(5);
        mixedPage.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task PagedListAsync_PreservesNonParameterizedDistinctProjectionsIncludingAnonymousWithEntityAndOwnedType()
    {
        await SeedStoresWithNullCitiesAsync();
        var repo = new Repository<Store>(DbContext);

        var anonEntitySpec = CreateDistinctSpec(s => new { s.City, s.Company });
        var initDtoSpec = CreateDistinctSpec(s => new InitCityCompanyDto { City = s.City, CompanyId = s.CompanyId });
        var scalarNullSpec = CreateDistinctSpec(s => s.City);

        var anonPage = await repo.PagedListAsync(anonEntitySpec, new PagingFilter { Page = 1, PageSize = 2 });
        var initPage = await repo.PagedListAsync(initDtoSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var scalarPage = await DbContext.Stores.ToPagedListAsync(scalarNullSpec, new PagingFilter { Page = 1, PageSize = 2 });

        anonPage.Pagination.TotalItems.Should().Be(5);
        anonPage.Items.Should().HaveCount(2);
        initPage.Pagination.TotalItems.Should().Be(5);
        initPage.Items.Should().HaveCount(2);
        scalarPage.Pagination.TotalItems.Should().Be(3); // NYC, null, LA
        scalarPage.Items.Should().HaveCount(2);

        // Owned entity (OwnsOne) fails GroupBy translation in EF Core 10, so this proves Distinct().CountAsync() runs first.
        var baseConn = DbContext.Database.GetConnectionString()!;
        var ownedConn = new SqlConnectionStringBuilder(baseConn)
        {
            InitialCatalog = $"SpecificationTestDB_Owned_{Guid.NewGuid():N}",
        }.ToString();
        var ownedOptions = new DbContextOptionsBuilder<OwnedTestDbContext>().UseSqlServer(ownedConn).Options;

        await using var ownedDb = new OwnedTestDbContext(ownedOptions);
        try
        {
            await ownedDb.Database.EnsureCreatedAsync();
            ownedDb.Warehouses.AddRange(
                new Warehouse { Name = "W1", Location = new WarehouseLocation { Aisle = "A1", Bin = "B1" } },
                new Warehouse { Name = "W2", Location = new WarehouseLocation { Aisle = "A1", Bin = "B1" } },
                new Warehouse { Name = "W3", Location = new WarehouseLocation { Aisle = null, Bin = null } });
            await ownedDb.SaveChangesAsync();

            var ownedRepo = new WarehouseRepository(ownedDb);
            var ownedSpec = new Specification<Warehouse, WarehouseLocation>();
            ownedSpec.Query.AsNoTracking().Distinct().Select(w => w.Location);

            var ownedPage = await ownedRepo.PagedListAsync(ownedSpec, new PagingFilter { Page = 1, PageSize = 2 });
            ownedPage.Pagination.TotalItems.Should().Be(3);
            ownedPage.Items.Should().HaveCount(2);
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await ownedDb.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task PagedListAsync_FailurePaths_RethrowOriginalInvalidOperationPreserveObjectDisposedAndRejectSkipTake()
    {
        await SeedStoresWithNullCitiesAsync();

        var sqlLog = new SqlCaptureInterceptor();
        var loggedOptions = new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlServer(DbContext.Database.GetConnectionString()!)
            .AddInterceptors(sqlLog)
            .Options;

        await using var loggedDb = new TestDbContext(loggedOptions);
        var repo = new Repository<Store>(loggedDb);

        var isEfCore11OrGreater = typeof(DbContext).Assembly.GetName().Version!.Major >= 11;

        // 1. Positional record embedding a navigation entity fails both Distinct().CountAsync() and GroupBy(x => x).CountAsync()
        // on EF Core 10 (where PagedQuery must rethrow the original Distinct().CountAsync() InvalidOperationException with 0 SQL);
        // EF Core 11 translates it natively.
        var entityInPosSpec = new Specification<Store, CityWithCompanyRecord>();
        entityInPosSpec.Query.Distinct().Select(s => new CityWithCompanyRecord(s.City, s.Company));

        sqlLog.Clear();
        if (isEfCore11OrGreater)
        {
            var entityInPosPage = await repo.PagedListAsync(entityInPosSpec, new PagingFilter { Page = 1, PageSize = 2 });
            entityInPosPage.Pagination.TotalItems.Should().Be(5);
            entityInPosPage.Items.Should().HaveCount(2);
        }
        else
        {
            var entityInPosAct = () => repo.PagedListAsync(entityInPosSpec, new PagingFilter { Page = 1, PageSize = 2 });
            var entityInPosEx = (await entityInPosAct.Should().ThrowAsync<InvalidOperationException>()).Which;
            entityInPosEx.GetType().Should().Be(typeof(InvalidOperationException));
            entityInPosEx.Message.Should().NotContainEquivalentOf("GroupBy");
            entityInPosEx.Message.Should().NotContainEquivalentOf("grouping key");
            sqlLog.Commands.Should().BeEmpty();
        }

        // 2. Conditional returning a positional record fails on EF Core 10 and translates natively on EF Core 11.
        var conditionalPosSpec = new Specification<Store, CityCompanyRecord>();
        conditionalPosSpec.Query.Distinct().Select(s => s.City != null
            ? new CityCompanyRecord(s.City, s.CompanyId)
            : new CityCompanyRecord("NONE", s.CompanyId));

        sqlLog.Clear();
        if (isEfCore11OrGreater)
        {
            var conditionalPage = await repo.PagedListAsync(conditionalPosSpec, new PagingFilter { Page = 1, PageSize = 2 });
            conditionalPage.Pagination.TotalItems.Should().Be(5);
            conditionalPage.Items.Should().HaveCount(2);
        }
        else
        {
            var conditionalAct = () => repo.PagedListAsync(conditionalPosSpec, new PagingFilter { Page = 1, PageSize = 2 });
            var conditionalEx = (await conditionalAct.Should().ThrowAsync<InvalidOperationException>()).Which;
            conditionalEx.GetType().Should().Be(typeof(InvalidOperationException));
            conditionalEx.Message.Should().NotContainEquivalentOf("GroupBy");
            sqlLog.Commands.Should().BeEmpty();
        }

        // 2b. An untranslatable predicate combined with a positional-record Distinct() projection triggers
        // PagedQuery's parameterized-constructor fallback on EF Core 10 (where both Distinct().CountAsync() and
        // GroupBy(x => x).CountAsync() fail translation and PagedQuery rethrows the original InvalidOperationException)
        // and propagates directly on EF Core 11 (#if NET10_0 compiles the fallback away) with 0 SQL.
        var untranslatablePosSpec = new Specification<Store, CityCompanyRecord>();
        untranslatablePosSpec.Query
            .Where(s => UntranslatablePredicate(s.City))
            .Distinct()
            .Select(s => new CityCompanyRecord(s.City, s.CompanyId));

        sqlLog.Clear();
        var untranslatableAct = () => repo.PagedListAsync(untranslatablePosSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var untranslatableEx = (await untranslatableAct.Should().ThrowAsync<InvalidOperationException>()).Which;
        untranslatableEx.GetType().Should().Be(typeof(InvalidOperationException));
        untranslatableEx.Message.Should().NotContainEquivalentOf("GroupBy");
        untranslatableEx.Message.Should().NotContainEquivalentOf("grouping key");
        sqlLog.Commands.Should().BeEmpty();

        // 3. Disposed DbContext throws ObjectDisposedException (subclass of InvalidOperationException) without invoking fallback.
        var posSpec = new Specification<Store, CityCompanyRecord>();
        posSpec.Query.Distinct().Select(s => new CityCompanyRecord(s.City, s.CompanyId));

        var disposedDb = new TestDbContext(loggedOptions);
        var disposedRepo = new Repository<Store>(disposedDb);
        await disposedDb.DisposeAsync();

        sqlLog.Clear();
        var disposedAct = () => disposedRepo.PagedListAsync(posSpec, new PagingFilter { Page = 1, PageSize = 2 });
        await disposedAct.Should().ThrowAsync<ObjectDisposedException>();
        sqlLog.Commands.Should().BeEmpty();

        // 4. Skip/Take on a positional-record Distinct() spec throws ArgumentException with 0 SQL commands sent.
        var skipSpec = new Specification<Store, CityCompanyRecord>();
        skipSpec.Query.Select(s => new CityCompanyRecord(s.City, s.CompanyId)).Distinct().Skip(1);

        sqlLog.Clear();
        var skipAct = () => repo.PagedListAsync(skipSpec, new PagingFilter { Page = 1, PageSize = 2 });
        await skipAct.Should().ThrowAsync<ArgumentException>().WithParameterName("specification");
        sqlLog.Commands.Should().BeEmpty();
    }

    [Theory]
    [InlineData("repo-select-count")]
    [InlineData("repo-select-paged")]
    [InlineData("repo-selectmany-count")]
    [InlineData("repo-groupby-count")]
    [InlineData("factory-select-count")]
    [InlineData("factory-select-paged")]
    public async Task CountDistinctAsync_FallbackRunsOnlyOnNet10_AndIsNotInvokedOnNet11(string scenario)
    {
        const string simulatedError = "Simulated Distinct().CountAsync() translation failure";
        var stores = new[] { new Store { Id = 1, Name = "S1", City = "NYC", CompanyId = 1 } };
        var provider = new ObservingDistinctCountQueryProvider(stores, simulatedError, fallbackResult: 42);

        var selectSpec = new Specification<Store, CityCompanyRecord>();
        selectSpec.Query.Distinct().Select(s => new CityCompanyRecord(s.City, s.CompanyId));

        var selectManySpec = new Specification<Company, CityCompanyRecord>();
        selectManySpec.Query.Distinct().SelectMany(c => c.Stores.Select(s => new CityCompanyRecord(s.City, c.Id)));

        var groupBySpec = new Specification<Store, BucketSummaryRecord>();
        groupBySpec.Query
            .GroupBy(s => new { s.City, s.CompanyId })
            .Select(g => new BucketSummaryRecord(g.Count(), g.Count() > 1 ? "multi" : "single"))
            .Distinct();

        var filter = new PagingFilter { Page = 1, PageSize = 2 };

        Task<int> InvokeAsync() => scenario switch
        {
            "repo-select-count" => new ProviderOverrideRepository<Store>(DbContext, provider).CountAsync(selectSpec),
            "repo-select-paged" => GetPagedTotalAsync(new ProviderOverrideRepository<Store>(DbContext, provider).PagedListAsync(selectSpec, filter)),
            "repo-selectmany-count" => new ProviderOverrideRepository<Company>(DbContext, provider).CountAsync(selectManySpec),
            "repo-groupby-count" => new ProviderOverrideRepository<Store>(DbContext, provider).CountAsync(groupBySpec),
            "factory-select-count" => new ProviderOverrideFactoryRepository<Store>(_contextFactory, provider).CountAsync(selectSpec),
            "factory-select-paged" => GetPagedTotalAsync(new ProviderOverrideFactoryRepository<Store>(_contextFactory, provider).PagedListAsync(selectSpec, filter)),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };

#if NET10_0
        var count = await InvokeAsync();
        count.Should().Be(42);
        provider.ExecuteCount.Should().Be(2);
        provider.DistinctCountAttempts.Should().Be(1);
        provider.GroupByFallbackAttempts.Should().Be(1);
#else
        var act = InvokeAsync;
        var ex = (await act.Should().ThrowAsync<InvalidOperationException>()).Which;
        ex.GetType().Should().Be(typeof(InvalidOperationException));
        ex.Message.Should().Be(simulatedError);
        provider.ExecuteCount.Should().Be(1);
        provider.DistinctCountAttempts.Should().Be(1);
        provider.GroupByFallbackAttempts.Should().Be(0);
#endif

        static async Task<int> GetPagedTotalAsync<TResult>(Task<PagedResult<TResult>> pagedTask)
            => (await pagedTask).Pagination.TotalItems;
    }

    private static bool UntranslatablePredicate(string? value) => value?.Length > 0;

    private static Specification<Store, TResult> CreateDistinctSpec<TResult>(Expression<Func<Store, TResult>> selector)
    {
        var spec = new Specification<Store, TResult>();
        spec.Query.Distinct().Select(selector);
        return spec;
    }

    private Task SeedStoresWithNullCitiesAsync()
    {
        var country = new Country { Name = "US" };
        var alpha = new Company
        {
            Name = "Alpha",
            Country = country,
            Stores =
            [
                new Store { Name = "S1", City = "NYC" },
                new Store { Name = "S2", City = "NYC" },
                new Store { Name = "S3", City = null },
                new Store { Name = "S4", City = null },
                new Store { Name = "S5", City = "LA" },
            ],
        };
        var beta = new Company
        {
            Name = "Beta",
            Country = country,
            Stores =
            [
                new Store { Name = "S6", City = "NYC" },
                new Store { Name = "S7", City = null },
                new Store { Name = "S8", City = null },
            ],
        };

        return SeedRangeAsync([alpha, beta]);
    }

    private sealed record CityCompanyRecord(string? City, int CompanyId);
    private readonly record struct CityCompanyRecordStruct(string? City, int CompanyId);
    private sealed class PlainCtorCityCompany(string? city, int companyId)
    {
        public string? City { get; } = city;
        public int CompanyId { get; } = companyId;
    }
    private sealed record MixedCityCompanyRecord(string? City)
    {
        public int CompanyId { get; init; }
    }
    private sealed record BucketSummaryRecord(int Count, string SizeBucket);
    private sealed record CityWithCompanyRecord(string? City, Company Company);
    private sealed class InitCityCompanyDto
    {
        public string? City { get; set; }
        public int CompanyId { get; set; }
    }

    private sealed class Warehouse
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public WarehouseLocation Location { get; set; } = new();
    }

    private sealed class WarehouseLocation
    {
        public string? Aisle { get; set; }
        public string? Bin { get; set; }
    }

    private sealed class OwnedTestDbContext(DbContextOptions<OwnedTestDbContext> options) : DbContext(options)
    {
        public DbSet<Warehouse> Warehouses => Set<Warehouse>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Warehouse>().OwnsOne(w => w.Location);
        }
    }

    private sealed class WarehouseRepository(OwnedTestDbContext context) : RepositoryBase<Warehouse>(context);

    private sealed class SqlCaptureInterceptor : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];
        public void Clear() => Commands.Clear();

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class StoreFactoryRepository(IDbContextFactory<TestDbContext> dbContextFactory)
        : ContextFactoryRepositoryBase<Store, TestDbContext>(dbContextFactory);

    private sealed class CompanyFactoryRepository(IDbContextFactory<TestDbContext> dbContextFactory)
        : ContextFactoryRepositoryBase<Company, TestDbContext>(dbContextFactory);

    private sealed class AlphaCompanyStoreRepository(TestDbContext context) : RepositoryBase<Store>(context)
    {
        protected override IQueryable<Store> ApplySpecification(ISpecification<Store> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
            => SpecificationEvaluator.GetQuery(DbContext.Set<Store>().Where(s => s.Company.Name == "Alpha"), specification, stage);

        protected override IQueryable<TResult> ApplySpecification<TResult>(ISpecification<Store, TResult> specification)
            => SpecificationEvaluator.GetQuery(DbContext.Set<Store>().Where(s => s.Company.Name == "Alpha"), specification);
    }

    private sealed class ProviderOverrideRepository<T>(TestDbContext context, ObservingDistinctCountQueryProvider provider)
        : RepositoryBase<T>(context) where T : class
    {
        protected override IQueryable<T> ApplySpecification(ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
            => SpecificationEvaluator.GetQuery(new ObservingQueryable<T>(provider, provider.SourceExpressionFor<T>()), specification, stage);

        protected override IQueryable<TResult> ApplySpecification<TResult>(ISpecification<T, TResult> specification)
            => SpecificationEvaluator.GetQuery(new ObservingQueryable<T>(provider, provider.SourceExpressionFor<T>()), specification);
    }

    private sealed class ProviderOverrideFactoryRepository<T>(IDbContextFactory<TestDbContext> dbContextFactory, ObservingDistinctCountQueryProvider provider)
        : ContextFactoryRepositoryBase<T, TestDbContext>(dbContextFactory) where T : class
    {
        protected override IQueryable<T> ApplySpecification(ISpecification<T> specification, TestDbContext dbContext, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
            => SpecificationEvaluator.GetQuery(new ObservingQueryable<T>(provider, provider.SourceExpressionFor<T>()), specification, stage);

        protected override IQueryable<TResult> ApplySpecification<TResult>(ISpecification<T, TResult> specification, TestDbContext dbContext)
            => SpecificationEvaluator.GetQuery(new ObservingQueryable<T>(provider, provider.SourceExpressionFor<T>()), specification);
    }

    private sealed class ObservingDistinctCountQueryProvider(Store[] stores, string errorMessage, int fallbackResult) : IAsyncQueryProvider
    {
        private readonly Company[] _companies = [new Company { Id = 1, Name = "Alpha", Stores = [.. stores] }];

        public int ExecuteCount { get; private set; }
        public int DistinctCountAttempts { get; private set; }
        public int GroupByFallbackAttempts { get; private set; }

        public Expression SourceExpressionFor<T>()
            => typeof(T) == typeof(Store)
                ? stores.AsQueryable().Expression
                : _companies.AsQueryable().Expression;

        public IQueryable CreateQuery(Expression expression)
        {
            var elementType = expression.Type.GetGenericArguments()[0];
            return (IQueryable)Activator.CreateInstance(typeof(ObservingQueryable<>).MakeGenericType(elementType), this, expression)!;
        }

        public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
            => new ObservingQueryable<TElement>(this, expression);

        public object? Execute(Expression expression) => stores.AsQueryable().Provider.Execute(expression);
        public TResult Execute<TResult>(Expression expression) => stores.AsQueryable().Provider.Execute<TResult>(expression);

        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
        {
            ExecuteCount++;
            if (expression is MethodCallExpression { Method.Name: "Count", Arguments: [MethodCallExpression inner, ..] })
            {
                if (inner.Method.Name == "Distinct")
                {
                    DistinctCountAttempts++;
                    throw new InvalidOperationException(errorMessage);
                }

                if (inner.Method.Name == "GroupBy")
                {
                    GroupByFallbackAttempts++;
                    return (TResult)(object)Task.FromResult(fallbackResult);
                }
            }

            return (TResult)(object)Task.FromResult(stores.Length);
        }

        public IEnumerator<TElement> ExecuteEnumerable<TElement>(Expression expression)
            => stores.AsQueryable().Provider.CreateQuery<TElement>(expression).GetEnumerator();

        public IAsyncEnumerator<TElement> CreateEnumerator<TElement>(Expression expression)
            => new SyncAsyncEnumerator<TElement>(stores.AsQueryable().Provider.CreateQuery<TElement>(expression).ToList());
    }

    private sealed class ObservingQueryable<T>(ObservingDistinctCountQueryProvider provider, Expression expression)
        : IOrderedQueryable<T>, IAsyncEnumerable<T>
    {
        public Type ElementType => typeof(T);
        public Expression Expression => expression;
        public IQueryProvider Provider => provider;
        public IEnumerator<T> GetEnumerator() => provider.ExecuteEnumerable<T>(expression);
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) => provider.CreateEnumerator<T>(expression);
    }

    private sealed class SyncAsyncEnumerator<T>(List<T> items) : IAsyncEnumerator<T>
    {
        private int _index = -1;
        public T Current => items[_index];
        public ValueTask<bool> MoveNextAsync() => ValueTask.FromResult(++_index < items.Count);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
