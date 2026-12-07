namespace OpenSpecification.EntityFrameworkCore;

/// <summary>
/// This evaluator applies EF Core's IgnoreAutoIncludes to a given query
/// </summary>
public class IgnoreAutoIncludesEvaluator : IEvaluator
{
    private IgnoreAutoIncludesEvaluator() { }
    public static IgnoreAutoIncludesEvaluator Instance { get; } = new IgnoreAutoIncludesEvaluator();

    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput;

    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (specification.IgnoreAutoIncludes)
        {
            query = query.IgnoreAutoIncludes();
        }

        return query;
    }
}
