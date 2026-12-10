using System.Threading.Tasks;
using OpenSpecification.Paging;
using OpenSpecification.Testing;

namespace Tests;

// #136: the exceptions a misbuilt specification throws name the specification's type and say how to fix it.
public class ActionableExceptionMessagesTests
{
    public record Customer(int Id, string Name, string City);

    private static readonly Customer[] _customers = [new(1, "ann", "oslo"), new(2, "bob", "lima")];

    private const string SelectorFix = "Use Select(), SelectMany(), or GroupBy(...).Select(...) in the specification to define the projection.";
    private const string ConcurrentFix = "Keep only one of Select(), SelectMany(), or GroupBy(...).Select(...) in the specification.";
    private const string ChainFix = "Start the ordering with a single OrderBy() or OrderByDescending() and continue it with ThenBy() or ThenByDescending().";

    private sealed class TwoSkips : Specification<Customer>
    {
        public TwoSkips() => Query.Skip(1).Skip(2);
    }

    private sealed class TwoTakes : Specification<Customer>
    {
        public TwoTakes() => Query.Take(1).Take(2);
    }

    private sealed class TwoGroupBys : Specification<Customer, string>
    {
        public TwoGroupBys()
        {
            Query.GroupBy(c => c.City, g => g.Key);
            Query.GroupBy(c => c.Name, g => g.Key);
        }
    }

    private sealed class TwoGroupSkips : Specification<Customer, string>
    {
        public TwoGroupSkips() => Query.GroupBy(c => c.City).Skip(1).Select(g => g.Key).Skip(2);
    }

    private sealed class TwoGroupTakes : Specification<Customer, string>
    {
        public TwoGroupTakes() => Query.GroupBy(c => c.City).Take(1).Select(g => g.Key).Take(2);
    }

    private sealed class NoSelector : Specification<Customer, string>
    {
        public NoSelector() => Query.Where(c => c.Id > 0);
    }

    private sealed class GroupAndSelect : Specification<Customer, string>
    {
        public GroupAndSelect()
        {
            Query.Select(c => c.Name);
            Query.GroupBy(c => c.City, g => g.Key);
        }
    }

    private sealed class TwoOrderChains : Specification<Customer>
    {
        public TwoOrderChains()
        {
            Query.OrderBy(c => c.Name);
            Query.OrderBy(c => c.City);
        }
    }

    private sealed class TwoResultChains : Specification<Customer, string>
    {
        public TwoResultChains()
        {
            Query.Select(c => c.Name).OrderBy(n => n);
            Query.Select(c => c.Name).OrderByDescending(n => n.Length);
        }
    }

    private sealed class TwoGroupChains : Specification<Customer, string>
    {
        public TwoGroupChains()
        {
            var grouped = Query.GroupBy(c => c.City);
            grouped.OrderBy(g => g.Key);
            grouped.OrderByDescending(g => g.Count()).Select(g => g.Key);
        }
    }

    private sealed class GroupByAfterOrder : Specification<Customer, string>
    {
        public GroupByAfterOrder()
        {
            Query.OrderBy(c => c.Name);
            Query.GroupBy(c => c.City, g => g.Key);
        }
    }

    private sealed class DistinctAfterOrder : Specification<Customer, string>
    {
        public DistinctAfterOrder()
        {
            Query.OrderBy(c => c.Name);
            Query.Select(c => c.Name).Distinct();
        }
    }

    // A hand-written specification: only OrderExpressions are set.
    private sealed class CustomOrder(params OrderExpressionInfo<Customer>[] orders) : ISpecification<Customer>
    {
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => orders;
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => -1;
        public Func<IEnumerable<Customer>, IEnumerable<Customer>>? PostProcessingAction => null;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IsDistinct => false;
        public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
        public bool IsSatisfiedBy(Customer entity) => true;
        public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
        public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    // Re-implements ResultOrderExpressions with a sequence that can be read only once (review finding, #136).
    private sealed class SinglePassResultOrder : Specification<Customer, int>, ISpecification<Customer, int>
    {
        private readonly Queue<OrderExpressionInfo<int>> _steps = new([OrderExpressionInfo<int>.Create(n => n, OrderTypeEnum.OrderByDescending)]);

        public SinglePassResultOrder() => Query.Select(c => c.Id).Distinct().Take(1);

        IEnumerable<OrderExpressionInfo<int>> ISpecification<Customer, int>.ResultOrderExpressions => ReadSteps();

        private IEnumerable<OrderExpressionInfo<int>> ReadSteps()
        {
            while (_steps.TryDequeue(out var step)) yield return step;
        }
    }

    private sealed class CustomProjectedOrder(
        bool isDistinct,
        OrderExpressionInfo<Customer>[] entityOrders,
        OrderExpressionInfo<string>[] resultOrders,
        int skip = -1) : ISpecification<Customer, string>
    {
        public Expression<Func<Customer, string>>? Selector => c => c.Name;
        public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
        public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
        Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => resultOrders;
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => entityOrders;
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => skip;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IsDistinct => isDistinct;
        public IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
        IEnumerable<Customer> ISpecification<Customer>.Evaluate(IEnumerable<Customer> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, (ISpecification<Customer>)this);
        public bool IsSatisfiedBy(Customer entity) => true;
        public PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
        public PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
        PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Customer>)this, filter);
        PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Customer>)this, filter, settings);
    }

    private sealed class ReimplResultOrderSpec : Specification<Customer, string>, ISpecification<Customer, string>
    {
        private readonly OrderTypeEnum[] _steps;

        public ReimplResultOrderSpec(params OrderTypeEnum[] steps)
        {
            _steps = steps;
            Query.Select(c => c.Name);
        }

        IEnumerable<OrderExpressionInfo<string>> ISpecification<Customer, string>.ResultOrderExpressions
            => _steps.Select(s => OrderExpressionInfo<string>.Create(n => n, s));
    }

    private sealed class GroupedReimplResultOrderSpec : Specification<Customer, string>, ISpecification<Customer, string>
    {
        private readonly OrderTypeEnum[] _steps;

        public GroupedReimplResultOrderSpec(bool withGroupOrder, params OrderTypeEnum[] steps)
        {
            _steps = steps;
            if (withGroupOrder)
            {
                Query.GroupBy(c => c.City).OrderBy(g => g.Key).Select(g => g.Key);
            }
            else
            {
                Query.GroupBy(c => c.City).Select(g => g.Key);
            }
        }

        IEnumerable<OrderExpressionInfo<string>> ISpecification<Customer, string>.ResultOrderExpressions
            => _steps.Select(s => OrderExpressionInfo<string>.Create(n => n, s));
    }

    private sealed class GroupedSpecWithInjectedOrder : Specification<Customer, string>
    {
        public GroupedSpecWithInjectedOrder(bool isDistinct, params OrderTypeEnum[] groupOrders)
        {
            var grouped = Query.GroupBy(c => c.City);
            var plan = (GroupingStagePlan<Customer, string, string>)GroupByPlan!;
            foreach (var orderType in groupOrders)
            {
                plan.AddOrderStep(g => g.Key, orderType);
            }

            var selected = grouped.Select(g => g.Key);
            if (isDistinct)
            {
                selected.Distinct();
            }
        }
    }

    [Fact]
    public void ResultOrderExpressions_AreReadOnce_SoASinglePassSequenceStillOrders()
    {
        new SinglePassResultOrder().Evaluate(_customers).Should().Equal(2);
    }

    [Fact]
    public void DuplicateSkipAndTake_NameTheSpecification()
    {
        FluentActions.Invoking(() => new TwoSkips()).Should().Throw<DuplicateSkipException>()
            .WithMessage("Specification 'TwoSkips' calls Skip() more than once. Call Skip() only once in the same specification.");
        FluentActions.Invoking(() => new TwoTakes()).Should().Throw<DuplicateTakeException>()
            .WithMessage("Specification 'TwoTakes' calls Take() more than once. Call Take() only once in the same specification.");
    }

    [Fact]
    public void DuplicateGroupBy_NamesTheSpecification()
    {
        FluentActions.Invoking(() => new TwoGroupBys()).Should().Throw<DuplicateGroupByException>()
            .WithMessage("Specification 'TwoGroupBys' calls GroupBy() more than once. Call GroupBy() only once*composite key*");
    }

    [Fact]
    public void DuplicateGroupSkipAndTake_NameTheSpecification()
    {
        FluentActions.Invoking(() => new TwoGroupSkips()).Should().Throw<DuplicateSkipException>()
            .WithMessage("Specification 'TwoGroupSkips' calls Skip() more than once on its GroupBy(...) stage. Call the group Skip() only once, either before or after .Select(...).");
        FluentActions.Invoking(() => new TwoGroupTakes()).Should().Throw<DuplicateTakeException>()
            .WithMessage("Specification 'TwoGroupTakes' calls Take() more than once on its GroupBy(...) stage. Call the group Take() only once, either before or after .Select(...).");
    }

    [Fact]
    public void SelectorNotFound_NamesTheSpecification_OnEveryInMemoryPath()
    {
        var spec = new NoSelector();
        var expected = $"Specification 'NoSelector' has no selector transform defined. {SelectorFix}";

        FluentActions.Invoking(() => spec.Evaluate(_customers).ToList()).Should().Throw<SelectorNotFoundException>().WithMessage(expected);
        FluentActions.Invoking(() => spec.EvaluatePaged(_customers, new PagingFilter { Page = 1, PageSize = 1 })).Should().Throw<SelectorNotFoundException>().WithMessage(expected);
    }

    [Fact]
    public void ConcurrentSelectors_NamesTheSpecification()
    {
        FluentActions.Invoking(() => new GroupAndSelect().Evaluate(_customers).ToList()).Should().Throw<ConcurrentSelectorsException>()
            .WithMessage($"Specification 'GroupAndSelect' defines more than one selector transform. {ConcurrentFix}");
    }

    [Fact]
    public void DuplicateOrderChain_NamesTheSpecification_ForEntityResultAndGroupOrdering()
    {
        FluentActions.Invoking(() => new TwoOrderChains().Evaluate(_customers).ToList()).Should().Throw<DuplicateOrderChainException>()
            .WithMessage($"Specification 'TwoOrderChains' contains more than one order chain. {ChainFix}");
        FluentActions.Invoking(() => new TwoResultChains().Evaluate(_customers).ToList()).Should().Throw<DuplicateOrderChainException>()
            .WithMessage($"Specification 'TwoResultChains' contains more than one order chain. {ChainFix}");
        FluentActions.Invoking(() => new TwoGroupChains().Evaluate(_customers).ToList()).Should().Throw<DuplicateOrderChainException>()
            .WithMessage($"Specification 'TwoGroupChains' contains more than one order chain. {ChainFix}");
    }

    [Fact]
    public void DuplicateOrderChain_NamesTheSpecification_ForCustomSpecification()
    {
        var spec = new CustomOrder(
            OrderExpressionInfo<Customer>.Create(c => c.Name, OrderTypeEnum.OrderBy),
            OrderExpressionInfo<Customer>.Create(c => c.City, OrderTypeEnum.OrderByDescending));

        FluentActions.Invoking(() => spec.Evaluate(_customers).ToList()).Should().Throw<DuplicateOrderChainException>()
            .WithMessage($"Specification 'CustomOrder' contains more than one order chain. {ChainFix}");
        FluentActions.Invoking(() => OrderEvaluator.Instance.GetQuery(_customers.AsQueryable(), spec)).Should().Throw<DuplicateOrderChainException>()
            .WithMessage("Specification 'CustomOrder'*");
    }

    [Theory]
    [InlineData(OrderTypeEnum.ThenBy)]
    [InlineData(OrderTypeEnum.ThenByDescending)]
    public void LeadingThenBy_ThrowsArgumentException_NamingTheSpecification(OrderTypeEnum orderType)
    {
        var spec = new CustomOrder(OrderExpressionInfo<Customer>.Create(c => c.Name, orderType));
        const string expected = "Specification 'CustomOrder' starts its OrderExpressions with ThenBy or ThenByDescending. " +
            "An order chain needs a leading OrderBy or OrderByDescending step before any ThenBy or ThenByDescending step.*";

        FluentActions.Invoking(() => spec.Evaluate(_customers).ToList()).Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
        FluentActions.Invoking(() => OrderEvaluator.Instance.GetQuery(_customers.AsQueryable(), spec)).Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
    }

    [Fact]
    public void LeadingThenBy_AfterAnOrderBy_StillOrders()
    {
        var spec = new CustomOrder(
            OrderExpressionInfo<Customer>.Create(c => c.City, OrderTypeEnum.OrderBy),
            OrderExpressionInfo<Customer>.Create(c => c.Name, OrderTypeEnum.ThenBy));

        spec.Evaluate(_customers).Select(c => c.Name).Should().Equal("bob", "ann");
    }

    [Theory]
    [InlineData(false, new[] { OrderTypeEnum.ThenBy })]
    [InlineData(false, new[] { OrderTypeEnum.ThenByDescending })]
    [InlineData(false, new[] { OrderTypeEnum.ThenBy, OrderTypeEnum.OrderBy })]
    [InlineData(false, new[] { OrderTypeEnum.ThenBy, OrderTypeEnum.ThenByDescending })]
    [InlineData(true, new[] { OrderTypeEnum.ThenBy })]
    public async Task LeadingThenBy_CustomResultOrderExpressions_ThrowsArgumentException_OnAllPaths(bool isDistinct, OrderTypeEnum[] steps)
    {
        var orderInfos = steps.Select(s => OrderExpressionInfo<string>.Create(n => n, s)).ToArray();
        var spec = new CustomProjectedOrder(isDistinct, [], orderInfos);
        var filter = new PagingFilter { Page = 1, PageSize = 5 };
        var repo = new InMemoryRepository<Customer>(_customers);
        const string expected = "Specification 'CustomProjectedOrder' starts its ResultOrderExpressions with ThenBy or ThenByDescending. " +
            "An order chain needs a leading OrderBy or OrderByDescending step before any ThenBy or ThenByDescending step.*";

        FluentActions.Invoking(() => spec.Evaluate(_customers).ToList()).Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
        FluentActions.Invoking(() => spec.EvaluatePaged(_customers, filter)).Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
        (await FluentActions.Awaiting(() => repo.ListAsync(spec)).Should().ThrowAsync<ArgumentException>()
                .WithParameterName("specification").WithMessage(expected))
            .Which.GetType().Should().Be<ArgumentException>();

        var oneOrMany = ResultOrderHelper.GetSteps(spec);
        FluentActions.Invoking(() => ResultOrderHelper.Apply(_customers.Select(c => c.Name).AsQueryable(), oneOrMany, spec))
            .Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
    }

    [Theory]
    [InlineData(new[] { OrderTypeEnum.ThenBy })]
    [InlineData(new[] { OrderTypeEnum.ThenByDescending, OrderTypeEnum.OrderBy })]
    public void LeadingThenBy_ReimplementedResultOrderExpressions_ThrowsArgumentException(OrderTypeEnum[] steps)
    {
        var spec = new ReimplResultOrderSpec(steps);
        var filter = new PagingFilter { Page = 1, PageSize = 5 };
        const string expected = "Specification 'ReimplResultOrderSpec' starts its ResultOrderExpressions with ThenBy or ThenByDescending. " +
            "An order chain needs a leading OrderBy or OrderByDescending step before any ThenBy or ThenByDescending step.*";

        FluentActions.Invoking(() => spec.Evaluate(_customers).ToList()).Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
        FluentActions.Invoking(() => spec.EvaluatePaged(_customers, filter)).Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
        FluentActions.Invoking(() => ResultOrderHelper.Apply(_customers.Select(c => c.Name).AsQueryable(), ResultOrderHelper.GetSteps(spec), spec))
            .Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
    }

    [Fact]
    public void LeadingThenBy_GroupedReimplementedResultOrderExpressions_ThrowsArgumentException()
    {
        var spec = new GroupedReimplResultOrderSpec(withGroupOrder: false, OrderTypeEnum.ThenBy);
        var filter = new PagingFilter { Page = 1, PageSize = 5 };
        const string expected = "Specification 'GroupedReimplResultOrderSpec' starts its ResultOrderExpressions with ThenBy or ThenByDescending. " +
            "An order chain needs a leading OrderBy or OrderByDescending step before any ThenBy or ThenByDescending step.*";

        FluentActions.Invoking(() => spec.Evaluate(_customers).ToList()).Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
        FluentActions.Invoking(() => spec.EvaluatePaged(_customers, filter)).Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
        FluentActions.Invoking(() => spec.GroupByPlan!.Apply(_customers.AsQueryable(), false, ResultOrderHelper.GetSteps(spec), spec))
            .Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
    }

    [Fact]
    public async Task ResultOrderHelper_HasOrdering_DoesNotMaskThenByOnly_OnConflicts()
    {
        var repo = new InMemoryRepository<Customer>(_customers);

        var entityOrderPlusThenBy = new CustomProjectedOrder(
            isDistinct: false,
            entityOrders: [OrderExpressionInfo<Customer>.Create(c => c.Id, OrderTypeEnum.OrderBy)],
            resultOrders: [OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.ThenBy)]);

        var entitySkipPlusThenBy = new CustomProjectedOrder(
            isDistinct: false,
            entityOrders: [],
            resultOrders: [OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.ThenByDescending)],
            skip: 1);

        var groupOrderPlusThenBy = new GroupedReimplResultOrderSpec(withGroupOrder: true, OrderTypeEnum.ThenBy);

        ResultOrderHelper.HasOrdering(entityOrderPlusThenBy).Should().BeTrue();
        ResultOrderHelper.HasOrdering(entitySkipPlusThenBy).Should().BeTrue();
        ResultOrderHelper.HasOrdering(groupOrderPlusThenBy).Should().BeTrue();

        FluentActions.Invoking(() => entityOrderPlusThenBy.Evaluate(_customers).ToList())
            .Should().Throw<NotSupportedException>().WithMessage("*combines entity OrderBy with post-projection OrderBy*");
        await FluentActions.Awaiting(() => repo.CountAsync(entityOrderPlusThenBy))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*combines entity OrderBy with post-projection OrderBy*");
        await FluentActions.Awaiting(() => repo.AnyAsync(entityOrderPlusThenBy))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*combines entity OrderBy with post-projection OrderBy*");

        FluentActions.Invoking(() => entitySkipPlusThenBy.Evaluate(_customers).ToList())
            .Should().Throw<NotSupportedException>().WithMessage("*applies entity Skip or Take before post-projection OrderBy*");
        await FluentActions.Awaiting(() => repo.CountAsync(entitySkipPlusThenBy))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*applies entity Skip or Take before post-projection OrderBy*");

        FluentActions.Invoking(() => groupOrderPlusThenBy.Evaluate(_customers).ToList())
            .Should().Throw<NotSupportedException>().WithMessage("*combines group OrderBy with post-select OrderBy*");
        await FluentActions.Awaiting(() => repo.CountAsync(groupOrderPlusThenBy))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*combines group OrderBy with post-select OrderBy*");
    }

    [Theory]
    [InlineData(new[] { OrderTypeEnum.ThenBy })]
    [InlineData(new[] { OrderTypeEnum.ThenByDescending })]
    [InlineData(new[] { OrderTypeEnum.ThenBy, OrderTypeEnum.OrderBy })]
    [InlineData(new[] { OrderTypeEnum.ThenBy, OrderTypeEnum.ThenByDescending })]
    public void LeadingThenBy_GroupingStagePlan_ThrowsArgumentException_OnQueryableAndEnumerable(OrderTypeEnum[] steps)
    {
        var spec = new GroupedSpecWithInjectedOrder(isDistinct: false, steps);
        var filter = new PagingFilter { Page = 1, PageSize = 5 };
        const string expected = "Specification 'GroupedSpecWithInjectedOrder' starts its group ordering with ThenBy or ThenByDescending. " +
            "An order chain needs a leading OrderBy or OrderByDescending step before any ThenBy or ThenByDescending step.*";

        FluentActions.Invoking(() => spec.Evaluate(_customers).ToList()).Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
        FluentActions.Invoking(() => spec.EvaluatePaged(_customers, filter)).Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
        FluentActions.Invoking(() => spec.GroupByPlan!.Apply(_customers.AsQueryable(), false, default, spec))
            .Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
    }

    [Fact]
    public void GroupingStagePlan_HasOrdering_DoesNotMaskThenByOnly()
    {
        var spec = new GroupedSpecWithInjectedOrder(isDistinct: true, OrderTypeEnum.ThenBy);

        spec.GroupByPlan!.HasOrdering.Should().BeTrue();
        FluentActions.Invoking(() => spec.Evaluate(_customers).ToList())
            .Should().Throw<NotSupportedException>().WithMessage("*orders groups before a distinct grouped projection*");
    }

    [Fact]
    public void ShapeNotSupportedExceptions_NameTheSpecification()
    {
        FluentActions.Invoking(() => new GroupByAfterOrder().Evaluate(_customers).ToList()).Should().Throw<NotSupportedException>()
            .WithMessage("Specification 'GroupByAfterOrder' orders entities before GroupBy, which is not supported. Remove entity OrderBy from the specification.");
        FluentActions.Invoking(() => new DistinctAfterOrder().Evaluate(_customers).ToList()).Should().Throw<NotSupportedException>()
            .WithMessage("Specification 'DistinctAfterOrder' orders entities before a distinct projection, which is not supported. Remove OrderBy from the specification.");
    }

    [Fact]
    public void BulkGuard_NamesTheProjectionSpecification()
    {
        FluentActions.Invoking(() => BulkSpecificationGuard.EnsureEntitySpecification<Customer>(new NoSelector())).Should().Throw<NotSupportedException>()
            .WithMessage("Specification 'NoSelector' is a projection specification (ISpecification<T, TResult>), which bulk operations don't support. Use an entity specification (ISpecification<T>) instead.");
    }

    private sealed class GroupedNoResultSelector : Specification<Customer, string>
    {
        public GroupedNoResultSelector() => Query.GroupBy(c => c.City);
    }

    [Fact]
    public void GroupByPlan_DefensiveSelectorNotFound_NamesTheSpecification()
    {
        var spec = new GroupedNoResultSelector();
        var plan = spec.GroupByPlan!;
        var expected = $"Specification 'GroupedNoResultSelector' has no selector transform defined. {SelectorFix}";

        FluentActions.Invoking(() => plan.Apply(_customers.AsQueryable(), false, default, spec))
            .Should().Throw<SelectorNotFoundException>().WithMessage(expected);
        FluentActions.Invoking(() => plan.Apply(_customers, false, default, spec))
            .Should().Throw<SelectorNotFoundException>().WithMessage(expected);

        var applyGroupProj = plan.GetType().GetMethod("ApplyGroupProjection")!;
        var countMethod = plan.GetType().GetMethod("Count")!;
        object?[] projArgs = applyGroupProj.GetParameters().Length == 2
            ? [_customers.AsQueryable(), spec]
            : [_customers.AsQueryable()];
        object?[] countArgs = countMethod.GetParameters().Length == 3
            ? [_customers, true, spec]
            : [_customers, true];

        Action invokeProj = () =>
        {
            try { applyGroupProj.Invoke(plan, projArgs); }
            catch (System.Reflection.TargetInvocationException tie) { throw tie.InnerException!; }
        };
        Action invokeCount = () =>
        {
            try { countMethod.Invoke(plan, countArgs); }
            catch (System.Reflection.TargetInvocationException tie) { throw tie.InnerException!; }
        };

        invokeProj.Should().Throw<SelectorNotFoundException>().WithMessage(expected);
        invokeCount.Should().Throw<SelectorNotFoundException>().WithMessage(expected);
    }
}
