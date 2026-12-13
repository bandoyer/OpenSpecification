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

    private sealed class CustomProjectedOrder(
        bool isDistinct,
        OrderExpressionInfo<Customer>[] entityOrders,
        IEnumerable<OrderExpressionInfo<string>> resultOrders,
        int skip = -1, int resultTake = -1) : ISpecification<Customer, string>
    {
        public Expression<Func<Customer, string>>? Selector => c => c.Name;
        public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
        public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
        Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => resultOrders;
        public int ResultSkip => -1;
        public int ResultTake => resultTake;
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

    private sealed class InjectedResultOrderSpec : Specification<Customer, string>
    {
        public InjectedResultOrderSpec(params OrderTypeEnum[] steps)
        {
            Query.Select(c => c.Name);
            foreach (var step in steps) AddResultOrderStep(n => n, step);
        }
    }

    private sealed class GroupedInjectedResultOrderSpec : Specification<Customer, string>
    {
        public GroupedInjectedResultOrderSpec(bool withGroupOrder, params OrderTypeEnum[] steps)
        {
            if (withGroupOrder)
            {
                Query.GroupBy(c => c.City).OrderBy(g => g.Key).Select(g => g.Key);
            }
            else
            {
                Query.GroupBy(c => c.City).Select(g => g.Key);
            }
            foreach (var step in steps) AddResultOrderStep(n => n, step);
        }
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReusingCustomProjection_PreservesOrderingAcrossOperations(bool orderEntities)
    {
        var spec = orderEntities
            ? new CustomProjectedOrder(false, [OrderExpressionInfo<Customer>.Create(c => c.Id, OrderTypeEnum.OrderByDescending)], [], skip: 0)
            : new CustomProjectedOrder(true, [], ReadSteps());
        var repo = new InMemoryRepository<Customer>(_customers);
        var filter = new PagingFilter { Page = 1, PageSize = 1 };

        spec.Describe().Should().Contain(orderEntities ? "Skip(0)" : "ResultOrderBy(1)");
        (await repo.CountAsync(spec)).Should().Be(2);
        (await repo.AnyAsync(spec)).Should().BeTrue();
        (await repo.ListAsync(spec)).Should().Equal("bob", "ann");
        (await repo.PagedListAsync(spec, filter)).Items.Should().Equal("bob");
        spec.Evaluate(_customers).Should().Equal("bob", "ann");

        static IEnumerable<OrderExpressionInfo<string>> ReadSteps()
        {
            yield return OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.OrderByDescending);
        }
    }

    [Fact]
    public void CustomEntityOrder_AppliesBeforeProjectedTake()
    {
        var order = OrderExpressionInfo<Customer>.Create(c => c.Id, OrderTypeEnum.OrderByDescending);
        var spec = new CustomProjectedOrder(false, [order], [], resultTake: 1);
        spec.Evaluate(_customers).Should().Equal("bob");
    }

    [Fact]
    public async Task PagedListAsync_RejectsCustomProjectionConflictBeforeCallingEvaluator()
    {
        var repo = new InMemoryRepository<Customer>(_customers, evaluator: new UnexpectedEvaluator());
        var spec = new CustomProjectedOrder(false,
            [OrderExpressionInfo<Customer>.Create(c => c.Id, OrderTypeEnum.OrderBy)],
            [OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.OrderBy)], skip: 0);

        await FluentActions.Awaiting(() => repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 1 }))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*applies entity Skip or Take before post-projection OrderBy*");
    }

    private sealed class UnexpectedEvaluator : InMemorySpecificationEvaluator
    {
        public override PagedResult<TResult> EvaluatePaged<T, TResult>(
            IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter, PaginationSettings settings)
            => throw new InvalidOperationException("An invalid projection reached the evaluator.");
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
    }

    [Theory]
    [InlineData(new[] { OrderTypeEnum.ThenBy })]
    [InlineData(new[] { OrderTypeEnum.ThenByDescending, OrderTypeEnum.OrderBy })]
    public void LeadingThenBy_BuiltInResultOrderExpressions_ThrowsArgumentException(OrderTypeEnum[] steps)
    {
        var spec = new InjectedResultOrderSpec(steps);
        var filter = new PagingFilter { Page = 1, PageSize = 5 };
        const string expected = "Specification 'InjectedResultOrderSpec' starts its ResultOrderExpressions with ThenBy or ThenByDescending. " +
            "An order chain needs a leading OrderBy or OrderByDescending step before any ThenBy or ThenByDescending step.*";

        FluentActions.Invoking(() => spec.Evaluate(_customers).ToList()).Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
        FluentActions.Invoking(() => spec.EvaluatePaged(_customers, filter)).Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
    }

    [Fact]
    public void LeadingThenBy_GroupedBuiltInResultOrderExpressions_ThrowsArgumentException()
    {
        var spec = new GroupedInjectedResultOrderSpec(withGroupOrder: false, OrderTypeEnum.ThenBy);
        var filter = new PagingFilter { Page = 1, PageSize = 5 };
        const string expected = "Specification 'GroupedInjectedResultOrderSpec' starts its ResultOrderExpressions with ThenBy or ThenByDescending. " +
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

        var groupOrderPlusThenBy = new GroupedInjectedResultOrderSpec(withGroupOrder: true, OrderTypeEnum.ThenBy);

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
        FluentActions.Invoking(() => plan.ApplyGroupProjection(_customers.AsQueryable(), spec))
            .Should().Throw<SelectorNotFoundException>().WithMessage(expected);
        FluentActions.Invoking(() => plan.Count(_customers, true, spec))
            .Should().Throw<SelectorNotFoundException>().WithMessage(expected);
    }
}
