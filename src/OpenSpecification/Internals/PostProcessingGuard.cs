namespace OpenSpecification;

internal static class PostProcessingGuard
{
    internal static void EnsureNotSet<T>(ISpecification<T> specification, string operationName)
    {
        ArgumentNullException.ThrowIfNull(specification);

        if (specification.GetAction() is not null || specification.HasResultAction)
        {
            ThrowUnsupported(specification, operationName);
        }
    }

    internal static void EnsureNotSet<T, TResult>(ISpecification<T, TResult> specification, string operationName)
        => EnsureNotSet<T>(specification, operationName);

    internal static void EnsureEntityActionNotSet<T, TResult>(ISpecification<T, TResult> specification, string operationName)
    {
        ArgumentNullException.ThrowIfNull(specification);

        if (((ISpecification<T>)specification).GetAction() is not null)
        {
            throw new NotSupportedException(
                $"Specification '{SpecificationErrors.TypeName(specification)}' defines an entity-level PostProcessingAction, which is not supported by {operationName}. " +
                "Remove the entity-level PostProcessingAction or move the transform to a projection-level PostProcessingAction (for ListAsync, ToListAsync, ToEnumerableAsync, or Evaluate).");
        }
    }

    private static void ThrowUnsupported(object specification, string operationName)
    {
        throw new NotSupportedException(
            $"Specification '{SpecificationErrors.TypeName(specification)}' defines a PostProcessingAction, which is not supported by {operationName}. " +
            "Remove PostProcessingAction from the specification, or use ListAsync, ToListAsync, ToEnumerableAsync, or Evaluate instead.");
    }
}
