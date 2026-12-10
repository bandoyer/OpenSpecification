namespace OpenSpecification;

/// <summary>
/// Represents an evaluator for where expressions.
/// </summary>
public class WhereEvaluator : IEvaluator, IInMemoryEvaluator
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="WhereEvaluator"/> class.
    /// </summary>
    public static WhereEvaluator Instance { get; } = new WhereEvaluator();
    private WhereEvaluator() { }

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (Specification<T>.TryGetOwnWhereExpressions(specification, out var ownWhere, out var fallbackWhere))
        {
            if (ownWhere.IsEmpty) return query;
            if (ownWhere.SingleOrDefault is { } whereExpression)
            {
                return query.Where(whereExpression.Filter);
            }

            foreach (var whereExpr in ownWhere.List)
            {
                query = query.Where(whereExpr.Filter);
            }
            return query;
        }

        if (fallbackWhere is null) return query;

        foreach (var whereExpression in fallbackWhere)
        {
            query = query.Where(whereExpression.Filter);
        }
        return query;
    }

    /// <inheritdoc/>
    public IEnumerable<T> Evaluate<T>(IEnumerable<T> query, ISpecification<T> specification)
    {
        if (Specification<T>.TryGetOwnWhereExpressions(specification, out var ownWhere, out var fallbackWhere))
        {
            if (ownWhere.IsEmpty) return query;
            if (ownWhere.SingleOrDefault is { } whereExpression)
            {
                return query.Where(whereExpression.FilterFunc);
            }

            foreach (var whereExpr in ownWhere.List)
            {
                query = query.Where(whereExpr.FilterFunc);
            }
            return query;
        }

        if (fallbackWhere is null) return query;

        foreach (var whereExpression in fallbackWhere)
        {
            query = query.Where(whereExpression.FilterFunc);
        }
        return query;
    }
}
