namespace OpenSpecification.EntityFrameworkCore;

/// <summary>
/// Applies EF Core's <c>AsNoTracking()</c> to a query when <see cref="ISpecification{T}.AsNoTracking"/> is <see langword="true"/>.
/// </summary>
public class AsNoTrackingEvaluator : IEvaluator
{
    private AsNoTrackingEvaluator() { }

    /// <summary>
    /// Gets the singleton instance of <see cref="AsNoTrackingEvaluator"/>.
    /// </summary>
    public static AsNoTrackingEvaluator Instance { get; } = new AsNoTrackingEvaluator();

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (specification is Specification<T> spec ? spec.AsNoTracking : specification.AsNoTracking)
        {
            query = query.AsNoTracking();
        }

        return query;
    }
}
