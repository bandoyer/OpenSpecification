namespace Tests.Validators;

public class WhereValidatorTests
{
    private static readonly WhereValidator _validator = WhereValidator.Instance;

    public record Customer(int Id, string Name);

    [Fact]
    public void ReturnsTrue_GivenEmptySpec()
    {
        var customer = new Customer(1, "Customer1");

        var spec = new Specification<Customer>();

        var result = _validator.IsValid(customer, spec);

        result.Should().BeTrue();
    }

    [Fact]
    public void ReturnsTrue_GivenSpecWithSingleWhere_WithValidEntity()
    {
        var customer = new Customer(1, "Customer1");

        var spec = new Specification<Customer>();
        spec.Query
            .Where(x => x.Id == 1);

        var result = _validator.IsValid(customer, spec);

        result.Should().BeTrue();
    }

    [Fact]
    public void ReturnsFalse_GivenSpecWithSingleWhere_WithInvalidEntity()
    {
        var customer = new Customer(1, "Customer1");

        var spec = new Specification<Customer>();
        spec.Query
            .Where(x => x.Id == 2);

        var result = _validator.IsValid(customer, spec);

        result.Should().BeFalse();
    }

    [Fact]
    public void ReturnsTrue_GivenSpecWithMultipleWhere_WithValidEntity()
    {
        var customer = new Customer(1, "Customer1");

        var spec = new Specification<Customer>();
        spec.Query
            .Where(x => x.Id == 1)
            .Where(x => x.Name == "Customer1");

        var result = _validator.IsValid(customer, spec);

        result.Should().BeTrue();
    }

    [Fact]
    public void ReturnsFalse_GivenSpecWithMultipleWhere_WithSingleInvalidValue()
    {
        var customer = new Customer(1, "Customer1");

        var spec = new Specification<Customer>();
        spec.Query
            .Where(x => x.Id == 2)
            .Where(x => x.Name == "Customer1");

        var result = _validator.IsValid(customer, spec);

        result.Should().BeFalse();
    }

    [Fact]
    public void ReturnsFalse_GivenSpecWithMultipleWhere_WithAllInvalidValues()
    {
        var customer = new Customer(1, "Customer1");

        var spec = new Specification<Customer>();
        spec.Query
            .Where(x => x.Id == 2)
            .Where(x => x.Name == "Customer2");

        var result = _validator.IsValid(customer, spec);

        result.Should().BeFalse();
    }

    [Fact]
    public void ReimplementedWhereExpressions_EmptySingleMultiAndClear_HonorsInterface()
    {
        var first = new Customer(1, "A");
        var third = new Customer(3, "C");

        var emptyBuilder = new ReimplWhereEmptyBuilderSpec();
        _validator.IsValid(first, emptyBuilder).Should().BeFalse();
        _validator.IsValid(third, emptyBuilder).Should().BeTrue();
        emptyBuilder.IsSatisfiedBy(third).Should().BeTrue();

        var singleBuilder = new ReimplWhereSingleBuilderSpec();
        _validator.IsValid(first, singleBuilder).Should().BeFalse();
        _validator.IsValid(third, singleBuilder).Should().BeTrue();

        var multiBuilder = new ReimplWhereMultiBuilderSpec();
        _validator.IsValid(first, multiBuilder).Should().BeFalse();
        _validator.IsValid(third, multiBuilder).Should().BeTrue();

        var clearBuilder = new ReimplWhereClearBuilderSpec();
        _validator.IsValid(first, clearBuilder).Should().BeTrue();
        _validator.IsValid(third, clearBuilder).Should().BeTrue();
    }

    [Fact]
    public void ThrowsArgumentNullException_GivenNullSpecification()
    {
        var customer = new Customer(1, "Customer1");

        FluentActions.Invoking(() => _validator.IsValid(customer, null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("specification");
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
}
