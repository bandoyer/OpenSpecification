namespace OpenSpecification;

internal interface IIncludeQueryBuilder<T>
{
    IQueryable<T> Include<TProperty>(
        IQueryable<T> query,
        Expression<Func<T, TProperty>> navigationSelector);

    IQueryable<T> ThenInclude<TPreviousProperty, TProperty>(
        IQueryable<T> query,
        Expression<Func<TPreviousProperty, TProperty>> navigationSelector);

    IQueryable<T> ThenIncludeAfterEnumerable<TPreviousProperty, TProperty>(
        IQueryable<T> query,
        Expression<Func<TPreviousProperty, TProperty>> navigationSelector);
}

/// <summary>
/// Encapsulates strongly typed data needed to build an <c>Include</c> or <c>ThenInclude</c> query step
/// without reflection or runtime expression compilation.
/// </summary>
/// <typeparam name="T">The type of the root entity being queried.</typeparam>
public abstract class IncludeExpressionInfo<T>
{
    /// <summary>
    /// If <see cref="Type" /> is <see cref="IncludeTypeEnum.Include" />, represents a related entity that should be included.<para />
    /// If <see cref="Type" /> is <see cref="IncludeTypeEnum.ThenInclude" />, represents a related entity that should be included as part of the previously included entity.
    /// </summary>
    public abstract LambdaExpression LambdaExpression { get; }

    /// <summary>
    /// The type of the previously included navigation property, or <see langword="null"/> for a root <see cref="IncludeTypeEnum.Include"/>.
    /// </summary>
    public abstract Type? PreviousPropertyType { get; }

    /// <summary>
    /// The include type.
    /// </summary>
    public abstract IncludeTypeEnum Type { get; }

    private protected IncludeExpressionInfo()
    {
    }

    /// <summary>
    /// Creates a root <see cref="IncludeTypeEnum.Include"/> step for <typeparamref name="T"/>.
    /// </summary>
    /// <typeparam name="TProperty">The type of the navigation property to include.</typeparam>
    /// <param name="expression">The navigation selector expression.</param>
    /// <returns>A strongly typed include step.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="expression"/> is <see langword="null"/>.</exception>
    public static IncludeExpressionInfo<T> Include<TProperty>(Expression<Func<T, TProperty>> expression)
        => new RootIncludeExpressionInfo<TProperty>(expression);

    /// <summary>
    /// Creates a <see cref="IncludeTypeEnum.ThenInclude"/> step following a reference navigation property.
    /// </summary>
    /// <typeparam name="TPreviousProperty">The type of the previously included reference navigation property.</typeparam>
    /// <typeparam name="TProperty">The type of the navigation property to include.</typeparam>
    /// <param name="expression">The navigation selector expression.</param>
    /// <returns>A strongly typed then-include step.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="expression"/> is <see langword="null"/>.</exception>
    public static IncludeExpressionInfo<T> ThenInclude<TPreviousProperty, TProperty>(
        Expression<Func<TPreviousProperty, TProperty>> expression)
        => new ReferenceThenIncludeExpressionInfo<TPreviousProperty, TProperty>(expression);

    /// <summary>
    /// Creates a <see cref="IncludeTypeEnum.ThenInclude"/> step following a collection (<see cref="IEnumerable{T}"/>) navigation property.
    /// </summary>
    /// <typeparam name="TPreviousProperty">The element type of the previously included collection navigation property.</typeparam>
    /// <typeparam name="TProperty">The type of the navigation property to include.</typeparam>
    /// <param name="expression">The navigation selector expression.</param>
    /// <returns>A strongly typed collection then-include step.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="expression"/> is <see langword="null"/>.</exception>
    public static IncludeExpressionInfo<T> ThenIncludeAfterEnumerable<TPreviousProperty, TProperty>(
        Expression<Func<TPreviousProperty, TProperty>> expression)
        => new EnumerableThenIncludeExpressionInfo<TPreviousProperty, TProperty>(expression);

    internal abstract IQueryable<T> Apply(IQueryable<T> query, IIncludeQueryBuilder<T> builder);

    private sealed class RootIncludeExpressionInfo<TProperty> : IncludeExpressionInfo<T>
    {
        private readonly Expression<Func<T, TProperty>> _expression;

        public RootIncludeExpressionInfo(Expression<Func<T, TProperty>> expression)
        {
            ArgumentNullException.ThrowIfNull(expression);
            _expression = expression;
        }

        public override LambdaExpression LambdaExpression => _expression;
        public override Type? PreviousPropertyType => null;
        public override IncludeTypeEnum Type => IncludeTypeEnum.Include;

        internal override IQueryable<T> Apply(IQueryable<T> query, IIncludeQueryBuilder<T> builder)
            => builder.Include(query, _expression);
    }

    private sealed class ReferenceThenIncludeExpressionInfo<TPreviousProperty, TProperty> : IncludeExpressionInfo<T>
    {
        private readonly Expression<Func<TPreviousProperty, TProperty>> _expression;

        public ReferenceThenIncludeExpressionInfo(Expression<Func<TPreviousProperty, TProperty>> expression)
        {
            ArgumentNullException.ThrowIfNull(expression);
            _expression = expression;
        }

        public override LambdaExpression LambdaExpression => _expression;
        public override Type? PreviousPropertyType => typeof(TPreviousProperty);
        public override IncludeTypeEnum Type => IncludeTypeEnum.ThenInclude;

        internal override IQueryable<T> Apply(IQueryable<T> query, IIncludeQueryBuilder<T> builder)
            => builder.ThenInclude(query, _expression);
    }

    private sealed class EnumerableThenIncludeExpressionInfo<TPreviousProperty, TProperty> : IncludeExpressionInfo<T>
    {
        private readonly Expression<Func<TPreviousProperty, TProperty>> _expression;

        public EnumerableThenIncludeExpressionInfo(Expression<Func<TPreviousProperty, TProperty>> expression)
        {
            ArgumentNullException.ThrowIfNull(expression);
            _expression = expression;
        }

        public override LambdaExpression LambdaExpression => _expression;
        public override Type? PreviousPropertyType => typeof(IEnumerable<TPreviousProperty>);
        public override IncludeTypeEnum Type => IncludeTypeEnum.ThenInclude;

        internal override IQueryable<T> Apply(IQueryable<T> query, IIncludeQueryBuilder<T> builder)
            => builder.ThenIncludeAfterEnumerable(query, _expression);
    }
}
