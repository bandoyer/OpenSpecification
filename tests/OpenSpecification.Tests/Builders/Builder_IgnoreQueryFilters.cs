namespace Tests.Builders;

public class Builder_IgnoreQueryFilters
{
    public record Customer(int Id, string Name);

    [Fact]
    public void DoesNothing_GivenNoIgnoreQueryFilters()
    {
        var spec1 = new Specification<Customer>();
        var spec2 = new Specification<Customer, string>();

        spec1.IgnoreQueryFilters.Should().Be(false);
        spec2.IgnoreQueryFilters.Should().Be(false);
    }

    [Fact]
    public void DoesNothing_GivenIgnoreQueryFiltersWithFalseCondition()
    {
        var spec1 = new Specification<Customer>();
        spec1.Query
            .IgnoreQueryFilters(false);

        var spec2 = new Specification<Customer, string>();
        spec2.Query
            .IgnoreQueryFilters(false);

        spec1.IgnoreQueryFilters.Should().Be(false);
        spec2.IgnoreQueryFilters.Should().Be(false);
    }

    [Fact]
    public void SetsIgnoreQueryFilters_GivenIgnoreQueryFilters()
    {
        var spec1 = new Specification<Customer>();
        spec1.Query
            .IgnoreQueryFilters();

        var spec2 = new Specification<Customer, string>();
        spec2.Query
            .IgnoreQueryFilters();

        spec1.IgnoreQueryFilters.Should().Be(true);
        spec2.IgnoreQueryFilters.Should().Be(true);
    }

    [Fact]
    public void IgnoredQueryFilters_IsEmptyByDefault()
    {
        var spec1 = new Specification<Customer>();
        var spec2 = new Specification<Customer, string>();

        spec1.IgnoredQueryFilters.Should().BeSameAs(Enumerable.Empty<string>());
        spec2.IgnoredQueryFilters.Should().BeSameAs(Enumerable.Empty<string>());
        ((IIgnoredQueryFiltersSpecification)spec1).IgnoredQueryFilters.Should().BeSameAs(Enumerable.Empty<string>());
    }

    [Fact]
    public void AddsSingleNamedFilterKey_WithoutSettingIgnoreQueryFiltersFlag()
    {
        var spec1 = new Specification<Customer>();
        spec1.Query.IgnoreQueryFilters("SoftDelete");

        var spec2 = new Specification<Customer, string>();
        spec2.Query.IgnoreQueryFilters("SoftDelete");

        spec1.IgnoreQueryFilters.Should().BeFalse();
        spec1.IgnoredQueryFilters.Should().Equal("SoftDelete");
        spec2.IgnoreQueryFilters.Should().BeFalse();
        spec2.IgnoredQueryFilters.Should().Equal("SoftDelete");
    }

    [Fact]
    public void AddsMultipleAndChainedFilterKeys_DeduplicatingOrdinalInInsertionOrder()
    {
        var spec1 = new Specification<Customer>();
        spec1.Query
            .IgnoreQueryFilters("SoftDelete", "MultiTenant", "SoftDelete")
            .IgnoreQueryFilters("MultiTenant", "softdelete");

        var spec2 = new Specification<Customer, string>();
        spec2.Query
            .IgnoreQueryFilters(["SoftDelete"])
            .IgnoreQueryFilters(true, "MultiTenant", "SoftDelete");

        spec1.IgnoreQueryFilters.Should().BeFalse();
        spec1.IgnoredQueryFilters.Should().Equal("SoftDelete", "MultiTenant", "softdelete");

        spec2.IgnoreQueryFilters.Should().BeFalse();
        spec2.IgnoredQueryFilters.Should().Equal("SoftDelete", "MultiTenant");
    }

    [Fact]
    public void DoesNothing_GivenEmptyArrayOrFalseCondition()
    {
        var spec1 = new Specification<Customer>();
        spec1.Query
            .IgnoreQueryFilters(Array.Empty<string>())
            .IgnoreQueryFilters(true, Array.Empty<string>())
            .IgnoreQueryFilters(false, "SoftDelete")
            .IgnoreQueryFilters(false, (string[])null!)
            .IgnoreQueryFilters(false, "", "   ");

        var spec2 = new Specification<Customer, string>();
        spec2.Query
            .IgnoreQueryFilters(Array.Empty<string>())
            .IgnoreQueryFilters(true, Array.Empty<string>())
            .IgnoreQueryFilters(false, "SoftDelete")
            .IgnoreQueryFilters(false, (string[])null!)
            .IgnoreQueryFilters(false, "", "   ");

        spec1.IgnoreQueryFilters.Should().BeFalse();
        spec1.IgnoredQueryFilters.Should().BeEmpty();
        spec2.IgnoreQueryFilters.Should().BeFalse();
        spec2.IgnoredQueryFilters.Should().BeEmpty();
    }

    [Fact]
    public void ThrowsArgumentNullException_GivenNullFilterKeysWhenConditionIsTrue()
    {
        var spec1 = new Specification<Customer>();
        spec1.Query.IgnoreQueryFilters("Existing");

        Action act1 = () => spec1.Query.IgnoreQueryFilters((string[])null!);
        Action act2 = () => spec1.Query.IgnoreQueryFilters(true, (string[])null!);

        act1.Should().Throw<ArgumentNullException>().WithParameterName("filterKeys");
        act2.Should().Throw<ArgumentNullException>().WithParameterName("filterKeys");
        spec1.IgnoredQueryFilters.Should().Equal("Existing");

        var spec2 = new Specification<Customer, string>();
        Action act3 = () => spec2.Query.IgnoreQueryFilters((string[])null!);
        Action act4 = () => spec2.Query.IgnoreQueryFilters(true, (string[])null!);

        act3.Should().Throw<ArgumentNullException>().WithParameterName("filterKeys");
        act4.Should().Throw<ArgumentNullException>().WithParameterName("filterKeys");
        spec2.IgnoredQueryFilters.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ThrowsArgumentExceptionAtomically_GivenInvalidFilterKeyElement(string? badKey)
    {
        var spec1 = new Specification<Customer>();
        Action act1 = () => spec1.Query.IgnoreQueryFilters("SoftDelete", badKey!);

        act1.Should().Throw<ArgumentException>().WithParameterName("filterKeys");
        spec1.IgnoredQueryFilters.Should().BeEmpty();
        spec1.IgnoreQueryFilters.Should().BeFalse();

        var spec2 = new Specification<Customer, string>();
        Action act2 = () => spec2.Query.IgnoreQueryFilters(true, "SoftDelete", badKey!);

        act2.Should().Throw<ArgumentException>().WithParameterName("filterKeys");
        spec2.IgnoredQueryFilters.Should().BeEmpty();
        spec2.IgnoreQueryFilters.Should().BeFalse();
    }

    [Fact]
    public void PreservesBothFlagAndNamedKeys_WhenCombinedInEitherOrder()
    {
        var spec1 = new Specification<Customer>();
        spec1.Query.IgnoreQueryFilters("SoftDelete").IgnoreQueryFilters();

        var spec2 = new Specification<Customer>();
        spec2.Query.IgnoreQueryFilters().IgnoreQueryFilters("SoftDelete");

        spec1.IgnoreQueryFilters.Should().BeTrue();
        spec1.IgnoredQueryFilters.Should().Equal("SoftDelete");
        spec2.IgnoreQueryFilters.Should().BeTrue();
        spec2.IgnoredQueryFilters.Should().Equal("SoftDelete");
    }

    [Fact]
    public void InMemoryEvaluate_TreatsNamedIgnoreQueryFiltersAsNoOp()
    {
        var spec = new Specification<Customer>();
        spec.Query
            .Where(x => x.Id > 1)
            .IgnoreQueryFilters("SoftDelete", "MultiTenant");

        var results = spec.Evaluate([new Customer(1, "A"), new Customer(2, "B"), new Customer(3, "C")]).ToList();

        results.Should().Equal(new Customer(2, "B"), new Customer(3, "C"));
    }
}
