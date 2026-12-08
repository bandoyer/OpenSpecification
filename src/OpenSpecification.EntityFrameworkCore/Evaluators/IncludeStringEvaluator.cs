namespace OpenSpecification.EntityFrameworkCore;

public sealed class IncludeStringEvaluator : IEvaluator
{
    private IncludeStringEvaluator() { }
    public static IncludeStringEvaluator Instance { get; } = new();

    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.ProjectionInput;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (Specification<T>.TryGetOwnIncludeStrings(specification, out var ownIncludeStrings, out var fallbackIncludeStrings))
        {
            if (ownIncludeStrings.IsEmpty) return query;
            if (ownIncludeStrings.SingleOrDefault is { } includeStr)
            {
                return query.Include(includeStr);
            }

            foreach (var includeString in ownIncludeStrings.List)
            {
                query = query.Include(includeString);
            }
            return query;
        }

        foreach (var includeString in fallbackIncludeStrings!)
        {
            query = query.Include(includeString);
        }
        return query;
    }
}
