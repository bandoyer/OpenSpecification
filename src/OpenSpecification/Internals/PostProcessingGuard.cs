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

internal sealed class ProjectionDescribeProperties
{
    internal required PropertyInfo Selector { get; init; }
    internal required PropertyInfo SelectorMany { get; init; }
    internal required PropertyInfo IsGrouped { get; init; }
    internal required PropertyInfo ResultOrderExpressions { get; init; }
    internal required Func<object?, int> CountResultOrderExpressions { get; init; }
    internal required PropertyInfo ResultSkip { get; init; }
    internal required PropertyInfo ResultTake { get; init; }
    internal required PropertyInfo PostProcessingAction { get; init; }
}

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

    internal static ProjectionDescribeProperties? GetProjectionDescribeProperties(Type specType)
        => GetEntry(specType).DescribeProperties;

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
                            var orderElementType = resultOrderExpressions.PropertyType.IsGenericType
                                ? resultOrderExpressions.PropertyType.GetGenericArguments()[0]
                                : null;
                            describeProperties = new ProjectionDescribeProperties
                            {
                                Selector = selector,
                                SelectorMany = selectorMany,
                                IsGrouped = isGrouped,
                                ResultOrderExpressions = resultOrderExpressions,
                                CountResultOrderExpressions = orderElementType is not null
                                    ? UntypedSequenceCounter.GetCounter(orderElementType)
                                    : UntypedSequenceCounter.CountFallback,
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
