using System.Linq.Expressions;

namespace Tests.Evaluators;

public class ParameterReplacerVisitorTests
{
    [Fact]
    public void ReturnsExpressionWithReplacedParameter()
    {
        Expression<Func<int, decimal, bool>> expected = (y, z) => y == 1;

        Expression<Func<int, decimal, bool>> expression = (x, z) => x == 1;
        var oldParameter = expression.Parameters[0];
        var newExpression = Expression.Parameter(typeof(int), "y");

        var visitor = new ParameterReplacerVisitor(oldParameter, newExpression);
        var result = visitor.Visit(expression);

        result.ToString().Should().Be(expected.ToString());
    }

    [Fact]
    public void Constructor_ThrowsArgumentNullException_GivenNullArguments()
    {
        var oldParameter = Expression.Parameter(typeof(int), "x");
        var newExpression = Expression.Parameter(typeof(int), "y");

        FluentActions.Invoking(() => new ParameterReplacerVisitor(null!, newExpression))
            .Should().Throw<ArgumentNullException>().WithParameterName("oldParameter");
        FluentActions.Invoking(() => new ParameterReplacerVisitor(oldParameter, null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("newExpression");
    }
}
