using System.Runtime.InteropServices;

namespace OpenSpecification.EntityFrameworkCore;

/// <summary>
/// Applies SQL <c>LIKE</c> filters from <see cref="ISpecification{T}.SearchCriterias"/> to an EF Core query, ORing expressions within each search group and ANDing across groups.
/// </summary>
public class SearchEvaluator : IEvaluator
{
    private SearchEvaluator() { }

    /// <summary>
    /// Gets the singleton instance of <see cref="SearchEvaluator"/>.
    /// </summary>
    public static SearchEvaluator Instance { get; } = new SearchEvaluator();

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (specification is Specification<T> builtIn)
        {
            var ownSearch = builtIn.OneOrManySearchExpressions;
            if (ownSearch.IsEmpty) return query;

            if (ownSearch.SingleOrDefault is { } searchExpression)
            {
                return query.ApplySingleLike(searchExpression);
            }

            // The search expressions are already sorted by SearchGroup.
            var span = CollectionsMarshal.AsSpan(ownSearch.List);
            return ApplyLike(query, span);
        }

        var fallbackSearch = specification.SearchCriterias;
        if (fallbackSearch is null) return query;

        // Fallback for custom ISpecification<T> implementations.
        foreach (var searchGroup in fallbackSearch.GroupBy(x => x.SearchGroup))
        {
            query = query.ApplyLikesAsOrGroup(searchGroup);
        }

        return query;
    }

    private static IQueryable<T> ApplyLike<T>(IQueryable<T> source, ReadOnlySpan<SearchExpressionInfo<T>> span) where T : class
    {
        var groupStart = 0;
        for (var i = 1; i <= span.Length; i++)
        {
            // If we reached the end of the span or the group has changed, we slice and process the group.
            if (i == span.Length || span[i].SearchGroup != span[groupStart].SearchGroup)
            {
                source = source.ApplyLikesAsOrGroup(span[groupStart..i]);
                groupStart = i;
            }
        }
        return source;
    }
}
