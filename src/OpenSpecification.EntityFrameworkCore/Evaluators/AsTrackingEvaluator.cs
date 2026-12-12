namespace OpenSpecification.EntityFrameworkCore;

/// <summary>
/// Applies EF Core's <c>AsTracking()</c> to a query when <see cref="ISpecification{T}.AsTracking"/> is <see langword="true"/>.
/// </summary>
public class AsTrackingEvaluator : IEvaluator
{
    private AsTrackingEvaluator() { }

    /// <summary>
    /// Gets the singleton instance of <see cref="AsTrackingEvaluator"/>.
    /// </summary>
    public static AsTrackingEvaluator Instance { get; } = new AsTrackingEvaluator();

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (specification is Specification<T> spec ? spec.AsTracking : specification.AsTracking)
        {
            query = query.AsTracking();
        }

        return query;
    }
}
