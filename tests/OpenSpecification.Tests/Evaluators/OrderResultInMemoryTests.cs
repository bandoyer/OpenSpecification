namespace Tests.Evaluators;

public class OrderResultInMemoryTests
{
    private sealed record Store(int Id, string City, string Name, decimal Revenue, string[] Tags);
    private sealed record CityStoreDto(string City, string Name, decimal Revenue);

    private static readonly Store[] SampleStores =
    [
        new(1, "Boston", "B-2", 200m, ["beta", "alpha"]),
        new(2, "Austin", "A-2", 100m, ["gamma", "alpha"]),
        new(3, "Boston", "B-1", 300m, ["delta"]),
        new(4, "Austin", "A-1", 100m, ["beta", "gamma"]),
        new(5, "Boston", "B-2", 200m, ["alpha"]),
    ];

    [Fact]
    public void Select_WithProjectedOrderByAndSkipTakeAndPostProcessing_OrdersAfterProjection()
    {
        var spec = new Specification<Store, CityStoreDto>();
        spec.Query
            .Select(s => new CityStoreDto(s.City, s.Name, s.Revenue))
            .OrderBy(d => d.City)
            .ThenByDescending(d => d.Revenue)
            .ThenBy(d => d.Name)
            .Skip(1)
            .Take(3)
            .PostProcessingAction(rows => rows.Select(r => r with { Name = "*" + r.Name }));

        var result = spec.Evaluate(SampleStores).ToList();

        result.Select(r => $"{r.City}:{r.Name}").Should().Equal("Austin:*A-2", "Boston:*B-1", "Boston:*B-2");
    }

    [Fact]
    public void SelectDistinct_WithProjectedOrderByAndScalarKey_OrdersAfterDistinctBeforeSkipTake()
    {
        var spec = new Specification<Store, string>();
        spec.Query
            .Select(s => s.City)
            .Distinct()
            .OrderByDescending(city => city)
            .Skip(1)
            .Take(1);

        spec.Evaluate(SampleStores).Should().Equal("Austin");
    }

    [Fact]
    public void PreProjectionDistinctAndPostProcessing_RemainCompatibleWithStagedSelect()
    {
        var spec = new Specification<Store, string>();
        spec.Query
            .Distinct()
            .PostProcessingAction(rows => rows.Select(c => "#" + c))
            .Select(s => s.City)
            .OrderBy(city => city);

        spec.Evaluate(SampleStores).Should().Equal("#Austin", "#Boston");
    }

    [Fact]
    public void SelectMany_WithAndWithoutDistinct_OrdersFlattenedRowsBeforeSkipTake()
    {
        var nonDistinct = new Specification<Store, string>();
        nonDistinct.Query
            .SelectMany(s => s.Tags)
            .OrderBy(t => t)
            .Skip(2)
            .Take(3);

        // Flattened sorted: alpha, alpha, alpha, beta, beta, delta, gamma, gamma
        nonDistinct.Evaluate(SampleStores).Should().Equal("alpha", "beta", "beta");

        var distinct = new Specification<Store, string>();
        distinct.Query
            .SelectMany(s => s.Tags)
            .Distinct()
            .OrderByDescending(t => t)
            .Skip(1)
            .Take(2);

        // Distinct descending: gamma, delta, beta, alpha
        distinct.Evaluate(SampleStores).Should().Equal("delta", "beta");
    }

    [Fact]
    public void TwoActivePrimaryProjectedOrderByChains_ThrowsDuplicateOrderChainException()
    {
        var spec = new Specification<Store, string>();
        spec.Query
            .Select(s => s.City)
            .OrderBy(c => c)
            .OrderByDescending(c => c);

        var act = () => spec.Evaluate(SampleStores).ToList();

        act.Should().Throw<DuplicateOrderChainException>();
    }

    [Fact]
    public void ActiveEntityOrderByCombinedWithActiveProjectedOrderBy_ThrowsNotSupportedException()
    {
        var selectSpec = new Specification<Store, string>();
        selectSpec.Query
            .OrderBy(s => s.Name)
            .Select(s => s.City)
            .OrderBy(c => c);

        var selectManySpec = new Specification<Store, string>();
        selectManySpec.Query
            .OrderByDescending(s => s.Name)
            .SelectMany(s => s.Tags)
            .OrderBy(t => t);

        var actSelect = () => selectSpec.Evaluate(SampleStores).ToList();
        var actMany = () => selectManySpec.Evaluate(SampleStores).ToList();

        actSelect.Should().Throw<NotSupportedException>()
            .WithMessage("*post-projection OrderBy*")
            .Which.Message.Should().NotContain("OrderByResult");
        actMany.Should().Throw<NotSupportedException>()
            .WithMessage("*post-projection OrderBy*");
    }

    [Fact]
    public void InactiveEntityOrProjectedOrderBy_DoesNotConflict()
    {
        var inactiveEntity = new Specification<Store, string>();
        inactiveEntity.Query
            .OrderBy(s => s.Name, false)
            .Select(s => s.City)
            .Distinct()
            .OrderBy(c => c);

        inactiveEntity.Evaluate(SampleStores).Should().Equal("Austin", "Boston");

        var inactiveResult = new Specification<Store, string>();
        inactiveResult.Query
            .OrderBy(s => s.Name)
            .Select(s => s.Name)
            .OrderBy(c => c, false)
            .Take(2);

        inactiveResult.Evaluate(SampleStores).Should().Equal("A-1", "A-2");
    }

    [Fact]
    public void WithProjectionOf_ClonesResultOrderStepsWithoutMutationLeakage()
    {
        var filterSpec = new Specification<Store>();
        filterSpec.Query.Where(s => s.Revenue >= 200m);

        var projectionSpec = new Specification<Store, CityStoreDto>();
        var projected = projectionSpec.Query
            .Select(s => new CityStoreDto(s.City, s.Name, s.Revenue))
            .Distinct()
            .OrderBy(d => d.Name);

        var composed = filterSpec.WithProjectionOf(projectionSpec);

        // Mutating original projectionSpec after composition must not affect composed.
        projected.OrderByDescending(d => d.Revenue);

        composed.Evaluate(SampleStores).Select(d => d.Name).Should().Equal("B-1", "B-2");
    }

    [Fact]
    public void SelectMany_PostProjectionSkipTake_AlwaysSlicesProjectedRowsRegardlessOfOrderByOrDistinct()
    {
        // SampleStores Tags flattened: ["beta", "alpha", "gamma", "alpha", "delta", "beta", "gamma", "alpha"]
        var condFalse = new Specification<Store, string>();
        condFalse.Query
            .SelectMany(s => s.Tags)
            .OrderBy(t => t, false)
            .Take(2);

        var condTrue = new Specification<Store, string>();
        condTrue.Query
            .SelectMany(s => s.Tags)
            .OrderBy(t => t, true)
            .Take(2);

        var plainTake = new Specification<Store, string>();
        plainTake.Query
            .SelectMany(s => s.Tags)
            .Take(2);

        var plainSkipTake = new Specification<Store, string>();
        plainSkipTake.Query
            .SelectMany(s => s.Tags)
            .Skip(1)
            .Take(2);

        var preTake = new Specification<Store, string>();
        preTake.Query
            .Take(2)
            .SelectMany(s => s.Tags);

        condFalse.Evaluate(SampleStores).Should().Equal("beta", "alpha");
        condTrue.Evaluate(SampleStores).Should().Equal("alpha", "alpha");
        plainTake.Evaluate(SampleStores).Should().Equal("beta", "alpha");
        plainSkipTake.Evaluate(SampleStores).Should().Equal("alpha", "gamma");
        // Pre-projection Take(2) slices first 2 stores (4 tags total)
        preTake.Evaluate(SampleStores).Should().Equal("beta", "alpha", "gamma", "alpha");

        condFalse.Skip.Should().Be(-1);
        condFalse.Take.Should().Be(-1);
        condFalse.ResultSkip.Should().Be(-1);
        condFalse.ResultTake.Should().Be(2);
        preTake.Take.Should().Be(2);
        preTake.ResultTake.Should().Be(-1);
    }

    [Fact]
    public void EntitySkipOrTake_CombinedWithPostProjectionPagingOrOrderByOrDistinct_ThrowsNotSupportedException()
    {
        var mixedSkipTake = new Specification<Store, string>();
        mixedSkipTake.Query.Skip(1).Select(s => s.Name).Take(2);

        var mixedTakeSkip = new Specification<Store, string>();
        mixedTakeSkip.Query.Take(2).Select(s => s.Name).Skip(1);

        var entitySkipZeroResultOrder = new Specification<Store, string>();
        entitySkipZeroResultOrder.Query.Skip(0).Select(s => s.Name).OrderBy(n => n);

        var entityTakeResultOrder = new Specification<Store, string>();
        entityTakeResultOrder.Query.Take(2).SelectMany(s => s.Tags).OrderBy(t => t);

        FluentActions.Invoking(() => mixedSkipTake.Evaluate(SampleStores).ToList())
            .Should().Throw<NotSupportedException>().WithMessage("*combines entity Skip or Take with post-projection Skip or Take*");
        FluentActions.Invoking(() => mixedTakeSkip.Evaluate(SampleStores).ToList())
            .Should().Throw<NotSupportedException>().WithMessage("*combines entity Skip or Take with post-projection Skip or Take*");
        FluentActions.Invoking(() => entitySkipZeroResultOrder.Evaluate(SampleStores).ToList())
            .Should().Throw<NotSupportedException>().WithMessage("*entity Skip or Take before post-projection OrderBy*");
        FluentActions.Invoking(() => entityTakeResultOrder.Evaluate(SampleStores).ToList())
            .Should().Throw<NotSupportedException>().WithMessage("*entity Skip or Take before post-projection OrderBy*");
    }

    private sealed class SinglePassEntityOrderProjectedSpec(int resultTake) : ISpecification<Store, string>
    {
        private readonly Queue<OrderExpressionInfo<Store>> _orders =
            new([OrderExpressionInfo<Store>.Create(s => s.Id, OrderTypeEnum.OrderByDescending)]);

        public Expression<Func<Store, string>>? Selector => s => s.Name;
        public Expression<Func<Store, IEnumerable<string>>>? SelectorMany => null;
        public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
        Func<IEnumerable<Store>, IEnumerable<Store>>? ISpecification<Store>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
        public int ResultSkip => -1;
        public int ResultTake => resultTake;
        public bool IsGrouped => false;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Store>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Store>> OrderExpressions => ReadOrders();
        public IEnumerable<IncludeExpressionInfo<Store>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Store>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => -1;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IsDistinct => false;
        public IEnumerable<string> Evaluate(IEnumerable<Store> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
        IEnumerable<Store> ISpecification<Store>.Evaluate(IEnumerable<Store> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, (ISpecification<Store>)this);
        public bool IsSatisfiedBy(Store entity) => true;
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Store> entities, OpenSpecification.Paging.IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Store> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
        OpenSpecification.Paging.PagedResult<Store> ISpecification<Store>.EvaluatePaged(IEnumerable<Store> entities, OpenSpecification.Paging.IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Store>)this, filter);
        OpenSpecification.Paging.PagedResult<Store> ISpecification<Store>.EvaluatePaged(IEnumerable<Store> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Store>)this, filter, settings);

        private IEnumerable<OrderExpressionInfo<Store>> ReadOrders()
        {
            while (_orders.TryDequeue(out var step)) yield return step;
        }
    }

    [Fact]
    public void CustomSinglePassEntityOrder_IsNotConsumedByValidationBeforePostProjectionPaging()
    {
        var spec = new SinglePassEntityOrderProjectedSpec(resultTake: 1);

        // Highest Id in SampleStores is Id=5 ("B-2").
        spec.Evaluate(SampleStores).Should().Equal("B-2");
    }

    [Fact]
    public void ReimplementedEntityOrderExpressions_HasEntityOrderingConflictsAndClear_HonorsInterface()
    {
        FluentActions.Invoking(() => new ReimplOrderWithDistinctSpec().Evaluate(SampleStores).ToList())
            .Should().Throw<NotSupportedException>().WithMessage("*orders entities before a distinct projection*");

        FluentActions.Invoking(() => new ReimplOrderWithResultOrderSpec().Evaluate(SampleStores).ToList())
            .Should().Throw<NotSupportedException>().WithMessage("*combines entity OrderBy with post-projection OrderBy*");

        FluentActions.Invoking(() => new ReimplOrderWithGroupBySpec().Evaluate(SampleStores).ToList())
            .Should().Throw<NotSupportedException>().WithMessage("*orders entities before GroupBy*");

        new ReimplOrderClearWithDistinctSpec().Evaluate(SampleStores).OrderBy(x => x).Should().Equal("Austin", "Boston");
    }

    [Fact]
    public void SinglePassReimplementedEntityOrder_AndGroupByOrdering_EnumeratedAtMostOnce()
    {
        var entityOrderSpec = new StrictSinglePassReimplEntityOrderSpec();
        entityOrderSpec.Evaluate(SampleStores).Should().Equal(5, 4, 3, 2, 1);
        entityOrderSpec.OrderEnumerations.Should().Be(1);

        var groupOrderedSpec = new StrictSinglePassGroupOrderedSpec();
        groupOrderedSpec.Evaluate(SampleStores).Should().Equal("Boston", "Austin");
        groupOrderedSpec.OrderEnumerations.Should().BeLessThanOrEqualTo(1);
        groupOrderedSpec.ResultOrderEnumerations.Should().BeLessThanOrEqualTo(1);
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

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ReimplOrderWithDistinctSpec : Specification<Store, string>, ISpecification<Store>
    {
        public ReimplOrderWithDistinctSpec() => Query.Select(s => s.City).Distinct();
        IEnumerable<OrderExpressionInfo<Store>> ISpecification<Store>.OrderExpressions =>
            [OrderExpressionInfo<Store>.Create(s => s.Id, OrderTypeEnum.OrderBy)];
    }

    private sealed class ReimplOrderWithResultOrderSpec : Specification<Store, int>, ISpecification<Store>
    {
        public ReimplOrderWithResultOrderSpec() => Query.Select(s => s.Id).OrderBy(x => x);
        IEnumerable<OrderExpressionInfo<Store>> ISpecification<Store>.OrderExpressions =>
            [OrderExpressionInfo<Store>.Create(s => s.Id, OrderTypeEnum.OrderBy)];
    }

    private sealed class ReimplOrderWithGroupBySpec : Specification<Store, string>, ISpecification<Store>
    {
        public ReimplOrderWithGroupBySpec() => Query.GroupBy(s => s.City).Select(g => g.Key);
        IEnumerable<OrderExpressionInfo<Store>> ISpecification<Store>.OrderExpressions =>
            [OrderExpressionInfo<Store>.Create(s => s.Id, OrderTypeEnum.OrderBy)];
    }

    private sealed class ReimplOrderClearWithDistinctSpec : Specification<Store, string>, ISpecification<Store>
    {
        public ReimplOrderClearWithDistinctSpec() => Query.OrderBy(s => s.Id).Select(s => s.City).Distinct();
        IEnumerable<OrderExpressionInfo<Store>> ISpecification<Store>.OrderExpressions => [];
    }

    private sealed class StrictSinglePassReimplEntityOrderSpec : Specification<Store, int>, ISpecification<Store>
    {
        private readonly StrictSinglePassEnumerable<OrderExpressionInfo<Store>> _orders =
            new(OrderExpressionInfo<Store>.Create(s => s.Id, OrderTypeEnum.OrderByDescending));

        public StrictSinglePassReimplEntityOrderSpec() => Query.Select(s => s.Id);
        public int OrderEnumerations => _orders.Enumerations;
        IEnumerable<OrderExpressionInfo<Store>> ISpecification<Store>.OrderExpressions => _orders;
    }

    private sealed class StrictSinglePassGroupOrderedSpec : Specification<Store, string>, ISpecification<Store, string>
    {
        private readonly StrictSinglePassEnumerable<OrderExpressionInfo<Store>> _orders = new();
        private readonly StrictSinglePassEnumerable<OrderExpressionInfo<string>> _resultOrders = new();

        public StrictSinglePassGroupOrderedSpec() => Query.GroupBy(s => s.City).OrderByDescending(g => g.Key).Select(g => g.Key);
        public int OrderEnumerations => _orders.Enumerations;
        public int ResultOrderEnumerations => _resultOrders.Enumerations;
        IEnumerable<OrderExpressionInfo<Store>> ISpecification<Store>.OrderExpressions => _orders;
        IEnumerable<OrderExpressionInfo<string>> ISpecification<Store, string>.ResultOrderExpressions => _resultOrders;
    }
}
