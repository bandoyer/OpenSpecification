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
        }

        IOrderedQueryable<T>? orderedQuery = null;
        var chainCount = 0;
        foreach (var orderExpression in specification.OrderExpressions)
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

        if (orderedQuery is not null)
        {
            query = orderedQuery;
        }

        return query;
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
        }

        IOrderedEnumerable<T>? orderedQuery = null;
        var chainCount = 0;
        foreach (var orderExpression in specification.OrderExpressions)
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

        if (orderedQuery is not null)
        {
            query = orderedQuery;
        }

        return query;
    }
}
