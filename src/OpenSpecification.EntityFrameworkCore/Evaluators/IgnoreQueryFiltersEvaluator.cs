namespace OpenSpecification.EntityFrameworkCore;

/// <summary>
/// This evaluator applies EF Core's IgnoreQueryFilters feature to a given query.
/// See: https://learn.microsoft.com/ef/core/querying/filters
/// </summary>
public class IgnoreQueryFiltersEvaluator : IEvaluator
{
    private IgnoreQueryFiltersEvaluator() { }

    /// <summary>
    /// Gets the singleton instance of <see cref="IgnoreQueryFiltersEvaluator"/>.
    /// </summary>
    public static IgnoreQueryFiltersEvaluator Instance { get; } = new IgnoreQueryFiltersEvaluator();

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (specification is Specification<T> builtIn)
        {
            if (builtIn.IgnoreQueryFilters) return query.IgnoreQueryFilters();

            var ownFilters = builtIn.OneOrManyIgnoredQueryFilters;
            if (ownFilters.IsEmpty)
            {
                return query;
            }

            return query.IgnoreQueryFilters(ownFilters.HasSingleItem
                ? (IReadOnlyCollection<string>)builtIn.IgnoredQueryFilters
                : ownFilters.List);
        }

        if (specification.IgnoreQueryFilters) return query.IgnoreQueryFilters();

        if (specification.IgnoredQueryFilters is { } filterKeys)
        {
            if (ReferenceEquals(filterKeys, Enumerable.Empty<string>()))
            {
                return query;
            }

            if (filterKeys.GetType() == typeof(List<string>))
            {
                var list = (List<string>)filterKeys;
                if (list.Count == 0)
                {
                    return query;
                }

                for (var i = 0; i < list.Count; i++)
                {
                    if (string.IsNullOrWhiteSpace(list[i]))
                    {
                        throw new ArgumentException("Filter key cannot be null or whitespace.", nameof(specification));
                    }
                }

                return query.IgnoreQueryFilters(list);
            }

            if (filterKeys is string[] array)
            {
                if (array.Length == 0)
                {
                    return query;
                }

                for (var i = 0; i < array.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(array[i]))
                    {
                        throw new ArgumentException("Filter key cannot be null or whitespace.", nameof(specification));
                    }
                }

                return query.IgnoreQueryFilters(array);
            }

            if (filterKeys is IReadOnlyCollection<string> collection)
            {
                if (collection.Count == 0)
                {
                    return query;
                }

                foreach (var key in collection)
                {
                    if (string.IsNullOrWhiteSpace(key))
                    {
                        throw new ArgumentException("Filter key cannot be null or whitespace.", nameof(specification));
                    }
                }

                return query.IgnoreQueryFilters(collection);
            }

            List<string>? collected = null;
            foreach (var key in filterKeys)
            {
                if (string.IsNullOrWhiteSpace(key))
                {
                    throw new ArgumentException("Filter key cannot be null or whitespace.", nameof(specification));
                }

                collected ??= [];
                collected.Add(key);
            }

            if (collected is null)
            {
                return query;
            }

            return query.IgnoreQueryFilters(collected);
        }

        return query;
    }
}
