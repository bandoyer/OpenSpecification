namespace Tests.Validators;

public class SearchValidatorTests
{
    private static readonly SearchValidator _validator = SearchValidator.Instance;

    public record Customer(int Id, string FirstName, string? LastName);

    [Fact]
    public void ReturnsTrue_GivenEmptySpec()
    {
        var customer = new Customer(1, "FirstName1", "LastName1");

        var spec = new Specification<Customer>();

        var result = _validator.IsValid(customer, spec);

        result.Should().BeTrue();
    }

    [Fact]
    public void ReturnsTrue_GivenNoSearch()
    {
        var customer = new Customer(1, "FirstName1", "LastName1");

        var spec = new Specification<Customer>();
        spec.Query
            .Where(x => x.Id == 1);

        var result = _validator.IsValid(customer, spec);

        result.Should().BeTrue();
    }

    [Fact]
    public void ReturnsTrue_GivenSpecWithSingleSearch_WithValidEntity()
    {
        var customer = new Customer(1, "FirstName1", "LastName1");

        var term = "irst";
        var spec = new Specification<Customer>();
        spec.Query
            .Search(x => x.FirstName, $"%{term}%");

        var result = _validator.IsValid(customer, spec);

        result.Should().BeTrue();
    }

    [Fact]
    public void ReturnsFalse_GivenSpecWithSingleSearch_WithInvalidEntity()
    {
        var customer = new Customer(1, "FirstName1", "LastName1");

        var term = "irstt";
        var spec = new Specification<Customer>();
        spec.Query
            .Search(x => x.FirstName, $"%{term}%");

        var result = _validator.IsValid(customer, spec);

        result.Should().BeFalse();
    }

    [Fact]
    public void ReturnsFalse_GivenSpecWithSingleSearch_WithNullProperty()
    {
        var customer = new Customer(1, "FirstName1", null);

        var term = "irst";
        var spec = new Specification<Customer>();
        spec.Query
            .Search(x => x.LastName, $"%{term}%");

        var result = _validator.IsValid(customer, spec);

        result.Should().BeFalse();
    }

    [Fact]
    public void ReturnsTrue_GivenSpecWithMultipleSearchSameGroup_WithValidEntity()
    {
        var customer = new Customer(1, "FirstName1", "LastName1");

        var term = "irst";
        var spec = new Specification<Customer>();
        spec.Query
            .Search(x => x.FirstName, $"%{term}%")
            .Search(x => x.LastName, $"%{term}%");

        var result = _validator.IsValid(customer, spec);

        result.Should().BeTrue();
    }

    [Fact]
    public void ReturnsFalse_GivenSpecWithMultipleSearchSameGroup_WithInvalidEntity()
    {
        var customer = new Customer(1, "FirstName1", "LastName1");

        var term = "irstt";
        var spec = new Specification<Customer>();
        spec.Query
            .Search(x => x.FirstName, $"%{term}%")
            .Search(x => x.LastName, $"%{term}%");

        var result = _validator.IsValid(customer, spec);

        result.Should().BeFalse();
    }

    [Fact]
    public void ReturnsTrue_GivenSpecWithMultipleSearchDifferentGroup_WithValidEntity()
    {
        var customer = new Customer(1, "FirstName1", "LastName1");

        var term = "Name";
        var spec = new Specification<Customer>();
        spec.Query
            .Search(x => x.FirstName, $"%{term}%", 1)
            .Search(x => x.LastName, $"%{term}%", 2);

        var result = _validator.IsValid(customer, spec);

        result.Should().BeTrue();
    }

    [Fact]
    public void ReturnsFalse_GivenSpecWithMultipleSearchDifferentGroup_WithInvalidEntity()
    {
        var customer = new Customer(1, "FirstName1", "LastName1");

        var term = "irst";
        var spec = new Specification<Customer>();
        spec.Query
            .Search(x => x.FirstName, $"%{term}%", 1)
            .Search(x => x.LastName, $"%{term}%", 2);

        var result = _validator.IsValid(customer, spec);

        result.Should().BeFalse();
    }

    [Fact]
    public void ReturnsTrue_GivenSpecWithMultipleSearchSameGroup_WithNullProperty()
    {
        var customer = new Customer(1, "FirstName1", null);

        var term = "irst";
        var spec = new Specification<Customer>();
        spec.Query
            .Search(x => x.FirstName, $"%{term}%", 1)
            .Search(x => x.LastName, $"%{term}%", 1);

        var result = _validator.IsValid(customer, spec);

        result.Should().BeTrue();
    }

    [Fact]
    public void ReturnsFalse_GivenSpecWithMultipleSearchDifferentGroup_WithNullProperty()
    {
        var customer = new Customer(1, "FirstName1", null);

        var term = "irst";
        var spec = new Specification<Customer>();
        spec.Query
            .Search(x => x.FirstName, $"%{term}%", 1)
            .Search(x => x.LastName, $"%{term}%", 2);

        var result = _validator.IsValid(customer, spec);

        result.Should().BeFalse();
    }

    [Fact]
    public void ReimplementedSearchCriterias_EmptySingleMultiAndClear_HonorsInterface()
    {
        var alpha = new Customer(1, "alpha", "x");
        var gamma = new Customer(3, "gamma", "z");

        var emptyBuilder = new ReimplSearchEmptyBuilderSpec();
        _validator.IsValid(alpha, emptyBuilder).Should().BeFalse();
        _validator.IsValid(gamma, emptyBuilder).Should().BeTrue();
        emptyBuilder.IsSatisfiedBy(gamma).Should().BeTrue();

        var singleBuilder = new ReimplSearchSingleBuilderSpec();
        _validator.IsValid(alpha, singleBuilder).Should().BeFalse();
        _validator.IsValid(gamma, singleBuilder).Should().BeTrue();

        var multiBuilder = new ReimplSearchMultiBuilderSpec();
        _validator.IsValid(alpha, multiBuilder).Should().BeFalse();
        _validator.IsValid(gamma, multiBuilder).Should().BeTrue();

        var clearBuilder = new ReimplSearchClearBuilderSpec();
        _validator.IsValid(alpha, clearBuilder).Should().BeTrue();
        _validator.IsValid(gamma, clearBuilder).Should().BeTrue();
    }

    [Fact]
    public void ThrowsArgumentNullException_GivenNullSpecification()
    {
        var customer = new Customer(1, "FirstName1", "LastName1");

        FluentActions.Invoking(() => _validator.IsValid(customer, null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("specification");
    }

    [Theory]
    [InlineData("[abc")]
    [InlineData("[]")]
    [InlineData("[")]
    public void InvalidSearchPattern_ThrowsUpfront_OnNullPropertyAndShortCircuitedOrOrAnd(string invalidPattern)
    {
        var customer = new Customer(1, "FirstName1", null);

        var single = new Specification<Customer>();
        single.Query.Search(x => x.LastName, invalidPattern);

        var shortCircuitOr = new Specification<Customer>();
        shortCircuitOr.Query.Search(x => x.FirstName, "%First%", 1).Search(x => x.LastName, invalidPattern, 1);

        var shortCircuitAnd = new Specification<Customer>();
        shortCircuitAnd.Query.Search(x => x.FirstName, "%NoMatch%", 1).Search(x => x.LastName, invalidPattern, 2);

        FluentActions.Invoking(() => _validator.IsValid(customer, single)).Should().Throw<InvalidSearchPatternException>();
        FluentActions.Invoking(() => _validator.IsValid(customer, shortCircuitOr)).Should().Throw<InvalidSearchPatternException>();
        FluentActions.Invoking(() => _validator.IsValid(customer, shortCircuitAnd)).Should().Throw<InvalidSearchPatternException>();
    }

    private sealed class ReimplSearchEmptyBuilderSpec : Specification<Customer>, ISpecification<Customer>
    {
        IEnumerable<SearchExpressionInfo<Customer>> ISpecification<Customer>.SearchCriterias =>
            [new(x => x.FirstName, "%gam%")];
    }

    private sealed class ReimplSearchSingleBuilderSpec : Specification<Customer>, ISpecification<Customer>
    {
        public ReimplSearchSingleBuilderSpec() => Query.Search(x => x.FirstName, "%alp%");
        IEnumerable<SearchExpressionInfo<Customer>> ISpecification<Customer>.SearchCriterias =>
            [new(x => x.FirstName, "%gam%")];
    }

    private sealed class ReimplSearchMultiBuilderSpec : Specification<Customer>, ISpecification<Customer>
    {
        public ReimplSearchMultiBuilderSpec() => Query.Search(x => x.FirstName, "%alp%", 1).Search(x => x.LastName, "%x%", 2);
        IEnumerable<SearchExpressionInfo<Customer>> ISpecification<Customer>.SearchCriterias =>
            [new(x => x.FirstName, "%gam%")];
    }

    private sealed class ReimplSearchClearBuilderSpec : Specification<Customer>, ISpecification<Customer>
    {
        public ReimplSearchClearBuilderSpec() => Query.Search(x => x.FirstName, "%alp%");
        IEnumerable<SearchExpressionInfo<Customer>> ISpecification<Customer>.SearchCriterias => [];
    }
}
