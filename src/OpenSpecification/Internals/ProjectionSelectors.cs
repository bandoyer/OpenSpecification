namespace OpenSpecification;

/// <summary>
/// The compiled <see cref="ISpecification{T, TResult}.Selector"/> and <see cref="ISpecification{T, TResult}.SelectorMany"/>
/// the in-memory evaluator runs. A <see cref="Specification{T, TResult}"/> keeps the delegate for the last selector expression
/// it compiled and reuses it while the builder keeps that expression. Custom implementations compile on every call.
/// </summary>
internal static class ProjectionSelectors
{
    internal static Func<T, TResult> Selector<T, TResult>(ISpecification<T, TResult> specification)
        => specification is Specification<T, TResult> builtIn ? builtIn.CompileSelector() : specification.Selector!.Compile();

    internal static Func<T, IEnumerable<TResult>> SelectorMany<T, TResult>(ISpecification<T, TResult> specification)
        => specification is Specification<T, TResult> builtIn ? builtIn.CompileSelectorMany() : specification.SelectorMany!.Compile();
}
