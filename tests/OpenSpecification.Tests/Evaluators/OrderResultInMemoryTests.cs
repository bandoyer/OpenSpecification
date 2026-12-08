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
}
