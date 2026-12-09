using System.Runtime.InteropServices;

namespace OpenSpecification;

public class SearchValidator : IValidator
{
    private SearchValidator() { }
    public static SearchValidator Instance { get; } = new SearchValidator();

    public bool IsValid<T>(T entity, ISpecification<T> specification)
    {
        if (Specification<T>.TryGetOwnSearchExpressions(specification, out var ownSearch, out var fallbackSearch))
        {
            if (ownSearch.IsEmpty) return true;

            if (ownSearch.SingleOrDefault is { } searchExpression)
            {
                return searchExpression.SelectorFunc(entity)?.Like(searchExpression.SearchTerm) ?? false;
            }

            // The search expressions are already sorted by SearchGroup.
            return IsValid(entity, ownSearch.List);
        }

        // Fallback for custom ISpecification<T> implementations or subclasses re-implementing SearchCriterias.
        return Fallback(entity, fallbackSearch!);

        static bool Fallback(T entity, IEnumerable<SearchExpressionInfo<T>> searchCriterias)
        {
            foreach (var searchGroup in searchCriterias.GroupBy(x => x.SearchGroup))
            {
                if (!searchGroup.Any(c => c.SelectorFunc(entity)?.Like(c.SearchTerm) ?? false))
                    return false;
            }

            return true;
        }
    }

    private static bool IsValid<T>(T entity, List<SearchExpressionInfo<T>> list)
    {
        var span = CollectionsMarshal.AsSpan(list);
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
                if (item.SelectorFunc(sourceItem)?.Like(item.SearchTerm) ?? false)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
