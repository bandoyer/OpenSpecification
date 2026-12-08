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
        if (specification is Specification<T> spec)
        {
            if (spec.OneOrManyOrderExpressions.IsEmpty) return query;
            if (spec.OneOrManyOrderExpressions.SingleOrDefault is { } orderExpression)
            {
                return orderExpression.OrderType is OrderTypeEnum.OrderBy or OrderTypeEnum.OrderByDescending
                    ? orderExpression.ApplyPrimary(query)
                    : query;
            }

            IOrderedQueryable<T>? orderedListQuery = null;
            var listChainCount = 0;
            foreach (var listOrderExpression in spec.OneOrManyOrderExpressions.List)
            {
                ApplyOrderStep(query, ref orderedListQuery, ref listChainCount, listOrderExpression, specification);
            }

            return orderedListQuery ?? query;
        }

        IOrderedQueryable<T>? orderedQuery = null;
        var chainCount = 0;
        foreach (var orderExpression in specification.OrderExpressions)
        {
            ApplyOrderStep(query, ref orderedQuery, ref chainCount, orderExpression, specification);
        }

        return orderedQuery ?? query;
    }

    /// <inheritdoc/>
    public IEnumerable<T> Evaluate<T>(IEnumerable<T> query, ISpecification<T> specification)
    {
        if (specification is Specification<T> spec)
        {
            if (spec.OneOrManyOrderExpressions.IsEmpty) return query;
            if (spec.OneOrManyOrderExpressions.SingleOrDefault is { } orderExpression)
            {
                return orderExpression.OrderType is OrderTypeEnum.OrderBy or OrderTypeEnum.OrderByDescending
                    ? orderExpression.ApplyPrimary(query)
                    : query;
            }

            IOrderedEnumerable<T>? orderedListQuery = null;
            var listChainCount = 0;
            foreach (var listOrderExpression in spec.OneOrManyOrderExpressions.List)
            {
                ApplyOrderStep(query, ref orderedListQuery, ref listChainCount, listOrderExpression, specification);
            }

            return orderedListQuery ?? query;
        }

        IOrderedEnumerable<T>? orderedQuery = null;
        var chainCount = 0;
        foreach (var orderExpression in specification.OrderExpressions)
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
