namespace Tests.Expressions;

public class OrderExpressionInfoTests
{
    public record Customer(int Id, string Name);

    [Fact]
    public void Create_ThrowsArgumentNullException_GivenNullExpression()
    {
        var sut = () => OrderExpressionInfo<Customer>.Create<int>(null!, OrderTypeEnum.OrderBy);

        sut.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");
    }

    [Fact]
    public void Create_KeepsTypedKeySelector_GivenValueTypeKey()
    {
        Expression<Func<Customer, int>> expr = x => x.Id;

        var sut = OrderExpressionInfo<Customer>.Create(expr, OrderTypeEnum.ThenByDescending);

        sut.KeySelector.Should().BeSameAs(expr);
        sut.KeySelector.ReturnType.Should().Be(typeof(int));
        sut.OrderType.Should().Be(OrderTypeEnum.ThenByDescending);
    }

    [Theory]
    [InlineData((OrderTypeEnum)0)]
    [InlineData((OrderTypeEnum)5)]
    [InlineData((OrderTypeEnum)(-1))]
    [InlineData((OrderTypeEnum)int.MaxValue)]
    public void Create_ThrowsArgumentOutOfRangeException_GivenUndefinedOrderTypeEnum(OrderTypeEnum invalidOrderType)
    {
        var sut = () => OrderExpressionInfo<Customer>.Create(x => x.Id, invalidOrderType);

        sut.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("orderType");
    }

    [Fact]
    public void Create_ThrowsArgumentNullExceptionBeforeArgumentOutOfRangeException_GivenNullSelectorAndInvalidOrderType()
    {
        var sut = () => OrderExpressionInfo<Customer>.Create<int>(null!, (OrderTypeEnum)999);

        sut.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");
    }
}
