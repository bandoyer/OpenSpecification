namespace OpenSpecification;

public static partial class SpecificationBuilderExtensions
{
    /// <summary>
    /// Adds an ascending post-projection <c>OrderBy</c> clause on <typeparamref name="TResult"/> that runs after <c>Select</c>/<c>SelectMany</c> and <c>Distinct</c>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The projected specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <returns>An ordered projected specification builder for optional <c>ThenBy</c>/<c>ThenByDescending</c> chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> or <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedProjectedSpecificationBuilder<T, TResult> OrderBy<T, TResult, TOrderKey>(
        this IProjectedSpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector)
        => OrderBy(builder, keySelector, true);

    /// <summary>
    /// Adds an ascending post-projection <c>OrderBy</c> clause on <typeparamref name="TResult"/> when <paramref name="condition"/> is <see langword="true"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The projected specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>An ordered projected specification builder for optional <c>ThenBy</c>/<c>ThenByDescending</c> chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>, or when <paramref name="condition"/> is <see langword="true"/> and <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedProjectedSpecificationBuilder<T, TResult> OrderBy<T, TResult, TOrderKey>(
        this IProjectedSpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector,
        bool condition)
        => AddProjectedOrderStart(builder, keySelector, OrderTypeEnum.OrderBy, condition);

    /// <summary>
    /// Adds a descending post-projection <c>OrderByDescending</c> clause on <typeparamref name="TResult"/> that runs after <c>Select</c>/<c>SelectMany</c> and <c>Distinct</c>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The projected specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <returns>An ordered projected specification builder for optional <c>ThenBy</c>/<c>ThenByDescending</c> chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> or <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedProjectedSpecificationBuilder<T, TResult> OrderByDescending<T, TResult, TOrderKey>(
        this IProjectedSpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector)
        => OrderByDescending(builder, keySelector, true);

    /// <summary>
    /// Adds a descending post-projection <c>OrderByDescending</c> clause on <typeparamref name="TResult"/> when <paramref name="condition"/> is <see langword="true"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The projected specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>An ordered projected specification builder for optional <c>ThenBy</c>/<c>ThenByDescending</c> chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>, or when <paramref name="condition"/> is <see langword="true"/> and <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedProjectedSpecificationBuilder<T, TResult> OrderByDescending<T, TResult, TOrderKey>(
        this IProjectedSpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector,
        bool condition)
        => AddProjectedOrderStart(builder, keySelector, OrderTypeEnum.OrderByDescending, condition);

    /// <summary>
    /// Adds a subsequent ascending post-projection <c>ThenBy</c> clause on <typeparamref name="TResult"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The ordered projected specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <returns>The updated ordered projected specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>, or when the order chain is active and <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedProjectedSpecificationBuilder<T, TResult> ThenBy<T, TResult, TOrderKey>(
        this IOrderedProjectedSpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector)
        => ThenBy(builder, keySelector, true);

    /// <summary>
    /// Adds a subsequent ascending post-projection <c>ThenBy</c> clause on <typeparamref name="TResult"/> when <paramref name="condition"/> is <see langword="true"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The ordered projected specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated ordered projected specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>, or when <paramref name="condition"/> is <see langword="true"/> on an active order chain and <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedProjectedSpecificationBuilder<T, TResult> ThenBy<T, TResult, TOrderKey>(
        this IOrderedProjectedSpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector,
        bool condition)
        => AddProjectedOrderContinuation(builder, keySelector, OrderTypeEnum.ThenBy, condition);

    /// <summary>
    /// Adds a subsequent descending post-projection <c>ThenByDescending</c> clause on <typeparamref name="TResult"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The ordered projected specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <returns>The updated ordered projected specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>, or when the order chain is active and <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedProjectedSpecificationBuilder<T, TResult> ThenByDescending<T, TResult, TOrderKey>(
        this IOrderedProjectedSpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector)
        => ThenByDescending(builder, keySelector, true);

    /// <summary>
    /// Adds a subsequent descending post-projection <c>ThenByDescending</c> clause on <typeparamref name="TResult"/> when <paramref name="condition"/> is <see langword="true"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The ordered projected specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated ordered projected specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>, or when <paramref name="condition"/> is <see langword="true"/> on an active order chain and <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedProjectedSpecificationBuilder<T, TResult> ThenByDescending<T, TResult, TOrderKey>(
        this IOrderedProjectedSpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector,
        bool condition)
        => AddProjectedOrderContinuation(builder, keySelector, OrderTypeEnum.ThenByDescending, condition);

    private static IOrderedProjectedSpecificationBuilder<T, TResult> AddProjectedOrderStart<T, TResult, TOrderKey>(
        IProjectedSpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector,
        OrderTypeEnum orderType,
        bool condition)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (condition)
        {
            ArgumentNullException.ThrowIfNull(keySelector);
            builder.Specification.AddResultOrderStep(keySelector, orderType);
            return new OrderedProjectedSpecificationBuilder<T, TResult>(builder.Specification, isChainDiscarded: false);
        }

        return new OrderedProjectedSpecificationBuilder<T, TResult>(builder.Specification, isChainDiscarded: true);
    }

    private static IOrderedProjectedSpecificationBuilder<T, TResult> AddProjectedOrderContinuation<T, TResult, TOrderKey>(
        IOrderedProjectedSpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector,
        OrderTypeEnum orderType,
        bool condition)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var isDiscarded = builder is OrderedProjectedSpecificationBuilder<T, TResult> { IsChainDiscarded: true };
        if (condition && !isDiscarded)
        {
            ArgumentNullException.ThrowIfNull(keySelector);
            builder.Specification.AddResultOrderStep(keySelector, orderType);
            return builder;
        }

        return isDiscarded
            ? builder
            : new OrderedProjectedSpecificationBuilder<T, TResult>(builder.Specification, isChainDiscarded: true);
    }
}
