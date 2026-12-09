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

    // This would be simpler using Span<SearchExpressionInfo<T>>
    // but CollectionsMarshal.AsSpan is not available in .NET Standard 2.0
    private static bool IsValid<T>(T entity, List<SearchExpressionInfo<T>> list)
    {
        var groupStart = 0;
        for (var i = 1; i <= list.Count; i++)
        {
            // If we reached the end of the span or the group has changed, we slice and process the group.
            if (i == list.Count || list[i].SearchGroup != list[groupStart].SearchGroup)
            {
                if (IsValidInOrGroup(entity, list, groupStart, i) is false)
                {
                    return false;
                }
                groupStart = i;
            }
        }
        return true;

        static bool IsValidInOrGroup(T sourceItem, List<SearchExpressionInfo<T>> list, int from, int to)
        {
            var validOrGroup = false;
            for (int i = from; i < to; i++)
            {
                if (list[i].SelectorFunc(sourceItem)?.Like(list[i].SearchTerm) ?? false)
                {
                    validOrGroup = true;
                    break;
                }
            }
            return validOrGroup;
        }
    }
}
