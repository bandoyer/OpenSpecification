using System.Threading.Tasks;

namespace Tests.Builders;

public class Builder_GroupBy
{
    public record Customer(int Id, string City, int Spend);

    [Fact]
    public void GroupBy_ReturnsIsolatedGroupedBuilder()
    {
        var spec = new Specification<Customer, int>();

        var grouped = spec.Query.GroupBy(c => c.City);
        var result = grouped.Select(g => g.Count());

        grouped.Specification.Should().BeSameAs(spec);
        result.Specification.Should().BeSameAs(spec);
        grouped.Should().NotBeAssignableTo<ISpecificationBuilder<Customer, int>>();
        result.Should().NotBeAssignableTo<ISpecificationBuilder<Customer, int>>();
    }

    [Fact]
    public void GroupByShorthand_ReturnsIsolatedGroupedResultBuilder_AndSupportsPostProjectionChaining()
    {
        var spec = new Specification<Customer, int>();
        Func<IEnumerable<int>, IEnumerable<int>> postAction = items => items.Select(x => x * 10);

        var result = spec.Query
            .Where(c => c.Spend > 0)
            .GroupBy(c => c.City, g => g.Count())
            .Distinct()
            .Skip(0)
            .Take(2)
            .PostProcessingAction(postAction);

        result.Specification.Should().BeSameAs(spec);
        result.Should().BeAssignableTo<IGroupedResultSpecificationBuilder<Customer, int>>();
        result.Should().NotBeAssignableTo<ISpecificationBuilder<Customer, int>>();
        result.Should().NotBeAssignableTo<IGroupedSpecificationBuilder<Customer, string, int>>();
        spec.IsDistinct.Should().BeTrue();
        spec.PostProcessingAction.Should().BeSameAs(postAction);

        var evaluated = spec.Evaluate([
            new(1, "Austin", 10),
            new(2, "Austin", 20),
            new(3, "Boston", 15),
            new(4, "Denver", 5),
            new(5, "Ignored", 0),
        ]).OrderBy(x => x).ToList();

        evaluated.Should().Equal(10, 20);

        // Positive Skip(1) and Take(1) on 2-arg shorthand slice the grouped results in memory.
        var skippedSpec = new Specification<Customer, string>();
        skippedSpec.Query
            .Where(c => c.Spend > 0)
            .GroupBy(c => c.City, g => g.Key)
            .Skip(1)
            .Take(1);

        skippedSpec.Evaluate([
            new(1, "Austin", 10),
            new(2, "Austin", 20),
            new(3, "Boston", 15),
            new(4, "Denver", 5),
        ]).Should().Equal("Boston");
    }

    [Fact]
    public void GroupByShorthand_ThrowsArgumentNullException_AtomicallyWithoutMutatingGroupByPlan()
    {
        ISpecificationBuilder<Customer, string> nullBuilder = null!;
        Action nullBuilderCall = () => nullBuilder.GroupBy(c => c.City, g => g.Key);
        nullBuilderCall.Should().Throw<ArgumentNullException>().WithParameterName("builder");

        var specAfterNullKey = new Specification<Customer, string>();
        Action nullKeyCall = () => specAfterNullKey.Query.GroupBy<Customer, string, string>(null!, g => g.Key);
        nullKeyCall.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");

        // Must remain unmutated so a subsequent valid GroupBy succeeds.
        specAfterNullKey.Query.GroupBy(c => c.City, g => g.Key);
        specAfterNullKey.Evaluate([new(1, "Austin", 10), new(2, "Austin", 20)]).Should().Equal("Austin");

        var specAfterNullResult = new Specification<Customer, string>();
        Expression<Func<IGrouping<string, Customer>, string>>? nullResult = null;
        Action nullResultCall = () => specAfterNullResult.Query.GroupBy(c => c.City, nullResult!);
        nullResultCall.Should().Throw<ArgumentNullException>().WithParameterName("resultSelector");

        // Must remain unmutated so a subsequent valid GroupBy succeeds.
        specAfterNullResult.Query.GroupBy(c => c.City, g => g.Key);
        specAfterNullResult.Evaluate([new(1, "Boston", 15)]).Should().Equal("Boston");

        // Null argument validation runs before duplicate check and preserves the first plan.
        Action nullResultOnExistingPlan = () => specAfterNullResult.Query.GroupBy(c => c.City, nullResult!);
        nullResultOnExistingPlan.Should().Throw<ArgumentNullException>().WithParameterName("resultSelector");
        specAfterNullResult.Evaluate([new(1, "Boston", 15)]).Should().Equal("Boston");
    }

    [Fact]
    public void GroupByShorthand_ThrowsDuplicateGroupByException_AcrossAll1ArgAnd2ArgCombinations_AndPreservesFirstPlan()
    {
        var customers = new List<Customer> { new(1, "Austin", 10), new(2, "Austin", 20) };

        var spec2Then2 = new Specification<Customer, string>();
        spec2Then2.Query.GroupBy(c => c.City, g => g.Key);
        Action dup2Then2 = () => spec2Then2.Query.GroupBy(c => c.Id, g => g.Key.ToString());
        dup2Then2.Should().Throw<DuplicateGroupByException>();
        spec2Then2.Evaluate(customers).Should().Equal("Austin");

        var spec1Then2 = new Specification<Customer, string>();
        spec1Then2.Query.GroupBy(c => c.City).Select(g => g.Key);
        Action dup1Then2 = () => spec1Then2.Query.GroupBy(c => c.Id, g => g.Key.ToString());
        dup1Then2.Should().Throw<DuplicateGroupByException>();
        spec1Then2.Evaluate(customers).Should().Equal("Austin");

        var spec2Then1 = new Specification<Customer, string>();
        spec2Then1.Query.GroupBy(c => c.City, g => g.Key);
        Action dup2Then1 = () => spec2Then1.Query.GroupBy(c => c.Id);
        dup2Then1.Should().Throw<DuplicateGroupByException>();
        spec2Then1.Evaluate(customers).Should().Equal("Austin");
    }

    [Fact]
    public void GroupByShorthand_AndDiscardedEntityOrder_WorkIndependently()
    {
        var spec = new Specification<Customer, string>();
        var discardedOrder = spec.Query.OrderBy(c => c.Spend, false);
        discardedOrder
            .GroupBy(c => c.City, g => g.Key)
            .Distinct();

        // Discarded entity order stays discarded (no active OrderBy added) and shorthand evaluates cleanly.
        discardedOrder.ThenBy(c => c.Id);
        spec.IsDistinct.Should().BeTrue();
        spec.Evaluate([new(1, "Austin", 10), new(2, "Austin", 20)]).Should().Equal("Austin");
    }

    [Fact]
    public void GroupBy_ThrowsDuplicateGroupByException_WhenCalledTwice_AndPreservesFirstPlan()
    {
        var spec = new Specification<Customer, string>();
        spec.Query.GroupBy(c => c.City).Select(g => g.Key);

        Action secondCall = () => spec.Query.GroupBy(c => c.Id);

        secondCall.Should().Throw<DuplicateGroupByException>();

        var evaluated = spec.Evaluate([new(1, "Austin", 10), new(2, "Austin", 20)]).ToList();
        evaluated.Should().Equal("Austin");
    }

    [Fact]
    public void GroupBy_ThrowsArgumentNullException_GivenNullKeySelector()
    {
        var spec = new Specification<Customer, int>();

        Action sut = () => spec.Query.GroupBy<Customer, string, int>(null!);

        sut.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");
    }

    [Fact]
    public void GroupedSelect_ThrowsArgumentNullException_GivenNullSelector()
    {
        var spec = new Specification<Customer, int>();
        var grouped = spec.Query.GroupBy(c => c.City);

        Action sut = () => grouped.Select(null!);

        sut.Should().Throw<ArgumentNullException>().WithParameterName("selector");
    }

    [Fact]
    public void PostProcessingAction_SetsSpecificationPostProcessingAction()
    {
        var spec = new Specification<Customer, int>();
        Func<IEnumerable<int>, IEnumerable<int>> action = items => items.Select(x => x * 2);

        var result = spec.Query
            .GroupBy(c => c.City)
            .Select(g => g.Count())
            .PostProcessingAction(action);

        result.Specification.Should().BeSameAs(spec);
        spec.PostProcessingAction.Should().BeSameAs(action);
    }

    [Fact]
    public void Having_ThrowsArgumentNullException_GivenNullBuilderOrActiveNullPredicate()
    {
        IGroupedSpecificationBuilder<Customer, string, int> nullBuilder = null!;
        var spec = new Specification<Customer, int>();
        var grouped = spec.Query.GroupBy(c => c.City);

        Action nullBuilderCall = () => nullBuilder.Having(g => g.Count() > 1);
        Action nullPredicateCall = () => grouped.Having(null!);
        Action activeNullPredicateCall = () => grouped.Having(null!, true);
        Action inactiveNullPredicateCall = () => grouped.Having(null!, false);

        nullBuilderCall.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        nullPredicateCall.Should().Throw<ArgumentNullException>().WithParameterName("predicate");
        activeNullPredicateCall.Should().Throw<ArgumentNullException>().WithParameterName("predicate");
        inactiveNullPredicateCall.Should().NotThrow();
    }

    [Fact]
    public void OrderBy_ReturnsIsolatedOrderedGroupedBuilder_AndHavingReturnsNonOrderedGroupedBuilder()
    {
        var spec = new Specification<Customer, string>();

        var grouped = spec.Query.GroupBy(c => c.City);
        var ordered = grouped.OrderBy(g => g.Key);
        var afterHaving = ordered.Having(g => g.Count() > 0);
        var afterInactiveHaving = ordered.Having(g => g.Count() > 99, false);

        ordered.Specification.Should().BeSameAs(spec);
        ordered.Should().BeAssignableTo<IOrderedGroupedSpecificationBuilder<Customer, string, string>>();
        ordered.Should().BeAssignableTo<IGroupedSpecificationBuilder<Customer, string, string>>();
        ordered.Should().NotBeAssignableTo<ISpecificationBuilder<Customer, string>>();

        afterHaving.Should().NotBeAssignableTo<IOrderedGroupedSpecificationBuilder<Customer, string, string>>();
        afterInactiveHaving.Should().NotBeAssignableTo<IOrderedGroupedSpecificationBuilder<Customer, string, string>>();
    }

    [Fact]
    public void OrderAndThenBy_ThrowArgumentNullException_GivenNullBuilderOrActiveNullSelector()
    {
        IGroupedSpecificationBuilder<Customer, string, int> nullGrouped = null!;
        IOrderedGroupedSpecificationBuilder<Customer, string, int> nullOrdered = null!;
        var spec = new Specification<Customer, int>();
        var grouped = spec.Query.GroupBy(c => c.City);
        var ordered = grouped.OrderBy(g => g.Key);
        var discarded = grouped.OrderBy(g => g.Key, false);

        Action a1 = () => nullGrouped.OrderBy(g => g.Key);
        Action a2 = () => nullGrouped.OrderByDescending(g => g.Key);
        Action a3 = () => nullOrdered.ThenBy(g => g.Key);
        Action a4 = () => nullOrdered.ThenByDescending(g => g.Key);
        Action a5 = () => grouped.OrderBy<Customer, string, int, string>(null!);
        Action a6 = () => grouped.OrderByDescending<Customer, string, int, string>(null!, true);
        Action a7 = () => ordered.ThenBy<Customer, string, int, int>(null!);
        Action a8 = () => ordered.ThenByDescending<Customer, string, int, int>(null!, true);

        Action inactiveOrder = () => grouped.OrderBy<Customer, string, int, string>(null!, false);
        Action inactiveThen = () => ordered.ThenBy<Customer, string, int, int>(null!, false);
        Action discardedThen = () => discarded.ThenBy<Customer, string, int, int>(null!, true);

        a1.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        a2.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        a3.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        a4.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        a5.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");
        a6.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");
        a7.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");
        a8.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");
        inactiveOrder.Should().NotThrow();
        inactiveThen.Should().NotThrow();
        discardedThen.Should().NotThrow();
    }

    [Fact]
    public async Task GroupedOrderChains_IsolateDiscardStateAcrossSavedHandlesSiblingSpecsAndThreads()
    {
        var customers = new List<Customer>
        {
            new(1, "B", 10),
            new(2, "B", 10), // Count=2, Sum=20
            new(3, "A", 15),
            new(4, "A", 25), // Count=2, Sum=40
            new(5, "C", 50), // Count=1, Sum=50
        };

        // 1. Discarded primary OrderBy discards its ThenBy chain; sibling active OrderBy works.
        var spec1 = new Specification<Customer, string>();
        var g1 = spec1.Query.GroupBy(c => c.City);
        var discardedChain = g1.OrderBy(g => g.Key, false);
        var activeChain = g1.OrderByDescending(g => g.Count(), true);
        await RunOnFreshThreadAsync(() => discardedChain.ThenByDescending(g => g.Sum(c => c.Spend)));
        await RunOnFreshThreadAsync(() => activeChain.ThenByDescending(g => g.Sum(c => c.Spend)));
        g1.Select(g => g.Key);

        spec1.Evaluate(customers).Should().Equal("A", "B", "C");

        // 2. Nested ThenBy(false) discards subsequent ThenBy on that branch, while saved handle stays active.
        var spec2 = new Specification<Customer, string>();
        var activeRoot = spec2.Query.GroupBy(c => c.City).OrderByDescending(g => g.Count());
        var deadBranch = activeRoot.ThenBy(g => g.Key, false);
        deadBranch.ThenByDescending(g => g.Sum(c => c.Spend)); // discarded
        activeRoot.ThenBy(g => g.Sum(c => c.Spend)); // active: Sum 20 (B) before Sum 40 (A)
        activeRoot.Select(g => g.Key);

        spec2.Evaluate(customers).Should().Equal("B", "A", "C");

        // 3. Separate specification's discarded chain does not leak into another specification's active chain.
        var spec3 = new Specification<Customer, string>();
        var spec4 = new Specification<Customer, string>();
        var active3 = spec3.Query.GroupBy(c => c.City).OrderByDescending(g => g.Count());
        spec4.Query.GroupBy(c => c.City).OrderBy(g => g.Key, false).ThenBy(g => g.Count());
        active3.ThenBy(g => g.Key).Select(g => g.Key);

        spec3.Evaluate(customers).Should().Equal("A", "B", "C");
    }

    [Fact]
    public void GroupSkipAndTake_WorkPreAndPostSelect_AndDemoteOrderedBuilder()
    {
        var spec1 = new Specification<Customer, string>();
        var ordered1 = spec1.Query.GroupBy(c => c.City).OrderBy(g => g.Key);
        var afterSkip = ordered1.Skip(1);
        var afterTake = afterSkip.Take(2);
        afterSkip.Should().NotBeAssignableTo<IOrderedGroupedSpecificationBuilder<Customer, string, string>>();
        afterTake.Should().NotBeAssignableTo<IOrderedGroupedSpecificationBuilder<Customer, string, string>>();
        afterTake.Select(g => g.Key);

        var spec2 = new Specification<Customer, string>();
        var result2 = spec2.Query.GroupBy(c => c.City).OrderBy(g => g.Key).Select(g => g.Key).Skip(1).Take(2);
        result2.Specification.Should().BeSameAs(spec2);

        // Conditional false is a no-op and never throws or mutates.
        var spec3 = new Specification<Customer, string>();
        spec3.Query
            .GroupBy(c => c.City)
            .OrderBy(g => g.Key)
            .Skip(99, false)
            .Take(0, false)
            .Skip(1, true)
            .Take(2, true)
            .Select(g => g.Key)
            .Skip(50, false)
            .Take(50, false);

        var customers = new List<Customer> { new(1, "A", 1), new(2, "B", 1), new(3, "C", 1), new(4, "D", 1) };
        spec1.Evaluate(customers).Should().Equal("B", "C");
        spec2.Evaluate(customers).Should().Equal("B", "C");
        spec3.Evaluate(customers).Should().Equal("B", "C");
    }

    [Fact]
    public void GroupSkipAndTake_ThrowDuplicateExceptions_AcrossAndWithinStages_WithoutMutatingFirstValue()
    {
        var preSkipSpec = new Specification<Customer, string>();
        var preSkip = preSkipSpec.Query.GroupBy(c => c.City).OrderBy(g => g.Key).Skip(1);
        Action dupPreSkip = () => preSkip.Skip(2);
        dupPreSkip.Should().Throw<DuplicateSkipException>();
        preSkip.Select(g => g.Key);

        var crossSkipSpec = new Specification<Customer, string>();
        var crossSkipResult = crossSkipSpec.Query.GroupBy(c => c.City).OrderBy(g => g.Key).Skip(1).Select(g => g.Key);
        Action dupCrossSkip = () => crossSkipResult.Skip(2);
        dupCrossSkip.Should().Throw<DuplicateSkipException>();

        var postSkipSpec = new Specification<Customer, string>();
        var postSkipResult = postSkipSpec.Query.GroupBy(c => c.City).OrderBy(g => g.Key).Select(g => g.Key).Skip(1);
        Action dupPostSkip = () => postSkipResult.Skip(2);
        dupPostSkip.Should().Throw<DuplicateSkipException>();

        var preTakeSpec = new Specification<Customer, string>();
        var preTake = preTakeSpec.Query.GroupBy(c => c.City).OrderBy(g => g.Key).Take(2);
        Action dupPreTake = () => preTake.Take(1);
        dupPreTake.Should().Throw<DuplicateTakeException>();
        preTake.Select(g => g.Key);

        var crossTakeSpec = new Specification<Customer, string>();
        var crossTakeResult = crossTakeSpec.Query.GroupBy(c => c.City).OrderBy(g => g.Key).Take(2).Select(g => g.Key);
        Action dupCrossTake = () => crossTakeResult.Take(1);
        dupCrossTake.Should().Throw<DuplicateTakeException>();

        var postTakeSpec = new Specification<Customer, string>();
        var postTakeResult = postTakeSpec.Query.GroupBy(c => c.City).OrderBy(g => g.Key).Select(g => g.Key).Take(2);
        Action dupPostTake = () => postTakeResult.Take(1);
        dupPostTake.Should().Throw<DuplicateTakeException>();

        // First value must remain intact after rejected duplicate calls.
        var customers = new List<Customer> { new(1, "A", 1), new(2, "B", 1), new(3, "C", 1) };
        preSkipSpec.Evaluate(customers).Should().Equal("B", "C");
        crossSkipSpec.Evaluate(customers).Should().Equal("B", "C");
        postSkipSpec.Evaluate(customers).Should().Equal("B", "C");
        preTakeSpec.Evaluate(customers).Should().Equal("A", "B");
        crossTakeSpec.Evaluate(customers).Should().Equal("A", "B");
        postTakeSpec.Evaluate(customers).Should().Equal("A", "B");
    }

    [Fact]
    public void GroupSkipAndTake_NegativeValuesThrowAtomicallyWhenActive_AndAreNoOpsWhenFalse()
    {
        var preSkip = new Specification<Customer, string>();
        var preOrdered = preSkip.Query.GroupBy(c => c.City).OrderBy(g => g.Key);
        FluentActions.Invoking(() => preOrdered.Skip(-1))
            .Should().Throw<ArgumentOutOfRangeException>().WithParameterName("skip");
        FluentActions.Invoking(() => preOrdered.Take(-1))
            .Should().Throw<ArgumentOutOfRangeException>().WithParameterName("take");

        // False condition is a no-op and still strips the ordered grouped builder.
        var strippedPre = preOrdered.Skip(-1, false);
        strippedPre.Should().NotBeAssignableTo<IOrderedGroupedSpecificationBuilder<Customer, string, string>>();
        strippedPre.Take(-1, false).Skip(0).Take(2).Select(g => g.Key);

        var postSpec = new Specification<Customer, string>();
        var postOrdered = postSpec.Query.GroupBy(c => c.City, g => g.Key).OrderBy(k => k);
        FluentActions.Invoking(() => postOrdered.Skip(-1))
            .Should().Throw<ArgumentOutOfRangeException>().WithParameterName("skip");
        FluentActions.Invoking(() => postOrdered.Take(-1))
            .Should().Throw<ArgumentOutOfRangeException>().WithParameterName("take");

        var strippedPost = postOrdered.Take(-1, false);
        strippedPost.Should().NotBeAssignableTo<IOrderedGroupedResultSpecificationBuilder<Customer, string>>();
        strippedPost.Skip(-1, false).Skip(1).Take(1);

        var customers = new List<Customer> { new(1, "A", 1), new(2, "B", 1), new(3, "C", 1) };
        preSkip.Evaluate(customers).Should().Equal("A", "B");
        postSpec.Evaluate(customers).Should().Equal("B");

        // Zero active Skip/Take still trigger cross-stage duplicate guards and preserve clone state.
        var zeroSkip = new Specification<Customer, string>();
        var zeroSkipResult = zeroSkip.Query.GroupBy(c => c.City).OrderBy(g => g.Key).Skip(0).Select(g => g.Key);
        FluentActions.Invoking(() => zeroSkipResult.Skip(1)).Should().Throw<DuplicateSkipException>();

        var zeroTake = new Specification<Customer, string>();
        var zeroTakeResult = zeroTake.Query.GroupBy(c => c.City).OrderBy(g => g.Key).Take(0).Select(g => g.Key);
        FluentActions.Invoking(() => zeroTakeResult.Take(1)).Should().Throw<DuplicateTakeException>();

        var source = new Specification<Customer>();
        var clonedSkip = source.WithProjectionOf(zeroSkip);
        var clonedTake = source.WithProjectionOf(zeroTake);
        clonedSkip.Describe().Should().Be("Specification<Customer, String>: GroupBy(OrderBy(1), Select, Skip(0))");
        clonedTake.Describe().Should().Be("Specification<Customer, String>: GroupBy(OrderBy(1), Select, Take(0))");
        clonedSkip.Evaluate(customers).Should().Equal("A", "B", "C");
        clonedTake.Evaluate(customers).Should().BeEmpty();
    }

    [Fact]
    public void PostGroupDistinct_SetsIsDistinctWhenActive_AndNullBuilderThrowsArgumentNullException()
    {
        var activeSpec = new Specification<Customer, int>();
        var result = activeSpec.Query.GroupBy(c => c.City).Select(g => g.Count()).Distinct();
        result.Specification.Should().BeSameAs(activeSpec);
        activeSpec.IsDistinct.Should().BeTrue();

        var inactiveSpec = new Specification<Customer, int>();
        inactiveSpec.Query.GroupBy(c => c.City).Select(g => g.Count()).Distinct(false);
        inactiveSpec.IsDistinct.Should().BeFalse();

        IGroupedSpecificationBuilder<Customer, string, int> nullGrouped = null!;
        IGroupedResultSpecificationBuilder<Customer, int> nullResult = null!;

        Action gSkip = () => nullGrouped.Skip(1);
        Action gSkipCond = () => nullGrouped.Skip(1, false);
        Action gTake = () => nullGrouped.Take(1);
        Action gTakeCond = () => nullGrouped.Take(1, false);
        Action rSkip = () => nullResult.Skip(1);
        Action rSkipCond = () => nullResult.Skip(1, false);
        Action rTake = () => nullResult.Take(1);
        Action rTakeCond = () => nullResult.Take(1, false);
        Action rDistinct = () => nullResult.Distinct();
        Action rDistinctCond = () => nullResult.Distinct(false);

        gSkip.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        gSkipCond.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        gTake.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        gTakeCond.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        rSkip.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        rSkipCond.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        rTake.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        rTakeCond.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        rDistinct.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        rDistinctCond.Should().Throw<ArgumentNullException>().WithParameterName("builder");
    }

    [Fact]
    public void GroupedResultOrderBy_NullGuards_ChainDiscarding_AndStrippingAfterNonOrderMethods()
    {
        IGroupedResultSpecificationBuilder<Customer, string> nullResult = null!;
        IOrderedGroupedResultSpecificationBuilder<Customer, string> nullOrdered = null!;

        Action n1 = () => nullResult.OrderBy(x => x);
        Action n2 = () => nullResult.OrderByDescending(x => x);
        Action n3 = () => nullOrdered.ThenBy(x => x);
        Action n4 = () => nullOrdered.ThenByDescending(x => x);
        n1.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        n2.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        n3.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        n4.Should().Throw<ArgumentNullException>().WithParameterName("builder");

        var spec = new Specification<Customer, string>();
        var resultBuilder = spec.Query.GroupBy(c => c.City, g => g.Key);
        Action nullSel1 = () => resultBuilder.OrderBy<Customer, string, string>(null!);
        Action nullSel2 = () => resultBuilder.OrderByDescending<Customer, string, string>(null!);
        nullSel1.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");
        nullSel2.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");

        var ordered = resultBuilder.OrderBy(x => x);
        Action nullSel3 = () => ordered.ThenBy<Customer, string, string>(null!);
        Action nullSel4 = () => ordered.ThenByDescending<Customer, string, string>(null!);
        nullSel3.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");
        nullSel4.Should().Throw<ArgumentNullException>().WithParameterName("keySelector");

        // False condition allows null selector and discards chained ThenBy.
        Action inactiveNull = () => resultBuilder
            .OrderBy<Customer, string, string>(null!, false)
            .ThenBy<Customer, string, string>(null!, true)
            .ThenByDescending<Customer, string, string>(null!, true);
        inactiveNull.Should().NotThrow();

        // Non-order methods strip IOrderedGroupedResultSpecificationBuilder back to IGroupedResultSpecificationBuilder.
        var stripSpec = new Specification<Customer, string>();
        var stripOrdered = stripSpec.Query.GroupBy(c => c.City, g => g.Key).OrderBy(x => x);
        stripOrdered.Distinct().Should().NotBeAssignableTo<IOrderedGroupedResultSpecificationBuilder<Customer, string>>();
        stripOrdered.Skip(1).Should().NotBeAssignableTo<IOrderedGroupedResultSpecificationBuilder<Customer, string>>();
        stripOrdered.Take(2).Should().NotBeAssignableTo<IOrderedGroupedResultSpecificationBuilder<Customer, string>>();
        stripOrdered.PostProcessingAction(x => x).Should().NotBeAssignableTo<IOrderedGroupedResultSpecificationBuilder<Customer, string>>();
    }

    private static Task RunOnFreshThreadAsync(Action action)
    {
        var tcs = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                action();
                tcs.SetResult(null);
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        thread.Start();
        return tcs.Task;
    }
}
