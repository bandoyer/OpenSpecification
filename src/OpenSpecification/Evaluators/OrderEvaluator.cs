namespace OpenSpecification;

/// <summary>
/// Represents an evaluator for order expressions.
/// </summary>
public class OrderEvaluator : IEvaluator, IInMemoryEvaluator
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="OrderEvaluator"/> class.
    /// </summary>
    public static OrderEvaluator Instance { get; } = new OrderEvaluator();
    private OrderEvaluator() { }

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage == SpecificationEvaluationStage.Full;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        IEnumerable<OrderExpressionInfo<T>> orderExpressions;
        if (specification is Specification<T> spec)
        {
            if (spec.OneOrManyOrderExpressions.IsEmpty) return query;
            if (spec.OneOrManyOrderExpressions.SingleOrDefault is { } orderExpression)
            {
                return orderExpression.OrderType is OrderTypeEnum.OrderBy or OrderTypeEnum.OrderByDescending
                    ? orderExpression.ApplyPrimary(query)
                    : query;
            }

            if (spec.IsExactBuiltInType)
            {
                return ApplyOrderList(query, spec.OneOrManyOrderExpressions.List, specification);
            }

            orderExpressions = specification.OrderExpressions;
            if (ReferenceEquals(orderExpressions, spec.OrderExpressions))
            {
                return ApplyOrderList(query, spec.OneOrManyOrderExpressions.List, specification);
            }
        }
        else
        {
            orderExpressions = specification.OrderExpressions;
        }

        IOrderedQueryable<T>? orderedQuery = null;
        var chainCount = 0;
        foreach (var orderExpression in orderExpressions)
        {
            ApplyOrderStep(query, ref orderedQuery, ref chainCount, orderExpression, specification);
        }

        return orderedQuery ?? query;
    }

    /// <inheritdoc/>
    public IEnumerable<T> Evaluate<T>(IEnumerable<T> query, ISpecification<T> specification)
    {
        IEnumerable<OrderExpressionInfo<T>> orderExpressions;
        if (specification is Specification<T> spec)
        {
            if (spec.OneOrManyOrderExpressions.IsEmpty) return query;
            if (spec.OneOrManyOrderExpressions.SingleOrDefault is { } orderExpression)
            {
                return orderExpression.OrderType is OrderTypeEnum.OrderBy or OrderTypeEnum.OrderByDescending
                    ? orderExpression.ApplyPrimary(query)
                    : query;
            }

            if (spec.IsExactBuiltInType)
            {
                return ApplyOrderList(query, spec.OneOrManyOrderExpressions.List, specification);
            }

            orderExpressions = specification.OrderExpressions;
            if (ReferenceEquals(orderExpressions, spec.OrderExpressions))
            {
                return ApplyOrderList(query, spec.OneOrManyOrderExpressions.List, specification);
            }
        }
        else
        {
            orderExpressions = specification.OrderExpressions;
        }

        IOrderedEnumerable<T>? orderedQuery = null;
        var chainCount = 0;
        foreach (var orderExpression in orderExpressions)
        {
            ApplyOrderStep(query, ref orderedQuery, ref chainCount, orderExpression, specification);
        }

        return orderedQuery ?? query;
    }

    private static IQueryable<T> ApplyOrderList<T>(
        IQueryable<T> query,
        List<OrderExpressionInfo<T>> orderExpressions,
        ISpecification<T> specification)
    {
        IOrderedQueryable<T>? orderedQuery = null;
        var chainCount = 0;
        foreach (var orderExpression in orderExpressions)
        {
            ApplyOrderStep(query, ref orderedQuery, ref chainCount, orderExpression, specification);
        }

        return orderedQuery ?? query;
    }

    private static IEnumerable<T> ApplyOrderList<T>(
        IEnumerable<T> query,
        List<OrderExpressionInfo<T>> orderExpressions,
        ISpecification<T> specification)
    {
        IOrderedEnumerable<T>? orderedQuery = null;
        var chainCount = 0;
        foreach (var orderExpression in orderExpressions)
        {
            ApplyOrderStep(query, ref orderedQuery, ref chainCount, orderExpression, specification);
        }

        return orderedQuery ?? query;
    }

    private static void ApplyOrderStep<T>(
        IQueryable<T> query,
        ref IOrderedQueryable<T>? orderedQuery,
        ref int chainCount,
        OrderExpressionInfo<T> orderExpression,
        ISpecification<T> specification)
    {
        if (orderExpression.OrderType is OrderTypeEnum.OrderBy or OrderTypeEnum.OrderByDescending)
        {
            chainCount++;
            if (chainCount == 2) throw SpecificationErrors.DuplicateOrderChain(specification);
            orderedQuery = orderExpression.ApplyPrimary(query);
        }
        else if (orderExpression.OrderType is OrderTypeEnum.ThenBy or OrderTypeEnum.ThenByDescending)
        {
            orderedQuery = orderExpression.ApplyThen(orderedQuery ?? throw SpecificationErrors.LeadingThenBy(specification));
        }
    }

    private static void ApplyOrderStep<T>(
        IEnumerable<T> query,
        ref IOrderedEnumerable<T>? orderedQuery,
        ref int chainCount,
        OrderExpressionInfo<T> orderExpression,
        ISpecification<T> specification)
    {
        if (orderExpression.OrderType is OrderTypeEnum.OrderBy or OrderTypeEnum.OrderByDescending)
        {
            chainCount++;
            if (chainCount == 2) throw SpecificationErrors.DuplicateOrderChain(specification);
            orderedQuery = orderExpression.ApplyPrimary(query);
        }
        else if (orderExpression.OrderType is OrderTypeEnum.ThenBy or OrderTypeEnum.ThenByDescending)
        {
            orderedQuery = orderExpression.ApplyThen(orderedQuery ?? throw SpecificationErrors.LeadingThenBy(specification));
        }
    }
}
