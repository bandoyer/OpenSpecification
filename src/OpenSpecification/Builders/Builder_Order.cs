namespace OpenSpecification;

public static partial class SpecificationBuilderExtensions
{
    /// <summary>
    /// Adds an OrderBy clause to the specification.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <returns>The updated ordered specification builder.</returns>
    /// <remarks>It orders the entities, before any projection, and starts the one primary order chain: a second active <c>OrderBy</c> or <c>OrderByDescending</c> throws <see cref="DuplicateOrderChainException"/> when the specification is evaluated (analyzer rule OSPEC005), so add keys with <c>ThenBy</c>. To order a projection, call <c>OrderBy</c> after <c>Select</c> instead; an entity <c>OrderBy</c> together with a projected <c>Distinct()</c> or post-projection <c>OrderBy</c> throws <see cref="NotSupportedException"/> (OSPEC002).</remarks>
    public static IOrderedSpecificationBuilder<T, TResult> OrderBy<T, TResult, TKey>(
        this ISpecificationBuilder<T, TResult> builder,
        Expression<Func<T, TKey>> keySelector)
        => OrderBy(builder, keySelector, true);

    /// <summary>
    /// Adds an OrderBy clause to the specification if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated ordered specification builder.</returns>
    /// <remarks>It orders the entities, before any projection, and starts the one primary order chain: a second active <c>OrderBy</c> or <c>OrderByDescending</c> throws <see cref="DuplicateOrderChainException"/> when the specification is evaluated (analyzer rule OSPEC005), so add keys with <c>ThenBy</c>. To order a projection, call <c>OrderBy</c> after <c>Select</c> instead; an entity <c>OrderBy</c> together with a projected <c>Distinct()</c> or post-projection <c>OrderBy</c> throws <see cref="NotSupportedException"/> (OSPEC002).</remarks>
    public static IOrderedSpecificationBuilder<T, TResult> OrderBy<T, TResult, TKey>(
        this ISpecificationBuilder<T, TResult> builder,
        Expression<Func<T, TKey>> keySelector,
        bool condition)
        => AddOrderStart(builder, keySelector, OrderTypeEnum.OrderBy, condition);

    /// <summary>
    /// Adds an OrderBy clause to the specification.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <returns>The updated ordered specification builder.</returns>
    /// <remarks>It orders the entities, before any projection, and starts the one primary order chain: a second active <c>OrderBy</c> or <c>OrderByDescending</c> throws <see cref="DuplicateOrderChainException"/> when the specification is evaluated (analyzer rule OSPEC005), so add keys with <c>ThenBy</c>. To order a projection, call <c>OrderBy</c> after <c>Select</c> instead; an entity <c>OrderBy</c> together with a projected <c>Distinct()</c> or post-projection <c>OrderBy</c> throws <see cref="NotSupportedException"/> (OSPEC002).</remarks>
    public static IOrderedSpecificationBuilder<T> OrderBy<T, TKey>(
        this ISpecificationBuilder<T> builder,
        Expression<Func<T, TKey>> keySelector)
        => OrderBy(builder, keySelector, true);

    /// <summary>
    /// Adds an OrderBy clause to the specification if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated ordered specification builder.</returns>
    /// <remarks>It orders the entities, before any projection, and starts the one primary order chain: a second active <c>OrderBy</c> or <c>OrderByDescending</c> throws <see cref="DuplicateOrderChainException"/> when the specification is evaluated (analyzer rule OSPEC005), so add keys with <c>ThenBy</c>. To order a projection, call <c>OrderBy</c> after <c>Select</c> instead; an entity <c>OrderBy</c> together with a projected <c>Distinct()</c> or post-projection <c>OrderBy</c> throws <see cref="NotSupportedException"/> (OSPEC002).</remarks>
    public static IOrderedSpecificationBuilder<T> OrderBy<T, TKey>(
        this ISpecificationBuilder<T> builder,
        Expression<Func<T, TKey>> keySelector,
        bool condition)
        => AddOrderStart(builder, keySelector, OrderTypeEnum.OrderBy, condition);

    /// <summary>
    /// Adds an OrderBy descending clause to the specification.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <returns>The updated ordered specification builder.</returns>
    /// <remarks>It orders the entities, before any projection, and starts the one primary order chain: a second active <c>OrderBy</c> or <c>OrderByDescending</c> throws <see cref="DuplicateOrderChainException"/> when the specification is evaluated (analyzer rule OSPEC005), so add keys with <c>ThenBy</c>. To order a projection, call <c>OrderBy</c> after <c>Select</c> instead; an entity <c>OrderBy</c> together with a projected <c>Distinct()</c> or post-projection <c>OrderBy</c> throws <see cref="NotSupportedException"/> (OSPEC002).</remarks>
    public static IOrderedSpecificationBuilder<T, TResult> OrderByDescending<T, TResult, TKey>(
        this ISpecificationBuilder<T, TResult> builder,
        Expression<Func<T, TKey>> keySelector)
        => OrderByDescending(builder, keySelector, true);

    /// <summary>
    /// Adds an OrderByDescending clause to the specification if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated ordered specification builder.</returns>
    /// <remarks>It orders the entities, before any projection, and starts the one primary order chain: a second active <c>OrderBy</c> or <c>OrderByDescending</c> throws <see cref="DuplicateOrderChainException"/> when the specification is evaluated (analyzer rule OSPEC005), so add keys with <c>ThenBy</c>. To order a projection, call <c>OrderBy</c> after <c>Select</c> instead; an entity <c>OrderBy</c> together with a projected <c>Distinct()</c> or post-projection <c>OrderBy</c> throws <see cref="NotSupportedException"/> (OSPEC002).</remarks>
    public static IOrderedSpecificationBuilder<T, TResult> OrderByDescending<T, TResult, TKey>(
        this ISpecificationBuilder<T, TResult> builder,
        Expression<Func<T, TKey>> keySelector,
        bool condition)
        => AddOrderStart(builder, keySelector, OrderTypeEnum.OrderByDescending, condition);

    /// <summary>
    /// Adds an OrderByDescending clause to the specification.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <returns>The updated ordered specification builder.</returns>
    /// <remarks>It orders the entities, before any projection, and starts the one primary order chain: a second active <c>OrderBy</c> or <c>OrderByDescending</c> throws <see cref="DuplicateOrderChainException"/> when the specification is evaluated (analyzer rule OSPEC005), so add keys with <c>ThenBy</c>. To order a projection, call <c>OrderBy</c> after <c>Select</c> instead; an entity <c>OrderBy</c> together with a projected <c>Distinct()</c> or post-projection <c>OrderBy</c> throws <see cref="NotSupportedException"/> (OSPEC002).</remarks>
    public static IOrderedSpecificationBuilder<T> OrderByDescending<T, TKey>(
        this ISpecificationBuilder<T> builder,
        Expression<Func<T, TKey>> keySelector)
        => OrderByDescending(builder, keySelector, true);

    /// <summary>
    /// Adds an OrderByDescending clause to the specification if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated ordered specification builder.</returns>
    /// <remarks>It orders the entities, before any projection, and starts the one primary order chain: a second active <c>OrderBy</c> or <c>OrderByDescending</c> throws <see cref="DuplicateOrderChainException"/> when the specification is evaluated (analyzer rule OSPEC005), so add keys with <c>ThenBy</c>. To order a projection, call <c>OrderBy</c> after <c>Select</c> instead; an entity <c>OrderBy</c> together with a projected <c>Distinct()</c> or post-projection <c>OrderBy</c> throws <see cref="NotSupportedException"/> (OSPEC002).</remarks>
    public static IOrderedSpecificationBuilder<T> OrderByDescending<T, TKey>(
        this ISpecificationBuilder<T> builder,
        Expression<Func<T, TKey>> keySelector,
        bool condition)
        => AddOrderStart(builder, keySelector, OrderTypeEnum.OrderByDescending, condition);

    /// <summary>
    /// Adds a ThenBy clause to the specification.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The ordered specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <returns>The updated ordered specification builder.</returns>
    public static IOrderedSpecificationBuilder<T, TResult> ThenBy<T, TResult, TKey>(
        this IOrderedSpecificationBuilder<T, TResult> builder,
        Expression<Func<T, TKey>> keySelector)
        => ThenBy(builder, keySelector, true);

    /// <summary>
    /// Adds a ThenBy clause to the specification if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The ordered specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated ordered specification builder.</returns>
    public static IOrderedSpecificationBuilder<T, TResult> ThenBy<T, TResult, TKey>(
        this IOrderedSpecificationBuilder<T, TResult> builder,
        Expression<Func<T, TKey>> keySelector,
        bool condition)
        => AddOrderContinuation(builder, keySelector, OrderTypeEnum.ThenBy, condition);

    /// <summary>
    /// Adds a ThenBy clause to the specification.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The ordered specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <returns>The updated ordered specification builder.</returns>
    public static IOrderedSpecificationBuilder<T> ThenBy<T, TKey>(
        this IOrderedSpecificationBuilder<T> builder,
        Expression<Func<T, TKey>> keySelector)
        => ThenBy(builder, keySelector, true);

    /// <summary>
    /// Adds a ThenBy clause to the specification if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The ordered specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated ordered specification builder.</returns>
    public static IOrderedSpecificationBuilder<T> ThenBy<T, TKey>(
        this IOrderedSpecificationBuilder<T> builder,
        Expression<Func<T, TKey>> keySelector,
        bool condition)
        => AddOrderContinuation(builder, keySelector, OrderTypeEnum.ThenBy, condition);

    /// <summary>
    /// Adds a ThenByDescending clause to the specification.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The ordered specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <returns>The updated ordered specification builder.</returns>
    public static IOrderedSpecificationBuilder<T, TResult> ThenByDescending<T, TResult, TKey>(
        this IOrderedSpecificationBuilder<T, TResult> builder,
        Expression<Func<T, TKey>> keySelector)
        => ThenByDescending(builder, keySelector, true);

    /// <summary>
    /// Adds a ThenByDescending clause to the specification if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The ordered specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated ordered specification builder.</returns>
    public static IOrderedSpecificationBuilder<T, TResult> ThenByDescending<T, TResult, TKey>(
        this IOrderedSpecificationBuilder<T, TResult> builder,
        Expression<Func<T, TKey>> keySelector,
        bool condition)
        => AddOrderContinuation(builder, keySelector, OrderTypeEnum.ThenByDescending, condition);

    /// <summary>
    /// Adds a ThenByDescending clause to the specification.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The ordered specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <returns>The updated ordered specification builder.</returns>
    public static IOrderedSpecificationBuilder<T> ThenByDescending<T, TKey>(
        this IOrderedSpecificationBuilder<T> builder,
        Expression<Func<T, TKey>> keySelector)
        => ThenByDescending(builder, keySelector, true);

    /// <summary>
    /// Adds a ThenByDescending clause to the specification if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="builder">The ordered specification builder.</param>
    /// <param name="keySelector">The key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated ordered specification builder.</returns>
    public static IOrderedSpecificationBuilder<T> ThenByDescending<T, TKey>(
        this IOrderedSpecificationBuilder<T> builder,
        Expression<Func<T, TKey>> keySelector,
        bool condition)
        => AddOrderContinuation(builder, keySelector, OrderTypeEnum.ThenByDescending, condition);

    private static IOrderedSpecificationBuilder<T, TResult> AddOrderStart<T, TResult, TKey>(
        ISpecificationBuilder<T, TResult> builder,
        Expression<Func<T, TKey>> keySelector,
        OrderTypeEnum orderType,
        bool condition)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (condition)
        {
            var expr = OrderExpressionInfo<T>.Create(keySelector, orderType);
            builder.Specification.Add(expr);
            return builder is SpecificationBuilder<T, TResult> { IsChainDiscarded: false } existing
                ? existing
                : new SpecificationBuilder<T, TResult>(builder.Specification);
        }

        return new SpecificationBuilder<T, TResult>(builder.Specification, isChainDiscarded: true);
    }

    private static IOrderedSpecificationBuilder<T> AddOrderStart<T, TKey>(
        ISpecificationBuilder<T> builder,
        Expression<Func<T, TKey>> keySelector,
        OrderTypeEnum orderType,
        bool condition)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (condition)
        {
            var expr = OrderExpressionInfo<T>.Create(keySelector, orderType);
            builder.Specification.Add(expr);
            return builder is SpecificationBuilder<T> { IsChainDiscarded: false } existing
                ? existing
                : new SpecificationBuilder<T>(builder.Specification);
        }

        return new SpecificationBuilder<T>(builder.Specification, isChainDiscarded: true);
    }

    private static IOrderedSpecificationBuilder<T, TResult> AddOrderContinuation<T, TResult, TKey>(
        IOrderedSpecificationBuilder<T, TResult> builder,
        Expression<Func<T, TKey>> keySelector,
        OrderTypeEnum orderType,
        bool condition)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var isDiscarded = builder is SpecificationBuilder<T> { IsChainDiscarded: true };
        if (condition && !isDiscarded)
        {
            var expr = OrderExpressionInfo<T>.Create(keySelector, orderType);
            builder.Specification.Add(expr);
            return builder;
        }

        return isDiscarded ? builder : new SpecificationBuilder<T, TResult>(builder.Specification, isChainDiscarded: true);
    }

    private static IOrderedSpecificationBuilder<T> AddOrderContinuation<T, TKey>(
        IOrderedSpecificationBuilder<T> builder,
        Expression<Func<T, TKey>> keySelector,
        OrderTypeEnum orderType,
        bool condition)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var isDiscarded = builder is SpecificationBuilder<T> { IsChainDiscarded: true };
        if (condition && !isDiscarded)
        {
            var expr = OrderExpressionInfo<T>.Create(keySelector, orderType);
            builder.Specification.Add(expr);
            return builder;
        }

        return isDiscarded ? builder : new SpecificationBuilder<T>(builder.Specification, isChainDiscarded: true);
    }
}
