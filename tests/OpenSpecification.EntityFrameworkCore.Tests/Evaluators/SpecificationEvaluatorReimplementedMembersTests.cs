using System.Collections;
using System.Linq.Expressions;
using OpenSpecification.Paging;

namespace Tests.Evaluators;

// #84 & #171: the evaluators read members through the interfaces, so a Specification<T> subclass
// that re-implements any ISpecification<T> / ISpecification<T, TResult> member explicitly is
// evaluated from its own value, and single-pass ordering sequences are read at most once.
[Collection("SharedCollection")]
public class SpecificationEvaluatorReimplementedMembersTests(TestFactory factory) : IntegrationTest(factory)
{
    private async Task SeedNamesAsync() => await SeedRangeAsync<Country>([new() { Name = "Z" }, new() { Name = "A" }, new() { Name = "A" }]);

    [Fact]
    public async Task ReimplementedResultOrderExpressions_OrderTheProjectedRows()
    {
        await SeedNamesAsync();
        var repo = new Repository<Country>(DbContext);

        (await repo.ListAsync(new ReimplementedOrdering())).Should().Equal("A", "A", "Z");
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
    public async Task ReimplementedOrderExpressions_EmptySingleMultiClearAndErrors_HonorsInterface()
    {
        await SeedRangeAsync<Country>([new() { Name = "A" }, new() { Name = "B" }, new() { Name = "C" }]);
        var repo = new Repository<Country>(DbContext);

        (await repo.ListAsync(new ReimplOrderEmptyBuilderSpec(OrderTypeEnum.OrderByDescending)))
            .Select(c => c.Name).Should().Equal("C", "B", "A");
        (await repo.ListAsync(new ReimplOrderSingleBuilderSpec()))
            .Select(c => c.Name).Should().Equal("C", "B", "A");
        (await repo.ListAsync(new ReimplOrderMultiBuilderSpec()))
            .Select(c => c.Name).Should().Equal("C", "B", "A");

        var clearSql = SpecificationEvaluator.Default.GetQuery(DbContext.Countries, new ReimplOrderClearBuilderSpec()).ToQueryString();
        clearSql.Should().NotContain("ORDER BY");

        await FluentActions.Awaiting(() => repo.ListAsync(new ReimplOrderEmptyBuilderSpec(OrderTypeEnum.ThenBy)))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("specification");
        await FluentActions.Awaiting(() => repo.ListAsync(new ReimplOrderEmptyBuilderSpec(OrderTypeEnum.OrderBy, OrderTypeEnum.OrderBy)))
            .Should().ThrowAsync<DuplicateOrderChainException>();
    }

    [Fact]
    public async Task ReimplementedOrderExpressions_HasEntityOrderingConflictsAndClear_HonorsInterface()
    {
        await SeedNamesAsync();
        var repo = new Repository<Country>(DbContext);

        await FluentActions.Awaiting(() => repo.ListAsync(new ReimplOrderWithDistinctSpec()))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*orders entities before a distinct projection*");
        await FluentActions.Awaiting(() => repo.ListAsync(new ReimplOrderWithResultOrderSpec()))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*combines entity OrderBy with post-projection OrderBy*");
        await FluentActions.Awaiting(() => repo.ListAsync(new ReimplOrderWithGroupBySpec()))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*orders entities before GroupBy*");

        (await repo.ListAsync(new ReimplOrderClearWithDistinctSpec())).Should().BeEquivalentTo(["A", "Z"]);
    }

    [Fact]
    public async Task ReimplementedWhereExpressions_EmptySingleMultiAndClear_HonorsInterface()
    {
        await SeedRangeAsync<Country>([new() { Name = "Alpha" }, new() { Name = "Beta" }, new() { Name = "Gamma" }]);
        var repo = new Repository<Country>(DbContext);

        (await repo.ListAsync(new ReimplWhereEmptyBuilderSpec())).Select(c => c.Name).Should().Equal("Gamma");
        (await repo.ListAsync(new ReimplWhereSingleBuilderSpec())).Select(c => c.Name).Should().Equal("Gamma");
        (await repo.ListAsync(new ReimplWhereMultiBuilderSpec())).Select(c => c.Name).Should().Equal("Gamma");
        (await repo.ListAsync(new ReimplWhereClearBuilderSpec())).Select(c => c.Name).Should().BeEquivalentTo(["Alpha", "Beta", "Gamma"]);
    }

    [Fact]
    public async Task ReimplementedSearchCriterias_EmptySingleAndClear_HonorsInterface()
    {
        await SeedRangeAsync<Country>([new() { Name = "Alpha" }, new() { Name = "Beta" }, new() { Name = "Gamma" }]);
        var repo = new Repository<Country>(DbContext);

        (await repo.ListAsync(new ReimplSearchEmptyBuilderSpec())).Select(c => c.Name).Should().Equal("Gamma");
        (await repo.ListAsync(new ReimplSearchSingleBuilderSpec())).Select(c => c.Name).Should().Equal("Gamma");
        (await repo.ListAsync(new ReimplSearchClearBuilderSpec())).Select(c => c.Name).Should().BeEquivalentTo(["Alpha", "Beta", "Gamma"]);
    }

    [Fact]
    public void ReimplementedIncludeExpressions_EmptyAndOverride_HonorsInterface()
    {
        var expected = DbContext.Stores.Include(s => s.Company).ThenInclude(c => c.Country).ToQueryString();
        IncludeEvaluator.Instance.GetQuery(DbContext.Stores, new ReimplIncludeEmptyBuilderSpec()).ToQueryString().Should().Be(expected);
        IncludeEvaluator.Instance.GetQuery(DbContext.Stores, new ReimplIncludeSingleBuilderSpec()).ToQueryString().Should().Be(expected);
    }

    [Fact]
    public void ReimplementedIncludeStrings_EmptyAndOverride_HonorsInterface()
    {
        var expected = DbContext.Stores.Include(nameof(Store.Company)).ToQueryString();
        IncludeStringEvaluator.Instance.GetQuery(DbContext.Stores, new ReimplIncludeStringEmptyBuilderSpec()).ToQueryString().Should().Be(expected);
        IncludeStringEvaluator.Instance.GetQuery(DbContext.Stores, new ReimplIncludeStringSingleBuilderSpec()).ToQueryString().Should().Be(expected);
    }

    [Fact]
    public void ReimplementedQueryTags_EmptySingleAndClear_HonorsInterface()
    {
        QueryTagEvaluator.Instance.GetQuery(DbContext.Countries, new ReimplQueryTagEmptyBuilderSpec())
            .ToQueryString().Should().Contain("-- reimpl-tag");

        var singleOverrideSql = QueryTagEvaluator.Instance.GetQuery(DbContext.Countries, new ReimplQueryTagSingleBuilderSpec()).ToQueryString();
        singleOverrideSql.Should().Contain("-- reimpl-override-tag").And.NotContain("-- builder-tag");

        QueryTagEvaluator.Instance.GetQuery(DbContext.Countries, new ReimplQueryTagClearBuilderSpec())
            .ToQueryString().Should().NotContain("-- builder-tag");
    }

    [Fact]
    public async Task SinglePassOrdering_ReimplementedAndCustom_EnumeratedAtMostOnceAcrossListAndPaged()
    {
        await SeedRangeAsync<Country>([new() { Name = "A" }, new() { Name = "B" }, new() { Name = "C" }]);
        var repo = new Repository<Country>(DbContext);
        var filter = new PagingFilter { Page = 1, PageSize = 2 };

        var reimplEntityList = new SinglePassReimplOrderSpec();
        (await repo.ListAsync(reimplEntityList)).Should().Equal("C", "B", "A");
        reimplEntityList.OrderEnumerations.Should().Be(1);

        var reimplEntityPaged = new SinglePassReimplOrderSpec();
        (await repo.PagedListAsync(reimplEntityPaged, filter)).Items.Should().Equal("C", "B");
        reimplEntityPaged.OrderEnumerations.Should().Be(1);

        var reimplResultPaged = new SinglePassReimplResultOrderSpec();
        (await repo.PagedListAsync(reimplResultPaged, filter)).Items.Should().Equal("C", "B");
        reimplResultPaged.ResultOrderEnumerations.Should().Be(1);
        reimplResultPaged.OrderEnumerations.Should().BeLessThanOrEqualTo(1);

        var reimplGroupPaged = new SinglePassReimplGroupedSpec();
        (await repo.PagedListAsync(reimplGroupPaged, filter)).Items.Should().Equal("C", "B");
        reimplGroupPaged.OrderEnumerations.Should().BeLessThanOrEqualTo(1);
        reimplGroupPaged.ResultOrderEnumerations.Should().Be(1);

        var reimplGroupOrdered = new SinglePassReimplGroupOrderedSpec();
        (await repo.ListAsync(reimplGroupOrdered)).Should().Equal("C", "B", "A");
        reimplGroupOrdered.OrderEnumerations.Should().BeLessThanOrEqualTo(1);
        reimplGroupOrdered.ResultOrderEnumerations.Should().BeLessThanOrEqualTo(1);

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
    public async Task LazyProbing_CountAsyncAndAnyAsync_DoNotInvokeUnrequestedGetters_AndNamedSubclassKeepsOneOrManyUnboxed()
    {
        await SeedRangeAsync<Country>([new() { Name = "A" }, new() { Name = "B" }, new() { Name = "C" }]);
        var repo = new Repository<Country>(DbContext);

        var lazySpec = new LazyCriteriaOnlySpec();
        (await repo.CountAsync(lazySpec)).Should().Be(3);
        (await repo.AnyAsync(lazySpec)).Should().BeTrue();
        lazySpec.UnusedGetterCalls.Should().Be(0);

        // Named subclass evaluated through EF Core SpecificationEvaluator.Default keeps all single-clause OneOrMany fields unboxed.
        _ = SpecificationEvaluator.Default.GetQuery(DbContext.Stores, new NamedSingleClauseStoreSpec());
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

    private sealed class NamedSingleClauseStoreSpec : Specification<Store>
    {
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
        public ReimplementedOrdering() => Query.Select(c => c.Name);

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

    private sealed class ReimplOrderEmptyBuilderSpec(params OrderTypeEnum[] steps) : Specification<Country>, ISpecification<Country>
    {
        IEnumerable<OrderExpressionInfo<Country>> ISpecification<Country>.OrderExpressions =>
            steps.Select(s => OrderExpressionInfo<Country>.Create(c => c.Name, s));
    }

    private sealed class ReimplOrderSingleBuilderSpec : Specification<Country>, ISpecification<Country>
    {
        public ReimplOrderSingleBuilderSpec() => Query.OrderBy(c => c.Name);
        IEnumerable<OrderExpressionInfo<Country>> ISpecification<Country>.OrderExpressions =>
            [OrderExpressionInfo<Country>.Create(c => c.Name, OrderTypeEnum.OrderByDescending)];
    }

    private sealed class ReimplOrderMultiBuilderSpec : Specification<Country>, ISpecification<Country>
    {
        public ReimplOrderMultiBuilderSpec() => Query.OrderBy(c => c.Id).ThenBy(c => c.Name);
        IEnumerable<OrderExpressionInfo<Country>> ISpecification<Country>.OrderExpressions =>
            [OrderExpressionInfo<Country>.Create(c => c.Name, OrderTypeEnum.OrderByDescending)];
    }

    private sealed class ReimplOrderClearBuilderSpec : Specification<Country>, ISpecification<Country>
    {
        public ReimplOrderClearBuilderSpec() => Query.OrderByDescending(c => c.Name);
        IEnumerable<OrderExpressionInfo<Country>> ISpecification<Country>.OrderExpressions => [];
    }

    private sealed class ReimplOrderWithDistinctSpec : Specification<Country, string?>, ISpecification<Country>
    {
        public ReimplOrderWithDistinctSpec() => Query.Select(c => c.Name).Distinct();
        IEnumerable<OrderExpressionInfo<Country>> ISpecification<Country>.OrderExpressions =>
            [OrderExpressionInfo<Country>.Create(c => c.Name, OrderTypeEnum.OrderBy)];
    }

    private sealed class ReimplOrderWithResultOrderSpec : Specification<Country, string?>, ISpecification<Country>
    {
        public ReimplOrderWithResultOrderSpec() => Query.Select(c => c.Name).OrderBy(n => n);
        IEnumerable<OrderExpressionInfo<Country>> ISpecification<Country>.OrderExpressions =>
            [OrderExpressionInfo<Country>.Create(c => c.Name, OrderTypeEnum.OrderBy)];
    }

    private sealed class ReimplOrderWithGroupBySpec : Specification<Country, string?>, ISpecification<Country>
    {
        public ReimplOrderWithGroupBySpec() => Query.GroupBy(c => c.Name).Select(g => g.Key);
        IEnumerable<OrderExpressionInfo<Country>> ISpecification<Country>.OrderExpressions =>
            [OrderExpressionInfo<Country>.Create(c => c.Name, OrderTypeEnum.OrderBy)];
    }

    private sealed class ReimplOrderClearWithDistinctSpec : Specification<Country, string?>, ISpecification<Country>
    {
        public ReimplOrderClearWithDistinctSpec() => Query.OrderBy(c => c.Name).Select(c => c.Name).Distinct();
        IEnumerable<OrderExpressionInfo<Country>> ISpecification<Country>.OrderExpressions => [];
    }

    private sealed class ReimplWhereEmptyBuilderSpec : Specification<Country>, ISpecification<Country>
    {
        IEnumerable<WhereExpressionInfo<Country>> ISpecification<Country>.WhereExpressions => [new(c => c.Name == "Gamma")];
    }

    private sealed class ReimplWhereSingleBuilderSpec : Specification<Country>, ISpecification<Country>
    {
        public ReimplWhereSingleBuilderSpec() => Query.Where(c => c.Name == "Alpha");
        IEnumerable<WhereExpressionInfo<Country>> ISpecification<Country>.WhereExpressions => [new(c => c.Name == "Gamma")];
    }

    private sealed class ReimplWhereMultiBuilderSpec : Specification<Country>, ISpecification<Country>
    {
        public ReimplWhereMultiBuilderSpec() => Query.Where(c => c.Name != null).Where(c => c.Name == "Alpha");
        IEnumerable<WhereExpressionInfo<Country>> ISpecification<Country>.WhereExpressions => [new(c => c.Name == "Gamma")];
    }

    private sealed class ReimplWhereClearBuilderSpec : Specification<Country>, ISpecification<Country>
    {
        public ReimplWhereClearBuilderSpec() => Query.Where(c => c.Name == "Alpha");
        IEnumerable<WhereExpressionInfo<Country>> ISpecification<Country>.WhereExpressions => [];
    }

    private sealed class ReimplSearchEmptyBuilderSpec : Specification<Country>, ISpecification<Country>
    {
        IEnumerable<SearchExpressionInfo<Country>> ISpecification<Country>.SearchCriterias => [new(c => c.Name, "%Gam%")];
    }

    private sealed class ReimplSearchSingleBuilderSpec : Specification<Country>, ISpecification<Country>
    {
        public ReimplSearchSingleBuilderSpec() => Query.Search(c => c.Name, "%Alp%");
        IEnumerable<SearchExpressionInfo<Country>> ISpecification<Country>.SearchCriterias => [new(c => c.Name, "%Gam%")];
    }

    private sealed class ReimplSearchClearBuilderSpec : Specification<Country>, ISpecification<Country>
    {
        public ReimplSearchClearBuilderSpec() => Query.Search(c => c.Name, "%Alp%");
        IEnumerable<SearchExpressionInfo<Country>> ISpecification<Country>.SearchCriterias => [];
    }

    private sealed class ReimplIncludeEmptyBuilderSpec : Specification<Store>, ISpecification<Store>
    {
        IEnumerable<IncludeExpressionInfo<Store>> ISpecification<Store>.IncludeExpressions =>
            [IncludeExpressionInfo<Store>.Include(s => s.Company), IncludeExpressionInfo<Store>.ThenInclude<Company, Country>(c => c.Country)];
    }

    private sealed class ReimplIncludeSingleBuilderSpec : Specification<Store>, ISpecification<Store>
    {
        public ReimplIncludeSingleBuilderSpec() => Query.Include(s => s.Products);
        IEnumerable<IncludeExpressionInfo<Store>> ISpecification<Store>.IncludeExpressions =>
            [IncludeExpressionInfo<Store>.Include(s => s.Company), IncludeExpressionInfo<Store>.ThenInclude<Company, Country>(c => c.Country)];
    }

    private sealed class ReimplIncludeStringEmptyBuilderSpec : Specification<Store>, ISpecification<Store>
    {
        IEnumerable<string> ISpecification<Store>.IncludeStrings => [nameof(Store.Company)];
    }

    private sealed class ReimplIncludeStringSingleBuilderSpec : Specification<Store>, ISpecification<Store>
    {
        public ReimplIncludeStringSingleBuilderSpec() => Query.Include(nameof(Store.Products));
        IEnumerable<string> ISpecification<Store>.IncludeStrings => [nameof(Store.Company)];
    }

    private sealed class ReimplQueryTagEmptyBuilderSpec : Specification<Country>, ISpecification<Country>
    {
        IEnumerable<string> ISpecification<Country>.QueryTags => ["reimpl-tag"];
    }

    private sealed class ReimplQueryTagSingleBuilderSpec : Specification<Country>, ISpecification<Country>
    {
        public ReimplQueryTagSingleBuilderSpec() => Query.TagWith("builder-tag");
        IEnumerable<string> ISpecification<Country>.QueryTags => ["reimpl-override-tag"];
    }

    private sealed class ReimplQueryTagClearBuilderSpec : Specification<Country>, ISpecification<Country>
    {
        public ReimplQueryTagClearBuilderSpec() => Query.TagWith("builder-tag");
        IEnumerable<string> ISpecification<Country>.QueryTags => [];
    }

    private sealed class SinglePassReimplOrderSpec : Specification<Country, string?>, ISpecification<Country>
    {
        private readonly StrictSinglePassEnumerable<OrderExpressionInfo<Country>> _orders =
            new(OrderExpressionInfo<Country>.Create(c => c.Name, OrderTypeEnum.OrderByDescending));

        public SinglePassReimplOrderSpec() => Query.Select(c => c.Name);
        public int OrderEnumerations => _orders.Enumerations;
        IEnumerable<OrderExpressionInfo<Country>> ISpecification<Country>.OrderExpressions => _orders;
    }

    private sealed class SinglePassReimplResultOrderSpec : Specification<Country, string?>, ISpecification<Country, string?>
    {
        private readonly StrictSinglePassEnumerable<OrderExpressionInfo<Country>> _orders = new();
        private readonly StrictSinglePassEnumerable<OrderExpressionInfo<string?>> _resultOrders =
            new(OrderExpressionInfo<string?>.Create(n => n, OrderTypeEnum.OrderByDescending));

        public SinglePassReimplResultOrderSpec() => Query.Select(c => c.Name);
        public int OrderEnumerations => _orders.Enumerations;
        public int ResultOrderEnumerations => _resultOrders.Enumerations;
        IEnumerable<OrderExpressionInfo<Country>> ISpecification<Country>.OrderExpressions => _orders;
        IEnumerable<OrderExpressionInfo<string?>> ISpecification<Country, string?>.ResultOrderExpressions => _resultOrders;
    }

    private sealed class SinglePassReimplGroupedSpec : Specification<Country, string?>, ISpecification<Country, string?>
    {
        private readonly StrictSinglePassEnumerable<OrderExpressionInfo<Country>> _orders = new();
        private readonly StrictSinglePassEnumerable<OrderExpressionInfo<string?>> _resultOrders =
            new(OrderExpressionInfo<string?>.Create(n => n, OrderTypeEnum.OrderByDescending));

        public SinglePassReimplGroupedSpec() => Query.GroupBy(c => c.Name).Select(g => g.Key);
        public int OrderEnumerations => _orders.Enumerations;
        public int ResultOrderEnumerations => _resultOrders.Enumerations;
        IEnumerable<OrderExpressionInfo<Country>> ISpecification<Country>.OrderExpressions => _orders;
        IEnumerable<OrderExpressionInfo<string?>> ISpecification<Country, string?>.ResultOrderExpressions => _resultOrders;
    }

    private sealed class SinglePassReimplGroupOrderedSpec : Specification<Country, string?>, ISpecification<Country, string?>
    {
        private readonly StrictSinglePassEnumerable<OrderExpressionInfo<Country>> _orders = new();
        private readonly StrictSinglePassEnumerable<OrderExpressionInfo<string?>> _resultOrders = new();

        public SinglePassReimplGroupOrderedSpec() => Query.GroupBy(c => c.Name).OrderByDescending(g => g.Key).Select(g => g.Key);
        public int OrderEnumerations => _orders.Enumerations;
        public int ResultOrderEnumerations => _resultOrders.Enumerations;
        IEnumerable<OrderExpressionInfo<Country>> ISpecification<Country>.OrderExpressions => _orders;
        IEnumerable<OrderExpressionInfo<string?>> ISpecification<Country, string?>.ResultOrderExpressions => _resultOrders;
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
