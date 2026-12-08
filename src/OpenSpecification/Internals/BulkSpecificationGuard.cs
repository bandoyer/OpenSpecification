namespace OpenSpecification;

internal static class BulkSpecificationGuard
{
    internal static void EnsureEntitySpecification<T>(ISpecification<T> specification)
    {
        if (specification is Specification<T> { IsProjection: true } || PostProcessingGuard.HasProjectionInterface(specification))
        {
            throw new NotSupportedException(
                $"Specification '{SpecificationErrors.TypeName(specification)}' is a projection specification (ISpecification<T, TResult>), which bulk operations don't support. Use an entity specification (ISpecification<T>) instead.");
        }
    }
}
