namespace Tests.Builders;

public class Builder_Skip
{
    public record Customer(int Id, string Name);

    [Fact]
    public void DoesNothing_GivenNoSkip()
    {
        var spec1 = new Specification<Customer>();
        var spec2 = new Specification<Customer, string>();

        spec1.Skip.Should().Be(-1);
        spec2.Skip.Should().Be(-1);
    }

    [Fact]
    public void DoesNothing_GivenSkipWithFalseCondition()
    {
        var skip = 1;

        var spec1 = new Specification<Customer>();
        spec1.Query
            .Skip(skip, false);

        var spec2 = new Specification<Customer, string>();
        spec2.Query
            .Skip(skip, false);

        spec1.Skip.Should().Be(-1);
        spec2.Skip.Should().Be(-1);
    }

    [Fact]
    public void SetsSkip_GivenSkip()
    {
        var skip = 1;

        var spec1 = new Specification<Customer>();
        spec1.Query
            .Skip(skip);

        var spec2 = new Specification<Customer, string>();
        spec2.Query
            .Skip(skip);

        spec1.Skip.Should().Be(skip);
        spec2.Skip.Should().Be(skip);
    }

    [Fact]
    public void ThrowsDuplicateSkipException_GivenNewSkip()
    {
        var skip = 1;
        var skipNew = 2;

        var spec1 = new Specification<Customer>();
        var sut1 = () => spec1.Query
            .Skip(skip)
            .Skip(skipNew);

        var spec2 = new Specification<Customer, string>();
        var sut2 = () => spec2.Query
            .Skip(skip)
            .Skip(skipNew);

        sut1.Should().Throw<DuplicateSkipException>();
        sut2.Should().Throw<DuplicateSkipException>();
    }

    [Fact]
    public void ThrowsDuplicateSkipException_GivenZeroSkip()
    {
        var spec = new Specification<Customer>();
        spec.Query.Skip(0);
        FluentActions.Invoking(() => spec.Query.Skip(-1))
            .Should().Throw<ArgumentOutOfRangeException>().WithParameterName("skip");
        FluentActions.Invoking(() => spec.Query.Skip(1)).Should().Throw<DuplicateSkipException>();
        spec.Skip.Should().Be(0);
    }

    [Fact]
    public void ThrowsArgumentOutOfRangeExceptionAtomically_GivenNegativeSkipWhenConditionIsTrue()
    {
        var spec1 = new Specification<Customer>();
        FluentActions.Invoking(() => spec1.Query.Skip(-1))
            .Should().Throw<ArgumentOutOfRangeException>().WithParameterName("skip");
        spec1.Skip.Should().Be(-1);
        spec1.Query.Skip(2);
        spec1.Skip.Should().Be(2);

        var spec2 = new Specification<Customer, string>();
        FluentActions.Invoking(() => spec2.Query.Skip(-5, true))
            .Should().Throw<ArgumentOutOfRangeException>().WithParameterName("skip");
        spec2.Skip.Should().Be(-1);
        spec2.Query.Skip(0);
        spec2.Skip.Should().Be(0);
    }

    [Fact]
    public void DoesNothing_GivenNegativeSkipWhenConditionIsFalse()
    {
        var spec1 = new Specification<Customer>();
        spec1.Query.Skip(-1, false);
        spec1.Skip.Should().Be(-1);
        spec1.Query.Skip(3);
        spec1.Skip.Should().Be(3);

        var spec2 = new Specification<Customer, string>();
        spec2.Query.Skip(-5, false);
        spec2.Skip.Should().Be(-1);
        spec2.Query.Skip(1);
        spec2.Skip.Should().Be(1);
    }
}
