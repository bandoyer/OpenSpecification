namespace Tests.Builders;

public class Builder_SelectMany
{
    public record Customer(int Id, List<string> FirstName, List<string> LastName);

    [Fact]
    public void DoesNothing_GivenNoSelectMany()
    {
        var spec = new Specification<Customer, string>();

        spec.SelectorMany.Should().BeNull();
    }

    [Fact]
    public void AddsSelectorManyAndReturnsProjectedBuilder_GivenSelectMany()
    {
        Expression<Func<Customer, IEnumerable<string>>> expr = x => x.FirstName;

        var spec = new Specification<Customer, string>();
        var projected = spec.Query
            .SelectMany(expr);

        projected.Should().BeAssignableTo<IProjectedSpecificationBuilder<Customer, string>>();
        projected.Should().NotBeAssignableTo<ISpecificationBuilder<Customer, string>>();
        projected.Specification.Should().BeSameAs(spec);
        spec.SelectorMany.Should().NotBeNull();
        spec.SelectorMany.Should().BeSameAs(expr);
    }

    [Fact]
    public void OverwritesSelectorMany_GivenMultipleSelectMany()
    {
        Expression<Func<Customer, IEnumerable<string>>> expr = x => x.FirstName;

        var spec = new Specification<Customer, string>();
        spec.Query
            .SelectMany(x => x.LastName);
        spec.Query
            .SelectMany(expr);

        spec.SelectorMany.Should().NotBeNull();
        spec.SelectorMany.Should().BeSameAs(expr);
    }

    [Fact]
    public void SelectMany_ThrowsArgumentNullExceptionAtomically_GivenNullBuilderOrSelector()
    {
        ISpecificationBuilder<Customer, string> nullBuilder = null!;
        var spec = new Specification<Customer, string>();
        Expression<Func<Customer, IEnumerable<string>>> existing = x => x.FirstName;
        spec.Query.SelectMany(existing);

        var actNullBuilder = () => nullBuilder.SelectMany(x => x.FirstName);
        var actNullSelector = () => spec.Query.SelectMany(null!);

        actNullBuilder.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        actNullSelector.Should().Throw<ArgumentNullException>().WithParameterName("selector");
        spec.SelectorMany.Should().BeSameAs(existing);
    }
}
