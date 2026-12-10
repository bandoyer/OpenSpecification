namespace OpenSpecification;

public static partial class SpecificationBuilderExtensions
{

    /// <summary>
    /// Specifies an in-memory function to apply to the projected query results returned by list-returning methods.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <param name="builder">The projected specification builder.</param>
    /// <param name="filter">The post-processing function.</param>
    /// <returns>The updated projected specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> or <paramref name="filter"/> is <see langword="null"/>.</exception>
    /// <remarks>The function runs in memory on the rows a list method returns: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one. Every other execution method (<c>FirstOrDefaultAsync</c>, <c>SingleOrDefaultAsync</c>, <c>CountAsync</c>, <c>AnyAsync</c>, <c>AsAsyncEnumerable</c>, <c>PagedListAsync</c>, <c>ToPagedListAsync</c>, <c>EvaluatePaged</c>, <c>DeleteRangeAsync</c>, <c>ExecuteDeleteAsync</c>, <c>ExecuteUpdateAsync</c>) throws <see cref="NotSupportedException"/> for the specification (analyzer rule OSPEC004). Put a filter that must reach the database, or change counts and pages, in <c>Where</c>. <c>WithSpecification</c> and <c>SpecificationEvaluator.GetQuery</c> ignore it, so a query built from them returns unprocessed rows even once materialized.</remarks>
    public static IProjectedSpecificationBuilder<T, TResult> PostProcessingAction<T, TResult>(
        this IProjectedSpecificationBuilder<T, TResult> builder,
        Func<IEnumerable<TResult>, IEnumerable<TResult>> filter)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(filter);

        builder.Specification.PostProcessingAction = filter;
        return StripOrderedProjectedBuilder(builder);
    }

    /// <summary>
    /// Specify a function to apply to the result of the query. It's an in-memory operation.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="filter">The filter function.</param>
    /// <returns>The updated specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> or <paramref name="filter"/> is <see langword="null"/>.</exception>
    /// <remarks>The function runs in memory on the rows a list method returns: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one. Every other execution method (<c>FirstOrDefaultAsync</c>, <c>SingleOrDefaultAsync</c>, <c>CountAsync</c>, <c>AnyAsync</c>, <c>AsAsyncEnumerable</c>, <c>PagedListAsync</c>, <c>ToPagedListAsync</c>, <c>EvaluatePaged</c>, <c>DeleteRangeAsync</c>, <c>ExecuteDeleteAsync</c>, <c>ExecuteUpdateAsync</c>) throws <see cref="NotSupportedException"/> for the specification (analyzer rule OSPEC004). Put a filter that must reach the database, or change counts and pages, in <c>Where</c>. <c>WithSpecification</c> and <c>SpecificationEvaluator.GetQuery</c> ignore it, so a query built from them returns unprocessed rows even once materialized.</remarks>
    public static ISpecificationBuilder<T, TResult> PostProcessingAction<T, TResult>(
        this ISpecificationBuilder<T, TResult> builder,
        Func<IEnumerable<TResult>, IEnumerable<TResult>> filter)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(filter);

        builder.Specification.PostProcessingAction = filter;

        return builder;
    }


    /// <summary>
    /// Specify a function to apply to the result of the query. It's an in-memory operation.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="filter">The filter function.</param>
    /// <returns>The updated specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> or <paramref name="filter"/> is <see langword="null"/>.</exception>
    /// <remarks>The function runs in memory on the rows a list method returns: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one. Every other execution method (<c>FirstOrDefaultAsync</c>, <c>SingleOrDefaultAsync</c>, <c>CountAsync</c>, <c>AnyAsync</c>, <c>AsAsyncEnumerable</c>, <c>PagedListAsync</c>, <c>ToPagedListAsync</c>, <c>EvaluatePaged</c>, <c>DeleteRangeAsync</c>, <c>ExecuteDeleteAsync</c>, <c>ExecuteUpdateAsync</c>) throws <see cref="NotSupportedException"/> for the specification (analyzer rule OSPEC004). Put a filter that must reach the database, or change counts and pages, in <c>Where</c>. <c>WithSpecification</c> and <c>SpecificationEvaluator.GetQuery</c> ignore it, so a query built from them returns unprocessed rows even once materialized.</remarks>
    public static ISpecificationBuilder<T> PostProcessingAction<T>(
        this ISpecificationBuilder<T> builder,
        Func<IEnumerable<T>, IEnumerable<T>> filter)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(filter);

        builder.Specification.PostProcessingAction = filter;

        return builder;
    }
}
