namespace OpenSpecification;

internal abstract class ResultOrderStep<TResult>
{
    public OrderTypeEnum OrderType { get; }

    public bool IsPrimary => OrderType is OrderTypeEnum.OrderBy or OrderTypeEnum.OrderByDescending;

    protected ResultOrderStep(OrderTypeEnum orderType)
    {
        OrderType = orderType;
    }

    public abstract IOrderedQueryable<TResult> ApplyPrimary(IQueryable<TResult> source);
    public abstract IOrderedQueryable<TResult> ApplyThen(IOrderedQueryable<TResult> source);
    public abstract IOrderedEnumerable<TResult> ApplyPrimary(IEnumerable<TResult> source);
    public abstract IOrderedEnumerable<TResult> ApplyThen(IOrderedEnumerable<TResult> source);
}

internal sealed class ResultOrderStep<TResult, TOrderKey> : ResultOrderStep<TResult>
{
    private Func<TResult, TOrderKey>? _compiledKeySelector;

    public Expression<Func<TResult, TOrderKey>> KeySelector { get; }

    private Func<TResult, TOrderKey> CompiledKeySelector => _compiledKeySelector ??= KeySelector.Compile();

    public ResultOrderStep(Expression<Func<TResult, TOrderKey>> keySelector, OrderTypeEnum orderType)
        : base(orderType)
    {
        KeySelector = keySelector ?? throw new ArgumentNullException(nameof(keySelector));
    }

    public override IOrderedQueryable<TResult> ApplyPrimary(IQueryable<TResult> source)
        => OrderType == OrderTypeEnum.OrderByDescending
            ? source.OrderByDescending(KeySelector)
            : source.OrderBy(KeySelector);

    public override IOrderedQueryable<TResult> ApplyThen(IOrderedQueryable<TResult> source)
        => OrderType == OrderTypeEnum.ThenByDescending
            ? source.ThenByDescending(KeySelector)
            : source.ThenBy(KeySelector);

    public override IOrderedEnumerable<TResult> ApplyPrimary(IEnumerable<TResult> source)
        => OrderType == OrderTypeEnum.OrderByDescending
            ? source.OrderByDescending(CompiledKeySelector)
            : source.OrderBy(CompiledKeySelector);

    public override IOrderedEnumerable<TResult> ApplyThen(IOrderedEnumerable<TResult> source)
        => OrderType == OrderTypeEnum.ThenByDescending
            ? source.ThenByDescending(CompiledKeySelector)
            : source.ThenBy(CompiledKeySelector);
}

internal static class ResultOrderHelper
{
    internal static bool HasOrdering<T, TResult>(ISpecification<T, TResult> specification)
        => specification is Specification<T, TResult> spec && spec.HasResultOrdering;

    internal static OneOrMany<ResultOrderStep<TResult>> GetSteps<T, TResult>(ISpecification<T, TResult> specification)
        => specification is Specification<T, TResult> spec ? spec.OneOrManyResultOrderSteps : default;

    internal static bool HasEntityOrdering<T>(ISpecification<T> specification)
        => specification is Specification<T> spec
            ? !spec.OneOrManyOrderExpressions.IsEmpty
            : specification.OrderExpressions.Any();

    internal static void ValidateNonGroupedProjection<T, TResult>(ISpecification<T, TResult> specification)
    {
        var hasEntityOrdering = HasEntityOrdering(specification);
        if (!hasEntityOrdering)
        {
            return;
        }

        if (DistinctEvaluator.IsDistinctSpecification(specification))
        {
            throw new NotSupportedException("Ordering entities before a distinct projection is not supported. Remove OrderBy from the specification.");
        }

        if (HasOrdering(specification))
        {
            throw new NotSupportedException("Combining entity OrderBy with post-projection OrderBy is not supported. Remove either entity OrderBy or post-projection OrderBy from the specification.");
        }
    }

    internal static IQueryable<TResult> Apply<TResult>(IQueryable<TResult> source, OneOrMany<ResultOrderStep<TResult>> steps)
    {
        if (steps.SingleOrDefault is { } singleOrder)
        {
            return singleOrder.IsPrimary ? singleOrder.ApplyPrimary(source) : source;
        }

        if (steps.IsEmpty)
        {
            return source;
        }

        IOrderedQueryable<TResult>? ordered = null;
        var chainCount = 0;
        foreach (var step in steps.List)
        {
            if (step.IsPrimary)
            {
                chainCount++;
                if (chainCount == 2) throw new DuplicateOrderChainException();
                ordered = step.ApplyPrimary(source);
            }
            else if (ordered is not null)
            {
                ordered = step.ApplyThen(ordered);
            }
        }

        return ordered ?? source;
    }

    internal static IEnumerable<TResult> Apply<TResult>(IEnumerable<TResult> source, OneOrMany<ResultOrderStep<TResult>> steps)
    {
        if (steps.SingleOrDefault is { } singleOrder)
        {
            return singleOrder.IsPrimary ? singleOrder.ApplyPrimary(source) : source;
        }

        if (steps.IsEmpty)
        {
            return source;
        }

        IOrderedEnumerable<TResult>? ordered = null;
        var chainCount = 0;
        foreach (var step in steps.List)
        {
            if (step.IsPrimary)
            {
                chainCount++;
                if (chainCount == 2) throw new DuplicateOrderChainException();
                ordered = step.ApplyPrimary(source);
            }
            else if (ordered is not null)
            {
                ordered = step.ApplyThen(ordered);
            }
        }

        return ordered ?? source;
    }

    internal static IQueryable<TResult> ApplyPostProjection<T, TResult>(IQueryable<T> query, ISpecification<T, TResult> specification)
    {
        var projected = specification.Selector is not null
            ? query.Select(specification.Selector)
            : query.SelectMany(specification.SelectorMany!);

        if (DistinctEvaluator.IsDistinctSpecification(specification))
        {
            projected = projected.Distinct();
        }

        var orderSteps = GetSteps(specification);
        if (!orderSteps.IsEmpty)
        {
            projected = Apply(projected, orderSteps);
        }

        // If skip is 0, avoid adding to the IQueryable, as PaginationEvaluator does.
        if (specification.Skip > 0)
        {
            projected = projected.Skip(specification.Skip);
        }

        if (specification.Take >= 0)
        {
            projected = projected.Take(specification.Take);
        }

        return projected;
    }

    internal static IEnumerable<TResult> ApplyPostProjection<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification)
    {
        var projected = specification.Selector is not null
            ? source.Select(specification.Selector.Compile())
            : source.SelectMany(specification.SelectorMany!.Compile());

        if (DistinctEvaluator.IsDistinctSpecification(specification))
        {
            projected = projected.Distinct();
        }

        var orderSteps = GetSteps(specification);
        if (!orderSteps.IsEmpty)
        {
            projected = Apply(projected, orderSteps);
        }

        if (specification.Skip > 0)
        {
            projected = projected.Skip(specification.Skip);
        }

        if (specification.Take >= 0)
        {
            projected = projected.Take(specification.Take);
        }

        return projected;
    }
}
