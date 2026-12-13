using System.Linq.Expressions;
using OpenSpecification.Paging;
using OpenSpecification.Testing;

namespace Tests.Evaluators;

[Collection("SharedCollection")]
public class SpecificationEvaluatorReimplementedMembersTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly TestFactory _factory = factory;

    private async Task SeedNamesAsync() => await SeedRangeAsync<Country>([new() { Name = "Z" }, new() { Name = "A" }, new() { Name = "A" }]);

    [Fact]
    public async Task BuiltInResultOrderingWinsOverReimplementedProperty()
    {
        await SeedNamesAsync();
        var repo = new Repository<Country>(DbContext);

        (await repo.ListAsync(new ReimplementedOrdering())).Should().Equal("Z", "A", "A");
    }

    [Fact]
    public async Task ReimplementedIsDistinct_LeavesTheBuilderProjectionUnchanged()
    {
        await SeedNamesAsync();
        var repo = new Repository<Country>(DbContext);
        var spec = new ReimplementedDistinct();

        (await repo.ListAsync(spec)).Should().BeEquivalentTo(["A", "A", "Z"]);
        (await repo.CountAsync(spec)).Should().Be(3);
    }

    [Fact]
    public async Task ReimplementedIsGrouped_LeavesTheBuilderProjectionUnchanged()
    {
        await SeedNamesAsync();
        var repo = new Repository<Country>(DbContext);
        var spec = new ReimplementedGrouped();

        (await repo.ListAsync(spec)).Should().BeEquivalentTo(["A", "A", "Z"]);
        (await repo.CountAsync(spec)).Should().Be(3);
    }

    [Fact]
    public void DirectCustomSpecificationSuppliesIncludesAndTags()
    {
        var custom = Substitute.For<ISpecification<Store>>();
        custom.IncludeExpressions.Returns([IncludeExpressionInfo<Store>.Include(s => s.Company),
            IncludeExpressionInfo<Store>.ThenInclude<Company, Country>(c => c.Country)]);
        custom.IncludeStrings.Returns([nameof(Store.Company)]);
        custom.QueryTags.Returns(["custom-tag"]);

        IncludeEvaluator.Instance.GetQuery(DbContext.Stores, custom).ToQueryString()
            .Should().Be(DbContext.Stores.Include(s => s.Company).ThenInclude(c => c.Country).ToQueryString());
        IncludeStringEvaluator.Instance.GetQuery(DbContext.Stores, custom).ToQueryString()
            .Should().Be(DbContext.Stores.Include(nameof(Store.Company)).ToQueryString());
        QueryTagEvaluator.Instance.GetQuery(DbContext.Stores, custom).ToQueryString().Should().Contain("custom-tag");
    }

    [Fact]
    public async Task ReusableCustomProjectionSpecs_GiveStableResultsAcrossScopedFactoryDbSetAndMemory()
    {
        await SeedRangeAsync<Country>([new() { Name = "A" }, new() { Name = "B" }, new() { Name = "C" }]);
        var repo = new Repository<Country>(DbContext);
        var factoryRepo = new CustomFactoryRepository(new RecordingContextFactory(_factory.DbContextOptions));
        var inMemory = await DbContext.Countries.AsNoTracking().ToListAsync();
        var memoryRepo = new InMemoryRepository<Country>(inMemory);
        var filter = new PagingFilter { Page = 1, PageSize = 2 };

        var entityOrder = new CustomProjectedCountrySpec(skip: 0, isDistinct: false, entityOrder: true, resultOrder: false);
        var resultOrder = new CustomProjectedCountrySpec(skip: -1, isDistinct: false, entityOrder: false, resultOrder: true);
        entityOrder.Describe().Should().Contain("OrderBy(1)").And.Contain("Skip(0)");
        resultOrder.Describe().Should().Contain("ResultOrderBy(1)");

        await CheckOrder(repo, entityOrder);
        await CheckOrder(factoryRepo, resultOrder);
        await CheckOrder(memoryRepo, resultOrder);

        async Task CheckOrder(IReadRepositoryBase<Country> repository, CustomProjectedCountrySpec spec)
        {
            (await repository.CountAsync(spec)).Should().Be(3);
            (await repository.AnyAsync(spec)).Should().BeTrue();
            (await repository.ListAsync(spec)).Should().Equal("C", "B", "A");
            var page = await repository.PagedListAsync(spec, filter);
            page.Items.Should().Equal("C", "B");
            page.Pagination.TotalItems.Should().Be(3);
            (await repository.ListAsync(spec)).Should().Equal("C", "B", "A");
        }

        var customDistinct = new CustomProjectedCountrySpec(skip: -1, isDistinct: true, entityOrder: false, resultOrder: false);
        customDistinct.Describe().Should().Contain("Select").And.Contain("Distinct");
        (await DbContext.Countries.CountAsync(customDistinct)).Should().Be(3);
        (await DbContext.Countries.AnyAsync(customDistinct)).Should().BeTrue();
        (await DbContext.Countries.ToListAsync(customDistinct)).Should().BeEquivalentTo(["A", "B", "C"]);
        var distinctPage = await DbContext.Countries.ToPagedListAsync(customDistinct, filter);
        distinctPage.Items.Should().HaveCount(2);
        distinctPage.Pagination.TotalItems.Should().Be(3);
        (await DbContext.Countries.ToListAsync(customDistinct)).Should().BeEquivalentTo(["A", "B", "C"]);
    }

    [Fact]
    public async Task PagedListAsync_WithCustomApplySpecificationOrNonValidatingEvaluator_ValidatesBuiltInAndCustomProjectionConflicts()
    {
        await SeedRangeAsync<Country>([new() { Name = "A" }, new() { Name = "B" }, new() { Name = "C" }]);
        var filter = new PagingFilter { Page = 1, PageSize = 2 };

        var orderDistinct = Specification.For<Country, string?>(q => q.OrderBy(c => c.Name).Select(c => c.Name).Distinct());
        var orderGroupBy = Specification.For<Country, string?>(q => q.OrderBy(c => c.Name).GroupBy(c => c.Name).Select(g => g.Key));
        var skipZeroDistinct = Specification.For<Country, string?>(q => q.Skip(0).Select(c => c.Name).Distinct());
        var customOrderDistinct = new CustomProjectedCountrySpec(skip: -1, isDistinct: true, entityOrder: true, resultOrder: false);
        var customSkipZeroResultOrder = new CustomProjectedCountrySpec(skip: 0, isDistinct: false, entityOrder: true, resultOrder: true);

        var directRepo = new DirectProjectionRepository(DbContext);
        await FluentActions.Awaiting(() => directRepo.PagedListAsync(orderDistinct, filter))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*orders entities before a distinct projection*");
        await FluentActions.Awaiting(() => directRepo.PagedListAsync(customOrderDistinct, filter))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*orders entities before a distinct projection*");
        await FluentActions.Awaiting(() => directRepo.PagedListAsync(customSkipZeroResultOrder, filter))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*applies entity Skip or Take before post-projection OrderBy*");

        var nonValidatingRepo = new CustomEvaluatorRepository(DbContext, new NonValidatingProjectionEvaluator());
        await FluentActions.Awaiting(() => nonValidatingRepo.PagedListAsync(orderDistinct, filter))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*orders entities before a distinct projection*");
        await FluentActions.Awaiting(() => nonValidatingRepo.PagedListAsync(orderGroupBy, filter))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*orders entities before GroupBy*");
        await FluentActions.Awaiting(() => nonValidatingRepo.PagedListAsync(skipZeroDistinct, filter))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*applies entity Skip or Take before a distinct projection*");
        await FluentActions.Awaiting(() => nonValidatingRepo.PagedListAsync(customOrderDistinct, filter))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*orders entities before a distinct projection*");
        await FluentActions.Awaiting(() => nonValidatingRepo.PagedListAsync(customSkipZeroResultOrder, filter))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*applies entity Skip or Take before post-projection OrderBy*");

        var contextFactory = new RecordingContextFactory(_factory.DbContextOptions);
        var nonValidatingFactoryRepo = new CustomFactoryRepository(contextFactory, new NonValidatingProjectionEvaluator());
        await FluentActions.Awaiting(() => nonValidatingFactoryRepo.PagedListAsync(customSkipZeroResultOrder, filter))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*applies entity Skip or Take before post-projection OrderBy*");
        contextFactory.Made.Should().BeEmpty();
    }

    [Fact]
    public async Task CountAsyncAndAnyAsync_DoNotInvokeUnrequestedGetters_AndNamedSubclassKeepsOneOrManyUnboxed()
    {
        await SeedRangeAsync<Country>([new() { Name = "A" }, new() { Name = "B" }, new() { Name = "C" }]);
        var repo = new Repository<Country>(DbContext);

        var lazySpec = new LazyCriteriaOnlySpec();
        (await repo.CountAsync(lazySpec)).Should().Be(3);
        (await repo.AnyAsync(lazySpec)).Should().BeTrue();
        lazySpec.UnusedGetterCalls.Should().Be(0);

        var namedStore = new NamedSingleClauseStoreSpec();
        _ = SpecificationEvaluator.Default.GetQuery(DbContext.Stores, namedStore);

        namedStore.OneOrManyWhereExpressions.RawValue.Should().BeOfType<WhereExpressionInfo<Store>>();
        namedStore.OneOrManySearchExpressions.RawValue.Should().BeOfType<SearchExpressionInfo<Store>>();
        namedStore.OneOrManyOrderExpressions.RawValue.Should().BeAssignableTo<OrderExpressionInfo<Store>>()
            .And.NotBeOfType<OrderExpressionInfo<Store>[]>();
        namedStore.OneOrManyIncludeExpressions.RawValue.Should().BeAssignableTo<IncludeExpressionInfo<Store>>()
            .And.NotBeOfType<IncludeExpressionInfo<Store>[]>();
        namedStore.OneOrManyIncludeStrings.RawValue.Should().BeOfType<string>();
        namedStore.OneOrManyQueryTags.RawValue.Should().BeOfType<string>();
    }

    private sealed class LazyCriteriaOnlySpec : Specification<Country>, ISpecification<Country>
    {
        public int UnusedGetterCalls { get; private set; }

        public LazyCriteriaOnlySpec() => Query.Where(c => c.Name != null);

        IEnumerable<OrderExpressionInfo<Country>> ISpecification<Country>.OrderExpressions
        {
            get { UnusedGetterCalls++; throw new InvalidOperationException("OrderExpressions invoked eagerly"); }
        }

        IEnumerable<IncludeExpressionInfo<Country>> ISpecification<Country>.IncludeExpressions
        {
            get { UnusedGetterCalls++; throw new InvalidOperationException("IncludeExpressions invoked eagerly"); }
        }

        IEnumerable<string> ISpecification<Country>.IncludeStrings
        {
            get { UnusedGetterCalls++; throw new InvalidOperationException("IncludeStrings invoked eagerly"); }
        }
    }

    private sealed class NamedSingleClauseStoreSpec : Specification<Store>, ISpecification<Store>
    {
        IEnumerable<IncludeExpressionInfo<Store>> ISpecification<Store>.IncludeExpressions => throw new InvalidOperationException();
        IEnumerable<string> ISpecification<Store>.IncludeStrings => throw new InvalidOperationException();
        IEnumerable<string> ISpecification<Store>.QueryTags => throw new InvalidOperationException();
        IEnumerable<SearchExpressionInfo<Store>> ISpecification<Store>.SearchCriterias => throw new InvalidOperationException();

        public NamedSingleClauseStoreSpec()
        {
            Query
                .Where(s => s.Id > 0)
                .Search(s => s.Name, "%a%")
                .OrderBy(s => s.Id)
                .Include(s => s.Company)
                .Include(nameof(Store.Company))
                .TagWith("ef-named-tag");
        }
    }

    private sealed class DirectProjectionRepository(DbContext dbContext) : RepositoryBase<Country>(dbContext)
    {
        protected override IQueryable<TResult> ApplySpecification<TResult>(ISpecification<Country, TResult> specification)
            => DbContext.Set<Country>().Select(specification.Selector!).Distinct();
    }

    private sealed class CustomEvaluatorRepository(DbContext dbContext, ISpecificationEvaluator evaluator)
        : RepositoryBase<Country>(dbContext, evaluator);

    private sealed class CustomFactoryRepository : ContextFactoryRepositoryBase<Country, TestDbContext>
    {
        public CustomFactoryRepository(IDbContextFactory<TestDbContext> contextFactory)
            : base(contextFactory) { }

        public CustomFactoryRepository(IDbContextFactory<TestDbContext> contextFactory, ISpecificationEvaluator evaluator)
            : base(contextFactory, evaluator) { }
    }

    private sealed class NonValidatingProjectionEvaluator : SpecificationEvaluator
    {
        public override IQueryable<TResult> GetQuery<T, TResult>(IQueryable<T> query, ISpecification<T, TResult> specification)
        {
            query = GetQuery(query, (ISpecification<T>)specification);
            return specification.Selector is not null
                ? query.Select(specification.Selector)
                : query.SelectMany(specification.SelectorMany!);
        }
    }

    private sealed class ReimplementedOrdering : Specification<Country, string?>, ISpecification<Country, string?>
    {
        public ReimplementedOrdering() => Query.Select(c => c.Name).OrderByDescending(n => n);

        IEnumerable<OrderExpressionInfo<string?>> ISpecification<Country, string?>.ResultOrderExpressions
            => [OrderExpressionInfo<string?>.Create(n => n, OrderTypeEnum.OrderBy)];
    }

    private sealed class ReimplementedDistinct : Specification<Country, string?>, ISpecification<Country>
    {
        public ReimplementedDistinct() => Query.Select(c => c.Name);

        bool ISpecification<Country>.IsDistinct => true;
    }

    private sealed class ReimplementedGrouped : Specification<Country, string?>, ISpecification<Country, string?>
    {
        public ReimplementedGrouped() => Query.Select(c => c.Name);

        bool ISpecification<Country, string?>.IsGrouped => true;
    }

    private sealed class CustomProjectedCountrySpec(int skip, bool isDistinct, bool entityOrder, bool resultOrder) : ISpecification<Country, string?>
    {
        public Expression<Func<Country, string?>>? Selector => c => c.Name;
        public Expression<Func<Country, IEnumerable<string?>>>? SelectorMany => null;
        public Func<IEnumerable<string?>, IEnumerable<string?>>? PostProcessingAction => null;
        Func<IEnumerable<Country>, IEnumerable<Country>>? ISpecification<Country>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string?>> ResultOrderExpressions => ReadResultOrders();
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Country>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Country>> OrderExpressions => ReadEntityOrders();
        public IEnumerable<IncludeExpressionInfo<Country>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Country>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => skip;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IsDistinct => isDistinct;
        public IEnumerable<string?> Evaluate(IEnumerable<Country> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
        IEnumerable<Country> ISpecification<Country>.Evaluate(IEnumerable<Country> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, (ISpecification<Country>)this);
        public bool IsSatisfiedBy(Country entity) => true;
        public PagedResult<string?> EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
        public PagedResult<string?> EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
        PagedResult<Country> ISpecification<Country>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Country>)this, filter);
        PagedResult<Country> ISpecification<Country>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Country>)this, filter, settings);

        private IEnumerable<OrderExpressionInfo<Country>> ReadEntityOrders()
        {
            if (entityOrder)
                yield return OrderExpressionInfo<Country>.Create(c => c.Name, OrderTypeEnum.OrderByDescending);
        }

        private IEnumerable<OrderExpressionInfo<string?>> ReadResultOrders()
        {
            if (resultOrder)
                yield return OrderExpressionInfo<string?>.Create(n => n, OrderTypeEnum.OrderByDescending);
        }
    }
}
