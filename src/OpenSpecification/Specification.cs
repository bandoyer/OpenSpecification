using System.ComponentModel;

namespace OpenSpecification;

/// <inheritdoc cref="ISpecification{T, TResult}"/>
public class Specification<T, TResult> : Specification<T>, ISpecification<T, TResult>
{
    /// <summary>
    /// Gets a builder that defines this specification's query and its projection to <typeparamref name="TResult"/>.
    /// The builder's methods are extension methods of <see cref="ISpecificationBuilder{T, TResult}"/>.
    /// </summary>
    public new ISpecificationBuilder<T, TResult> Query => new SpecificationBuilder<T, TResult>(this);

    /// <inheritdoc/>
    public Expression<Func<T, TResult>>? Selector { get; internal set; }

    /// <inheritdoc/>
    public Expression<Func<T, IEnumerable<TResult>>>? SelectorMany { get; internal set; }

    /// <inheritdoc/>
    public new Func<IEnumerable<TResult>, IEnumerable<TResult>>? PostProcessingAction { get; internal set; } = null;

    private OneOrMany<ResultOrderStep<TResult>> _resultOrderSteps = new();

    internal IGroupByPlan<T, TResult>? GroupByPlan { get; set; }

    internal OneOrMany<ResultOrderStep<TResult>> OneOrManyResultOrderSteps => _resultOrderSteps;

    internal bool HasResultOrdering
    {
        get
        {
            if (_resultOrderSteps.SingleOrDefault is { } single)
            {
                return single.IsPrimary;
            }

            if (_resultOrderSteps.IsEmpty)
            {
                return false;
            }

            foreach (var step in _resultOrderSteps.List)
            {
                if (step.IsPrimary)
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal void AddResultOrderStep<TOrderKey>(Expression<Func<TResult, TOrderKey>> keySelector, OrderTypeEnum orderType)
        => _resultOrderSteps.Add(new ResultOrderStep<TResult, TOrderKey>(keySelector, orderType));

    internal OneOrMany<ResultOrderStep<TResult>> CloneResultOrderSteps() => _resultOrderSteps.Clone();

    internal void SetResultOrderSteps(OneOrMany<ResultOrderStep<TResult>> steps) => _resultOrderSteps = steps;

    internal override bool IsProjection => true;

    /// <inheritdoc/>
    public new virtual IEnumerable<TResult> Evaluate(IEnumerable<T> entities)
    {
        var evaluator = Evaluator;
        return evaluator.Evaluate(entities, this);
    }
}

/// <inheritdoc cref="ISpecification{T}"/>
public class Specification<T> : ISpecification<T>, IDistinctSpecification
{
    // Retained unused for 10.x binary compatibility; chain-discarding state is tracked per builder instance.
    [ThreadStatic]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [Obsolete("Chain-discarding state is tracked per builder instance; this field is unused and retained only for 10.x binary compatibility.")]
    public static bool IsChainDiscarded;

    // The state is null initially, but we're spending 8 bytes per reference (on x64).
    // This will be reconsidered for version 10 where we may store the whole state as a single array of structs.
    private OneOrMany<WhereExpressionInfo<T>> _whereExpressions = new();
    private OneOrMany<SearchExpressionInfo<T>> _searchExpressions = new();
    private OneOrMany<OrderExpressionInfo<T>> _orderExpressions = new();
    private OneOrMany<IncludeExpressionInfo> _includeExpressions = new();
    private OneOrMany<string> _includeStrings = new();
    private OneOrMany<string> _queryTags = new();
    private Dictionary<string, object>? _items;

    /// <summary>
    /// Gets a builder that defines this specification's query, such as its filters, includes and ordering.
    /// The builder's methods are extension methods of <see cref="ISpecificationBuilder{T}"/>.
    /// </summary>
    public ISpecificationBuilder<T> Query => new SpecificationBuilder<T>(this);

    /// <summary>
    /// Gets the evaluator used to process the specification in memory.
    /// </summary>
    protected virtual IInMemorySpecificationEvaluator Evaluator => InMemorySpecificationEvaluator.Default;

    /// <summary>
    /// Gets the validator used to validate entities against the specification.
    /// </summary>
    protected virtual ISpecificationValidator Validator => SpecificationValidator.Default;

    /// <inheritdoc/>
    public virtual IEnumerable<T> Evaluate(IEnumerable<T> entities)
    {
        var evaluator = Evaluator;
        return evaluator.Evaluate(entities, this);
    }

    /// <inheritdoc/>
    public virtual bool IsSatisfiedBy(T entity)
    {
        var validator = Validator;
        return validator.IsValid(entity, this);
    }

    /// <inheritdoc/>
    public Func<IEnumerable<T>, IEnumerable<T>>? PostProcessingAction { get; internal set; }

    /// <inheritdoc/>
    public string? CacheKey { get; internal set; }

    /// <inheritdoc/>
    public bool CacheEnabled => CacheKey is not null;

    /// <inheritdoc/>
    public int Take { get; internal set; } = -1;

    /// <inheritdoc/>
    public int Skip { get; internal set; } = -1;


    // We may store all the flags in a single byte. But, based on the object alignment of 8 bytes, we won't save any space anyway.
    // And we'll have unnecessary overhead with enum flags for now. This will be reconsidered for version 10.
    // Based on the alignment of 8 bytes (on x64) we can store 8 flags here. So, we have space for 2 more flags for free.

    /// <inheritdoc/>
    public bool IgnoreQueryFilters { get; internal set; } = false;

    /// <inheritdoc/>
    public bool IgnoreAutoIncludes { get; internal set; } = false;

    /// <inheritdoc/>
    public bool AsSplitQuery { get; internal set; } = false;

    /// <inheritdoc/>
    public bool AsNoTracking { get; internal set; } = false;

    /// <inheritdoc/>
    public bool AsTracking { get; internal set; } = false;

    /// <inheritdoc/>
    public bool AsNoTrackingWithIdentityResolution { get; internal set; } = false;

    /// <inheritdoc/>
    public bool IsDistinct { get; internal set; } = false;

    internal virtual bool IsProjection => false;

    /// <inheritdoc/>
    public Dictionary<string, object> Items => _items ??= [];

    /// <inheritdoc/>
    public IEnumerable<WhereExpressionInfo<T>> WhereExpressions => _whereExpressions.Values;

    /// <inheritdoc/>
    public IEnumerable<SearchExpressionInfo<T>> SearchCriterias => _searchExpressions.Values;

    /// <inheritdoc/>
    public IEnumerable<OrderExpressionInfo<T>> OrderExpressions => _orderExpressions.Values;

    /// <inheritdoc/>
    public IEnumerable<IncludeExpressionInfo> IncludeExpressions => _includeExpressions.Values;

    /// <inheritdoc/>
    public IEnumerable<string> IncludeStrings => _includeStrings.Values;

    /// <inheritdoc/>
    public IEnumerable<string> QueryTags => _queryTags.Values;

    internal OneOrMany<WhereExpressionInfo<T>> OneOrManyWhereExpressions => _whereExpressions;
    internal OneOrMany<SearchExpressionInfo<T>> OneOrManySearchExpressions => _searchExpressions;
    internal OneOrMany<OrderExpressionInfo<T>> OneOrManyOrderExpressions => _orderExpressions;
    internal OneOrMany<IncludeExpressionInfo> OneOrManyIncludeExpressions => _includeExpressions;
    internal OneOrMany<string> OneOrManyIncludeStrings => _includeStrings;
    internal OneOrMany<string> OneOrManyQueryTags => _queryTags;

    internal void Add(WhereExpressionInfo<T> whereExpression) => _whereExpressions.Add(whereExpression);
    internal void Add(SearchExpressionInfo<T> searchExpression) => _searchExpressions.AddSorted(searchExpression, SearchExpressionComparer<T>.Default);
    internal void Add(OrderExpressionInfo<T> orderExpression) => _orderExpressions.Add(orderExpression);
    internal void Add(IncludeExpressionInfo includeExpression) => _includeExpressions.Add(includeExpression);
    internal void Add(string includeString) => _includeStrings.Add(includeString);
    internal void AddQueryTag(string queryTag) => _queryTags.Add(queryTag);

    internal Specification<T> Clone()
    {
        var newSpec = new Specification<T>();
        CopyState(this, newSpec);
        return newSpec;
    }

    internal Specification<T, TResult> Clone<TResult>()
    {
        var newSpec = new Specification<T, TResult>();
        CopyState(this, newSpec);
        return newSpec;
    }

    private static void CopyState(Specification<T> source, Specification<T> target)
    {
        target.PostProcessingAction = source.PostProcessingAction;
        target.CacheKey = source.CacheKey;
        target.Take = source.Take;
        target.Skip = source.Skip;
        target.IgnoreAutoIncludes = source.IgnoreAutoIncludes;
        target.IgnoreQueryFilters = source.IgnoreQueryFilters;
        target.AsSplitQuery = source.AsSplitQuery;
        target.AsNoTracking = source.AsNoTracking;
        target.AsTracking = source.AsTracking;
        target.AsNoTrackingWithIdentityResolution = source.AsNoTrackingWithIdentityResolution;
        target.IsDistinct = source.IsDistinct;
        target._whereExpressions = source._whereExpressions.Clone();
        target._searchExpressions = source._searchExpressions.Clone();
        target._orderExpressions = source._orderExpressions.Clone();
        target._includeExpressions = source._includeExpressions.Clone();
        target._includeStrings = source._includeStrings.Clone();
        target._queryTags = source._queryTags.Clone();
        if (source._items is not null)
        {
            target._items = new Dictionary<string, object>(source._items);
        }
    }
}
