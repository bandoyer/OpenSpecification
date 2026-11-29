namespace OpenSpecification;

/// <summary>
/// Represents a projection specification builder after post-projection <c>OrderByResult</c> or <c>OrderByResultDescending</c>.
/// </summary>
/// <typeparam name="T">The type of the entity.</typeparam>
/// <typeparam name="TResult">The type of the projected result.</typeparam>
public interface IOrderedResultSpecificationBuilder<T, TResult>
    : ISpecificationBuilder<T, TResult>
{
}

internal sealed class OrderedResultSpecificationBuilder<T, TResult>
    : SpecificationBuilder<T, TResult>, IOrderedResultSpecificationBuilder<T, TResult>
{
    internal bool IsResultChainDiscarded { get; }

    public OrderedResultSpecificationBuilder(Specification<T, TResult> specification, bool isResultChainDiscarded = false)
        : base(specification, isChainDiscarded: false)
    {
        IsResultChainDiscarded = isResultChainDiscarded;
    }
}

public static partial class SpecificationBuilderExtensions
{
    /// <summary>
    /// Adds an ascending post-projection <c>OrderBy</c> clause on <typeparamref name="TResult"/> that runs after <c>Select</c>/<c>SelectMany</c> and <c>Distinct</c>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <returns>An ordered result specification builder for optional <c>ThenByResult</c>/<c>ThenByResultDescending</c> chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> or <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedResultSpecificationBuilder<T, TResult> OrderByResult<T, TResult, TOrderKey>(
        this ISpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector)
        => OrderByResult(builder, keySelector, true);

    /// <summary>
    /// Adds an ascending post-projection <c>OrderBy</c> clause on <typeparamref name="TResult"/> when <paramref name="condition"/> is <see langword="true"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>An ordered result specification builder for optional <c>ThenByResult</c>/<c>ThenByResultDescending</c> chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>, or when <paramref name="condition"/> is <see langword="true"/> and <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedResultSpecificationBuilder<T, TResult> OrderByResult<T, TResult, TOrderKey>(
        this ISpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector,
        bool condition)
        => AddResultOrderStart(builder, keySelector, OrderTypeEnum.OrderBy, condition);

    /// <summary>
    /// Adds a descending post-projection <c>OrderByDescending</c> clause on <typeparamref name="TResult"/> that runs after <c>Select</c>/<c>SelectMany</c> and <c>Distinct</c>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <returns>An ordered result specification builder for optional <c>ThenByResult</c>/<c>ThenByResultDescending</c> chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> or <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedResultSpecificationBuilder<T, TResult> OrderByResultDescending<T, TResult, TOrderKey>(
        this ISpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector)
        => OrderByResultDescending(builder, keySelector, true);

    /// <summary>
    /// Adds a descending post-projection <c>OrderByDescending</c> clause on <typeparamref name="TResult"/> when <paramref name="condition"/> is <see langword="true"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>An ordered result specification builder for optional <c>ThenByResult</c>/<c>ThenByResultDescending</c> chaining.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>, or when <paramref name="condition"/> is <see langword="true"/> and <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedResultSpecificationBuilder<T, TResult> OrderByResultDescending<T, TResult, TOrderKey>(
        this ISpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector,
        bool condition)
        => AddResultOrderStart(builder, keySelector, OrderTypeEnum.OrderByDescending, condition);

    /// <summary>
    /// Adds a subsequent ascending post-projection <c>ThenBy</c> clause on <typeparamref name="TResult"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The ordered result specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <returns>The updated ordered result specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>, or when the order chain is active and <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedResultSpecificationBuilder<T, TResult> ThenByResult<T, TResult, TOrderKey>(
        this IOrderedResultSpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector)
        => ThenByResult(builder, keySelector, true);

    /// <summary>
    /// Adds a subsequent ascending post-projection <c>ThenBy</c> clause on <typeparamref name="TResult"/> when <paramref name="condition"/> is <see langword="true"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The ordered result specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated ordered result specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>, or when <paramref name="condition"/> is <see langword="true"/> on an active order chain and <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedResultSpecificationBuilder<T, TResult> ThenByResult<T, TResult, TOrderKey>(
        this IOrderedResultSpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector,
        bool condition)
        => AddResultOrderContinuation(builder, keySelector, OrderTypeEnum.ThenBy, condition);

    /// <summary>
    /// Adds a subsequent descending post-projection <c>ThenByDescending</c> clause on <typeparamref name="TResult"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The ordered result specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <returns>The updated ordered result specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>, or when the order chain is active and <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedResultSpecificationBuilder<T, TResult> ThenByResultDescending<T, TResult, TOrderKey>(
        this IOrderedResultSpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector)
        => ThenByResultDescending(builder, keySelector, true);

    /// <summary>
    /// Adds a subsequent descending post-projection <c>ThenByDescending</c> clause on <typeparamref name="TResult"/> when <paramref name="condition"/> is <see langword="true"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <typeparam name="TOrderKey">The type of the ordering key.</typeparam>
    /// <param name="builder">The ordered result specification builder.</param>
    /// <param name="keySelector">The result ordering key selector expression.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated ordered result specification builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="builder"/> is <see langword="null"/>, or when <paramref name="condition"/> is <see langword="true"/> on an active order chain and <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    public static IOrderedResultSpecificationBuilder<T, TResult> ThenByResultDescending<T, TResult, TOrderKey>(
        this IOrderedResultSpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector,
        bool condition)
        => AddResultOrderContinuation(builder, keySelector, OrderTypeEnum.ThenByDescending, condition);

    private static IOrderedResultSpecificationBuilder<T, TResult> AddResultOrderStart<T, TResult, TOrderKey>(
        ISpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector,
        OrderTypeEnum orderType,
        bool condition)
    {
        if (builder is null) throw new ArgumentNullException(nameof(builder));

        if (condition)
        {
            if (keySelector is null) throw new ArgumentNullException(nameof(keySelector));
            builder.Specification.AddResultOrderStep(keySelector, orderType);
            return new OrderedResultSpecificationBuilder<T, TResult>(builder.Specification, isResultChainDiscarded: false);
        }

        return new OrderedResultSpecificationBuilder<T, TResult>(builder.Specification, isResultChainDiscarded: true);
    }

    private static IOrderedResultSpecificationBuilder<T, TResult> AddResultOrderContinuation<T, TResult, TOrderKey>(
        IOrderedResultSpecificationBuilder<T, TResult> builder,
        Expression<Func<TResult, TOrderKey>> keySelector,
        OrderTypeEnum orderType,
        bool condition)
    {
        if (builder is null) throw new ArgumentNullException(nameof(builder));

        var isDiscarded = builder is OrderedResultSpecificationBuilder<T, TResult> { IsResultChainDiscarded: true };
        if (condition && !isDiscarded)
        {
            if (keySelector is null) throw new ArgumentNullException(nameof(keySelector));
            builder.Specification.AddResultOrderStep(keySelector, orderType);
            return builder;
        }

        return isDiscarded
            ? builder
            : new OrderedResultSpecificationBuilder<T, TResult>(builder.Specification, isResultChainDiscarded: true);
    }
}
