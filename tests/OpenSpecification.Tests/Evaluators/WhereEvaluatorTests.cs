namespace Tests.Evaluators;

public class WhereEvaluatorTests
{
    private static readonly WhereEvaluator _evaluator = WhereEvaluator.Instance;

    public record Customer(int Id);

    [Fact]
    public void AppliesTo_MatchesAllThreeStagesOnly()
    {
        _evaluator.AppliesTo(SpecificationEvaluationStage.Full).Should().BeTrue();
        _evaluator.AppliesTo(SpecificationEvaluationStage.CriteriaOnly).Should().BeTrue();
        _evaluator.AppliesTo(SpecificationEvaluationStage.ProjectionInput).Should().BeTrue();
        _evaluator.AppliesTo((SpecificationEvaluationStage)99).Should().BeFalse();
    }

    [Fact]
    public void Filters_GivenSingleWhereExpression()
    {
        List<Customer> input = [new(1), new(2), new(3), new(4), new(5)];
        List<Customer> expected = [new(4), new(5)];

        var spec = new Specification<Customer>();
        spec.Query
            .Where(x => x.Id > 3);

        Assert(spec, input, expected);
    }

    [Fact]
    public void Filters_GivenMultipleWhereExpressions()
    {
        List<Customer> input = [new(1), new(2), new(3), new(4), new(5)];
        List<Customer> expected = [new(4)];

        var spec = new Specification<Customer>();
        spec.Query
            .Where(x => x.Id > 3)
            .Where(x => x.Id < 5);

        Assert(spec, input, expected);
    }

    [Fact]
    public void DoesNotFilter_GivenNoWhereExpression()
    {
        List<Customer> input = [new(1), new(2), new(3), new(4), new(5)];
        List<Customer> expected = [new(1), new(2), new(3), new(4), new(5)];

        var spec = new Specification<Customer>();

        Assert(spec, input, expected);
    }

    [Fact]
    public void ReimplementedWhereExpressions_EmptySingleMultiAndClear_HonorsInterface()
    {
        List<Customer> input = [new(1), new(2), new(3)];

        Assert(new ReimplWhereEmptyBuilderSpec(), input, [new(3)]);
        Assert(new ReimplWhereSingleBuilderSpec(), input, [new(3)]);
        Assert(new ReimplWhereMultiBuilderSpec(), input, [new(3)]);
        Assert(new ReimplWhereClearBuilderSpec(), input, input);
    }

    private sealed class ReimplWhereEmptyBuilderSpec : Specification<Customer>, ISpecification<Customer>
    {
        IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions => [new(x => x.Id == 3)];
    }

    private sealed class ReimplWhereSingleBuilderSpec : Specification<Customer>, ISpecification<Customer>
    {
        public ReimplWhereSingleBuilderSpec() => Query.Where(x => x.Id == 1);
        IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions => [new(x => x.Id == 3)];
    }

    private sealed class ReimplWhereMultiBuilderSpec : Specification<Customer>, ISpecification<Customer>
    {
        public ReimplWhereMultiBuilderSpec() => Query.Where(x => x.Id >= 1).Where(x => x.Id <= 2);
        IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions => [new(x => x.Id == 3)];
    }

    private sealed class ReimplWhereClearBuilderSpec : Specification<Customer>, ISpecification<Customer>
    {
        public ReimplWhereClearBuilderSpec() => Query.Where(x => x.Id == 1);
        IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions => [];
    }

    private static void Assert<T>(Specification<T> spec, List<T> input, List<T> expected) where T : class
    {
        var actualForIEnumerable = _evaluator.Evaluate(input, spec);
        actualForIEnumerable.Should().NotBeNull();
        actualForIEnumerable.Should().Equal(expected);

        var actualForIQueryable = _evaluator.GetQuery(input.AsQueryable(), spec);
        actualForIQueryable.Should().NotBeNull();
        actualForIQueryable.Should().Equal(expected);
    }
}
