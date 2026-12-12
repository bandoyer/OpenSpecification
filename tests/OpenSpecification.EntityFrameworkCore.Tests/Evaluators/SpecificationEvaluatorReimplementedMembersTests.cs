using System.Collections;
using System.Linq.Expressions;
using OpenSpecification.Paging;

namespace Tests.Evaluators;

[Collection("SharedCollection")]
public class SpecificationEvaluatorReimplementedMembersTests(TestFactory factory) : IntegrationTest(factory)
{
    private async Task SeedNamesAsync() => await SeedRangeAsync<Country>([new() { Name = "Z" }, new() { Name = "A" }, new() { Name = "A" }]);

    [Fact]
    public async Task BuiltInResultOrderingWinsOverReimplementedProperty()
    {
        await SeedNamesAsync();
        var repo = new Repository<Country>(DbContext);

        (await repo.ListAsync(new ReimplementedOrdering())).Should().Equal("Z", "A", "A");
    }

    [Fact]
    public async Task ReimplementedIsDistinct_DeduplicatesAndCountsTheProjectedRows()
    {
        await SeedNamesAsync();
        var repo = new Repository<Country>(DbContext);
        var spec = new ReimplementedDistinct();

        (await repo.ListAsync(spec)).Should().BeEquivalentTo(["A", "Z"]);
        (await repo.CountAsync(spec)).Should().Be(2);
    }

    [Fact]
    public async Task ReimplementedIsGroupedTrue_ThrowsNotSupportedException()
    {
        var repo = new Repository<Country>(DbContext);

        await FluentActions.Awaiting(() => repo.ListAsync(new ReimplementedGrouped()))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*ReimplementedGrouped*IsGrouped = true*");
        await FluentActions.Awaiting(() => repo.CountAsync(new ReimplementedGrouped()))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*ReimplementedGrouped*IsGrouped = true*");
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
    public async Task SinglePassOrdering_Custom_EnumeratedAtMostOnceAcrossListAndPaged()
    {
        await SeedRangeAsync<Country>([new() { Name = "A" }, new() { Name = "B" }, new() { Name = "C" }]);
        var repo = new Repository<Country>(DbContext);
        var filter = new PagingFilter { Page = 1, PageSize = 2 };

        var customList = new CustomSinglePassProjectedSpec(skip: -1, isDistinct: false, entityOrder: true, resultOrder: false);
        (await repo.ListAsync(customList)).Should().Equal("C", "B", "A");
        customList.OrderEnumerations.Should().Be(1);

        var customSkipZero = new CustomSinglePassProjectedSpec(skip: 0, isDistinct: false, entityOrder: true, resultOrder: false);
        (await repo.PagedListAsync(customSkipZero, filter)).Items.Should().Equal("C", "B");
        customSkipZero.OrderEnumerations.Should().Be(1);
        customSkipZero.ResultOrderEnumerations.Should().BeLessThanOrEqualTo(1);

        var customDistinct = new CustomSinglePassProjectedSpec(skip: -1, isDistinct: true, entityOrder: false, resultOrder: false);
        (await repo.PagedListAsync(customDistinct, filter)).Items.Should().HaveCount(2);
        customDistinct.OrderEnumerations.Should().BeLessThanOrEqualTo(1);
        customDistinct.ResultOrderEnumerations.Should().BeLessThanOrEqualTo(1);

        var customResultOrder = new CustomSinglePassProjectedSpec(skip: -1, isDistinct: false, entityOrder: false, resultOrder: true);
        (await repo.PagedListAsync(customResultOrder, filter)).Items.Should().Equal("C", "B");
        customResultOrder.OrderEnumerations.Should().BeLessThanOrEqualTo(1);
        customResultOrder.ResultOrderEnumerations.Should().Be(1);
    }

    [Fact]
    public async Task PagedListAsync_WithCustomApplySpecificationOrNonValidatingEvaluator_StillValidatesBuiltInOrderingConflicts()
    {
        await SeedRangeAsync<Country>([new() { Name = "A" }, new() { Name = "B" }, new() { Name = "C" }]);
        var filter = new PagingFilter { Page = 1, PageSize = 2 };

        var orderDistinct = Specification.For<Country, string?>(q => q.OrderBy(c => c.Name).Select(c => c.Name).Distinct());
        var orderGroupBy = Specification.For<Country, string?>(q => q.OrderBy(c => c.Name).GroupBy(c => c.Name).Select(g => g.Key));
        var skipZeroDistinct = Specification.For<Country, string?>(q => q.Skip(0).Select(c => c.Name).Distinct());

        var directRepo = new DirectProjectionRepository(DbContext);
        await FluentActions.Awaiting(() => directRepo.PagedListAsync(orderDistinct, filter))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*orders entities before a distinct projection*");

        var nonValidatingRepo = new CustomEvaluatorRepository(DbContext, new NonValidatingProjectionEvaluator());
        await FluentActions.Awaiting(() => nonValidatingRepo.PagedListAsync(orderDistinct, filter))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*orders entities before a distinct projection*");
        await FluentActions.Awaiting(() => nonValidatingRepo.PagedListAsync(orderGroupBy, filter))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*orders entities before GroupBy*");
        await FluentActions.Awaiting(() => nonValidatingRepo.PagedListAsync(skipZeroDistinct, filter))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*applies entity Skip or Take before a distinct projection*");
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

    private sealed class StrictSinglePassEnumerable<T>(params T[] items) : IEnumerable<T>
    {
        public int Enumerations { get; private set; }

        public IEnumerator<T> GetEnumerator()
        {
            Enumerations++;
            if (Enumerations > 1)
                throw new InvalidOperationException($"Enumerated {Enumerations} times.");

            foreach (var item in items)
                yield return item;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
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

    private sealed class CustomSinglePassProjectedSpec(int skip, bool isDistinct, bool entityOrder, bool resultOrder) : ISpecification<Country, string?>
    {
        private readonly StrictSinglePassEnumerable<OrderExpressionInfo<Country>> _orders = entityOrder
            ? new(OrderExpressionInfo<Country>.Create(c => c.Name, OrderTypeEnum.OrderByDescending))
            : new();
        private readonly StrictSinglePassEnumerable<OrderExpressionInfo<string?>> _resultOrders = resultOrder
            ? new(OrderExpressionInfo<string?>.Create(n => n, OrderTypeEnum.OrderByDescending))
            : new();

        public int OrderEnumerations => _orders.Enumerations;
        public int ResultOrderEnumerations => _resultOrders.Enumerations;

        public Expression<Func<Country, string?>>? Selector => c => c.Name;
        public Expression<Func<Country, IEnumerable<string?>>>? SelectorMany => null;
        public Func<IEnumerable<string?>, IEnumerable<string?>>? PostProcessingAction => null;
        Func<IEnumerable<Country>, IEnumerable<Country>>? ISpecification<Country>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string?>> ResultOrderExpressions => _resultOrders;
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Country>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Country>> OrderExpressions => _orders;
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
    }
}
