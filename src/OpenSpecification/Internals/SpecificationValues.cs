namespace OpenSpecification;

// The built-in builder owns these values even if a subclass reimplements a property.
// Direct custom implementations supply their own values. Read only the requested clause.
internal static class SpecificationValues
{
    internal static int GetSkip<T>(this ISpecification<T> spec)
        => spec is Specification<T> builtIn ? builtIn.Skip : spec.Skip;

    internal static int GetTake<T>(this ISpecification<T> spec)
        => spec is Specification<T> builtIn ? builtIn.Take : spec.Take;

    internal static int GetResultSkip<T, TResult>(this ISpecification<T, TResult> spec)
        => spec is Specification<T, TResult> builtIn ? builtIn.ResultSkip : spec.ResultSkip;

    internal static int GetResultTake<T, TResult>(this ISpecification<T, TResult> spec)
        => spec is Specification<T, TResult> builtIn ? builtIn.ResultTake : spec.ResultTake;

    internal static Func<IEnumerable<T>, IEnumerable<T>>? GetAction<T>(this ISpecification<T> spec)
        => spec is Specification<T> builtIn ? builtIn.PostProcessingAction : spec.PostProcessingAction;

    internal static Func<IEnumerable<TResult>, IEnumerable<TResult>>? GetAction<T, TResult>(this ISpecification<T, TResult> spec)
        => spec is Specification<T, TResult> builtIn ? builtIn.PostProcessingAction : spec.PostProcessingAction;

    internal static Expression<Func<T, TResult>>? GetSelector<T, TResult>(this ISpecification<T, TResult> spec)
        => spec is Specification<T, TResult> builtIn ? builtIn.Selector : spec.Selector;

    internal static Expression<Func<T, IEnumerable<TResult>>>? GetSelectorMany<T, TResult>(this ISpecification<T, TResult> spec)
        => spec is Specification<T, TResult> builtIn ? builtIn.SelectorMany : spec.SelectorMany;

    internal static void ValidateSelectors<T, TResult>(this ISpecification<T, TResult> specification)
    {
        var hasSelector = specification.GetSelector() is not null;
        var hasMany = specification.GetSelectorMany() is not null;
        if (!hasSelector && !hasMany) throw SpecificationErrors.SelectorNotFound(specification);
        if (hasSelector && hasMany) throw SpecificationErrors.ConcurrentSelectors(specification);
    }
}
