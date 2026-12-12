namespace OpenSpecification.EntityFrameworkCore;

/// <summary>
/// Applies EF Core's <c>AsNoTrackingWithIdentityResolution()</c> to a query when <see cref="ISpecification{T}.AsNoTrackingWithIdentityResolution"/> is <see langword="true"/>.
/// </summary>
public class AsNoTrackingWithIdentityResolutionEvaluator : IEvaluator
{
    private AsNoTrackingWithIdentityResolutionEvaluator() { }

    /// <summary>
    /// Gets the singleton instance of <see cref="AsNoTrackingWithIdentityResolutionEvaluator"/>.
    /// </summary>
    public static AsNoTrackingWithIdentityResolutionEvaluator Instance { get; } = new AsNoTrackingWithIdentityResolutionEvaluator();

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (specification is Specification<T> spec ? spec.AsNoTrackingWithIdentityResolution : specification.AsNoTrackingWithIdentityResolution)
        {
            query = query.AsNoTrackingWithIdentityResolution();
        }

        return query;
    }
}
