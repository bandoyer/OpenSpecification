namespace OpenSpecification;

internal interface IGroupByPlan<T, TResult>
{
    bool HasResultSelector { get; }
    LambdaExpression? ResultSelectorExpression { get; }
    bool HasOrdering { get; }
    int Skip { get; }
    int Take { get; }
    void Describe(SpecificationDescription description);
    void SetSkip(int skip, object specification);
    void SetTake(int take, object specification);
    IQueryable<TResult> Apply(IQueryable<T> criteriaSource, bool isDistinct, OneOrMany<OrderExpressionInfo<TResult>> resultOrderSteps, object specification);
    IEnumerable<TResult> Apply(IEnumerable<T> criteriaSource, bool isDistinct, OneOrMany<OrderExpressionInfo<TResult>> resultOrderSteps, object specification);
    IQueryable<int> ApplyCount(IQueryable<T> criteriaSource);
    // Kept alongside the specification-aware overloads for binary compatibility with OpenSpecification.EntityFrameworkCore 12.0.0.
    IQueryable<TResult> ApplyGroupProjection(IQueryable<T> criteriaSource);
    IQueryable<TResult> ApplyGroupProjection(IQueryable<T> criteriaSource, object specification);
    int Count(IEnumerable<T> criteriaSource, bool isDistinct);
    int Count(IEnumerable<T> criteriaSource, bool isDistinct, object specification);
    bool Any(IEnumerable<T> criteriaSource);
    IGroupByPlan<T, TResult> Clone();
}

internal sealed class GroupHavingPredicate<TKey, T>
{
    private Func<IGrouping<TKey, T>, bool>? _compiledPredicate;

    public Expression<Func<IGrouping<TKey, T>, bool>> Predicate { get; }

    public Func<IGrouping<TKey, T>, bool> CompiledPredicate => _compiledPredicate ??= Predicate.Compile();

    public GroupHavingPredicate(Expression<Func<IGrouping<TKey, T>, bool>> predicate)
    {
        Predicate = predicate ?? throw new ArgumentNullException(nameof(predicate));
    }
}

internal abstract class GroupOrderStep<T, TKey>
{
    public OrderTypeEnum OrderType { get; }

    public bool IsPrimary => OrderType is OrderTypeEnum.OrderBy or OrderTypeEnum.OrderByDescending;
    public bool IsSecondary => OrderType is OrderTypeEnum.ThenBy or OrderTypeEnum.ThenByDescending;

    protected GroupOrderStep(OrderTypeEnum orderType)
    {
        OrderType = orderType;
    }

    public abstract IOrderedQueryable<IGrouping<TKey, T>> ApplyPrimary(IQueryable<IGrouping<TKey, T>> source);
    public abstract IOrderedQueryable<IGrouping<TKey, T>> ApplyThen(IOrderedQueryable<IGrouping<TKey, T>> source);
    public abstract IOrderedEnumerable<IGrouping<TKey, T>> ApplyPrimary(IEnumerable<IGrouping<TKey, T>> source);
    public abstract IOrderedEnumerable<IGrouping<TKey, T>> ApplyThen(IOrderedEnumerable<IGrouping<TKey, T>> source);
}

internal sealed class GroupOrderStep<T, TKey, TOrderKey> : GroupOrderStep<T, TKey>
{
    private Func<IGrouping<TKey, T>, TOrderKey>? _compiledKeySelector;

    public Expression<Func<IGrouping<TKey, T>, TOrderKey>> KeySelector { get; }

    private Func<IGrouping<TKey, T>, TOrderKey> CompiledKeySelector => _compiledKeySelector ??= KeySelector.Compile();

    public GroupOrderStep(Expression<Func<IGrouping<TKey, T>, TOrderKey>> keySelector, OrderTypeEnum orderType)
        : base(orderType)
    {
        KeySelector = keySelector ?? throw new ArgumentNullException(nameof(keySelector));
    }

    public override IOrderedQueryable<IGrouping<TKey, T>> ApplyPrimary(IQueryable<IGrouping<TKey, T>> source)
        => OrderType == OrderTypeEnum.OrderByDescending
            ? source.OrderByDescending(KeySelector)
            : source.OrderBy(KeySelector);

    public override IOrderedQueryable<IGrouping<TKey, T>> ApplyThen(IOrderedQueryable<IGrouping<TKey, T>> source)
        => OrderType == OrderTypeEnum.ThenByDescending
            ? source.ThenByDescending(KeySelector)
            : source.ThenBy(KeySelector);

    public override IOrderedEnumerable<IGrouping<TKey, T>> ApplyPrimary(IEnumerable<IGrouping<TKey, T>> source)
        => OrderType == OrderTypeEnum.OrderByDescending
            ? source.OrderByDescending(CompiledKeySelector)
            : source.OrderBy(CompiledKeySelector);

    public override IOrderedEnumerable<IGrouping<TKey, T>> ApplyThen(IOrderedEnumerable<IGrouping<TKey, T>> source)
        => OrderType == OrderTypeEnum.ThenByDescending
            ? source.ThenByDescending(CompiledKeySelector)
            : source.ThenBy(CompiledKeySelector);
}

internal sealed class GroupingStagePlan<T, TKey, TResult> : IGroupByPlan<T, TResult>
{
    private Func<T, TKey>? _compiledKeySelector;
    private Func<IGrouping<TKey, T>, TResult>? _compiledResultSelector;
    private Expression<Func<IGrouping<TKey, T>, TResult>>? _resultSelector;
    private OneOrMany<GroupHavingPredicate<TKey, T>> _havingPredicates = new();
    private OneOrMany<GroupOrderStep<T, TKey>> _orderSteps = new();

    public Expression<Func<T, TKey>> KeySelector { get; }

    public Expression<Func<IGrouping<TKey, T>, TResult>>? ResultSelector
    {
        get => _resultSelector;
        set
        {
            _resultSelector = value;
            _compiledResultSelector = null;
        }
    }

    public bool HasResultSelector => _resultSelector is not null;

    public bool HasOrdering => !_orderSteps.IsEmpty;

    private bool _hasSkip;
    private bool _hasTake;

    public int Skip { get; private set; } = -1;

    public int Take { get; private set; } = -1;

    public GroupingStagePlan(Expression<Func<T, TKey>> keySelector)
    {
        KeySelector = keySelector ?? throw new ArgumentNullException(nameof(keySelector));
    }

    private GroupingStagePlan(
        Expression<Func<T, TKey>> keySelector,
        Func<T, TKey>? compiledKeySelector,
        Expression<Func<IGrouping<TKey, T>, TResult>>? resultSelector,
        Func<IGrouping<TKey, T>, TResult>? compiledResultSelector,
        OneOrMany<GroupHavingPredicate<TKey, T>> havingPredicates,
        OneOrMany<GroupOrderStep<T, TKey>> orderSteps,
        bool hasSkip,
        int skip,
        bool hasTake,
        int take)
    {
        KeySelector = keySelector;
        _compiledKeySelector = compiledKeySelector;
        _resultSelector = resultSelector;
        _compiledResultSelector = compiledResultSelector;
        _havingPredicates = havingPredicates;
        _orderSteps = orderSteps;
        _hasSkip = hasSkip;
        Skip = skip;
        _hasTake = hasTake;
        Take = take;
    }

    public void Describe(SpecificationDescription description)
    {
        description.Flag("GroupBy", true);
        var builder = description.Builder;
        builder.Append('(');
        var parts = new SpecificationDescription(builder, nested: true);
        parts.Count("Having", _havingPredicates.Count);
        parts.Count("OrderBy", _orderSteps.Count);
        parts.Flag("Select", HasResultSelector);
        parts.Count("Skip", Skip, _hasSkip);
        parts.Count("Take", Take, _hasTake);
        builder.Append(')');
    }

    public void SetSkip(int skip, object specification)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        if (_hasSkip) throw SpecificationErrors.DuplicateGroupSkip(specification);
        _hasSkip = true;
        Skip = skip;
    }

    public void SetTake(int take, object specification)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(take);
        if (_hasTake) throw SpecificationErrors.DuplicateGroupTake(specification);
        _hasTake = true;
        Take = take;
    }

    public void AddHaving(Expression<Func<IGrouping<TKey, T>, bool>> predicate)
        => _havingPredicates.Add(new GroupHavingPredicate<TKey, T>(predicate));

    public void AddOrderStep<TOrderKey>(Expression<Func<IGrouping<TKey, T>, TOrderKey>> keySelector, OrderTypeEnum orderType)
        => _orderSteps.Add(new GroupOrderStep<T, TKey, TOrderKey>(keySelector, orderType));

    private IQueryable<IGrouping<TKey, T>> ApplyGroupAndHaving(IQueryable<T> criteriaSource)
    {
        var grouped = criteriaSource.GroupBy(KeySelector);

        if (_havingPredicates.SingleOrDefault is { } singleHaving)
        {
            grouped = grouped.Where(singleHaving.Predicate);
        }
        else if (!_havingPredicates.IsEmpty)
        {
            foreach (var having in _havingPredicates.List)
            {
                grouped = grouped.Where(having.Predicate);
            }
        }

        return grouped;
    }

    public IQueryable<TResult> Apply(IQueryable<T> criteriaSource, bool isDistinct, OneOrMany<OrderExpressionInfo<TResult>> resultOrderSteps, object specification)
    {
        var resultSelector = _resultSelector ?? throw SpecificationErrors.SelectorNotFound(specification);
        var grouped = ApplyGroupAndHaving(criteriaSource);

        if (_orderSteps.SingleOrDefault is { } singleOrder)
        {
            if (singleOrder.IsPrimary)
            {
                grouped = singleOrder.ApplyPrimary(grouped);
            }
            else if (singleOrder.IsSecondary)
            {
                throw SpecificationErrors.LeadingThenBy(specification, "group ordering");
            }
        }
        else if (!_orderSteps.IsEmpty)
        {
            IOrderedQueryable<IGrouping<TKey, T>>? ordered = null;
            var chainCount = 0;
            foreach (var step in _orderSteps.List)
            {
                if (step.IsPrimary)
                {
                    chainCount++;
                    if (chainCount == 2) throw SpecificationErrors.DuplicateOrderChain(specification);
                    ordered = step.ApplyPrimary(grouped);
                }
                else if (step.IsSecondary)
                {
                    ordered = step.ApplyThen(ordered ?? throw SpecificationErrors.LeadingThenBy(specification, "group ordering"));
                }
            }

            if (ordered is not null)
            {
                grouped = ordered;
            }
        }

        var projected = grouped.Select(resultSelector);

        if (isDistinct)
        {
            projected = projected.Distinct();
        }

        if (!resultOrderSteps.IsEmpty)
        {
            projected = ResultOrderHelper.Apply(projected, resultOrderSteps, specification);
        }

        // If skip is 0, avoid adding to the IQueryable, as PaginationEvaluator does.
        if (Skip > 0)
        {
            projected = projected.Skip(Skip);
        }

        if (Take >= 0)
        {
            projected = projected.Take(Take);
        }

        return projected;
    }

    private IEnumerable<IGrouping<TKey, T>> ApplyGroupAndHaving(IEnumerable<T> criteriaSource)
    {
        var keyFunc = _compiledKeySelector ??= KeySelector.Compile();
        var grouped = criteriaSource.GroupBy(keyFunc, EqualityComparer<TKey>.Default);

        if (_havingPredicates.SingleOrDefault is { } singleHaving)
        {
            grouped = grouped.Where(singleHaving.CompiledPredicate);
        }
        else if (!_havingPredicates.IsEmpty)
        {
            foreach (var having in _havingPredicates.List)
            {
                grouped = grouped.Where(having.CompiledPredicate);
            }
        }

        return grouped;
    }

    public IEnumerable<TResult> Apply(IEnumerable<T> criteriaSource, bool isDistinct, OneOrMany<OrderExpressionInfo<TResult>> resultOrderSteps, object specification)
    {
        var resultSelector = _resultSelector ?? throw SpecificationErrors.SelectorNotFound(specification);
        var resultFunc = _compiledResultSelector ??= resultSelector.Compile();
        var grouped = ApplyGroupAndHaving(criteriaSource);

        if (_orderSteps.SingleOrDefault is { } singleOrder)
        {
            if (singleOrder.IsPrimary)
            {
                grouped = singleOrder.ApplyPrimary(grouped);
            }
            else if (singleOrder.IsSecondary)
            {
                throw SpecificationErrors.LeadingThenBy(specification, "group ordering");
            }
        }
        else if (!_orderSteps.IsEmpty)
        {
            IOrderedEnumerable<IGrouping<TKey, T>>? ordered = null;
            var chainCount = 0;
            foreach (var step in _orderSteps.List)
            {
                if (step.IsPrimary)
                {
                    chainCount++;
                    if (chainCount == 2) throw SpecificationErrors.DuplicateOrderChain(specification);
                    ordered = step.ApplyPrimary(grouped);
                }
                else if (step.IsSecondary)
                {
                    ordered = step.ApplyThen(ordered ?? throw SpecificationErrors.LeadingThenBy(specification, "group ordering"));
                }
            }

            if (ordered is not null)
            {
                grouped = ordered;
            }
        }

        var projected = grouped.Select(resultFunc);

        if (isDistinct)
        {
            projected = projected.Distinct();
        }

        if (!resultOrderSteps.IsEmpty)
        {
            projected = ResultOrderHelper.Apply(projected, resultOrderSteps, specification);
        }

        if (Skip > 0)
        {
            projected = projected.Skip(Skip);
        }

        if (Take >= 0)
        {
            projected = projected.Take(Take);
        }

        return projected;
    }

    public IQueryable<int> ApplyCount(IQueryable<T> criteriaSource)
        => ApplyGroupAndHaving(criteriaSource).Select(_ => 1);

    public LambdaExpression? ResultSelectorExpression => _resultSelector;

    IQueryable<TResult> IGroupByPlan<T, TResult>.ApplyGroupProjection(IQueryable<T> criteriaSource)
        => ApplyGroupProjectionCore(criteriaSource, specification: null);

    public IQueryable<TResult> ApplyGroupProjection(IQueryable<T> criteriaSource, object specification)
        => ApplyGroupProjectionCore(criteriaSource, specification);

    private IQueryable<TResult> ApplyGroupProjectionCore(IQueryable<T> criteriaSource, object? specification)
    {
        var resultSelector = _resultSelector ?? throw (specification is not null
            ? SpecificationErrors.SelectorNotFound(specification)
            : new SelectorNotFoundException());
        return ApplyGroupAndHaving(criteriaSource).Select(resultSelector);
    }

    int IGroupByPlan<T, TResult>.Count(IEnumerable<T> criteriaSource, bool isDistinct)
        => CountCore(criteriaSource, isDistinct, specification: null);

    public int Count(IEnumerable<T> criteriaSource, bool isDistinct, object specification)
        => CountCore(criteriaSource, isDistinct, specification);

    private int CountCore(IEnumerable<T> criteriaSource, bool isDistinct, object? specification)
    {
        var grouped = ApplyGroupAndHaving(criteriaSource);
        if (!isDistinct)
        {
            return grouped.Count();
        }

        var resultSelector = _resultSelector ?? throw (specification is not null
            ? SpecificationErrors.SelectorNotFound(specification)
            : new SelectorNotFoundException());
        var resultFunc = _compiledResultSelector ??= resultSelector.Compile();
        return grouped.Select(resultFunc).Distinct().Count();
    }

    public bool Any(IEnumerable<T> criteriaSource)
        => ApplyGroupAndHaving(criteriaSource).Any();

    public IGroupByPlan<T, TResult> Clone()
        => new GroupingStagePlan<T, TKey, TResult>(
            KeySelector,
            _compiledKeySelector,
            _resultSelector,
            _compiledResultSelector,
            _havingPredicates.Clone(),
            _orderSteps.Clone(),
            _hasSkip,
            Skip,
            _hasTake,
            Take);
}

internal static class GroupByHelper
{
    internal static IGroupByPlan<T, TResult>? GetPlan<T, TResult>(ISpecification<T, TResult> specification)
    {
        if (specification is Specification<T, TResult> builtIn)
        {
            return builtIn.GroupByPlan;
        }

        if (specification is Specification<T>)
        {
            throw SpecificationErrors.NotSupported(specification,
                "adds a projection interface to an entity specification",
                "Derive from Specification<T, TResult> and use Query.Select or implement ISpecification<T, TResult> directly.");
        }

        if (specification.IsGrouped)
        {
            throw new NotSupportedException(
                $"Specification '{SpecificationErrors.TypeName(specification)}' returns IsGrouped = true, but only Query.GroupBy(...) on a Specification<T, TResult> can define a GroupBy. " +
                "Derive the specification from Specification<T, TResult> and call Query.GroupBy(...), or return IsGrouped = false.");
        }

        return null;
    }

    internal static void Validate<T, TResult>(ISpecification<T, TResult> specification, IGroupByPlan<T, TResult> plan)
    {
        ValidateBeforeResultOrder(specification, plan);

        if (plan.HasOrdering && ResultOrderHelper.HasOrdering(specification))
            throw SpecificationErrors.NotSupported(specification, "combines group OrderBy with post-select OrderBy", "Remove either group OrderBy or post-select OrderBy from the specification.");
    }

    internal static OneOrMany<OrderExpressionInfo<TResult>> ValidateAndGetResultOrderSteps<T, TResult>(
        ISpecification<T, TResult> specification,
        IGroupByPlan<T, TResult> plan)
    {
        ValidateBeforeResultOrder(specification, plan);

        var resultOrderSteps = ResultOrderHelper.GetSteps(specification);
        if (plan.HasOrdering && ResultOrderHelper.HasOrdering(resultOrderSteps))
            throw SpecificationErrors.NotSupported(specification, "combines group OrderBy with post-select OrderBy", "Remove either group OrderBy or post-select OrderBy from the specification.");

        return resultOrderSteps;
    }

    private static void ValidateBeforeResultOrder<T, TResult>(ISpecification<T, TResult> specification, IGroupByPlan<T, TResult> plan)
    {
        if (specification.GetSelector() is not null || specification.GetSelectorMany() is not null)
            throw SpecificationErrors.ConcurrentSelectors(specification);

        if (!plan.HasResultSelector)
            throw SpecificationErrors.SelectorNotFound(specification);

        if (ResultOrderHelper.HasEntityOrdering(specification))
            throw SpecificationErrors.NotSupported(specification, "orders entities before GroupBy", "Remove entity OrderBy from the specification.");

        if (specification.GetSkip() >= 0 || specification.GetTake() >= 0)
            throw SpecificationErrors.NotSupported(specification, "applies entity Skip or Take before GroupBy", "Remove entity Skip and Take from the specification.");

        if (ResultOrderHelper.HasResultPaging(specification))
            throw SpecificationErrors.NotSupported(specification, "applies post-projection ResultSkip or ResultTake on a GroupBy specification", "Use group-stage Skip or Take on GroupBy(...).Select(...) instead.");

        if (DistinctEvaluator.IsDistinctSpecification(specification) && plan.HasOrdering)
            throw SpecificationErrors.NotSupported(specification, "orders groups before a distinct grouped projection", "Remove group OrderBy from the specification.");
    }
}
