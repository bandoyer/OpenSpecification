namespace OpenSpecification.EntityFrameworkCore;

public class QueryTagEvaluator : IEvaluator
{
    private QueryTagEvaluator() { }
    public static QueryTagEvaluator Instance { get; } = new QueryTagEvaluator();

    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput;

    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (Specification<T>.TryGetOwnQueryTags(specification, out var ownTags, out var fallbackTags))
        {
            if (ownTags.IsEmpty) return query;

            if (ownTags.HasSingleItem)
            {
                return query.TagWith(ownTags.Single);
            }

            foreach (var tag in ownTags.List)
            {
                query = query.TagWith(tag);
            }
            return query;
        }

        foreach (var tag in fallbackTags!)
        {
            query = query.TagWith(tag);
        }
        return query;
    }
}
