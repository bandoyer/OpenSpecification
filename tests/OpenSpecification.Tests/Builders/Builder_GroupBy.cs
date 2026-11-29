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
            .PostProcessingAction(postAction)
            .EnableCache("GroupedShorthand", "US", 1);

        result.Specification.Should().BeSameAs(spec);
        result.Should().BeAssignableTo<IGroupedResultSpecificationBuilder<Customer, int>>();
        result.Should().NotBeAssignableTo<ISpecificationBuilder<Customer, int>>();
        result.Should().NotBeAssignableTo<IGroupedSpecificationBuilder<Customer, string, int>>();
        spec.IsDistinct.Should().BeTrue();
        spec.PostProcessingAction.Should().BeSameAs(postAction);
        spec.CacheEnabled.Should().BeTrue();
        spec.CacheKey.Should().Be("GroupedShorthand-US-1");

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
    public void GroupByShorthand_WithCacheKeyAndDiscardedEntityOrder_WorkIndependently()
    {
        var spec = new Specification<Customer, string>();
        var discardedOrder = spec.Query.OrderBy(c => c.Spend, false);
        discardedOrder
            .GroupBy(c => c.City, g => g.Key)
            .WithCacheKey("ignored", false)
            .WithCacheKey("shorthand-key");

        // Discarded entity order stays discarded (no active OrderBy added) and shorthand evaluates cleanly.
        discardedOrder.ThenBy(c => c.Id);
        spec.CacheEnabled.Should().BeTrue();
        spec.CacheKey.Should().Be("shorthand-key");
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
    public void EnableCache_SetsCacheKeyIdenticallyToStandardBuilder()
    {
        var spec = new Specification<Customer, int>();

        spec.Query
            .GroupBy(c => c.City)
            .Select(g => g.Count())
            .EnableCache("GroupedCustomers", "US", 42);

        spec.CacheEnabled.Should().BeTrue();
        spec.CacheKey.Should().Be("GroupedCustomers-US-42");
    }

    [Fact]
    public void EnableCache_WithFalseCondition_DoesNotSetCacheKey()
    {
        var spec = new Specification<Customer, int>();

        spec.Query
            .GroupBy(c => c.City)
            .Select(g => g.Count())
            .EnableCache("GroupedCustomers", false, "US");

        spec.CacheEnabled.Should().BeFalse();
        spec.CacheKey.Should().BeNull();
    }

    [Fact]
    public void EnableCache_WithNullOrEmptyNameWhenActive_ThrowsArgumentException()
    {
        var spec = new Specification<Customer, int>();
        var result = spec.Query.GroupBy(c => c.City).Select(g => g.Count());

        Action emptyCall = () => result.EnableCache("");
        Action nullCall = () => result.EnableCache(null!);

        emptyCall.Should().Throw<ArgumentException>();
        nullCall.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void WithCacheKey_SetsCacheKeyIdenticallyToStandardBuilder()
    {
        var spec = new Specification<Customer, int>();

        spec.Query
            .GroupBy(c => c.City)
            .Select(g => g.Count())
            .WithCacheKey("custom-grouped-key");

        spec.CacheEnabled.Should().BeTrue();
        spec.CacheKey.Should().Be("custom-grouped-key");
    }

    [Fact]
    public void WithCacheKey_WithFalseCondition_DoesNotSetCacheKey()
    {
        var spec = new Specification<Customer, int>();

        spec.Query
            .GroupBy(c => c.City)
            .Select(g => g.Count())
            .WithCacheKey("custom-grouped-key", false);

        spec.CacheEnabled.Should().BeFalse();
        spec.CacheKey.Should().BeNull();
    }

    [Fact]
    public void WithCacheKey_WithNullOrEmptyKeyWhenActive_ThrowsArgumentException()
    {
        var spec = new Specification<Customer, int>();
        var result = spec.Query.GroupBy(c => c.City).Select(g => g.Count());

        Action emptyCall = () => result.WithCacheKey("");
        Action nullCall = () => result.WithCacheKey(null!);

        emptyCall.Should().Throw<ArgumentException>();
        nullCall.Should().Throw<ArgumentException>();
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
    public void GroupSkipAndTake_WithNegativeOneActiveCall_StillTriggerDuplicateGuardsAndPreserveCloneState()
    {
        var skipNegOnePre = new Specification<Customer, string>();
        var skipNegOneResult = skipNegOnePre.Query.GroupBy(c => c.City).OrderBy(g => g.Key).Skip(-1).Select(g => g.Key);
        Action dupCrossSkip = () => skipNegOneResult.Skip(1);
        dupCrossSkip.Should().Throw<DuplicateSkipException>();

        var skipNegOneSame = new Specification<Customer, string>();
        var skipNegOneGrouped = skipNegOneSame.Query.GroupBy(c => c.City).Skip(-1);
        Action dupSameSkip = () => skipNegOneGrouped.Skip(1);
        dupSameSkip.Should().Throw<DuplicateSkipException>();

        var takeNegOnePre = new Specification<Customer, string>();
        var takeNegOneResult = takeNegOnePre.Query.GroupBy(c => c.City).OrderBy(g => g.Key).Take(-1).Select(g => g.Key);
        Action dupCrossTake = () => takeNegOneResult.Take(1);
        dupCrossTake.Should().Throw<DuplicateTakeException>();

        var takeNegOneSame = new Specification<Customer, string>();
        var takeNegOneGrouped = takeNegOneSame.Query.GroupBy(c => c.City).Take(-1);
        Action dupSameTake = () => takeNegOneGrouped.Take(1);
        dupSameTake.Should().Throw<DuplicateTakeException>();

        // Inactive Skip(-1, false) / Take(-1, false) must NOT mark Skip/Take as set.
        var inactiveNegOne = new Specification<Customer, string>();
        inactiveNegOne.Query
            .GroupBy(c => c.City)
            .OrderBy(g => g.Key)
            .Skip(-1, false)
            .Take(-1, false)
            .Select(g => g.Key)
            .Skip(1)
            .Take(1);

        // Slicing semantics stay intact (Skip(-1)/Take(-1) are no-ops at evaluation time; first value preserved).
        var customers = new List<Customer> { new(1, "A", 1), new(2, "B", 1), new(3, "C", 1) };
        skipNegOnePre.Evaluate(customers).Should().Equal("A", "B", "C");
        takeNegOnePre.Evaluate(customers).Should().Equal("A", "B", "C");
        inactiveNegOne.Evaluate(customers).Should().Equal("B");

        // WithProjectionOf preserves _hasSkip/_hasTake on the cloned plan.
        var source = new Specification<Customer>();
        var clonedSkip = source.WithProjectionOf(skipNegOnePre);
        var clonedTake = source.WithProjectionOf(takeNegOnePre);
        clonedSkip.Evaluate(customers).Should().Equal("A", "B", "C");
        clonedTake.Evaluate(customers).Should().Equal("A", "B", "C");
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
        stripOrdered.EnableCache("key").Should().NotBeAssignableTo<IOrderedGroupedResultSpecificationBuilder<Customer, string>>();
        stripOrdered.WithCacheKey("key2").Should().NotBeAssignableTo<IOrderedGroupedResultSpecificationBuilder<Customer, string>>();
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
