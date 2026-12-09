namespace OpenSpecification;

public static partial class SpecificationBuilderExtensions
{
    /// <summary>
    /// Configures the projected specification to deduplicate projected results.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <param name="builder">The projected specification builder.</param>
    /// <returns>The updated projected specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <remarks>It runs after the projection and before the post-projection <c>OrderBy</c>, <c>Skip</c> and <c>Take</c>, and <c>CountAsync</c> and <c>PagedListAsync</c> count the distinct values. Order the distinct values with <c>.Distinct().OrderBy(...)</c>: an entity <c>OrderBy</c> before <c>Select</c> makes evaluation throw <see cref="NotSupportedException"/> (analyzer rule OSPEC002).</remarks>
    public static IProjectedSpecificationBuilder<T, TResult> Distinct<T, TResult>(
        this IProjectedSpecificationBuilder<T, TResult> builder)
        => Distinct(builder, true);

    /// <summary>
    /// Configures the projected specification to deduplicate projected results when <paramref name="condition"/> is <see langword="true"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <param name="builder">The projected specification builder.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated projected specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <remarks>It runs after the projection and before the post-projection <c>OrderBy</c>, <c>Skip</c> and <c>Take</c>, and <c>CountAsync</c> and <c>PagedListAsync</c> count the distinct values. Order the distinct values with <c>.Distinct().OrderBy(...)</c>: an entity <c>OrderBy</c> before <c>Select</c> makes evaluation throw <see cref="NotSupportedException"/> (analyzer rule OSPEC002).</remarks>
    public static IProjectedSpecificationBuilder<T, TResult> Distinct<T, TResult>(
        this IProjectedSpecificationBuilder<T, TResult> builder,
        bool condition)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (condition)
        {
            builder.Specification.IsDistinct = true;
        }

        return StripOrderedProjectedBuilder(builder);
    }

    /// <summary>
    /// Configures the specification to deduplicate query results.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <returns>The updated specification builder.</returns>
    /// <remarks>On a projection specification this deduplicates the projected values, as <c>Select(...).Distinct()</c> does; prefer that order. With an entity <c>OrderBy</c>, evaluation throws <see cref="NotSupportedException"/> (analyzer rule OSPEC002).</remarks>
    public static ISpecificationBuilder<T, TResult> Distinct<T, TResult>(
        this ISpecificationBuilder<T, TResult> builder)
    {
        Distinct((ISpecificationBuilder<T>)builder, true);
        return builder;
    }

    /// <summary>
    /// Configures the specification to deduplicate query results if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated specification builder.</returns>
    /// <remarks>On a projection specification this deduplicates the projected values, as <c>Select(...).Distinct()</c> does; prefer that order. With an entity <c>OrderBy</c>, evaluation throws <see cref="NotSupportedException"/> (analyzer rule OSPEC002).</remarks>
    public static ISpecificationBuilder<T, TResult> Distinct<T, TResult>(
        this ISpecificationBuilder<T, TResult> builder,
        bool condition)
    {
        Distinct((ISpecificationBuilder<T>)builder, condition);
        return builder;
    }

    /// <summary>
    /// Configures the specification to deduplicate query results.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <returns>The updated specification builder.</returns>
    /// <remarks>It removes duplicate entities after <c>Where</c> and <c>Search</c> and before <c>OrderBy</c>, <c>Skip</c> and <c>Take</c>; <c>CountAsync</c>, <c>AnyAsync</c> and <c>PagedListAsync</c> count the distinct entities.</remarks>
    public static ISpecificationBuilder<T> Distinct<T>(
        this ISpecificationBuilder<T> builder)
        => Distinct(builder, true);

    /// <summary>
    /// Configures the specification to deduplicate query results if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated specification builder.</returns>
    /// <remarks>It removes duplicate entities after <c>Where</c> and <c>Search</c> and before <c>OrderBy</c>, <c>Skip</c> and <c>Take</c>; <c>CountAsync</c>, <c>AnyAsync</c> and <c>PagedListAsync</c> count the distinct entities.</remarks>
    public static ISpecificationBuilder<T> Distinct<T>(
        this ISpecificationBuilder<T> builder,
        bool condition)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (condition)
        {
            builder.Specification.IsDistinct = true;
        }

        return builder;
    }
}
