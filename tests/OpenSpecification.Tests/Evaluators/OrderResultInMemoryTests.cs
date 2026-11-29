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
    public void Select_WithOrderByResultAndSkipTakeAndPostProcessing_OrdersAfterProjection()
    {
        var spec = new Specification<Store, CityStoreDto>();
        spec.Query
            .OrderByResult(d => d.City)
            .ThenByResultDescending(d => d.Revenue)
            .ThenByResult(d => d.Name)
            .Skip(1)
            .Take(3)
            .PostProcessingAction(rows => rows.Select(r => r with { Name = "*" + r.Name }))
            .Select(s => new CityStoreDto(s.City, s.Name, s.Revenue));

        var result = spec.Evaluate(SampleStores).ToList();

        result.Select(r => $"{r.City}:{r.Name}").Should().Equal("Austin:*A-2", "Boston:*B-1", "Boston:*B-2");
    }

    [Fact]
    public void SelectDistinct_WithOrderByResultAndScalarKey_OrdersAfterDistinctBeforeSkipTake()
    {
        var spec = new Specification<Store, string>();
        spec.Query
            .Distinct()
            .OrderByResultDescending(city => city)
            .Skip(1)
            .Take(1)
            .Select(s => s.City);

        spec.Evaluate(SampleStores).Should().Equal("Austin");
    }

    [Fact]
    public void SelectMany_WithAndWithoutDistinct_OrdersFlattenedRowsBeforeSkipTake()
    {
        var nonDistinct = new Specification<Store, string>();
        nonDistinct.Query
            .OrderByResult(t => t)
            .Skip(2)
            .Take(3)
            .SelectMany(s => s.Tags);

        // Flattened sorted: alpha, alpha, alpha, beta, beta, delta, gamma, gamma
        nonDistinct.Evaluate(SampleStores).Should().Equal("alpha", "beta", "beta");

        var distinct = new Specification<Store, string>();
        distinct.Query
            .Distinct()
            .OrderByResultDescending(t => t)
            .Skip(1)
            .Take(2)
            .SelectMany(s => s.Tags);

        // Distinct descending: gamma, delta, beta, alpha
        distinct.Evaluate(SampleStores).Should().Equal("delta", "beta");
    }

    [Fact]
    public void TwoActivePrimaryOrderByResultChains_ThrowsDuplicateOrderChainException()
    {
        var spec = new Specification<Store, string>();
        spec.Query
            .OrderByResult(c => c)
            .OrderByResultDescending(c => c)
            .Select(s => s.City);

        var act = () => spec.Evaluate(SampleStores).ToList();

        act.Should().Throw<DuplicateOrderChainException>();
    }

    [Fact]
    public void ActiveEntityOrderByCombinedWithActiveOrderByResult_ThrowsNotSupportedException()
    {
        var selectSpec = new Specification<Store, string>();
        selectSpec.Query
            .OrderBy(s => s.Name)
            .OrderByResult(c => c)
            .Select(s => s.City);

        var selectManySpec = new Specification<Store, string>();
        selectManySpec.Query
            .OrderByDescending(s => s.Name)
            .OrderByResult(t => t)
            .SelectMany(s => s.Tags);

        var actSelect = () => selectSpec.Evaluate(SampleStores).ToList();
        var actMany = () => selectManySpec.Evaluate(SampleStores).ToList();

        actSelect.Should().Throw<NotSupportedException>();
        actMany.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void InactiveEntityOrResultOrderBy_DoesNotConflict()
    {
        var inactiveEntity = new Specification<Store, string>();
        inactiveEntity.Query
            .OrderBy(s => s.Name, false)
            .Distinct()
            .OrderByResult(c => c)
            .Select(s => s.City);

        inactiveEntity.Evaluate(SampleStores).Should().Equal("Austin", "Boston");

        var inactiveResult = new Specification<Store, string>();
        inactiveResult.Query
            .OrderBy(s => s.Name)
            .OrderByResult(c => c, false)
            .Take(2)
            .Select(s => s.Name);

        inactiveResult.Evaluate(SampleStores).Should().Equal("A-1", "A-2");
    }

    [Fact]
    public void WithProjectionOf_ClonesResultOrderStepsWithoutMutationLeakage()
    {
        var filterSpec = new Specification<Store>();
        filterSpec.Query.Where(s => s.Revenue >= 200m);

        var projectionSpec = new Specification<Store, CityStoreDto>();
        projectionSpec.Query
            .Distinct()
            .OrderByResult(d => d.Name)
            .Select(s => new CityStoreDto(s.City, s.Name, s.Revenue));

        var composed = filterSpec.WithProjectionOf(projectionSpec);

        // Mutating original projectionSpec after composition must not affect composed.
        projectionSpec.Query.OrderByResultDescending(d => d.Revenue);

        composed.Evaluate(SampleStores).Select(d => d.Name).Should().Equal("B-1", "B-2");
    }
}
