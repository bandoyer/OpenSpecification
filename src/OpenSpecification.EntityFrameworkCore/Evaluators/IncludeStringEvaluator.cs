namespace OpenSpecification.EntityFrameworkCore;

/// <summary>
/// Applies string-based <see cref="ISpecification{T}.IncludeStrings"/> navigation paths to an EF Core query.
/// </summary>
public sealed class IncludeStringEvaluator : IEvaluator
{
    private IncludeStringEvaluator() { }

    /// <summary>
    /// Gets the singleton instance of <see cref="IncludeStringEvaluator"/>.
    /// </summary>
    public static IncludeStringEvaluator Instance { get; } = new();

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.ProjectionInput;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (specification is Specification<T> builtIn)
        {
            var ownIncludeStrings = builtIn.OneOrManyIncludeStrings;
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

        var fallbackIncludeStrings = specification.IncludeStrings;
        if (fallbackIncludeStrings is null) return query;

        foreach (var includeString in fallbackIncludeStrings)
        {
            query = query.Include(includeString);
        }
        return query;
    }
}
