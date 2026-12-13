namespace Tests.Evaluators;

public class OrderEvaluatorTests
{
    private static readonly OrderEvaluator _evaluator = OrderEvaluator.Instance;

    public record Customer(int Id, string? Name = null, int Rank = 0);

    [Fact]
    public void AppliesTo_MatchesFullOnly()
    {
        _evaluator.AppliesTo(SpecificationEvaluationStage.Full).Should().BeTrue();
        _evaluator.AppliesTo(SpecificationEvaluationStage.CriteriaOnly).Should().BeFalse();
        _evaluator.AppliesTo(SpecificationEvaluationStage.ProjectionInput).Should().BeFalse();
        _evaluator.AppliesTo((SpecificationEvaluationStage)99).Should().BeFalse();
    }

    [Fact]
    public void ThrowsDuplicateOrderChainException_GivenMultipleOrderByChains()
    {
        List<Customer> input = [new(3), new(1), new(2), new(5), new(4)];
        List<Customer> expected = [new(1), new(2), new(3), new(4), new(5)];

        var spec = new Specification<Customer>();
        spec.Query
            .OrderBy(x => x.Id)
            .OrderBy(x => x.Name);

        var sut1 = new Action(() => _evaluator.Evaluate(input, spec));
        var sut2 = new Action(() => _evaluator.GetQuery(input.AsQueryable(), spec));

        sut1.Should().Throw<DuplicateOrderChainException>();
        sut2.Should().Throw<DuplicateOrderChainException>();
    }

    [Fact]
    public void ThrowsDuplicateOrderChainException_GivenMultipleOrderByDescendingChains()
    {
        List<Customer> input = [new(3), new(1), new(2), new(5), new(4)];
        List<Customer> expected = [new(1), new(2), new(3), new(4), new(5)];

        var spec = new Specification<Customer>();
        spec.Query
            .OrderByDescending(x => x.Id)
            .OrderByDescending(x => x.Name);

        var sut1 = new Action(() => _evaluator.Evaluate(input, spec));
        var sut2 = new Action(() => _evaluator.GetQuery(input.AsQueryable(), spec));

        sut1.Should().Throw<DuplicateOrderChainException>();
        sut2.Should().Throw<DuplicateOrderChainException>();
    }

    [Fact]
    public void OrdersItemsAscending_GivenOrderBy()
    {
        List<Customer> input = [new(3), new(1), new(2), new(5), new(4)];
        List<Customer> expected = [new(1), new(2), new(3), new(4), new(5)];

        var spec = new Specification<Customer>();
        spec.Query
            .OrderBy(x => x.Id);

        Assert(spec, input, expected);
    }

    [Fact]
    public void OrdersItemsDescending_GivenOrderByDescending()
    {
        List<Customer> input = [new(3), new(1), new(2), new(5), new(4)];
        List<Customer> expected = [new(5), new(4), new(3), new(2), new(1)];

        var spec = new Specification<Customer>();
        spec.Query
            .OrderByDescending(x => x.Id);

        Assert(spec, input, expected);
    }

    [Theory]
    [InlineData(OrderTypeEnum.ThenBy)]
    [InlineData(OrderTypeEnum.ThenByDescending)]
    public void ThrowsArgumentException_GivenSingleClauseThenBy(OrderTypeEnum orderType)
    {
        List<Customer> input = [new(3), new(1), new(2), new(5), new(4)];

        var spec = new Specification<Customer>();
        spec.Add(OrderExpressionInfo<Customer>.Create(x => x.Id, orderType));

        const string expected = "Specification 'Specification<Customer>' starts its OrderExpressions with ThenBy or ThenByDescending. " +
            "An order chain needs a leading OrderBy or OrderByDescending step before any ThenBy or ThenByDescending step.*";

        FluentActions.Invoking(() => _evaluator.Evaluate(input, spec))
            .Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException))
            .WithParameterName("specification")
            .WithMessage(expected);
        FluentActions.Invoking(() => _evaluator.GetQuery(input.AsQueryable(), spec))
            .Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException))
            .WithParameterName("specification")
            .WithMessage(expected);
    }

    [Fact]
    public void ThrowsArgumentException_GivenTwoClauseChainStartingWithThenBy()
    {
        List<Customer> input = [new(3, "c"), new(1, "b"), new(1, "a")];

        var spec = new Specification<Customer>();
        spec.Add(OrderExpressionInfo<Customer>.Create(x => x.Id, OrderTypeEnum.ThenBy));
        spec.Add(OrderExpressionInfo<Customer>.Create(x => x.Name, OrderTypeEnum.OrderBy));

        FluentActions.Invoking(() => _evaluator.Evaluate(input, spec))
            .Should().Throw<ArgumentException>().WithParameterName("specification");
        FluentActions.Invoking(() => _evaluator.GetQuery(input.AsQueryable(), spec))
            .Should().Throw<ArgumentException>().WithParameterName("specification");
    }

    [Fact]
    public void OrdersItems_GivenThreeClauseOrderChain()
    {
        List<Customer> input =
        [
            new(2, "a", 1),
            new(1, "b", 1),
            new(1, "a", 1),
            new(1, "a", 3),
            new(1, "a", 2),
            new(2, "b", 1),
        ];
        List<Customer> expected =
        [
            new(1, "a", 3),
            new(1, "a", 2),
            new(1, "a", 1),
            new(1, "b", 1),
            new(2, "a", 1),
            new(2, "b", 1),
        ];

        var spec = new Specification<Customer>();
        spec.Query
            .OrderBy(x => x.Id)
            .ThenBy(x => x.Name)
            .ThenByDescending(x => x.Rank);

        Assert(spec, input, expected);
    }

    [Fact]
    public void OrdersItems_GivenOrderByThenBy()
    {
        List<Customer> input = [new(3, "c"), new(1, "b"), new(1, "a")];
        List<Customer> expected = [new(1, "a"), new(1, "b"), new(3, "c")];

        var spec = new Specification<Customer>();
        spec.Query
            .OrderBy(x => x.Id)
            .ThenBy(x => x.Name);

        Assert(spec, input, expected);
    }

    [Fact]
    public void OrdersItems_GivenOrderByThenByDescending()
    {
        List<Customer> input = [new(3, "c"), new(1, "a"), new(1, "b")];
        List<Customer> expected = [new(1, "b"), new(1, "a"), new(3, "c")];

        var spec = new Specification<Customer>();
        spec.Query
            .OrderBy(x => x.Id)
            .ThenByDescending(x => x.Name);

        Assert(spec, input, expected);
    }

    [Fact]
    public void OrdersItems_GivenOrderByDescendingThenBy()
    {
        List<Customer> input = [new(1, "b"), new(1, "a"), new(3, "c")];
        List<Customer> expected = [new(3, "c"), new(1, "a"), new(1, "b")];

        var spec = new Specification<Customer>();
        spec.Query
            .OrderByDescending(x => x.Id)
            .ThenBy(x => x.Name);

        Assert(spec, input, expected);
    }

    [Fact]
    public void OrdersItems_GivenOrderByDescendingThenByDescending()
    {
        List<Customer> input = [new(1, "a"), new(1, "b"), new(3, "c")];
        List<Customer> expected = [new(3, "c"), new(1, "b"), new(1, "a")];

        var spec = new Specification<Customer>();
        spec.Query
            .OrderByDescending(x => x.Id)
            .ThenByDescending(x => x.Name);

        Assert(spec, input, expected);
    }

    [Fact]
    public void DoesNotOrder_GivenNoOrder()
    {
        List<Customer> input = [new(3), new(1), new(2), new(5), new(4)];
        List<Customer> expected = [new(3), new(1), new(2), new(5), new(4)];
        var spec = new Specification<Customer>();

        Assert(spec, input, expected);
    }

    [Fact]
    public void GetQuery_AddsNoConvertToObject_GivenValueTypeKeys()
    {
        List<Customer> input = [new(3, "c"), new(1, "b"), new(1, "a")];

        var spec = new Specification<Customer>();
        spec.Query
            .OrderBy(x => x.Id)
            .ThenByDescending(x => x.Id);

        var query = _evaluator.GetQuery(input.AsQueryable(), spec);

        ObjectConvertFinder.Find(query.Expression).Should().BeFalse();
    }

    private sealed class ObjectConvertFinder : ExpressionVisitor
    {
        private bool _found;

        public static bool Find(Expression expression)
        {
            var finder = new ObjectConvertFinder();
            finder.Visit(expression);
            return finder._found;
        }

        protected override Expression VisitUnary(UnaryExpression node)
        {
            _found |= node.NodeType is ExpressionType.Convert or ExpressionType.ConvertChecked && node.Type == typeof(object);
            return base.VisitUnary(node);
        }
    }

    [Fact]
    public void CustomOrderExpressions_OrderBothQueryKinds()
    {
        List<Customer> input = [new(1, "a"), new(2, "b"), new(3, "c")];
        Assert(CustomOrder(OrderTypeEnum.OrderByDescending), input, [input[2], input[1], input[0]]);
    }

    [Fact]
    public void CustomOrderExpressions_LeadingThenBy_ThrowsArgumentException()
    {
        List<Customer> input = [new(1, "a"), new(2, "b")];
        var spec = CustomOrder(OrderTypeEnum.ThenBy);

        FluentActions.Invoking(() => _evaluator.Evaluate(input, spec))
            .Should().Throw<ArgumentException>().WithParameterName("specification");
        FluentActions.Invoking(() => _evaluator.GetQuery(input.AsQueryable(), spec))
            .Should().Throw<ArgumentException>().WithParameterName("specification");
    }

    [Fact]
    public void CustomOrderExpressions_DuplicatePrimary_ThrowsDuplicateOrderChainException()
    {
        List<Customer> input = [new(1, "a"), new(2, "b")];
        var spec = CustomOrder(OrderTypeEnum.OrderBy, OrderTypeEnum.OrderBy);

        FluentActions.Invoking(() => _evaluator.Evaluate(input, spec))
            .Should().Throw<DuplicateOrderChainException>();
        FluentActions.Invoking(() => _evaluator.GetQuery(input.AsQueryable(), spec))
            .Should().Throw<DuplicateOrderChainException>();
    }

    [Fact]
    public void NullOrderExpressions_OnCustomSpec_ReturnsSourceUnchanged()
    {
        List<Customer> input = [new(2, "b"), new(1, "a")];

        var custom = Substitute.For<ISpecification<Customer>>();
        custom.OrderExpressions.Returns((IEnumerable<OrderExpressionInfo<Customer>>)null!);

        _evaluator.Evaluate(input, custom).Should().Equal(input);
        _evaluator.GetQuery(input.AsQueryable(), custom).Should().Equal(input);
    }

    private static ISpecification<Customer> CustomOrder(params OrderTypeEnum[] steps)
    {
        var spec = Substitute.For<ISpecification<Customer>>();
        spec.OrderExpressions.Returns(steps.Select(s => OrderExpressionInfo<Customer>.Create(c => c.Id, s)));
        return spec;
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
