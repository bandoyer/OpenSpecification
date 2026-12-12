namespace Tests.Builders;

public class Builder_Take
{
    public record Customer(int Id, string Name);

    [Fact]
    public void DoesNothing_GivenNoTake()
    {
        var spec1 = new Specification<Customer>();
        var spec2 = new Specification<Customer, string>();

        spec1.Take.Should().Be(-1);
        spec2.Take.Should().Be(-1);
    }

    [Fact]
    public void DoesNothing_GivenTakeWithFalseCondition()
    {
        var take = 1;

        var spec1 = new Specification<Customer>();
        spec1.Query
            .Take(take, false);

        var spec2 = new Specification<Customer, string>();
        spec2.Query
            .Take(take, false);

        spec1.Take.Should().Be(-1);
        spec2.Take.Should().Be(-1);
    }

    [Fact]
    public void SetsTake_GivenTake()
    {
        var take = 1;

        var spec1 = new Specification<Customer>();
        spec1.Query
            .Take(take);

        var spec2 = new Specification<Customer, string>();
        spec2.Query
            .Take(take);

        spec1.Take.Should().Be(take);
        spec2.Take.Should().Be(take);
    }

    [Fact]
    public void ThrowsDuplicateTakeException_GivenNewTake()
    {
        var take = 1;
        var takeNew = 2;

        var spec1 = new Specification<Customer>();
        var sut1 = () => spec1.Query
            .Take(take)
            .Take(takeNew);

        var spec2 = new Specification<Customer, string>();
        var sut2 = () => spec2.Query
            .Take(take)
            .Take(takeNew);

        sut1.Should().Throw<DuplicateTakeException>();
        sut2.Should().Throw<DuplicateTakeException>();
    }

    [Fact]
    public void ThrowsDuplicateTakeException_GivenZeroTake()
    {
        var spec = new Specification<Customer>();
        spec.Query.Take(0);
        FluentActions.Invoking(() => spec.Query.Take(-1))
            .Should().Throw<ArgumentOutOfRangeException>().WithParameterName("take");
        FluentActions.Invoking(() => spec.Query.Take(1)).Should().Throw<DuplicateTakeException>();
        spec.Take.Should().Be(0);
    }

    [Fact]
    public void ThrowsArgumentOutOfRangeExceptionAtomically_GivenNegativeTakeWhenConditionIsTrue()
    {
        var spec1 = new Specification<Customer>();
        FluentActions.Invoking(() => spec1.Query.Take(-1))
            .Should().Throw<ArgumentOutOfRangeException>().WithParameterName("take");
        spec1.Take.Should().Be(-1);
        spec1.Query.Take(2);
        spec1.Take.Should().Be(2);

        var spec2 = new Specification<Customer, string>();
        FluentActions.Invoking(() => spec2.Query.Take(-5, true))
            .Should().Throw<ArgumentOutOfRangeException>().WithParameterName("take");
        spec2.Take.Should().Be(-1);
        spec2.Query.Take(0);
        spec2.Take.Should().Be(0);
    }

    [Fact]
    public void DoesNothing_GivenNegativeTakeWhenConditionIsFalse()
    {
        var spec1 = new Specification<Customer>();
        spec1.Query.Take(-1, false);
        spec1.Take.Should().Be(-1);
        spec1.Query.Take(3);
        spec1.Take.Should().Be(3);

        var spec2 = new Specification<Customer, string>();
        spec2.Query.Take(-5, false);
        spec2.Take.Should().Be(-1);
        spec2.Query.Take(1);
        spec2.Take.Should().Be(1);
    }
}
