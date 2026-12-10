namespace OpenSpecification;

internal interface IOrderExpressionInfo;

/// <summary>
/// Encapsulates strongly typed data needed to perform sorting, without boxing value-type keys.
/// </summary>
/// <typeparam name="T">Type of the entity to apply sort on.</typeparam>
public abstract class OrderExpressionInfo<T> : IOrderExpressionInfo
{
    /// <summary>
    /// A function to extract a key from an element. Its <see cref="LambdaExpression.ReturnType"/> is the key's type.
    /// </summary>
    public abstract LambdaExpression KeySelector { get; }

    /// <summary>
    /// Whether to (subsequently) sort ascending or descending.
    /// </summary>
    public OrderTypeEnum OrderType { get; }

    private protected OrderExpressionInfo(OrderTypeEnum orderType)
    {
        if (orderType is not (OrderTypeEnum.OrderBy or OrderTypeEnum.OrderByDescending or OrderTypeEnum.ThenBy or OrderTypeEnum.ThenByDescending))
        {
            throw new ArgumentOutOfRangeException(nameof(orderType), orderType, $"Unknown order type '{orderType}'.");
        }

        OrderType = orderType;
    }

    /// <summary>
    /// Creates a strongly typed sort step for <typeparamref name="T"/>.
    /// </summary>
    /// <typeparam name="TKey">The type of the key returned by <paramref name="keySelector"/>.</typeparam>
    /// <param name="keySelector">A function to extract a key from an element.</param>
    /// <param name="orderType">Whether to (subsequently) sort ascending or descending.</param>
    /// <returns>A strongly typed sort step.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">If <paramref name="orderType"/> is not a defined <see cref="OrderTypeEnum"/> value.</exception>
    public static OrderExpressionInfo<T> Create<TKey>(Expression<Func<T, TKey>> keySelector, OrderTypeEnum orderType)
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        return new TypedOrderExpressionInfo<TKey>(keySelector, orderType);
    }

    internal bool IsPrimary => OrderType is OrderTypeEnum.OrderBy or OrderTypeEnum.OrderByDescending;
    internal bool IsSecondary => OrderType is OrderTypeEnum.ThenBy or OrderTypeEnum.ThenByDescending;

    internal abstract IOrderedQueryable<T> ApplyPrimary(IQueryable<T> source);
    internal abstract IOrderedQueryable<T> ApplyThen(IOrderedQueryable<T> source);
    internal abstract IOrderedEnumerable<T> ApplyPrimary(IEnumerable<T> source);
    internal abstract IOrderedEnumerable<T> ApplyThen(IOrderedEnumerable<T> source);

    private sealed class TypedOrderExpressionInfo<TKey> : OrderExpressionInfo<T>
    {
        private readonly Expression<Func<T, TKey>> _keySelector;
        private Func<T, TKey>? _keySelectorFunc;

        public TypedOrderExpressionInfo(Expression<Func<T, TKey>> keySelector, OrderTypeEnum orderType)
            : base(orderType)
        {
            ArgumentNullException.ThrowIfNull(keySelector);
            _keySelector = keySelector;
        }

        public override LambdaExpression KeySelector => _keySelector;

        private Func<T, TKey> KeySelectorFunc => _keySelectorFunc ??= _keySelector.Compile();

        internal override IOrderedQueryable<T> ApplyPrimary(IQueryable<T> source)
            => OrderType == OrderTypeEnum.OrderByDescending
                ? source.OrderByDescending(_keySelector)
                : source.OrderBy(_keySelector);

        internal override IOrderedQueryable<T> ApplyThen(IOrderedQueryable<T> source)
            => OrderType == OrderTypeEnum.ThenByDescending
                ? source.ThenByDescending(_keySelector)
                : source.ThenBy(_keySelector);

        internal override IOrderedEnumerable<T> ApplyPrimary(IEnumerable<T> source)
            => OrderType == OrderTypeEnum.OrderByDescending
                ? source.OrderByDescending(KeySelectorFunc)
                : source.OrderBy(KeySelectorFunc);

        internal override IOrderedEnumerable<T> ApplyThen(IOrderedEnumerable<T> source)
            => OrderType == OrderTypeEnum.ThenByDescending
                ? source.ThenByDescending(KeySelectorFunc)
                : source.ThenBy(KeySelectorFunc);
    }
}
