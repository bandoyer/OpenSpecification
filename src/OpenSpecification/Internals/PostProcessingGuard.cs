namespace OpenSpecification;

internal static class PostProcessingGuard
{
    internal static void EnsureNotSet<T>(ISpecification<T> specification, string operationName)
    {
        ArgumentNullException.ThrowIfNull(specification);

        if (specification.PostProcessingAction is not null)
        {
            ThrowUnsupported(specification, operationName);
        }

        if (specification is Specification<T> { HasPostProcessingAction: true })
        {
            ThrowUnsupported(specification, operationName);
        }

        if (specification.GetType() != typeof(Specification<T>)
            && HasCustomProjectionPostProcessingAction(specification))
        {
            ThrowUnsupported(specification, operationName);
        }
    }

    internal static void EnsureNotSet<T, TResult>(ISpecification<T, TResult> specification, string operationName)
    {
        ArgumentNullException.ThrowIfNull(specification);

        if (specification.PostProcessingAction is not null
            || ((ISpecification<T>)specification).PostProcessingAction is not null
            || specification is Specification<T> { HasPostProcessingAction: true })
        {
            ThrowUnsupported(specification, operationName);
        }
    }

    internal static void EnsureEntityActionNotSet<T, TResult>(ISpecification<T, TResult> specification, string operationName)
    {
        ArgumentNullException.ThrowIfNull(specification);

        if (((ISpecification<T>)specification).PostProcessingAction is not null
            || (specification is Specification<T> concrete && concrete.PostProcessingAction is not null))
        {
            throw new NotSupportedException(
                $"Specification '{FormatTypeName(specification.GetType())}' defines an entity-level PostProcessingAction, which is not supported by {operationName}. " +
                "Remove the entity-level PostProcessingAction or move the transform to a projection-level PostProcessingAction (for ListAsync, ToListAsync, ToEnumerableAsync, or Evaluate).");
        }
    }

    private static void ThrowUnsupported(object specification, string operationName)
    {
        throw new NotSupportedException(
            $"Specification '{FormatTypeName(specification.GetType())}' defines a PostProcessingAction, which is not supported by {operationName}. " +
            "Remove PostProcessingAction from the specification, or use ListAsync, ToListAsync, ToEnumerableAsync, or Evaluate instead.");
    }

    internal static bool HasProjectionInterface<T>(ISpecification<T> specification)
    {
        if (specification.GetType() == typeof(Specification<T>))
        {
            return false;
        }

        foreach (var iface in specification.GetType().GetInterfaces())
        {
            if (IsProjectionInterfaceFor<T>(iface))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasCustomProjectionPostProcessingAction<T>(ISpecification<T> specification)
    {
        foreach (var iface in specification.GetType().GetInterfaces())
        {
            if (IsProjectionInterfaceFor<T>(iface))
            {
                var property = iface.GetProperty(nameof(ISpecification<T>.PostProcessingAction));
                if (property?.GetValue(specification) is not null)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsProjectionInterfaceFor<T>(Type iface)
        => iface.IsGenericType
            && iface.GetGenericTypeDefinition() == typeof(ISpecification<,>)
            && iface.GetGenericArguments()[0] == typeof(T);

    private static string FormatTypeName(Type type)
    {
        if (!type.IsGenericType)
        {
            return type.Name;
        }

        var tickIndex = type.Name.IndexOf('`');
        var baseName = tickIndex >= 0 ? type.Name[..tickIndex] : type.Name;
        var args = string.Join(", ", type.GetGenericArguments().Select(FormatTypeName));
        return $"{baseName}<{args}>";
    }
}
