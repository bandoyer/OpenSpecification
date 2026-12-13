namespace OpenSpecification.EntityFrameworkCore;

/// <summary>
/// Applies EF Core's <c>TagWith</c> query tags from <see cref="ISpecification{T}.QueryTags"/> to a query.
/// </summary>
public class QueryTagEvaluator : IEvaluator
{
    private QueryTagEvaluator() { }

    /// <summary>
    /// Gets the singleton instance of <see cref="QueryTagEvaluator"/>.
    /// </summary>
    public static QueryTagEvaluator Instance { get; } = new QueryTagEvaluator();

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (specification is Specification<T> builtIn)
        {
            var ownTags = builtIn.OneOrManyQueryTags;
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

        var fallbackTags = specification.QueryTags;
        if (fallbackTags is null) return query;

        foreach (var tag in fallbackTags)
        {
            query = query.TagWith(tag);
        }
        return query;
    }
}
