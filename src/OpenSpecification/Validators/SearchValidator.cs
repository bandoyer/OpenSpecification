using System.Runtime.InteropServices;

namespace OpenSpecification;

/// <summary>
/// Validates an entity against a specification's <see cref="ISpecification{T}.SearchCriterias"/> using SQL <c>LIKE</c> matching.
/// </summary>
public class SearchValidator : IValidator
{
    private SearchValidator() { }

    /// <summary>
    /// Gets the singleton instance of <see cref="SearchValidator"/>.
    /// </summary>
    public static SearchValidator Instance { get; } = new SearchValidator();

    /// <inheritdoc/>
    public bool IsValid<T>(T entity, ISpecification<T> specification)
    {
        ArgumentNullException.ThrowIfNull(specification);

        if (specification is Specification<T> builtIn)
        {
            var ownSearch = builtIn.OneOrManySearchExpressions;
            if (ownSearch.IsEmpty) return true;

            if (ownSearch.SingleOrDefault is { } searchExpression)
            {
                searchExpression.EnsurePatternValidated();
                return searchExpression.SelectorFunc(entity)?.LikeValidated(searchExpression.SearchTerm) ?? false;
            }

            // The search expressions are already sorted by SearchGroup.
            return IsValid(entity, ownSearch.List);
        }

        var fallbackSearch = specification.SearchCriterias;
        if (fallbackSearch is null) return true;

        // Fallback for custom ISpecification<T> implementations.
        return Fallback(entity, fallbackSearch);

        static bool Fallback(T entity, IEnumerable<SearchExpressionInfo<T>> searchCriterias)
        {
            var groups = searchCriterias.GroupBy(x => x.SearchGroup).ToList();
            for (var i = 0; i < groups.Count; i++)
            {
                foreach (var criteria in groups[i])
                {
                    criteria.EnsurePatternValidated();
                }
            }

            for (var i = 0; i < groups.Count; i++)
            {
                if (!groups[i].Any(c => c.SelectorFunc(entity)?.LikeValidated(c.SearchTerm) ?? false))
                    return false;
            }

            return true;
        }
    }

    private static bool IsValid<T>(T entity, List<SearchExpressionInfo<T>> list)
    {
        var span = CollectionsMarshal.AsSpan(list);
        for (var i = 0; i < span.Length; i++)
        {
            span[i].EnsurePatternValidated();
        }

        var groupStart = 0;
        for (var i = 1; i <= span.Length; i++)
        {
            // If we reached the end of the span or the group has changed, we slice and process the group.
            if (i == span.Length || span[i].SearchGroup != span[groupStart].SearchGroup)
            {
                if (!IsValidInOrGroup(entity, span[groupStart..i]))
                {
                    return false;
                }
                groupStart = i;
            }
        }
        return true;

        static bool IsValidInOrGroup(T sourceItem, ReadOnlySpan<SearchExpressionInfo<T>> group)
        {
            foreach (var item in group)
            {
                if (item.SelectorFunc(sourceItem)?.LikeValidated(item.SearchTerm) ?? false)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
