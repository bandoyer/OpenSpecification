namespace OpenSpecification.EntityFrameworkCore;

/// <summary>
/// This evaluator applies EF Core's IgnoreQueryFilters feature to a given query.
/// See: https://learn.microsoft.com/ef/core/querying/filters
/// </summary>
public class IgnoreQueryFiltersEvaluator : IEvaluator
{
    private IgnoreQueryFiltersEvaluator() { }
    public static IgnoreQueryFiltersEvaluator Instance { get; } = new IgnoreQueryFiltersEvaluator();

    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput;

    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (specification.IgnoreQueryFilters)
        {
            return query.IgnoreQueryFilters();
        }

        if (specification is IIgnoredQueryFiltersSpecification { IgnoredQueryFilters: { } filterKeys })
        {
            if (ReferenceEquals(filterKeys, Enumerable.Empty<string>()))
            {
                return query;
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
