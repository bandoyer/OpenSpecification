using System.Data.Common;
using System.Linq.Expressions;
using System.Threading;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification.Paging;

namespace Tests.Repositories;

[Collection("SharedCollection")]
public class Repository_DeleteRangeAndAddRangeTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly TestFactory _factory = factory;

    private (TestDbContext Context, AsyncOnlyCommandInterceptor Interceptor) CreateInterceptedContext(bool blockSyncReader = false)
    {
        var interceptor = new AsyncOnlyCommandInterceptor { BlockSyncReader = blockSyncReader };
        var options = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions)
            .AddInterceptors(interceptor)
            .Options;
        return (new TestDbContext(options), interceptor);
    }

    private async Task<List<Country>> ReadCountriesFreshAsync()
    {
        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        return await fresh.Countries.OrderBy(c => c.Name).ToListAsync();
    }

    [Fact]
    public async Task DeleteRangeAsync_ExecutesSelectAsynchronously_WithZeroSyncReaderCalls()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "DeleteMe-1" },
            new() { Name = "DeleteMe-2" },
            new() { Name = "KeepMe" },
        ]);

        var (context, interceptor) = CreateInterceptedContext(blockSyncReader: true);
        await using (context)
        {
            var repo = new TrackingRepository<Country>(context);
            var spec = new Specification<Country>();
            spec.Query.Where(c => c.Name!.StartsWith("DeleteMe-"));

            var deleted = await repo.DeleteRangeAsync(spec);

            deleted.Should().Be(2);
            interceptor.SyncReaderCalls.Should().Be(0);
            interceptor.AsyncReaderCalls.Should().BeGreaterThanOrEqualTo(1);
            repo.SaveChangesCalls.Should().Be(1);
        }

        (await ReadCountriesFreshAsync()).Select(c => c.Name).Should().Equal("KeepMe");
    }

    [Fact]
    public async Task DeleteRangeAsync_ThrowsOperationCanceled_WithZeroSqlAndZeroDeletions_GivenCanceledToken()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Alpha" },
            new() { Name = "Beta" },
        ]);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var (context, interceptor) = CreateInterceptedContext();
        await using (context)
        {
            await context.Database.OpenConnectionAsync();
            interceptor.Reset();
            var repo = new TrackingRepository<Country>(context);
            var targetId = new Lazy<int>(() => DbContext.Countries.Where(c => c.Name == "Alpha").Select(c => c.Id).Single());
            var spec = new Specification<Country>();
            spec.Query.Where(c => c.Id == targetId.Value);

            await FluentActions.Awaiting(() => repo.DeleteRangeAsync(spec, cts.Token))
                .Should().ThrowAsync<OperationCanceledException>();

            targetId.IsValueCreated.Should().BeFalse();
            interceptor.TotalSqlCommands.Should().Be(0);
            repo.SaveChangesCalls.Should().Be(0);
        }

        // Also inside an ambient open transaction
        var (txContext, txInterceptor) = CreateInterceptedContext();
        await using (txContext)
        {
            await using var tx = await txContext.Database.BeginTransactionAsync();
            txInterceptor.Reset();
            var repo = new TrackingRepository<Country>(txContext);
            var spec = new Specification<Country>();
            spec.Query.Where(c => c.Name == "Alpha");

            await FluentActions.Awaiting(() => repo.DeleteRangeAsync(spec, cts.Token))
                .Should().ThrowAsync<OperationCanceledException>();

            txInterceptor.TotalSqlCommands.Should().Be(0);
            repo.SaveChangesCalls.Should().Be(0);
            await tx.RollbackAsync();
        }

        (await ReadCountriesFreshAsync()).Select(c => c.Name).Should().Equal("Alpha", "Beta");
    }

    [Fact]
    public async Task DeleteRangeAsync_ThrowsNotSupportedExceptionWithZeroSql_GivenProjectionSpec()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Alpha" },
            new() { Name = "Beta" },
        ]);

        var specs = new (ISpecification<Country> Spec, string ExpectedName)[]
        {
            (new CountrySelectSpec(), nameof(CountrySelectSpec)),
            (new CountrySelectManySpec(), nameof(CountrySelectManySpec)),
            (new CountryGroupBySpec(), nameof(CountryGroupBySpec)),
            (new CustomProjectedCountrySpec(), nameof(CustomProjectedCountrySpec)),
        };

        var (context, interceptor) = CreateInterceptedContext();
        await using (context)
        {
            var repo = new TrackingRepository<Country>(context);

            foreach (var (spec, expectedName) in specs)
            {
                interceptor.Reset();
                (await FluentActions.Awaiting(() => repo.DeleteRangeAsync(spec))
                    .Should().ThrowAsync<NotSupportedException>())
                    .WithMessage($"*{expectedName}*");

                interceptor.TotalSqlCommands.Should().Be(0);
            }

            repo.SaveChangesCalls.Should().Be(0);
        }

        (await ReadCountriesFreshAsync()).Should().HaveCount(2);
    }

    [Fact]
    public async Task DeleteRangeAsync_PrefersPostProcessingActionError_OverProjectionError()
    {
        await SeedAsync(new Country { Name = "Alpha" });

        var (context, interceptor) = CreateInterceptedContext();
        await using (context)
        {
            var repo = new TrackingRepository<Country>(context);
            var spec = new PostProcessedCountryProjectionSpec();

            (await FluentActions.Awaiting(() => repo.DeleteRangeAsync(spec))
                .Should().ThrowAsync<NotSupportedException>())
                .WithMessage("*PostProcessingAction*");

            interceptor.TotalSqlCommands.Should().Be(0);
        }

        (await ReadCountriesFreshAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteRangeAsync_AcceptsCrossEntitySpec_ThatAlsoImplementsOtherProjection()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Target" },
            new() { Name = "Keep" },
        ]);

        var repo = new Repository<Country>(DbContext);
        var deleted = await repo.DeleteRangeAsync(new CrossEntityCountrySpec("Target"));

        deleted.Should().Be(1);
        (await ReadCountriesFreshAsync()).Select(c => c.Name).Should().Equal("Keep");
    }

    [Fact]
    public async Task AddRangeAsync_MaterializesDeferredSequenceOnce_AndReturnsSavedInstancesWithGeneratedKeys()
    {
        var enumerations = 0;
        var deferred = new[] { "First", "Second" }.Select(name =>
        {
            enumerations++;
            return new Country { Name = name };
        });

        var repo = new Repository<Country>(DbContext);
        var returned = await repo.AddRangeAsync(deferred);

        var firstPass = returned.ToList();
        var secondPass = returned.ToList();

        enumerations.Should().Be(2);
        firstPass.Should().HaveCount(2);
        firstPass.Should().OnlyContain(c => c.Id > 0);
        firstPass[0].Should().BeSameAs(secondPass[0]);
        firstPass[1].Should().BeSameAs(secondPass[1]);

        var inDb = await ReadCountriesFreshAsync();
        inDb.Select(c => (c.Id, c.Name)).Should().BeEquivalentTo(firstPass.Select(c => (c.Id, c.Name)));
    }

    [Fact]
    public async Task AddRangeAsync_MaterializesDeferredSequenceOnce_WhenAutoSaveChangesIsFalse()
    {
        var enumerations = 0;
        var deferred = new[] { "Deferred-A", "Deferred-B" }.Select(name =>
        {
            enumerations++;
            return new Country { Name = name };
        });

        var repo = new TrackingRepository<Country>(DbContext, autoSaveChanges: false);
        var returned = await repo.AddRangeAsync(deferred);
        repo.SaveChangesCalls.Should().Be(0);

        await repo.SaveChangesAsync();

        var firstPass = returned.ToList();
        var secondPass = returned.ToList();

        enumerations.Should().Be(2);
        firstPass.Should().OnlyContain(c => c.Id > 0);
        firstPass[0].Should().BeSameAs(secondPass[0]);
        firstPass[1].Should().BeSameAs(secondPass[1]);
    }

    [Fact]
    public async Task AddRangeAsync_PreservesCollectionReferenceIdentity_AndThrowsArgumentNullOnNull()
    {
        var (context, interceptor) = CreateInterceptedContext();
        await using (context)
        {
            var repo = new TrackingRepository<Country>(context);

            (await FluentActions.Awaiting(() => repo.AddRangeAsync(null!))
                .Should().ThrowAsync<ArgumentNullException>())
                .WithParameterName("entities");
            interceptor.TotalSqlCommands.Should().Be(0);

            var array = new[] { new Country { Name = "Arr" } };
            var returned = await repo.AddRangeAsync(array);
            returned.Should().BeSameAs(array);
            array[0].Id.Should().BeGreaterThan(0);
        }
    }

    [Fact]
    public async Task DeleteRangeAsync_SucceedsWithoutDuplicateKeyCrash_GivenAsNoTrackingAndTrackedEntity()
    {
        var c1 = new Country { Name = "Track-1" };
        var c2 = new Country { Name = "Keep-1" };
        await SeedRangeAsync<Country>([c1, c2]);

        await using var context = new TestDbContext(_factory.DbContextOptions);
        var repo = new Repository<Country>(context);
        var tracked = await context.Countries.SingleAsync(c => c.Id == c1.Id);
        tracked.Name.Should().Be("Track-1");

        var spec = new Specification<Country>();
        spec.Query.Where(c => c.Id == c1.Id).AsNoTracking();

        var deleted = await repo.DeleteRangeAsync(spec);

        deleted.Should().Be(1);
        (await ReadCountriesFreshAsync()).Select(c => c.Name).Should().Equal("Keep-1");
    }

    [Fact]
    public async Task DeleteRangeAsync_SucceedsWithoutDuplicateKeyCrash_GivenAsNoTrackingWithIdentityResolutionAndTrackedEntity()
    {
        var c1 = new Country { Name = "IdRes-1" };
        var c2 = new Country { Name = "Keep-2" };
        await SeedRangeAsync<Country>([c1, c2]);

        await using var context = new TestDbContext(_factory.DbContextOptions);
        var repo = new Repository<Country>(context);
        _ = await context.Countries.SingleAsync(c => c.Id == c1.Id);

        var spec = new Specification<Country>();
        spec.Query.Where(c => c.Id == c1.Id).AsNoTrackingWithIdentityResolution();

        var deleted = await repo.DeleteRangeAsync(spec);

        deleted.Should().Be(1);
        (await ReadCountriesFreshAsync()).Select(c => c.Name).Should().Equal("Keep-2");
    }

    [Fact]
    public async Task DeleteRangeAsync_SucceedsWithoutDuplicateKeyCrash_GivenIncludeAndAsNoTrackingSharedPrincipal()
    {
        var country = new Country { Name = "Host" };
        await SeedAsync(country);
        var company = new Company { Name = "SharedCo", CountryId = country.Id };
        await SeedAsync(company);
        await SeedRangeAsync<Store>([
            new() { Name = "S1", CompanyId = company.Id },
            new() { Name = "S2", CompanyId = company.Id },
        ]);

        await using var context = new TestDbContext(_factory.DbContextOptions);
        var repo = new Repository<Store>(context);
        var spec = new Specification<Store>();
        spec.Query.Include(s => s.Company).AsNoTracking();

        var deleted = await repo.DeleteRangeAsync(spec);

        deleted.Should().Be(2);
        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        (await fresh.Stores.CountAsync()).Should().Be(0);
        (await fresh.Companies.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task DeleteRangeAsync_SucceedsWithoutDuplicateKeyCrash_GivenDefaultNoTrackingContextAndInclude()
    {
        var country = new Country { Name = "Host2" };
        await SeedAsync(country);
        var company = new Company { Name = "SharedCo2", CountryId = country.Id };
        await SeedAsync(company);
        await SeedRangeAsync<Store>([
            new() { Name = "S1", CompanyId = company.Id },
            new() { Name = "S2", CompanyId = company.Id },
        ]);

        await using var context = new TestDbContext(_factory.DbContextOptions);
        context.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
        var repo = new Repository<Store>(context);
        var spec = new Specification<Store>();
        spec.Query.Include(s => s.Company);

        var deleted = await repo.DeleteRangeAsync(spec);

        deleted.Should().Be(2);
        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        (await fresh.Stores.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task AddRangeAsync_PreservesHashSetCollectionReferenceIdentity()
    {
        await using var context = new TestDbContext(_factory.DbContextOptions);
        var repo = new Repository<Country>(context);
        var set = new HashSet<Country>
        {
            new() { Name = "Set-1" },
            new() { Name = "Set-2" },
        };

        var returned = await repo.AddRangeAsync(set);

        returned.Should().BeSameAs(set);
        set.Should().OnlyContain(c => c.Id > 0);
        (await ReadCountriesFreshAsync()).Select(c => c.Name).Should().Equal("Set-1", "Set-2");
    }

    private sealed class TrackingRepository<T>(TestDbContext context, bool autoSaveChanges = true)
        : RepositoryBase<T>(context) where T : class
    {
        public int SaveChangesCalls { get; private set; }
        protected override bool AutoSaveChanges => autoSaveChanges;

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveChangesCalls++;
            return base.SaveChangesAsync(cancellationToken);
        }
    }

    private sealed class AsyncOnlyCommandInterceptor : DbCommandInterceptor
    {
        public bool BlockSyncReader { get; set; }
        public int SyncReaderCalls { get; private set; }
        public int AsyncReaderCalls { get; private set; }
        public int TotalSqlCommands { get; private set; }

        public void Reset()
        {
            SyncReaderCalls = 0;
            AsyncReaderCalls = 0;
            TotalSqlCommands = 0;
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            SyncReaderCalls++;
            TotalSqlCommands++;
            if (BlockSyncReader)
            {
                throw new InvalidOperationException("Synchronous DB reader execution is forbidden.");
            }
            return base.ReaderExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            AsyncReaderCalls++;
            TotalSqlCommands++;
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            TotalSqlCommands++;
            return base.NonQueryExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            TotalSqlCommands++;
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class CountrySelectSpec : Specification<Country, string?>
    {
        public CountrySelectSpec() => Query.Where(c => c.Name != null).Select(c => c.Name);
    }

    private sealed class CountrySelectManySpec : Specification<Country, char>
    {
        public CountrySelectManySpec() => Query.Where(c => c.Name != null).SelectMany(c => c.Name!);
    }

    private sealed class CountryGroupBySpec : Specification<Country, string?>
    {
        public CountryGroupBySpec() => Query.GroupBy(c => c.Name).Select(g => g.Key);
    }

    private sealed class PostProcessedCountryProjectionSpec : Specification<Country, string?>
    {
        public PostProcessedCountryProjectionSpec()
            => Query.Where(c => c.Name != null).Select(c => c.Name).PostProcessingAction(names => names);
    }

    private sealed class CustomProjectedCountrySpec : ISpecification<Country, string?>
    {
        private readonly Specification<Country, string?> _inner = new CountrySelectSpec();
        public Expression<Func<Country, string?>>? Selector => _inner.Selector;
        public Expression<Func<Country, IEnumerable<string?>>>? SelectorMany => _inner.SelectorMany;
        public Func<IEnumerable<string?>, IEnumerable<string?>>? PostProcessingAction => _inner.PostProcessingAction;
        Func<IEnumerable<Country>, IEnumerable<Country>>? ISpecification<Country>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string?>> ResultOrderExpressions => _inner.ResultOrderExpressions;
        public int ResultSkip => _inner.ResultSkip;
        public int ResultTake => _inner.ResultTake;
        public bool IsGrouped => _inner.IsGrouped;
        public Dictionary<string, object> Items => _inner.Items;
        public IEnumerable<WhereExpressionInfo<Country>> WhereExpressions => _inner.WhereExpressions;
        public IEnumerable<OrderExpressionInfo<Country>> OrderExpressions => _inner.OrderExpressions;
        public IEnumerable<IncludeExpressionInfo<Country>> IncludeExpressions => _inner.IncludeExpressions;
        public IEnumerable<string> IncludeStrings => _inner.IncludeStrings;
        public IEnumerable<SearchExpressionInfo<Country>> SearchCriterias => _inner.SearchCriterias;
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
        public IEnumerable<string?> Evaluate(IEnumerable<Country> entities) => _inner.Evaluate(entities);
        IEnumerable<Country> ISpecification<Country>.Evaluate(IEnumerable<Country> entities) => ((ISpecification<Country>)_inner).Evaluate(entities);
        public bool IsSatisfiedBy(Country entity) => _inner.IsSatisfiedBy(entity);
        public PagedResult<string?> EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter) => _inner.EvaluatePaged(entities, filter);
        public PagedResult<string?> EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings) => _inner.EvaluatePaged(entities, filter, settings);
        PagedResult<Country> ISpecification<Country>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter) => ((ISpecification<Country>)_inner).EvaluatePaged(entities, filter);
        PagedResult<Country> ISpecification<Country>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings) => ((ISpecification<Country>)_inner).EvaluatePaged(entities, filter, settings);
    }

    private sealed class CrossEntityCountrySpec : Specification<Country>, ISpecification<Company, string>
    {
        private readonly Specification<Company, string> _other = new();

        public CrossEntityCountrySpec(string name)
        {
            Query.Where(c => c.Name == name);
            _other.Query.Select(x => x.Name);
        }

        Expression<Func<Company, string>>? ISpecification<Company, string>.Selector => _other.Selector;
        Expression<Func<Company, IEnumerable<string>>>? ISpecification<Company, string>.SelectorMany => _other.SelectorMany;
        Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Company, string>.PostProcessingAction => _other.PostProcessingAction;
        Func<IEnumerable<Company>, IEnumerable<Company>>? ISpecification<Company>.PostProcessingAction => null;
        IEnumerable<OrderExpressionInfo<string>> ISpecification<Company, string>.ResultOrderExpressions => _other.ResultOrderExpressions;
        int ISpecification<Company, string>.ResultSkip => _other.ResultSkip;
        int ISpecification<Company, string>.ResultTake => _other.ResultTake;
        bool ISpecification<Company, string>.IsGrouped => _other.IsGrouped;
        IEnumerable<WhereExpressionInfo<Company>> ISpecification<Company>.WhereExpressions => _other.WhereExpressions;
        IEnumerable<OrderExpressionInfo<Company>> ISpecification<Company>.OrderExpressions => _other.OrderExpressions;
        IEnumerable<IncludeExpressionInfo<Company>> ISpecification<Company>.IncludeExpressions => _other.IncludeExpressions;
        IEnumerable<SearchExpressionInfo<Company>> ISpecification<Company>.SearchCriterias => _other.SearchCriterias;
        IEnumerable<string> ISpecification<Company, string>.Evaluate(IEnumerable<Company> entities) => _other.Evaluate(entities);
        IEnumerable<Company> ISpecification<Company>.Evaluate(IEnumerable<Company> entities) => ((ISpecification<Company>)_other).Evaluate(entities);
        bool ISpecification<Company>.IsSatisfiedBy(Company entity) => _other.IsSatisfiedBy(entity);
        PagedResult<string> ISpecification<Company, string>.EvaluatePaged(IEnumerable<Company> entities, IPagingFilter filter) => _other.EvaluatePaged(entities, filter);
        PagedResult<string> ISpecification<Company, string>.EvaluatePaged(IEnumerable<Company> entities, IPagingFilter filter, PaginationSettings settings) => _other.EvaluatePaged(entities, filter, settings);
        PagedResult<Company> ISpecification<Company>.EvaluatePaged(IEnumerable<Company> entities, IPagingFilter filter) => ((ISpecification<Company>)_other).EvaluatePaged(entities, filter);
        PagedResult<Company> ISpecification<Company>.EvaluatePaged(IEnumerable<Company> entities, IPagingFilter filter, PaginationSettings settings) => ((ISpecification<Company>)_other).EvaluatePaged(entities, filter, settings);
    }
}
