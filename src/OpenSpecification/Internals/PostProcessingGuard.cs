using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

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

        if (specification is Specification<T> concrete)
        {
            if (concrete.HasPostProcessingAction)
            {
                ThrowUnsupported(specification, operationName);
            }

            if (concrete.IsExactBuiltInType)
            {
                return;
            }
        }

        if (ProjectionTypeCache<T>.HasCustomProjectionPostProcessingAction(specification, specification.GetType()))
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

    private static string FormatTypeName(Type type) => SpecificationErrors.FormatTypeName(type);
}

internal static class ProjectionTypeCache<T>
{
    private sealed class Entry(bool hasProjectionInterface, PropertyInfo[] postProcessingProperties)
    {
        internal static readonly Entry NotProjection = new(false, []);
        internal bool HasProjectionInterface { get; } = hasProjectionInterface;
        internal PropertyInfo[] PostProcessingProperties { get; } = postProcessingProperties;
    }

    private static readonly ConcurrentDictionary<Type, Entry> Cache = new();

    internal static bool IsProjection(ISpecification<T> specification)
    {
        if (specification is Specification<T> concrete)
        {
            if (concrete.IsProjection)
            {
                return true;
            }

            var concreteType = concrete.GetType();
            if (concreteType == typeof(Specification<T>))
            {
                return false;
            }

            return GetEntry(concreteType).HasProjectionInterface;
        }

        return GetEntry(specification.GetType()).HasProjectionInterface;
    }

    internal static bool HasCustomProjectionPostProcessingAction(ISpecification<T> specification, Type specType)
    {
        var properties = GetEntry(specType).PostProcessingProperties;
        for (var i = 0; i < properties.Length; i++)
        {
            if (properties[i].GetValue(specification) is not null)
            {
                return true;
            }
        }

        return false;
    }

    private static Entry GetEntry(Type specType)
        => Cache.TryGetValue(specType, out var entry)
            ? entry
            : Cache.GetOrAdd(specType, static type => InspectType(type));

    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicProperties, typeof(ISpecification<,>))]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2070",
        Justification = "Specification<T, TResult> subclasses short-circuit via IsProjection without reflection; custom ISpecification<T, TResult> types retain their implemented ISpecification<,> interfaces when referenced as projections.")]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075",
        Justification = "ISpecification<,>.PostProcessingAction is preserved by DynamicDependency on this method.")]
    private static Entry InspectType(Type specType)
    {
        var builtInResultType = FindBuiltInProjectionResultType(specType);
        List<PropertyInfo>? properties = null;
        var hasProjectionInterface = false;

        foreach (var iface in specType.GetInterfaces())
        {
            if (iface.IsGenericType
                && iface.GetGenericTypeDefinition() == typeof(ISpecification<,>))
            {
                var args = iface.GetGenericArguments();
                if (args[0] == typeof(T))
                {
                    hasProjectionInterface = true;

                    // Specification<T, TBuiltInResult>.HasPostProcessingAction already checks
                    // ((ISpecification<T, TBuiltInResult>)this).PostProcessingAction directly without reflection.
                    if (args[1] == builtInResultType)
                    {
                        continue;
                    }

                    var property = iface.GetProperty(nameof(ISpecification<T>.PostProcessingAction));
                    if (property is not null)
                    {
                        properties ??= [];
                        properties.Add(property);
                    }
                }
            }
        }

        return hasProjectionInterface
            ? new Entry(true, properties is null ? [] : [.. properties])
            : Entry.NotProjection;
    }

    private static Type? FindBuiltInProjectionResultType(Type specType)
    {
        for (var current = specType; current is not null && current != typeof(Specification<T>); current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(Specification<,>))
            {
                var args = current.GetGenericArguments();
                if (args[0] == typeof(T))
                {
                    return args[1];
                }
            }
        }

        return null;
    }
}
