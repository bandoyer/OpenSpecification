namespace OpenSpecification;

public static partial class SpecificationBuilderExtensions
{
    /// <summary>
    /// Adds a Select clause to the specification and transitions the builder to the post-projection stage.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="selector">The selector expression.</param>
    /// <returns>A projected specification builder for post-projection configuration.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> or <paramref name="selector"/> is <see langword="null"/>.</exception>
    public static IProjectedSpecificationBuilder<T, TResult> Select<T, TResult>(
        this ISpecificationBuilder<T, TResult> builder,
        Expression<Func<T, TResult>> selector)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(selector);

        builder.Specification.Selector = selector;
        return new ProjectedSpecificationBuilder<T, TResult>(builder.Specification);
    }

    /// <summary>
    /// Adds a SelectMany clause to the specification and transitions the builder to the post-projection stage.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="selector">The selector expression.</param>
    /// <returns>A projected specification builder for post-projection configuration.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> or <paramref name="selector"/> is <see langword="null"/>.</exception>
    public static IProjectedSpecificationBuilder<T, TResult> SelectMany<T, TResult>(
        this ISpecificationBuilder<T, TResult> builder,
        Expression<Func<T, IEnumerable<TResult>>> selector)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(selector);

        builder.Specification.SelectorMany = selector;
        return new ProjectedSpecificationBuilder<T, TResult>(builder.Specification);
    }

    private static IProjectedSpecificationBuilder<T, TResult> StripOrderedProjectedBuilder<T, TResult>(
        IProjectedSpecificationBuilder<T, TResult> builder)
        => builder is IOrderedProjectedSpecificationBuilder<T, TResult>
            ? new ProjectedSpecificationBuilder<T, TResult>(builder.Specification)
            : builder;
}
