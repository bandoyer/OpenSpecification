namespace OpenSpecification.EntityFrameworkCore;

/// <summary>
/// This evaluator applies EF Core's IgnoreAutoIncludes to a given query
/// </summary>
public class IgnoreAutoIncludesEvaluator : IEvaluator
{
    private IgnoreAutoIncludesEvaluator() { }

    /// <summary>
    /// Gets the singleton instance of <see cref="IgnoreAutoIncludesEvaluator"/>.
    /// </summary>
    public static IgnoreAutoIncludesEvaluator Instance { get; } = new IgnoreAutoIncludesEvaluator();

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (specification is Specification<T> spec ? spec.IgnoreAutoIncludes : specification.IgnoreAutoIncludes)
        {
            query = query.IgnoreAutoIncludes();
        }

        return query;
    }
}
