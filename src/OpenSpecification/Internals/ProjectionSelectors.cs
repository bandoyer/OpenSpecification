namespace OpenSpecification;

/// <summary>
/// The compiled <see cref="ISpecification{T, TResult}.Selector"/> and <see cref="ISpecification{T, TResult}.SelectorMany"/>
/// the in-memory evaluator runs. A <see cref="Specification{T, TResult}"/> keeps the delegate for the last selector expression
/// it compiled and reuses it while the interface returns that same expression instance, so a reassigned selector, or a
/// subclass that returns a new expression each time, compiles again. Any other implementation compiles on every call.
/// </summary>
internal static class ProjectionSelectors
{
    internal static Func<T, TResult> Selector<T, TResult>(ISpecification<T, TResult> specification)
    {
        var selector = specification.Selector!;
        return specification is Specification<T, TResult> spec
            ? spec.CompileSelector(selector)
            : selector.Compile();
    }

    internal static Func<T, IEnumerable<TResult>> SelectorMany<T, TResult>(ISpecification<T, TResult> specification)
    {
        var selector = specification.SelectorMany!;
        return specification is Specification<T, TResult> spec
            ? spec.CompileSelectorMany(selector)
            : selector.Compile();
    }
}
