namespace OpenSpecification.EntityFrameworkCore;

public class AsSplitQueryEvaluator : IEvaluator
{
    private AsSplitQueryEvaluator() { }
    public static AsSplitQueryEvaluator Instance { get; } = new AsSplitQueryEvaluator();

    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput;

    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (specification.AsSplitQuery)
        {
            query = query.AsSplitQuery();
        }

        return query;
    }
}
