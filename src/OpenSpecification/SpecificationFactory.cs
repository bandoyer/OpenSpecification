namespace OpenSpecification;

/// <summary>
/// Creates inline specifications, for a query used in one place that doesn't need its own
/// <see cref="Specification{T}"/> subclass.
/// </summary>
/// <example>
/// <code>
/// var spec = Specification.For&lt;Customer&gt;(q => q
///     .Where(x => x.Age >= 18)
///     .OrderBy(x => x.Name));
///
/// var adults = await repository.ListAsync(spec, cancellationToken);
/// </code>
/// </example>
public static class Specification
{
    /// <summary>
    /// Creates a <see cref="Specification{T}"/> and defines its query by calling <paramref name="configure"/> with its builder.
    /// </summary>
    /// <typeparam name="T">The type of the entity to query.</typeparam>
    /// <param name="configure">Defines the query through the specification's <see cref="Specification{T}.Query"/> builder. It runs once, before this method returns.</param>
    /// <returns>A new <see cref="Specification{T}"/>, usable wherever a named specification is.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="configure"/> is null.</exception>
    /// <remarks>An exception <paramref name="configure"/> throws, such as a builder's <see cref="DuplicateSkipException"/>, reaches the caller unchanged.</remarks>
    public static Specification<T> For<T>(Action<ISpecificationBuilder<T>> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);

        var specification = new Specification<T>();
        configure(specification.Query);
        return specification;
    }

    /// <summary>
    /// Creates a <see cref="Specification{T, TResult}"/> and defines its query and projection to <typeparamref name="TResult"/>
    /// by calling <paramref name="configure"/> with its builder.
    /// </summary>
    /// <typeparam name="T">The type of the entity to query.</typeparam>
    /// <typeparam name="TResult">The type the query projects each result to.</typeparam>
    /// <param name="configure">Defines the query through the specification's <see cref="Specification{T, TResult}.Query"/> builder, including its <c>Select</c>, <c>SelectMany</c> or <c>GroupBy</c>. It runs once, before this method returns.</param>
    /// <returns>A new <see cref="Specification{T, TResult}"/>, usable wherever a named projection specification is.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="configure"/> is null.</exception>
    /// <remarks>
    /// An exception <paramref name="configure"/> throws reaches the caller unchanged. As with a named specification,
    /// evaluating one whose <paramref name="configure"/> sets no projection throws <see cref="SelectorNotFoundException"/>.
    /// </remarks>
    public static Specification<T, TResult> For<T, TResult>(Action<ISpecificationBuilder<T, TResult>> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);

        var specification = new Specification<T, TResult>();
        configure(specification.Query);
        return specification;
    }
}
