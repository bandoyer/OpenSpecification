using OpenSpecification;
using Microsoft.EntityFrameworkCore;

namespace OpenSpecification.Sample.App3;

public class QueryTagEvaluator : IEvaluator
{
    private QueryTagEvaluator() { }
    public static QueryTagEvaluator Instance { get; } = new QueryTagEvaluator();

    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput;

    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        var hasTag = specification is Specification<T> concrete
            ? concrete.TryGetItem("TagWith", out var value)
            : specification.Items.TryGetValue("TagWith", out value);

        if (hasTag && value is string tag)
        {
            query = query.TagWith(tag);
        }

        return query;
    }
}
