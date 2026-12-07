namespace Tests.Expressions;

public class IncludeExpressionInfoTests
{
    public record Customer(int Id, Address Address, List<Order> Orders);
    public record Address(int Id, City City);
    public record City(int Id);
    public record Order(int Id, List<OrderItem> Items);
    public record OrderItem(int Id);

    [Fact]
    public void Factories_ThrowArgumentNullException_GivenNullExpression()
    {
        var include = () => IncludeExpressionInfo<Customer>.Include<Address>(null!);
        include.Should().Throw<ArgumentNullException>().WithParameterName("expression");

        var thenInclude = () => IncludeExpressionInfo<Customer>.ThenInclude<Address, City>(null!);
        thenInclude.Should().Throw<ArgumentNullException>().WithParameterName("expression");

        var thenIncludeAfterEnumerable = () => IncludeExpressionInfo<Customer>.ThenIncludeAfterEnumerable<Order, List<OrderItem>>(null!);
        thenIncludeAfterEnumerable.Should().Throw<ArgumentNullException>().WithParameterName("expression");
    }

    [Fact]
    public void Include_SetsExpectedMetadata()
    {
        Expression<Func<Customer, Address>> expr = x => x.Address;

        var sut = IncludeExpressionInfo<Customer>.Include(expr);

        sut.Type.Should().Be(IncludeTypeEnum.Include);
        sut.LambdaExpression.Should().BeSameAs(expr);
        sut.PreviousPropertyType.Should().BeNull();
    }

    [Fact]
    public void ThenInclude_SetsExpectedMetadata()
    {
        Expression<Func<Address, City>> expr = x => x.City;

        var sut = IncludeExpressionInfo<Customer>.ThenInclude(expr);

        sut.Type.Should().Be(IncludeTypeEnum.ThenInclude);
        sut.LambdaExpression.Should().BeSameAs(expr);
        sut.PreviousPropertyType.Should().Be(typeof(Address));
    }

    [Fact]
    public void ThenIncludeAfterEnumerable_SetsExpectedMetadata()
    {
        Expression<Func<Order, List<OrderItem>>> expr = x => x.Items;

        var sut = IncludeExpressionInfo<Customer>.ThenIncludeAfterEnumerable(expr);

        sut.Type.Should().Be(IncludeTypeEnum.ThenInclude);
        sut.LambdaExpression.Should().BeSameAs(expr);
        sut.PreviousPropertyType.Should().Be(typeof(IEnumerable<Order>));
    }

    [Fact]
    public void IncludeExpressionInfo_IsAbstractWithNoPublicConstructors()
    {
        typeof(IncludeExpressionInfo<Customer>).IsAbstract.Should().BeTrue();
        typeof(IncludeExpressionInfo<Customer>).GetConstructors().Should().BeEmpty();
        typeof(Specification<>).Assembly.GetType("OpenSpecification.IncludeExpressionInfo").Should().BeNull();
    }
}
