using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Threading;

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

            if (ProjectionTypeCache<T>.HasCustomProjectionPostProcessingAction(concrete))
            {
                ThrowUnsupported(specification, operationName);
            }

            return;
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

internal sealed class ProjectionDescribeProperties
{
    internal required PropertyInfo Selector { get; init; }
    internal required PropertyInfo SelectorMany { get; init; }
    internal required PropertyInfo IsGrouped { get; init; }
    internal required PropertyInfo ResultOrderExpressions { get; init; }
    internal required PropertyInfo ResultSkip { get; init; }
    internal required PropertyInfo ResultTake { get; init; }
    internal required PropertyInfo PostProcessingAction { get; init; }
}

// Inspects custom/hybrid ISpecification<T, TResult> implementations once per (specType, typeof(T)) and caches the
// result. Named Specification<T> subclasses attach the cached Entry lazily onto SpecificationMemberCache.TypeFlags so
// repeated guard, DistinctEvaluator, and Describe() calls stay allocation-free and dictionary-free.
//
// Trimming / NativeAOT caveat: Specification<T, TResult> subclasses short-circuit via IsProjection and
// HasPostProcessingAction without reflection. Custom ISpecification<T, TResult> or hybrid (Specification<T> +
// ISpecification<T, TResult>) types upcast solely to ISpecification<T> rely on Type.GetInterfaces() here; if an app
// never statically references the closed ISpecification<T, TResult> interface, the IL trimmer may remove that
// interface from metadata unless preserved.
internal static class ProjectionTypeCache<T>
{
    private sealed class Entry(
        bool hasProjectionInterface,
        PropertyInfo[] postProcessingProperties,
        ProjectionDescribeProperties? describeProperties)
    {
        internal static readonly Entry NotProjection = new(false, [], null);
        internal bool HasProjectionInterface { get; } = hasProjectionInterface;
        internal PropertyInfo[] PostProcessingProperties { get; } = postProcessingProperties;
        internal ProjectionDescribeProperties? DescribeProperties { get; } = describeProperties;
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

            if (concrete.IsExactBuiltInType)
            {
                return false;
            }

            return GetEntry(concrete).HasProjectionInterface;
        }

        return GetEntry(specification.GetType()).HasProjectionInterface;
    }

    internal static bool HasCustomProjectionPostProcessingAction(Specification<T> specification)
        => HasCustomProjectionPostProcessingAction(specification, GetEntry(specification).PostProcessingProperties);

    internal static bool HasCustomProjectionPostProcessingAction(ISpecification<T> specification, Type specType)
        => HasCustomProjectionPostProcessingAction(specification, GetEntry(specType).PostProcessingProperties);

    private static bool HasCustomProjectionPostProcessingAction(ISpecification<T> specification, PropertyInfo[] properties)
    {
        for (var i = 0; i < properties.Length; i++)
        {
            if (properties[i].GetValue(specification) is not null)
            {
                return true;
            }
        }

        return false;
    }

    internal static ProjectionDescribeProperties? GetProjectionDescribeProperties(Specification<T> specification)
        => GetEntry(specification).DescribeProperties;

    internal static ProjectionDescribeProperties? GetProjectionDescribeProperties(Type specType)
        => GetEntry(specType).DescribeProperties;

    private static Entry GetEntry(Specification<T> concrete)
    {
        var flags = SpecificationMemberCache.GetOrAdd(concrete.GetType());
        if (Volatile.Read(ref flags.ProjectionEntry) is Entry cached)
        {
            return cached;
        }

        var entry = GetEntry(flags.Type);
        Volatile.Write(ref flags.ProjectionEntry, entry);
        return entry;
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
        Justification = "ISpecification<,> public properties are preserved by DynamicDependency on this method.")]
    private static Entry InspectType(Type specType)
    {
        var builtInResultType = FindBuiltInProjectionResultType(specType);
        List<PropertyInfo>? properties = null;
        ProjectionDescribeProperties? describeProperties = null;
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

                    var postProcessingProperty = iface.GetProperty(nameof(ISpecification<T>.PostProcessingAction));

                    if (describeProperties is null && postProcessingProperty is not null)
                    {
                        var selector = iface.GetProperty(nameof(ISpecification<T, object>.Selector));
                        var selectorMany = iface.GetProperty(nameof(ISpecification<T, object>.SelectorMany));
                        var isGrouped = iface.GetProperty(nameof(ISpecification<T, object>.IsGrouped));
                        var resultOrderExpressions = iface.GetProperty(nameof(ISpecification<T, object>.ResultOrderExpressions));
                        var resultSkip = iface.GetProperty(nameof(ISpecification<T, object>.ResultSkip));
                        var resultTake = iface.GetProperty(nameof(ISpecification<T, object>.ResultTake));
                        if (selector is not null
                            && selectorMany is not null
                            && isGrouped is not null
                            && resultOrderExpressions is not null
                            && resultSkip is not null
                            && resultTake is not null)
                        {
                            describeProperties = new ProjectionDescribeProperties
                            {
                                Selector = selector,
                                SelectorMany = selectorMany,
                                IsGrouped = isGrouped,
                                ResultOrderExpressions = resultOrderExpressions,
                                ResultSkip = resultSkip,
                                ResultTake = resultTake,
                                PostProcessingAction = postProcessingProperty,
                            };
                        }
                    }

                    // Specification<T, TBuiltInResult>.HasPostProcessingAction already checks
                    // ((ISpecification<T, TBuiltInResult>)this).PostProcessingAction directly without reflection.
                    if (args[1] == builtInResultType)
                    {
                        continue;
                    }

                    if (postProcessingProperty is not null)
                    {
                        properties ??= [];
                        properties.Add(postProcessingProperty);
                    }
                }
            }
        }

        return hasProjectionInterface
            ? new Entry(true, properties is null ? [] : [.. properties], describeProperties)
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
