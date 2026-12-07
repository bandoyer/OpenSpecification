namespace Tests.Evaluators;

// #84: the evaluators read IsDistinct, ResultOrderExpressions and IsGrouped through the interfaces, so a
// Specification<T> subclass that re-implements one of them explicitly is evaluated from its own value.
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
}
