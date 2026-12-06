namespace OpenSpecification.EntityFrameworkCore;

internal static class BulkSpecificationGuard
{
    internal static void EnsureEntitySpecification<T>(ISpecification<T> specification)
    {
        if (specification is Specification<T> { IsProjection: true } || ImplementsProjectionInterface(specification))
        {
            throw new NotSupportedException(
                "Projection specifications (ISpecification<T, TResult>) are not supported for bulk operations. Use an entity specification (ISpecification<T>) instead.");
        }
    }

    private static bool ImplementsProjectionInterface<T>(ISpecification<T> specification)
    {
        if (specification.GetType() == typeof(Specification<T>))
        {
            return false;
        }

        foreach (var iface in specification.GetType().GetInterfaces())
        {
            if (iface.IsGenericType
                && iface.GetGenericTypeDefinition() == typeof(ISpecification<,>)
                && iface.GetGenericArguments()[0] == typeof(T))
            {
                return true;
            }
        }

        return false;
    }
}
