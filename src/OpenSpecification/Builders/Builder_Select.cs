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
    /// <remarks>A projection specification takes one selector: <c>Select</c>, <c>SelectMany</c>, or <c>GroupBy(...).Select(...)</c>; calling <c>Select</c> again replaces it. With none, evaluating it throws <see cref="SelectorNotFoundException"/> (analyzer rule OSPEC001). <c>Select</c> with <c>SelectMany</c>, or either with <c>GroupBy</c>, throws <see cref="ConcurrentSelectorsException"/>; OSPEC006 reports <c>Select</c> with <c>SelectMany</c>. The returned builder chains <c>Distinct()</c>, <c>OrderBy</c>/<c>ThenBy</c> on the projected values, <c>Skip</c>, <c>Take</c> and <c>PostProcessingAction</c>. <c>Distinct()</c> and <c>OrderBy</c> run after the projection. <c>Skip</c> and <c>Take</c> run after it when <c>Distinct()</c> or a post-projection <c>OrderBy</c> is set, and otherwise on the entities before it, so <c>SelectMany(...).Take(2)</c> without an <c>OrderBy</c> takes two entities and returns all their rows. An entity <c>OrderBy</c> before the projection can't be combined with <c>Distinct()</c> or an <c>OrderBy</c> after it (<see cref="NotSupportedException"/>, OSPEC002).</remarks>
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
    /// <remarks>A projection specification takes one selector: <c>Select</c>, <c>SelectMany</c>, or <c>GroupBy(...).Select(...)</c>; calling <c>Select</c> again replaces it. With none, evaluating it throws <see cref="SelectorNotFoundException"/> (analyzer rule OSPEC001). <c>Select</c> with <c>SelectMany</c>, or either with <c>GroupBy</c>, throws <see cref="ConcurrentSelectorsException"/>; OSPEC006 reports <c>Select</c> with <c>SelectMany</c>. The returned builder chains <c>Distinct()</c>, <c>OrderBy</c>/<c>ThenBy</c> on the projected values, <c>Skip</c>, <c>Take</c> and <c>PostProcessingAction</c>. <c>Distinct()</c> and <c>OrderBy</c> run after the projection. <c>Skip</c> and <c>Take</c> run after it when <c>Distinct()</c> or a post-projection <c>OrderBy</c> is set, and otherwise on the entities before it, so <c>SelectMany(...).Take(2)</c> without an <c>OrderBy</c> takes two entities and returns all their rows. An entity <c>OrderBy</c> before the projection can't be combined with <c>Distinct()</c> or an <c>OrderBy</c> after it (<see cref="NotSupportedException"/>, OSPEC002).</remarks>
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
