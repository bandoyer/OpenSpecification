namespace Tests.Builders;

public class Builder_OrderResult
{
    private sealed record Item(int Id, string Category, string Name, decimal Price);
    private sealed record ItemDto(string Category, string Name, decimal Price);

    [Fact]
    public void OrderByResult_ThrowsArgumentNullException_GivenNullBuilderOrKeySelector()
    {
        ISpecificationBuilder<Item, ItemDto> nullBuilder = null!;
        var spec = new Specification<Item, ItemDto>();

        var actNullBuilder = () => nullBuilder.OrderByResult(r => r.Name);
        var actNullBuilderDesc = () => nullBuilder.OrderByResultDescending(r => r.Name);
        var actNullSelector = () => spec.Query.OrderByResult<Item, ItemDto, string>(null!);
        var actNullSelectorDesc = () => spec.Query.OrderByResultDescending<Item, ItemDto, string>(null!);

        actNullBuilder.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        actNullBuilderDesc.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        actNullSelector.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");
        actNullSelectorDesc.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");

        // Atomic non-mutation: spec remains usable after failed null-selector call.
        spec.Query.OrderByResult(r => r.Name).Select(x => new ItemDto(x.Category, x.Name, x.Price));
        var result = spec.Evaluate([new Item(1, "B", "Z", 10m), new Item(2, "A", "A", 20m)]).ToList();
        result.Select(x => x.Name).Should().Equal("A", "Z");
    }

    [Fact]
    public void OrderByResult_DoesNotThrowOnNullKeySelector_GivenFalseCondition()
    {
        var spec = new Specification<Item, ItemDto>();
        var act = () => spec.Query
            .OrderByResult<Item, ItemDto, string>(null!, false)
            .ThenByResult<Item, ItemDto, string>(null!, true)
            .ThenByResultDescending<Item, ItemDto, string>(null!, true);

        act.Should().NotThrow();
    }

    [Fact]
    public void ThenByResult_ThrowsArgumentNullException_GivenNullBuilderOrActiveNullSelector()
    {
        IOrderedResultSpecificationBuilder<Item, ItemDto> nullBuilder = null!;
        var spec = new Specification<Item, ItemDto>();
        var ordered = spec.Query.OrderByResult(r => r.Category);

        var actNullBuilder = () => nullBuilder.ThenByResult(r => r.Name);
        var actNullBuilderDesc = () => nullBuilder.ThenByResultDescending(r => r.Name);
        var actNullSelector = () => ordered.ThenByResult<Item, ItemDto, string>(null!);
        var actNullSelectorDesc = () => ordered.ThenByResultDescending<Item, ItemDto, string>(null!);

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

        // Primary discarded -> chained ThenByResult discarded; subsequent active primary works cleanly.
        var spec1 = new Specification<Item, ItemDto>();
        spec1.Query
            .OrderByResult(r => r.Price, false)
            .ThenByResult(r => r.Name)
            .OrderByResult(r => r.Category, true)
            .ThenByResult(r => r.Name, false)
            .ThenByResultDescending(r => r.Price) // discarded because previous ThenByResult was false
            .Select(x => new ItemDto(x.Category, x.Name, x.Price));

        spec1.Evaluate(items).Select(x => x.Name).Should().Equal("A2", "A1", "B2", "B1");

        // Branched saved handle remains active even after another branch discards.
        var spec2 = new Specification<Item, ItemDto>();
        var activeHandle = spec2.Query.OrderByResult(r => r.Category);
        _ = activeHandle.ThenByResult(r => r.Price, false);
        activeHandle.ThenByResult(r => r.Name).Select(x => new ItemDto(x.Category, x.Name, x.Price));

        spec2.Evaluate(items).Select(x => x.Name).Should().Equal("A1", "A2", "B1", "B2");
    }

    [Fact]
    public void EnableCacheAndWithCacheKey_WorkAfterOrderByResult()
    {
        var spec = new Specification<Item, ItemDto>();
        spec.Query
            .OrderByResult(r => r.Name)
            .EnableCache("ItemsByName", 1)
            .Select(x => new ItemDto(x.Category, x.Name, x.Price));

        spec.CacheEnabled.Should().BeTrue();
        spec.CacheKey.Should().Be("ItemsByName-1");

        var spec2 = new Specification<Item, ItemDto>();
        spec2.Query
            .OrderByResultDescending(r => r.Price, false)
            .WithCacheKey("CustomKey")
            .Select(x => new ItemDto(x.Category, x.Name, x.Price));

        spec2.CacheKey.Should().Be("CustomKey");
    }

    [Fact]
    public void EntityOrderDiscard_DoesNotPoisonSubsequentOrderByResultChain()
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
            .OrderByResult(r => r.Category)
            .ThenByResult(r => r.Name)
            .Select(x => new ItemDto(x.Category, x.Name, x.Price));

        spec.Evaluate(items).Select(x => x.Name).Should().Equal("A1", "A2", "B2");
    }
}
