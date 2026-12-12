namespace OpenSpecification.EntityFrameworkCore;

/// <summary>
/// Applies EF Core's <c>AsSplitQuery()</c> to a query when <see cref="ISpecification{T}.AsSplitQuery"/> is <see langword="true"/>.
/// </summary>
public class AsSplitQueryEvaluator : IEvaluator
{
    private AsSplitQueryEvaluator() { }

    /// <summary>
    /// Gets the singleton instance of <see cref="AsSplitQueryEvaluator"/>.
    /// </summary>
    public static AsSplitQueryEvaluator Instance { get; } = new AsSplitQueryEvaluator();

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (specification is Specification<T> spec ? spec.AsSplitQuery : specification.AsSplitQuery)
        {
            query = query.AsSplitQuery();
        }

        return query;
    }
}
