namespace OpenSpecification.EntityFrameworkCore;

internal static class BulkSpecificationGuard
{
    internal static void EnsureEntitySpecification<T>(ISpecification<T> specification)
    {
        if (specification is Specification<T> { IsProjection: true } || PostProcessingGuard.HasProjectionInterface(specification))
        {
            throw new NotSupportedException(
                "Projection specifications (ISpecification<T, TResult>) are not supported for bulk operations. Use an entity specification (ISpecification<T>) instead.");
        }
    }
}
