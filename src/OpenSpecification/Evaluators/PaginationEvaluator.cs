namespace OpenSpecification;

/// <summary>
/// Represents an evaluator for take and skip expressions.
/// </summary>
public class PaginationEvaluator : IEvaluator, IInMemoryEvaluator
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="PaginationEvaluator"/> class.
    /// </summary>
    public static PaginationEvaluator Instance { get; } = new PaginationEvaluator();
    private PaginationEvaluator() { }

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage == SpecificationEvaluationStage.Full;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        // If skip is 0, avoid adding to the IQueryable. It will generate more optimized SQL that way.
        var skip = specification.GetSkip();
        if (skip > 0)
        {
            query = query.Skip(skip);
        }

        var take = specification.GetTake();
        if (take >= 0)
        {
            query = query.Take(take);
        }

        return query;
    }

    /// <inheritdoc/>
    public IEnumerable<T> Evaluate<T>(IEnumerable<T> query, ISpecification<T> specification)
    {
        var skip = specification.GetSkip();
        if (skip > 0)
        {
            query = query.Skip(skip);
        }

        var take = specification.GetTake();
        if (take >= 0)
        {
            query = query.Take(take);
        }

        return query;
    }
}
