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
        spec.Skip.Should().Be(1);
        spec.Take.Should().Be(2);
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
    }

    [Fact]
    public void ProjectedBuilder_ThrowsDuplicateSkipOrTake_AcrossPreAndPostProjectionStages()
    {
        var skipSpec = new Specification<Customer, string>();
        var actSkip = () => skipSpec.Query.Skip(1).Select(x => x.FirstName).Skip(2);
        actSkip.Should().Throw<DuplicateSkipException>();

        var takeSpec = new Specification<Customer, string>();
        var actTake = () => takeSpec.Query.Take(1).Select(x => x.FirstName).Take(2);
        actTake.Should().Throw<DuplicateTakeException>();

        var postSkipSpec = new Specification<Customer, string>();
        var actPostSkip = () => postSkipSpec.Query.Select(x => x.FirstName).Skip(1).Skip(2);
        actPostSkip.Should().Throw<DuplicateSkipException>();

        var postTakeSpec = new Specification<Customer, string>();
        var actPostTake = () => postTakeSpec.Query.Select(x => x.FirstName).Take(1).Take(2);
        actPostTake.Should().Throw<DuplicateTakeException>();
    }

    [Fact]
    public void ProjectedBuilder_ActiveNegativeOneSkipOrTake_TriggersDuplicateGuardsAndPreservesCloneState()
    {
        var selectSkip = new Specification<Customer, string>();
        FluentActions.Invoking(() => selectSkip.Query.Skip(-1, true).Select(x => x.FirstName).Skip(1))
            .Should().Throw<DuplicateSkipException>();

        var selectTake = new Specification<Customer, string>();
        FluentActions.Invoking(() => selectTake.Query.Take(-1, true).Select(x => x.FirstName).Take(1))
            .Should().Throw<DuplicateTakeException>();

        var selectManySkip = new Specification<Customer, char>();
        FluentActions.Invoking(() => selectManySkip.Query.Skip(-1, true).SelectMany(x => x.FirstName).Skip(1))
            .Should().Throw<DuplicateSkipException>();

        var selectManyTake = new Specification<Customer, char>();
        FluentActions.Invoking(() => selectManyTake.Query.Take(-1, true).SelectMany(x => x.FirstName).Take(1))
            .Should().Throw<DuplicateTakeException>();

        var postThenPostSkip = new Specification<Customer, string>();
        FluentActions.Invoking(() => postThenPostSkip.Query.Select(x => x.FirstName).Skip(-1).Skip(1))
            .Should().Throw<DuplicateSkipException>();

        var postThenPostTake = new Specification<Customer, string>();
        FluentActions.Invoking(() => postThenPostTake.Query.Select(x => x.FirstName).Take(-1).Take(1))
            .Should().Throw<DuplicateTakeException>();

        // Inactive -1 must not mark Skip/Take as set.
        var inactiveNegOne = new Specification<Customer, string>();
        inactiveNegOne.Query.Skip(-1, false).Take(-1, false).Select(x => x.FirstName).Skip(1).Take(2);
        inactiveNegOne.Skip.Should().Be(1);
        inactiveNegOne.Take.Should().Be(2);

        // Clone / WithProjectionOf preserves active -1 guard state.
        var source = new Specification<Customer>();
        source.Query.Skip(-1).Take(-1);
        var proj = new Specification<Customer, string>();
        proj.Query.Select(x => x.FirstName);
        var combined = source.WithProjectionOf(proj);
        FluentActions.Invoking(() => combined.Query.Skip(1)).Should().Throw<DuplicateSkipException>();
        FluentActions.Invoking(() => combined.Query.Take(1)).Should().Throw<DuplicateTakeException>();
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
