namespace Tests.Builders;

public class Builder_OrderResult
{
    private sealed record Item(int Id, string Category, string Name, decimal Price);
    private sealed record ItemDto(string Category, string Name, decimal Price);

    [Fact]
    public void ProjectedOrderBy_ThrowsArgumentNullException_GivenNullBuilderOrKeySelector()
    {
        IProjectedSpecificationBuilder<Item, ItemDto> nullBuilder = null!;
        var spec = new Specification<Item, ItemDto>();
        var projected = spec.Query.Select(x => new ItemDto(x.Category, x.Name, x.Price));

        var actNullBuilder = () => nullBuilder.OrderBy(r => r.Name);
        var actNullBuilderDesc = () => nullBuilder.OrderByDescending(r => r.Name);
        var actNullSelector = () => projected.OrderBy<Item, ItemDto, string>(null!);
        var actNullSelectorDesc = () => projected.OrderByDescending<Item, ItemDto, string>(null!);

        actNullBuilder.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        actNullBuilderDesc.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        actNullSelector.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");
        actNullSelectorDesc.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");

        // Atomic non-mutation: spec remains usable after failed null-selector call.
        projected.OrderBy(r => r.Name);
        var result = spec.Evaluate([new Item(1, "B", "Z", 10m), new Item(2, "A", "A", 20m)]).ToList();
        result.Select(x => x.Name).Should().Equal("A", "Z");
    }

    [Fact]
    public void ProjectedOrderBy_DoesNotThrowOnNullKeySelector_GivenFalseCondition()
    {
        var spec = new Specification<Item, ItemDto>();
        var act = () => spec.Query
            .Select(x => new ItemDto(x.Category, x.Name, x.Price))
            .OrderBy<Item, ItemDto, string>(null!, false)
            .ThenBy<Item, ItemDto, string>(null!, true)
            .ThenByDescending<Item, ItemDto, string>(null!, true);

        act.Should().NotThrow();
    }

    [Fact]
    public void ProjectedThenBy_ThrowsArgumentNullException_GivenNullBuilderOrActiveNullSelector()
    {
        IOrderedProjectedSpecificationBuilder<Item, ItemDto> nullBuilder = null!;
        var spec = new Specification<Item, ItemDto>();
        var ordered = spec.Query
            .Select(x => new ItemDto(x.Category, x.Name, x.Price))
            .OrderBy(r => r.Category);

        var actNullBuilder = () => nullBuilder.ThenBy(r => r.Name);
        var actNullBuilderDesc = () => nullBuilder.ThenByDescending(r => r.Name);
        var actNullSelector = () => ordered.ThenBy<Item, ItemDto, string>(null!);
        var actNullSelectorDesc = () => ordered.ThenByDescending<Item, ItemDto, string>(null!);

        actNullBuilder.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        actNullBuilderDesc.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        actNullSelector.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");
        actNullSelectorDesc.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");
    }

    [Fact]
    public void ConditionalChainDiscarding_IsolatesDiscardedChainsAndSavedHandles()
    {
        var items = new[]
        {
            new Item(1, "B", "B2", 20m),
            new Item(2, "A", "A2", 10m),
            new Item(3, "A", "A1", 30m),
            new Item(4, "B", "B1", 40m),
        };

        // Primary discarded -> chained ThenBy discarded; subsequent active primary works cleanly.
        var spec1 = new Specification<Item, ItemDto>();
        spec1.Query
            .Select(x => new ItemDto(x.Category, x.Name, x.Price))
            .OrderBy(r => r.Price, false)
            .ThenBy(r => r.Name)
            .OrderBy(r => r.Category, true)
            .ThenBy(r => r.Name, false)
            .ThenByDescending(r => r.Price); // discarded because previous ThenBy was false

        spec1.Evaluate(items).Select(x => x.Name).Should().Equal("A2", "A1", "B2", "B1");

        // Branched saved handle remains active even after another branch discards.
        var spec2 = new Specification<Item, ItemDto>();
        var activeHandle = spec2.Query
            .Select(x => new ItemDto(x.Category, x.Name, x.Price))
            .OrderBy(r => r.Category);
        _ = activeHandle.ThenBy(r => r.Price, false);
        activeHandle.ThenBy(r => r.Name);

        spec2.Evaluate(items).Select(x => x.Name).Should().Equal("A1", "A2", "B1", "B2");
    }

    [Fact]
    public void EntityOrderDiscard_DoesNotPoisonSubsequentProjectedOrderByChain()
    {
        var items = new[]
        {
            new Item(1, "B", "B2", 20m),
            new Item(2, "A", "A2", 10m),
            new Item(3, "A", "A1", 30m),
        };

        var spec = new Specification<Item, ItemDto>();
        spec.Query
            .OrderBy(x => x.Id, false)
            .Select(x => new ItemDto(x.Category, x.Name, x.Price))
            .OrderBy(r => r.Category)
            .ThenBy(r => r.Name);

        spec.Evaluate(items).Select(x => x.Name).Should().Equal("A1", "A2", "B2");
    }

    [Fact]
    public void LegacyOrderByResultApis_AreRemovedFromPublicSurface()
    {
        var assembly = typeof(SpecificationBuilderExtensions).Assembly;
        assembly.GetType("OpenSpecification.IOrderedResultSpecificationBuilder`2").Should().BeNull();

        var legacyMethods = typeof(SpecificationBuilderExtensions)
            .GetMethods()
            .Where(m => m.Name is "OrderByResult" or "OrderByResultDescending" or "ThenByResult" or "ThenByResultDescending");

        legacyMethods.Should().BeEmpty();
    }
}
