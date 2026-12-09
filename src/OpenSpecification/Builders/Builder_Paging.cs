namespace OpenSpecification;

public static partial class SpecificationBuilderExtensions
{
    /// <summary>
    /// Sets the number of projected items to take in the specification. Always applied after <c>Select</c>/<c>SelectMany</c>, <c>Distinct</c>, and post-projection <c>OrderBy</c>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <param name="builder">The projected specification builder.</param>
    /// <param name="take">The non-negative number of projected items to take.</param>
    /// <returns>The updated projected specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="take"/> is negative.</exception>
    /// <exception cref="DuplicateTakeException">If take value is already set.</exception>
    /// <remarks>For a paged query, leave <c>Skip</c> and <c>Take</c> unset and pass an <c>IPagingFilter</c>: <c>PagedListAsync</c>, <c>ToPagedListAsync</c> and <c>EvaluatePaged</c> throw <see cref="ArgumentException"/> for a specification with a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003).</remarks>
    public static IProjectedSpecificationBuilder<T, TResult> Take<T, TResult>(
        this IProjectedSpecificationBuilder<T, TResult> builder,
        int take)
        => Take(builder, take, true);

    /// <summary>
    /// Sets the number of projected items to take in the specification when <paramref name="condition"/> is <see langword="true"/>. Always applied after <c>Select</c>/<c>SelectMany</c>, <c>Distinct</c>, and post-projection <c>OrderBy</c>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <param name="builder">The projected specification builder.</param>
    /// <param name="take">The non-negative number of projected items to take.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated projected specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="condition"/> is <see langword="true"/> and <paramref name="take"/> is negative.</exception>
    /// <exception cref="DuplicateTakeException">If take value is already set.</exception>
    /// <remarks>For a paged query, leave <c>Skip</c> and <c>Take</c> unset and pass an <c>IPagingFilter</c>: <c>PagedListAsync</c>, <c>ToPagedListAsync</c> and <c>EvaluatePaged</c> throw <see cref="ArgumentException"/> for a specification with a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003).</remarks>
    public static IProjectedSpecificationBuilder<T, TResult> Take<T, TResult>(
        this IProjectedSpecificationBuilder<T, TResult> builder,
        int take,
        bool condition)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (condition)
        {
            builder.Specification.SetResultTake(take);
        }

        return StripOrderedProjectedBuilder(builder);
    }

    /// <summary>
    /// Sets the number of projected items to skip in the specification. Always applied after <c>Select</c>/<c>SelectMany</c>, <c>Distinct</c>, and post-projection <c>OrderBy</c>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <param name="builder">The projected specification builder.</param>
    /// <param name="skip">The non-negative number of projected items to skip.</param>
    /// <returns>The updated projected specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="skip"/> is negative.</exception>
    /// <exception cref="DuplicateSkipException">If the skip value is already set.</exception>
    /// <remarks>For a paged query, leave <c>Skip</c> and <c>Take</c> unset and pass an <c>IPagingFilter</c>: <c>PagedListAsync</c>, <c>ToPagedListAsync</c> and <c>EvaluatePaged</c> throw <see cref="ArgumentException"/> for a specification with a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003).</remarks>
    public static IProjectedSpecificationBuilder<T, TResult> Skip<T, TResult>(
        this IProjectedSpecificationBuilder<T, TResult> builder,
        int skip)
        => Skip(builder, skip, true);

    /// <summary>
    /// Sets the number of projected items to skip in the specification when <paramref name="condition"/> is <see langword="true"/>. Always applied after <c>Select</c>/<c>SelectMany</c>, <c>Distinct</c>, and post-projection <c>OrderBy</c>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <param name="builder">The projected specification builder.</param>
    /// <param name="skip">The non-negative number of projected items to skip.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated projected specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="condition"/> is <see langword="true"/> and <paramref name="skip"/> is negative.</exception>
    /// <exception cref="DuplicateSkipException">If the skip value is already set.</exception>
    /// <remarks>For a paged query, leave <c>Skip</c> and <c>Take</c> unset and pass an <c>IPagingFilter</c>: <c>PagedListAsync</c>, <c>ToPagedListAsync</c> and <c>EvaluatePaged</c> throw <see cref="ArgumentException"/> for a specification with a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003).</remarks>
    public static IProjectedSpecificationBuilder<T, TResult> Skip<T, TResult>(
        this IProjectedSpecificationBuilder<T, TResult> builder,
        int skip,
        bool condition)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (condition)
        {
            builder.Specification.SetResultSkip(skip);
        }

        return StripOrderedProjectedBuilder(builder);
    }

    /// <summary>
    /// Sets the number of items to take in the specification.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="take">The number of items to take.</param>
    /// <returns>The updated specification builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="take"/> is negative.</exception>
    /// <exception cref="DuplicateTakeException">If take value is already set.</exception>
    /// <remarks>For a paged query, leave <c>Skip</c> and <c>Take</c> unset and pass an <c>IPagingFilter</c>: <c>PagedListAsync</c>, <c>ToPagedListAsync</c> and <c>EvaluatePaged</c> throw <see cref="ArgumentException"/> for a specification with a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003).</remarks>
    public static ISpecificationBuilder<T, TResult> Take<T, TResult>(
        this ISpecificationBuilder<T, TResult> builder,
        int take)
    {
        Take((ISpecificationBuilder<T>)builder, take, true);
        return builder;
    }

    /// <summary>
    /// Sets the number of items to take in the specification if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="take">The number of items to take.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated specification builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="take"/> is negative.</exception>
    /// <exception cref="DuplicateTakeException">If take value is already set.</exception>
    /// <remarks>For a paged query, leave <c>Skip</c> and <c>Take</c> unset and pass an <c>IPagingFilter</c>: <c>PagedListAsync</c>, <c>ToPagedListAsync</c> and <c>EvaluatePaged</c> throw <see cref="ArgumentException"/> for a specification with a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003).</remarks>
    public static ISpecificationBuilder<T, TResult> Take<T, TResult>(
        this ISpecificationBuilder<T, TResult> builder,
        int take,
        bool condition)
    {
        Take((ISpecificationBuilder<T>)builder, take, condition);
        return builder;
    }

    /// <summary>
    /// Sets the number of items to take in the specification.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="take">The number of items to take.</param>
    /// <returns>The updated specification builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="take"/> is negative.</exception>
    /// <exception cref="DuplicateTakeException">If take value is already set.</exception>
    /// <remarks>For a paged query, leave <c>Skip</c> and <c>Take</c> unset and pass an <c>IPagingFilter</c>: <c>PagedListAsync</c>, <c>ToPagedListAsync</c> and <c>EvaluatePaged</c> throw <see cref="ArgumentException"/> for a specification with a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003).</remarks>
    public static ISpecificationBuilder<T> Take<T>(
        this ISpecificationBuilder<T> builder,
        int take)
        => Take(builder, take, true);

    /// <summary>
    /// Sets the number of items to take in the specification if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="take">The number of items to take.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated specification builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="take"/> is negative.</exception>
    /// <exception cref="DuplicateTakeException">If take value is already set.</exception>
    /// <remarks>For a paged query, leave <c>Skip</c> and <c>Take</c> unset and pass an <c>IPagingFilter</c>: <c>PagedListAsync</c>, <c>ToPagedListAsync</c> and <c>EvaluatePaged</c> throw <see cref="ArgumentException"/> for a specification with a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003).</remarks>
    public static ISpecificationBuilder<T> Take<T>(
        this ISpecificationBuilder<T> builder,
        int take,
        bool condition)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (condition)
        {
            builder.Specification.SetTake(take);
        }

        return builder;
    }

    /// <summary>
    /// Sets the number of items to skip in the specification.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="skip">The number of items to skip.</param>
    /// <returns>The updated specification builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="skip"/> is negative.</exception>
    /// <exception cref="DuplicateSkipException">If the skip value is already set.</exception>
    /// <remarks>For a paged query, leave <c>Skip</c> and <c>Take</c> unset and pass an <c>IPagingFilter</c>: <c>PagedListAsync</c>, <c>ToPagedListAsync</c> and <c>EvaluatePaged</c> throw <see cref="ArgumentException"/> for a specification with a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003).</remarks>
    public static ISpecificationBuilder<T, TResult> Skip<T, TResult>(
        this ISpecificationBuilder<T, TResult> builder,
        int skip)
    {
        Skip((ISpecificationBuilder<T>)builder, skip, true);
        return builder;
    }

    /// <summary>
    /// Sets the number of items to skip in the specification if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="skip">The number of items to skip.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated specification builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="skip"/> is negative.</exception>
    /// <exception cref="DuplicateSkipException">If the skip value is already set.</exception>
    /// <remarks>For a paged query, leave <c>Skip</c> and <c>Take</c> unset and pass an <c>IPagingFilter</c>: <c>PagedListAsync</c>, <c>ToPagedListAsync</c> and <c>EvaluatePaged</c> throw <see cref="ArgumentException"/> for a specification with a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003).</remarks>
    public static ISpecificationBuilder<T, TResult> Skip<T, TResult>(
        this ISpecificationBuilder<T, TResult> builder,
        int skip,
        bool condition)
    {
        Skip((ISpecificationBuilder<T>)builder, skip, condition);
        return builder;
    }

    /// <summary>
    /// Sets the number of items to skip in the specification.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="skip">The number of items to skip.</param>
    /// <returns>The updated specification builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="skip"/> is negative.</exception>
    /// <exception cref="DuplicateSkipException">If the skip value is already set.</exception>
    /// <remarks>For a paged query, leave <c>Skip</c> and <c>Take</c> unset and pass an <c>IPagingFilter</c>: <c>PagedListAsync</c>, <c>ToPagedListAsync</c> and <c>EvaluatePaged</c> throw <see cref="ArgumentException"/> for a specification with a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003).</remarks>
    public static ISpecificationBuilder<T> Skip<T>(
        this ISpecificationBuilder<T> builder,
        int skip)
        => Skip(builder, skip, true);

    /// <summary>
    /// Sets the number of items to skip in the specification if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="skip">The number of items to skip.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated specification builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="skip"/> is negative.</exception>
    /// <exception cref="DuplicateSkipException">If the skip value is already set.</exception>
    /// <remarks>For a paged query, leave <c>Skip</c> and <c>Take</c> unset and pass an <c>IPagingFilter</c>: <c>PagedListAsync</c>, <c>ToPagedListAsync</c> and <c>EvaluatePaged</c> throw <see cref="ArgumentException"/> for a specification with a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003).</remarks>
    public static ISpecificationBuilder<T> Skip<T>(
        this ISpecificationBuilder<T> builder,
        int skip,
        bool condition)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (condition)
        {
            builder.Specification.SetSkip(skip);
        }

        return builder;
    }
}
