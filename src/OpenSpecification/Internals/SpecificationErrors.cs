namespace OpenSpecification;

// The exceptions a misbuilt specification throws, each naming the specification's type and how to fix it.
internal static class SpecificationErrors
{
    internal static SelectorNotFoundException SelectorNotFound(object specification)
        => new($"Specification '{TypeName(specification)}' has no selector transform defined. {SelectorNotFoundException.FIX}");

    internal static ConcurrentSelectorsException ConcurrentSelectors(object specification)
        => new($"Specification '{TypeName(specification)}' defines more than one selector transform. {ConcurrentSelectorsException.FIX}");

    internal static DuplicateOrderChainException DuplicateOrderChain(object specification)
        => new($"Specification '{TypeName(specification)}' contains more than one order chain. {DuplicateOrderChainException.FIX}");

    internal static DuplicateSkipException DuplicateSkip(object specification)
        => new($"Specification '{TypeName(specification)}' calls Skip() more than once. {DuplicateSkipException.FIX}");

    internal static DuplicateTakeException DuplicateTake(object specification)
        => new($"Specification '{TypeName(specification)}' calls Take() more than once. {DuplicateTakeException.FIX}");

    internal static DuplicateSkipException DuplicateGroupSkip(object specification)
        => new($"Specification '{TypeName(specification)}' calls Skip() more than once on its GroupBy(...) stage. Call the group Skip() only once, either before or after .Select(...).");

    internal static DuplicateTakeException DuplicateGroupTake(object specification)
        => new($"Specification '{TypeName(specification)}' calls Take() more than once on its GroupBy(...) stage. Call the group Take() only once, either before or after .Select(...).");

    internal static DuplicateGroupByException DuplicateGroupBy(object specification)
        => new($"Specification '{TypeName(specification)}' calls GroupBy() more than once. {DuplicateGroupByException.FIX}");

    internal static ArgumentException LeadingThenBy(object specification, string orderSource = "OrderExpressions")
        => new($"Specification '{TypeName(specification)}' starts its {orderSource} with ThenBy or ThenByDescending. " +
            "An order chain needs a leading OrderBy or OrderByDescending step before any ThenBy or ThenByDescending step.",
            nameof(specification));

    internal static ArgumentException PagedWithSkipOrTake(object specification)
        => new($"Specification '{TypeName(specification)}' defines Skip or Take, but a paged query sets Skip and Take from the paging filter. Remove Skip and Take from the specification.",
            nameof(specification));

    internal static NotSupportedException NotSupported(object specification, string problem, string fix)
        => new($"Specification '{TypeName(specification)}' {problem}, which is not supported. {fix}");

    internal static string TypeName(object specification) => FormatTypeName(specification.GetType());

    internal static string FormatTypeName(Type type)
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
