namespace Tests.Evaluators;

public class WhereEvaluatorCustomSpecTests
{
    private static readonly WhereEvaluator _evaluator = WhereEvaluator.Instance;

    public record Customer(int Id);

    [Fact]
    public void Filters_GivenSingleWhereExpression()
    {
        List<Customer> input = [new(1), new(2), new(3), new(4), new(5)];
        List<Customer> expected = [new(4), new(5)];

        var spec = Substitute.For<ISpecification<Customer>>();
        spec.WhereExpressions.Returns(
        [
            new WhereExpressionInfo<Customer>(x => x.Id > 3)
        ]);

        Assert(spec, input, expected);
    }

    [Fact]
    public void Filters_GivenMultipleWhereExpressions()
    {
        List<Customer> input = [new(1), new(2), new(3), new(4), new(5)];
        List<Customer> expected = [new(4)];

        var spec = Substitute.For<ISpecification<Customer>>();
        spec.WhereExpressions.Returns(
        [
            new WhereExpressionInfo<Customer>(x => x.Id > 3),
            new WhereExpressionInfo<Customer>(x => x.Id < 5)
        ]);

        Assert(spec, input, expected);
    }

    [Fact]
    public void DoesNotFilter_GivenNoWhereExpression()
    {
        List<Customer> input = [new(1), new(2), new(3), new(4), new(5)];
        List<Customer> expected = [new(1), new(2), new(3), new(4), new(5)];

        var spec = Substitute.For<ISpecification<Customer>>();

        Assert(spec, input, expected);
    }

    [Fact]
    public void DoesNotFilter_GivenNullWhereExpressions()
    {
        List<Customer> input = [new(1), new(2), new(3)];

        var custom = Substitute.For<ISpecification<Customer>>();
        custom.WhereExpressions.Returns((IEnumerable<WhereExpressionInfo<Customer>>)null!);

        Assert(custom, input, input);
        Assert(new ReimplNullWhereSpec(), input, input);
    }

    private sealed class ReimplNullWhereSpec : Specification<Customer>, ISpecification<Customer>
    {
        IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions => null!;
    }

    private static void Assert<T>(ISpecification<T> spec, List<T> input, List<T> expected) where T : class
    {
        var actualForIEnumerable = _evaluator.Evaluate(input, spec);
        actualForIEnumerable.Should().NotBeNull();
        actualForIEnumerable.Should().Equal(expected);

        var actualForIQueryable = _evaluator.GetQuery(input.AsQueryable(), spec);
        actualForIQueryable.Should().NotBeNull();
        actualForIQueryable.Should().Equal(expected);
    }
}
