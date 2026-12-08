namespace Tests.Builders;

public class Builder_Select
{
    public record Customer(int Id, string FirstName, string LastName);

    [Fact]
    public void DoesNothing_GivenNoSelect()
    {
        var spec = new Specification<Customer, string>();

        spec.Selector.Should().BeNull();
    }

    [Fact]
    public void AddsSelectorAndReturnsProjectedBuilder_GivenSelect()
    {
        Expression<Func<Customer, string>> expr = x => x.FirstName;

        var spec = new Specification<Customer, string>();
        var projected = spec.Query
            .Select(expr);

        projected.Should().BeAssignableTo<IProjectedSpecificationBuilder<Customer, string>>();
        projected.Should().NotBeAssignableTo<ISpecificationBuilder<Customer, string>>();
        projected.Should().NotBeAssignableTo<ISpecificationBuilder<Customer>>();
        projected.Specification.Should().BeSameAs(spec);
        spec.Selector.Should().NotBeNull();
        spec.Selector.Should().BeSameAs(expr);
    }

    [Fact]
    public void OverwritesSelector_GivenMultipleSelect()
    {
        Expression<Func<Customer, string>> expr = x => x.FirstName;

        var spec = new Specification<Customer, string>();
        spec.Query
            .Select(x => x.LastName);
        spec.Query
            .Select(expr);

        spec.Selector.Should().NotBeNull();
        spec.Selector.Should().BeSameAs(expr);
    }

    [Fact]
    public void Select_ThrowsArgumentNullExceptionAtomically_GivenNullBuilderOrSelector()
    {
        ISpecificationBuilder<Customer, string> nullBuilder = null!;
        var spec = new Specification<Customer, string>();
        Expression<Func<Customer, string>> existing = x => x.FirstName;
        spec.Query.Select(existing);

        var actNullBuilder = () => nullBuilder.Select(x => x.FirstName);
        var actNullSelector = () => spec.Query.Select(null!);

        actNullBuilder.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        actNullSelector.Should().Throw<ArgumentNullException>().WithParameterName("selector");
        spec.Selector.Should().BeSameAs(existing);
    }

    [Fact]
    public void ProjectedBuilder_SupportsNaturalLinqChaining_DistinctOrderSkipTakePostProcessing()
    {
        var spec = new Specification<Customer, string>();
        Func<IEnumerable<string>, IEnumerable<string>> postAction = items => items.Select(x => x.ToUpperInvariant());

        var afterDistinct = spec.Query
            .Where(x => x.Id > 0)
            .Select(x => x.FirstName)
            .Distinct();
        var ordered = afterDistinct
            .OrderBy(n => n)
            .ThenByDescending(n => n.Length);
        var afterSkip = ordered.Skip(1);
        var afterTake = afterSkip.Take(2);
        var afterPost = afterTake.PostProcessingAction(postAction);

        ordered.Should().BeAssignableTo<IOrderedProjectedSpecificationBuilder<Customer, string>>();
        afterSkip.Should().NotBeAssignableTo<IOrderedProjectedSpecificationBuilder<Customer, string>>();
        afterTake.Should().NotBeAssignableTo<IOrderedProjectedSpecificationBuilder<Customer, string>>();
        afterPost.Should().NotBeAssignableTo<IOrderedProjectedSpecificationBuilder<Customer, string>>();
        ordered.Distinct(false).Should().NotBeAssignableTo<IOrderedProjectedSpecificationBuilder<Customer, string>>();
        ordered.Skip(99, false).Should().NotBeAssignableTo<IOrderedProjectedSpecificationBuilder<Customer, string>>();
        ordered.Take(99, false).Should().NotBeAssignableTo<IOrderedProjectedSpecificationBuilder<Customer, string>>();
        ordered.PostProcessingAction(postAction).Should().NotBeAssignableTo<IOrderedProjectedSpecificationBuilder<Customer, string>>();

        spec.IsDistinct.Should().BeTrue();
        spec.Skip.Should().Be(-1);
        spec.Take.Should().Be(-1);
        spec.ResultSkip.Should().Be(1);
        spec.ResultTake.Should().Be(2);
        spec.PostProcessingAction.Should().BeSameAs(postAction);
    }

    [Fact]
    public void ProjectedBuilder_ConditionalFalseNoOps_DoNotMutateSpecification()
    {
        var spec = new Specification<Customer, string>();
        spec.Query
            .Select(x => x.FirstName)
            .Distinct(false)
            .Skip(5, false)
            .Take(10, false);

        spec.IsDistinct.Should().BeFalse();
        spec.Skip.Should().Be(-1);
        spec.Take.Should().Be(-1);
        spec.ResultSkip.Should().Be(-1);
        spec.ResultTake.Should().Be(-1);
    }

    [Fact]
    public void ProjectedBuilder_ThrowsDuplicateSkipOrTake_AcrossPreAndPostProjectionStages()
    {
        var skipSpec = new Specification<Customer, string>();
        var actSkip = () => skipSpec.Query.Skip(1).Select(x => x.FirstName).Skip(2);
        actSkip.Should().Throw<DuplicateSkipException>();

        var skipRevSpec = new Specification<Customer, string>();
        skipRevSpec.Query.Select(x => x.FirstName).Skip(2);
        FluentActions.Invoking(() => skipRevSpec.Query.Skip(1)).Should().Throw<DuplicateSkipException>();

        var takeSpec = new Specification<Customer, string>();
        var actTake = () => takeSpec.Query.Take(1).Select(x => x.FirstName).Take(2);
        actTake.Should().Throw<DuplicateTakeException>();

        var takeRevSpec = new Specification<Customer, string>();
        takeRevSpec.Query.Select(x => x.FirstName).Take(2);
        FluentActions.Invoking(() => takeRevSpec.Query.Take(1)).Should().Throw<DuplicateTakeException>();

        var postSkipSpec = new Specification<Customer, string>();
        var actPostSkip = () => postSkipSpec.Query.Select(x => x.FirstName).Skip(1).Skip(2);
        actPostSkip.Should().Throw<DuplicateSkipException>();

        var postTakeSpec = new Specification<Customer, string>();
        var actPostTake = () => postTakeSpec.Query.Select(x => x.FirstName).Take(1).Take(2);
        actPostTake.Should().Throw<DuplicateTakeException>();
    }

    [Fact]
    public void ProjectedBuilder_NegativeSkipOrTake_ThrowsAtomicallyWhenTrue_AndIsNoOpWhenFalse()
    {
        var spec = new Specification<Customer, string>();
        var ordered = spec.Query.Select(x => x.FirstName).OrderBy(n => n);

        FluentActions.Invoking(() => ordered.Skip(-1))
            .Should().Throw<ArgumentOutOfRangeException>().WithParameterName("skip");
        FluentActions.Invoking(() => ordered.Take(-1))
            .Should().Throw<ArgumentOutOfRangeException>().WithParameterName("take");
        spec.ResultSkip.Should().Be(-1);
        spec.ResultTake.Should().Be(-1);

        // False condition is a no-op and still strips the ordered projected builder.
        var strippedSkip = ordered.Skip(-1, false);
        var strippedTake = ordered.Take(-1, false);
        strippedSkip.Should().NotBeAssignableTo<IOrderedProjectedSpecificationBuilder<Customer, string>>();
        strippedTake.Should().NotBeAssignableTo<IOrderedProjectedSpecificationBuilder<Customer, string>>();

        // Atomic: valid Skip/Take still succeed after rejected negative calls and false-condition calls.
        strippedSkip.Skip(1).Take(2);
        spec.ResultSkip.Should().Be(1);
        spec.ResultTake.Should().Be(2);
        spec.Skip.Should().Be(-1);
        spec.Take.Should().Be(-1);

        // Zero active Skip/Take still trigger duplicate guards and preserve clone state.
        var zeroSpec = new Specification<Customer, string>();
        zeroSpec.Query.Select(x => x.FirstName).Skip(0).Take(0);
        FluentActions.Invoking(() => zeroSpec.Query.Select(x => x.FirstName).Skip(1)).Should().Throw<DuplicateSkipException>();
        FluentActions.Invoking(() => zeroSpec.Query.Select(x => x.FirstName).Take(1)).Should().Throw<DuplicateTakeException>();
        FluentActions.Invoking(() => zeroSpec.Query.Skip(1)).Should().Throw<DuplicateSkipException>();
        FluentActions.Invoking(() => zeroSpec.Query.Take(1)).Should().Throw<DuplicateTakeException>();
    }

    [Fact]
    public void ProjectedBuilder_ThrowsArgumentNullException_GivenNullBuilder()
    {
        IProjectedSpecificationBuilder<Customer, string> nullBuilder = null!;

        FluentActions.Invoking(() => nullBuilder.Distinct()).Should().Throw<ArgumentNullException>().WithParameterName("builder");
        FluentActions.Invoking(() => nullBuilder.Distinct(false)).Should().Throw<ArgumentNullException>().WithParameterName("builder");
        FluentActions.Invoking(() => nullBuilder.Skip(1)).Should().Throw<ArgumentNullException>().WithParameterName("builder");
        FluentActions.Invoking(() => nullBuilder.Skip(1, false)).Should().Throw<ArgumentNullException>().WithParameterName("builder");
        FluentActions.Invoking(() => nullBuilder.Take(1)).Should().Throw<ArgumentNullException>().WithParameterName("builder");
        FluentActions.Invoking(() => nullBuilder.Take(1, false)).Should().Throw<ArgumentNullException>().WithParameterName("builder");
        FluentActions.Invoking(() => nullBuilder.PostProcessingAction(x => x)).Should().Throw<ArgumentNullException>().WithParameterName("builder");
    }
}
