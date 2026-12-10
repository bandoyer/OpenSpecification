using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using OpenSpecification.Paging;

namespace OpenSpecification;

/// <inheritdoc cref="ISpecification{T, TResult}"/>
[DebuggerDisplay("{Describe(),nq}")]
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

    // The last selector compiled and its delegate, kept together so a reader never pairs one selector with another's
    // delegate. Keyed by the expression's reference: expressions are immutable, so the same reference compiles the same.
    private Tuple<Expression<Func<T, TResult>>, Func<T, TResult>>? _compiledSelector;
    private Tuple<Expression<Func<T, IEnumerable<TResult>>>, Func<T, IEnumerable<TResult>>>? _compiledSelectorMany;

    private OneOrMany<OrderExpressionInfo<TResult>> _resultOrderSteps = new();

    /// <inheritdoc/>
    public IEnumerable<OrderExpressionInfo<TResult>> ResultOrderExpressions => _resultOrderSteps.Values;

    IEnumerable<OrderExpressionInfo<TResult>> ISpecification<T, TResult>.ResultOrderExpressions
        => SpecificationProbeState.IsProbing(this, SpecificationMemberCache.PropResultOrderExpressions)
            ? ProbeSentinel<OrderExpressionInfo<TResult>>.Instance
            : ResultOrderExpressions;

    private bool _hasResultSkip;
    private bool _hasResultTake;

    /// <inheritdoc/>
    public int ResultSkip { get; internal set; } = -1;

    /// <inheritdoc/>
    public int ResultTake { get; internal set; } = -1;

    internal override bool HasResultSkip => _hasResultSkip;

    internal override bool HasResultTake => _hasResultTake;

    internal void SetResultSkip(int skip)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        if (_hasResultSkip || HasSkip) throw SpecificationErrors.DuplicateSkip(this);
        _hasResultSkip = true;
        ResultSkip = skip;
    }

    internal void SetResultTake(int take)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(take);
        if (_hasResultTake || HasTake) throw SpecificationErrors.DuplicateTake(this);
        _hasResultTake = true;
        ResultTake = take;
    }

    internal void CopyResultPagingFrom(Specification<T, TResult> source)
    {
        if (source.IsExactBuiltInType)
        {
            _hasResultSkip = source._hasResultSkip;
            ResultSkip = source.ResultSkip;
            _hasResultTake = source._hasResultTake;
            ResultTake = source.ResultTake;
            return;
        }

        ISpecification<T, TResult> sourceInterface = source;
        var resultSkip = sourceInterface.ResultSkip;
        var resultTake = sourceInterface.ResultTake;
        _hasResultSkip = resultSkip >= 0;
        ResultSkip = resultSkip;
        _hasResultTake = resultTake >= 0;
        ResultTake = resultTake;
    }

    /// <inheritdoc/>
    public bool IsGrouped => GroupByPlan is not null;

    internal IGroupByPlan<T, TResult>? GroupByPlan { get; set; }

    internal OneOrMany<OrderExpressionInfo<TResult>> OneOrManyResultOrderSteps => _resultOrderSteps;

    internal void AddResultOrderStep<TOrderKey>(Expression<Func<TResult, TOrderKey>> keySelector, OrderTypeEnum orderType)
    {
        _resultOrderSteps.Add(OrderExpressionInfo<TResult>.Create(keySelector, orderType));
    }

    internal Func<T, TResult> CompileSelector(Expression<Func<T, TResult>> selector)
    {
        var cached = _compiledSelector;
        if (cached is not null && ReferenceEquals(cached.Item1, selector))
        {
            return cached.Item2;
        }

        var compiled = selector.Compile();
        _compiledSelector = Tuple.Create(selector, compiled);
        return compiled;
    }

    internal Func<T, IEnumerable<TResult>> CompileSelectorMany(Expression<Func<T, IEnumerable<TResult>>> selector)
    {
        var cached = _compiledSelectorMany;
        if (cached is not null && ReferenceEquals(cached.Item1, selector))
        {
            return cached.Item2;
        }

        var compiled = selector.Compile();
        _compiledSelectorMany = Tuple.Create(selector, compiled);
        return compiled;
    }

    internal OneOrMany<OrderExpressionInfo<TResult>> CloneResultOrderSteps() => _resultOrderSteps.Clone();

    internal void SetResultOrderSteps(OneOrMany<OrderExpressionInfo<TResult>> steps)
    {
        _resultOrderSteps = steps;
    }

    internal override bool IsProjection => true;

    internal override bool IsExactBuiltInType => GetType() == typeof(Specification<T, TResult>);

    internal override void DescribeProjection(SpecificationDescription description)
    {
        if (IsExactBuiltInType)
        {
            if (GroupByPlan is { } exactPlan)
            {
                exactPlan.Describe(description);
            }

            description.Flag("Select", Selector is not null);
            description.Flag("SelectMany", SelectorMany is not null);
            return;
        }

        ISpecification<T, TResult> iface = this;
        if (GroupByPlan is { } plan)
        {
            plan.Describe(description);
        }
        else
        {
            description.Flag("GroupBy", iface.IsGrouped);
        }

        description.Flag("Select", iface.Selector is not null);
        description.Flag("SelectMany", iface.SelectorMany is not null);
    }

    internal override void DescribeResultOrdering(SpecificationDescription description)
    {
        var count = TryGetOwnResultOrderExpressions(this, out var own, out var fallback)
            ? own.Count
            : CountSequence(fallback);
        description.Count("ResultOrderBy", count);
    }

    internal override void DescribeResultPaging(SpecificationDescription description)
    {
        if (IsExactBuiltInType)
        {
            description.Count("ResultSkip", ResultSkip, _hasResultSkip);
            description.Count("ResultTake", ResultTake, _hasResultTake);
            return;
        }

        ISpecification<T, TResult> iface = this;
        var resultSkip = iface.ResultSkip;
        var resultTake = iface.ResultTake;
        description.Count("ResultSkip", resultSkip, resultSkip >= 0);
        description.Count("ResultTake", resultTake, resultTake >= 0);
    }

    internal override void DescribeResultPostProcessing(SpecificationDescription description)
    {
        var hasPostProcessing = IsExactBuiltInType
            ? PostProcessingAction is not null
            : ((ISpecification<T, TResult>)this).PostProcessingAction is not null;
        description.Flag("PostProcessingAction(result)", hasPostProcessing);
    }

    internal bool UsesOwnResultOrderExpressions()
        => IsExactBuiltInType
            || SpecificationMemberCache.TryResolveOwnCollection<ISpecification<T, TResult>, OrderExpressionInfo<TResult>>(
                this,
                this,
                SpecificationMemberCache.PropResultOrderExpressions,
                SpecificationMemberCache.ShiftResultOrderExpressions,
                static s => s.ResultOrderExpressions,
                out _);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryGetOwnResultOrderExpressions(
        ISpecification<T, TResult> specification,
        out OneOrMany<OrderExpressionInfo<TResult>> own,
        out IEnumerable<OrderExpressionInfo<TResult>>? fallback)
    {
        if (specification.GetType() == typeof(Specification<T, TResult>))
        {
            own = ((Specification<T, TResult>)specification)._resultOrderSteps;
            fallback = null;
            return true;
        }

        return TryGetOwnResultOrderExpressionsSlow(specification, out own, out fallback);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryGetOwnResultOrderExpressionsSlow(
        ISpecification<T, TResult> specification,
        out OneOrMany<OrderExpressionInfo<TResult>> own,
        out IEnumerable<OrderExpressionInfo<TResult>>? fallback)
    {
        if (specification is Specification<T, TResult> spec)
        {
            if (SpecificationMemberCache.IsOwnFast(spec.GetType(), SpecificationMemberCache.ShiftResultOrderExpressions)
                || SpecificationMemberCache.TryResolveOwnCollection<ISpecification<T, TResult>, OrderExpressionInfo<TResult>>(
                    specification,
                    spec,
                    SpecificationMemberCache.PropResultOrderExpressions,
                    SpecificationMemberCache.ShiftResultOrderExpressions,
                    static s => s.ResultOrderExpressions,
                    out fallback))
            {
                own = spec._resultOrderSteps;
                fallback = null;
                return true;
            }

            own = default;
            return false;
        }

        own = default;
        fallback = specification.ResultOrderExpressions;
        return false;
    }

    internal override bool HasPostProcessingAction
        => ((ISpecification<T, TResult>)this).PostProcessingAction is not null
            || PostProcessingAction is not null
            || base.HasPostProcessingAction;

    /// <inheritdoc/>
    public new virtual IEnumerable<TResult> Evaluate(IEnumerable<T> entities)
    {
        var evaluator = Evaluator;
        return evaluator.Evaluate(entities, this);
    }

    /// <summary>
    /// Evaluates this projection specification against an in-memory sequence and returns the requested page and its pagination details.
    /// <para>
    /// <see cref="Pagination.TotalItems"/> counts the rows the pages hold: one per matching entity for <c>Select</c>,
    /// flattened rows for <c>SelectMany</c>, deduplicated projected values when <c>Distinct</c> is enabled, and surviving
    /// (or distinct projected) groups for <c>GroupBy</c>. Specifications with an entity-level or projection-level
    /// <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before enumerating the source.
    /// </para>
    /// </summary>
    /// <param name="entities">The entities to evaluate.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <returns>The page's projected items and pagination details.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="entities"/> or <paramref name="filter"/> is null.</exception>
    /// <exception cref="ArgumentException">If this specification defines <c>Skip</c> (&gt; 0) or <c>Take</c> (&gt;= 0), including post-projection <see cref="ResultSkip"/>/<see cref="ResultTake"/> or group-level <c>Skip</c> or <c>Take</c>.</exception>
    /// <exception cref="NotSupportedException">If this specification defines a <c>PostProcessingAction</c>.</exception>
    /// <remarks>Uses <see cref="PaginationSettings.Default"/> for the default page size and limit.</remarks>
    public new virtual PagedResult<TResult> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter)
    {
        _ = entities ?? throw new ArgumentNullException(nameof(entities));
        return Evaluator.EvaluatePaged(entities, this, filter);
    }

    /// <summary>
    /// Evaluates this projection specification against an in-memory sequence and returns the requested page and its pagination details.
    /// <para>
    /// <see cref="Pagination.TotalItems"/> counts the rows the pages hold: one per matching entity for <c>Select</c>,
    /// flattened rows for <c>SelectMany</c>, deduplicated projected values when <c>Distinct</c> is enabled, and surviving
    /// (or distinct projected) groups for <c>GroupBy</c>. Specifications with an entity-level or projection-level
    /// <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before enumerating the source.
    /// </para>
    /// </summary>
    /// <param name="entities">The entities to evaluate.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <param name="settings">The default page size and the page size limit.</param>
    /// <returns>The page's projected items and pagination details.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="entities"/>, <paramref name="filter"/>, or <paramref name="settings"/> is null.</exception>
    /// <exception cref="ArgumentException">If this specification defines <c>Skip</c> (&gt; 0) or <c>Take</c> (&gt;= 0), including post-projection <see cref="ResultSkip"/>/<see cref="ResultTake"/> or group-level <c>Skip</c> or <c>Take</c>.</exception>
    /// <exception cref="NotSupportedException">If this specification defines a <c>PostProcessingAction</c>.</exception>
    public new virtual PagedResult<TResult> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter, PaginationSettings settings)
    {
        _ = entities ?? throw new ArgumentNullException(nameof(entities));
        return Evaluator.EvaluatePaged(entities, this, filter, settings);
    }
}

/// <inheritdoc cref="ISpecification{T}"/>
[DebuggerDisplay("{Describe(),nq}")]
public class Specification<T> : ISpecification<T>
{
    private OneOrMany<WhereExpressionInfo<T>> _whereExpressions = new();
    private OneOrMany<SearchExpressionInfo<T>> _searchExpressions = new();
    private OneOrMany<OrderExpressionInfo<T>> _orderExpressions = new();
    private OneOrMany<IncludeExpressionInfo<T>> _includeExpressions = new();
    private OneOrMany<string> _includeStrings = new();
    // Stores OneOrMany<string>.RawValue for QueryTags directly (null, string, string[1], or List<string>),
    // or a QueryMetadata box once IgnoredQueryFilters is populated, avoiding an extra reference field on empty Specification<T>.
    private object? _queryMetadata;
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

    /// <summary>
    /// Evaluates this specification against an in-memory sequence and returns the requested page and its pagination details.
    /// <para>
    /// Specifications that define <see cref="PostProcessingAction"/> throw <see cref="NotSupportedException"/> before enumerating the source.
    /// </para>
    /// </summary>
    /// <param name="entities">The entities to evaluate.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <returns>The page's items and pagination details.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="entities"/> or <paramref name="filter"/> is null.</exception>
    /// <exception cref="ArgumentException">If this specification defines <c>Skip</c> (&gt; 0) or <c>Take</c> (&gt;= 0).</exception>
    /// <exception cref="NotSupportedException">If this specification defines a <see cref="PostProcessingAction"/>.</exception>
    /// <remarks>Uses <see cref="PaginationSettings.Default"/> for the default page size and limit.</remarks>
    public virtual PagedResult<T> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter)
    {
        _ = entities ?? throw new ArgumentNullException(nameof(entities));
        return Evaluator.EvaluatePaged(entities, this, filter);
    }

    /// <summary>
    /// Evaluates this specification against an in-memory sequence and returns the requested page and its pagination details.
    /// <para>
    /// Specifications that define <see cref="PostProcessingAction"/> throw <see cref="NotSupportedException"/> before enumerating the source.
    /// </para>
    /// </summary>
    /// <param name="entities">The entities to evaluate.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <param name="settings">The default page size and the page size limit.</param>
    /// <returns>The page's items and pagination details.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="entities"/>, <paramref name="filter"/>, or <paramref name="settings"/> is null.</exception>
    /// <exception cref="ArgumentException">If this specification defines <c>Skip</c> (&gt; 0) or <c>Take</c> (&gt;= 0).</exception>
    /// <exception cref="NotSupportedException">If this specification defines a <see cref="PostProcessingAction"/>.</exception>
    public virtual PagedResult<T> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter, PaginationSettings settings)
    {
        _ = entities ?? throw new ArgumentNullException(nameof(entities));
        return Evaluator.EvaluatePaged(entities, this, filter, settings);
    }

    /// <inheritdoc/>
    public virtual bool IsSatisfiedBy(T entity)
    {
        var validator = Validator;
        return validator.IsValid(entity, this);
    }

    /// <inheritdoc/>
    public Func<IEnumerable<T>, IEnumerable<T>>? PostProcessingAction { get; internal set; }

    private bool _hasTake;
    private bool _hasSkip;

    /// <inheritdoc/>
    public int Take { get; internal set; } = -1;

    /// <inheritdoc/>
    public int Skip { get; internal set; } = -1;

    internal bool HasTake => _hasTake;
    internal bool HasSkip => _hasSkip;

    internal virtual bool HasResultTake => false;
    internal virtual bool HasResultSkip => false;

    internal void SetTake(int take)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(take);
        if (_hasTake || HasResultTake) throw SpecificationErrors.DuplicateTake(this);
        _hasTake = true;
        Take = take;
    }

    internal void SetSkip(int skip)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        if (_hasSkip || HasResultSkip) throw SpecificationErrors.DuplicateSkip(this);
        _hasSkip = true;
        Skip = skip;
    }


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

    internal virtual bool IsExactBuiltInType => GetType() == typeof(Specification<T>);

    /// <summary>
    /// Returns a one-line summary of the clauses this specification defines, for logs, test failure messages and the
    /// debugger, such as <c>OrdersByCustomerSpec: Where(2), Search(1), Include(1), ThenInclude(1), OrderBy(2), Skip(10), Take(20), AsNoTracking, TagWith(1)</c>.
    /// <para>
    /// The summary starts with the specification's type name and a colon, then lists each clause that is set in a fixed
    /// pipeline order: <c>Where(n)</c>, <c>Search(n)</c>, <c>Include(n)</c>, <c>ThenInclude(n)</c>,
    /// <c>IncludeString(n)</c>, <c>OrderBy(n)</c>, then for entity specifications <c>Distinct</c>, <c>Skip(n)</c>,
    /// <c>Take(n)</c> (during evaluation, entity <c>Distinct</c> runs after <c>Search</c> and before <c>Include</c> and
    /// <c>OrderBy</c>), and for projection specifications entity <c>Skip(n)</c>, <c>Take(n)</c>, then <c>Select</c>,
    /// <c>SelectMany</c> or <c>GroupBy(Having(n), OrderBy(n), Select, Skip(n), Take(n))</c> (group <c>Skip</c> and
    /// <c>Take</c> are shown inside <c>GroupBy(...)</c> though evaluated after <c>Distinct</c> and
    /// <c>ResultOrderBy</c>), then <c>Distinct</c>, <c>ResultOrderBy(n)</c> (post-projection ordering),
    /// <c>ResultSkip(n)</c>, <c>ResultTake(n)</c> (post-projection paging), <c>PostProcessingAction(entity)</c>,
    /// <c>PostProcessingAction(result)</c>, <c>AsTracking</c>, <c>AsNoTracking</c>,
    /// <c>AsNoTrackingWithIdentityResolution</c>, <c>AsSplitQuery</c>, <c>IgnoreQueryFilters</c>,
    /// <c>IgnoreQueryFilters(n)</c> (named filters), <c>IgnoreAutoIncludes</c>, <c>TagWith(n)</c> and <c>Items(n)</c>.
    /// A specification with no clause reads <c>&lt;TypeName&gt;: (empty)</c>.
    /// </para>
    /// <para>
    /// The counts come from the specification's own state: it never compiles or evaluates an expression, never allocates
    /// <see cref="Items"/>, and never touches a database, and the same specification always gives the same summary.
    /// </para>
    /// </summary>
    /// <returns>The summary of the specification's clauses.</returns>
    public string Describe()
    {
        var builder = new StringBuilder(SpecificationErrors.TypeName(this)).Append(':');
        var description = new SpecificationDescription(builder);

        if (IsExactBuiltInType)
        {
            DescribeOwn(description);
        }
        else
        {
            DescribeViaInterface(description);
        }

        if (!description.HasClauses)
        {
            builder.Append(" (empty)");
        }

        return builder.ToString();
    }

    private void DescribeOwn(SpecificationDescription description)
    {
        description.Count("Where", _whereExpressions.Count);
        description.Count("Search", _searchExpressions.Count);
        var thenIncludes = CountThenIncludes(_includeExpressions);
        description.Count("Include", _includeExpressions.Count - thenIncludes);
        description.Count("ThenInclude", thenIncludes);
        description.Count("IncludeString", _includeStrings.Count);
        description.Count("OrderBy", _orderExpressions.Count);
        if (IsProjection)
        {
            description.Count("Skip", Skip, _hasSkip);
            description.Count("Take", Take, _hasTake);
            DescribeProjection(description);
            description.Flag("Distinct", IsDistinct);
            DescribeResultOrdering(description);
            DescribeResultPaging(description);
        }
        else
        {
            description.Flag("Distinct", IsDistinct);
            description.Count("Skip", Skip, _hasSkip);
            description.Count("Take", Take, _hasTake);
        }
        description.Flag("PostProcessingAction(entity)", PostProcessingAction is not null);
        DescribeResultPostProcessing(description);
        description.Flag("AsTracking", AsTracking);
        description.Flag("AsNoTracking", AsNoTracking);
        description.Flag("AsNoTrackingWithIdentityResolution", AsNoTrackingWithIdentityResolution);
        description.Flag("AsSplitQuery", AsSplitQuery);
        description.Flag("IgnoreQueryFilters", IgnoreQueryFilters);
        description.Count("IgnoreQueryFilters", _queryMetadata is QueryMetadata metadata ? metadata.IgnoredQueryFilters.Count : 0);
        description.Flag("IgnoreAutoIncludes", IgnoreAutoIncludes);
        description.Count("TagWith", OneOrManyQueryTags.Count);
        description.Count("Items", _items?.Count ?? 0);
    }

    private void DescribeViaInterface(SpecificationDescription description)
    {
        ISpecification<T> iface = this;

        description.Count("Where", TryGetOwnWhereExpressions(this, out var ownWhere, out var fallbackWhere) ? ownWhere.Count : CountSequence(fallbackWhere));
        description.Count("Search", TryGetOwnSearchExpressions(this, out var ownSearch, out var fallbackSearch) ? ownSearch.Count : CountSequence(fallbackSearch));

        if (TryGetOwnIncludeExpressions(this, out var ownIncludes, out var fallbackIncludes))
        {
            var thenIncludes = CountThenIncludes(ownIncludes);
            description.Count("Include", ownIncludes.Count - thenIncludes);
            description.Count("ThenInclude", thenIncludes);
        }
        else
        {
            DescribeIncludes(description, fallbackIncludes);
        }

        description.Count("IncludeString", TryGetOwnIncludeStrings(this, out var ownIncludeStrings, out var fallbackIncludeStrings) ? ownIncludeStrings.Count : CountSequence(fallbackIncludeStrings));
        description.Count("OrderBy", TryGetOwnOrderExpressions(this, out var ownOrders, out var fallbackOrders) ? ownOrders.Count : CountSequence(fallbackOrders));

        var skip = iface.Skip;
        var take = iface.Take;
        var isDistinct = iface.IsDistinct;

        if (IsProjection)
        {
            description.Count("Skip", skip, skip >= 0);
            description.Count("Take", take, take >= 0);
            DescribeProjection(description);
            description.Flag("Distinct", isDistinct);
            DescribeResultOrdering(description);
            DescribeResultPaging(description);
            description.Flag("PostProcessingAction(entity)", iface.PostProcessingAction is not null);
            DescribeResultPostProcessing(description);
        }
        else if (ProjectionTypeCache<T>.GetProjectionDescribeProperties(this) is { } hybridProjection)
        {
            DescribeCustomProjectionSection(description, this, hybridProjection, skip, take, isDistinct);
        }
        else
        {
            description.Flag("Distinct", isDistinct);
            description.Count("Skip", skip, skip >= 0);
            description.Count("Take", take, take >= 0);
            description.Flag("PostProcessingAction(entity)", iface.PostProcessingAction is not null);
        }

        description.Flag("AsTracking", iface.AsTracking);
        description.Flag("AsNoTracking", iface.AsNoTracking);
        description.Flag("AsNoTrackingWithIdentityResolution", iface.AsNoTrackingWithIdentityResolution);
        description.Flag("AsSplitQuery", iface.AsSplitQuery);
        description.Flag("IgnoreQueryFilters", iface.IgnoreQueryFilters);
        description.Count("IgnoreQueryFilters", TryGetOwnIgnoredQueryFilters(this, out var ownIgnoredFilters, out var fallbackIgnoredFilters) ? ownIgnoredFilters.Count : CountSequence(fallbackIgnoredFilters));
        description.Flag("IgnoreAutoIncludes", iface.IgnoreAutoIncludes);
        description.Count("TagWith", TryGetOwnQueryTags(this, out var ownTags, out var fallbackTags) ? ownTags.Count : CountSequence(fallbackTags));
        description.Count("Items", ReadItemsCountNonAllocating());
    }

    internal static string DescribeCustom(ISpecification<T> specification)
    {
        var builder = new StringBuilder(SpecificationErrors.TypeName(specification)).Append(':');
        var description = new SpecificationDescription(builder);

        description.Count("Where", CountSequence(specification.WhereExpressions));
        description.Count("Search", CountSequence(specification.SearchCriterias));
        DescribeIncludes(description, specification.IncludeExpressions);
        description.Count("IncludeString", CountSequence(specification.IncludeStrings));
        description.Count("OrderBy", CountSequence(specification.OrderExpressions));

        var skip = specification.Skip;
        var take = specification.Take;
        var isDistinct = specification.IsDistinct;

        if (ProjectionTypeCache<T>.GetProjectionDescribeProperties(specification.GetType()) is { } projection)
        {
            DescribeCustomProjectionSection(description, specification, projection, skip, take, isDistinct);
        }
        else
        {
            description.Flag("Distinct", isDistinct);
            description.Count("Skip", skip, skip >= 0);
            description.Count("Take", take, take >= 0);
            description.Flag("PostProcessingAction(entity)", specification.PostProcessingAction is not null);
        }

        description.Flag("AsTracking", specification.AsTracking);
        description.Flag("AsNoTracking", specification.AsNoTracking);
        description.Flag("AsNoTrackingWithIdentityResolution", specification.AsNoTrackingWithIdentityResolution);
        description.Flag("AsSplitQuery", specification.AsSplitQuery);
        description.Flag("IgnoreQueryFilters", specification.IgnoreQueryFilters);
        description.Count("IgnoreQueryFilters", CountSequence(specification.IgnoredQueryFilters));
        description.Flag("IgnoreAutoIncludes", specification.IgnoreAutoIncludes);
        description.Count("TagWith", CountSequence(specification.QueryTags));
        description.Count("Items", specification.Items?.Count ?? 0);

        if (!description.HasClauses)
        {
            builder.Append(" (empty)");
        }

        return builder.ToString();
    }

    private static void DescribeCustomProjectionSection(
        SpecificationDescription description,
        ISpecification<T> specification,
        ProjectionDescribeProperties projection,
        int skip,
        int take,
        bool isDistinct)
    {
        description.Count("Skip", skip, skip >= 0);
        description.Count("Take", take, take >= 0);
        description.Flag("GroupBy", projection.IsGrouped.GetValue(specification) is true);
        description.Flag("Select", projection.Selector.GetValue(specification) is not null);
        description.Flag("SelectMany", projection.SelectorMany.GetValue(specification) is not null);
        description.Flag("Distinct", isDistinct);
        description.Count("ResultOrderBy", CountUntypedSequence(projection.ResultOrderExpressions.GetValue(specification)));

        var resultSkip = projection.ResultSkip.GetValue(specification) is int rs ? rs : -1;
        var resultTake = projection.ResultTake.GetValue(specification) is int rt ? rt : -1;
        description.Count("ResultSkip", resultSkip, resultSkip >= 0);
        description.Count("ResultTake", resultTake, resultTake >= 0);

        description.Flag("PostProcessingAction(entity)", specification.PostProcessingAction is not null);
        description.Flag("PostProcessingAction(result)", projection.PostProcessingAction.GetValue(specification) is not null);
    }

    private static void DescribeIncludes(SpecificationDescription description, IEnumerable<IncludeExpressionInfo<T>>? includeExpressions)
    {
        if (includeExpressions is null || (includeExpressions.TryGetNonEnumeratedCount(out var knownCount) && knownCount == 0))
        {
            return;
        }

        var totalIncludes = 0;
        var thenIncludes = 0;
        foreach (var include in includeExpressions)
        {
            totalIncludes++;
            if (include.Type == IncludeTypeEnum.ThenInclude) thenIncludes++;
        }

        description.Count("Include", totalIncludes - thenIncludes);
        description.Count("ThenInclude", thenIncludes);
    }

    private static int CountUntypedSequence(object? sequence)
        => sequence switch
        {
            null => 0,
            IReadOnlyCollection<IOrderExpressionInfo> readOnlyCollection => readOnlyCollection.Count,
            IEnumerable<IOrderExpressionInfo> enumerable => enumerable.Count(),
            ICollection nonGenericCollection => nonGenericCollection.Count,
            IEnumerable enumerable => enumerable.Cast<object?>().Count(),
            _ => 0,
        };

    private int ReadItemsCountNonAllocating()
        => ReadItemsNonAllocating()?.Count ?? 0;

    private Dictionary<string, object>? ReadItemsNonAllocating()
    {
        var flags = SpecificationMemberCache.GetOrAdd(GetType());
        var state = SpecificationMemberCache.ReadState(flags, SpecificationMemberCache.ShiftItems);
        if (state == SpecificationMemberCache.StateOwn)
        {
            return _items;
        }

        if (state == SpecificationMemberCache.StateReimplemented)
        {
            return ((ISpecification<T>)this).Items;
        }

        var previousTarget = SpecificationProbeState.Target;
        var previousProperty = SpecificationProbeState.Property;
        SpecificationProbeState.Target = this;
        SpecificationProbeState.Property = SpecificationMemberCache.PropItems;
        Dictionary<string, object>? probed;
        try
        {
            probed = ((ISpecification<T>)this).Items;
        }
        finally
        {
            SpecificationProbeState.Target = previousTarget;
            SpecificationProbeState.Property = previousProperty;
        }

        if (ReferenceEquals(probed, SpecificationMemberCache.ItemsProbeSentinel))
        {
            SpecificationMemberCache.SetState(flags, SpecificationMemberCache.ShiftItems, SpecificationMemberCache.StateOwn);
            return _items;
        }

        SpecificationMemberCache.SetState(flags, SpecificationMemberCache.ShiftItems, SpecificationMemberCache.StateReimplemented);
        return probed;
    }

    private static int CountThenIncludes(OneOrMany<IncludeExpressionInfo<T>> includeExpressions)
    {
        if (includeExpressions.IsEmpty)
        {
            return 0;
        }

        if (includeExpressions.HasSingleItem)
        {
            return includeExpressions.Single.Type == IncludeTypeEnum.ThenInclude ? 1 : 0;
        }

        var count = 0;
        foreach (var include in includeExpressions.List)
        {
            if (include.Type == IncludeTypeEnum.ThenInclude) count++;
        }

        return count;
    }

    private protected static int CountSequence<TItem>(IEnumerable<TItem>? sequence)
        => sequence is null ? 0 : sequence.TryGetNonEnumeratedCount(out var count) ? count : sequence.Count();

    internal virtual void DescribeProjection(SpecificationDescription description)
    {
    }

    internal virtual void DescribeResultOrdering(SpecificationDescription description)
    {
    }

    internal virtual void DescribeResultPaging(SpecificationDescription description)
    {
    }

    internal virtual void DescribeResultPostProcessing(SpecificationDescription description)
    {
    }

    internal virtual bool HasPostProcessingAction => PostProcessingAction is not null;

    /// <inheritdoc/>
    public Dictionary<string, object> Items => _items ??= [];

    Dictionary<string, object> ISpecification<T>.Items
        => SpecificationProbeState.IsProbing(this, SpecificationMemberCache.PropItems)
            ? SpecificationMemberCache.ItemsProbeSentinel
            : Items;

    /// <summary>
    /// Gets a value indicating whether <see cref="Items"/> contains any entries, without allocating or mutating the backing dictionary.
    /// </summary>
    public bool HasItems => _items is { Count: > 0 };

    /// <summary>
    /// Gets the value associated with <paramref name="key"/> from <see cref="Items"/> without allocating or mutating
    /// the backing dictionary when <see cref="Items"/> has not been initialized.
    /// </summary>
    /// <param name="key">The key of the item to look up.</param>
    /// <param name="value">When this method returns <see langword="true"/>, the value associated with <paramref name="key"/>; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if <see cref="Items"/> contains a non-null entry with the specified key; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="key"/> is <see langword="null"/>.</exception>
    public bool TryGetItem(string key, [NotNullWhen(true)] out object? value)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (_items is { } items && items.TryGetValue(key, out var found) && found is not null)
        {
            value = found;
            return true;
        }

        value = null;
        return false;
    }

    /// <inheritdoc/>
    public IEnumerable<WhereExpressionInfo<T>> WhereExpressions => _whereExpressions.Values;

    IEnumerable<WhereExpressionInfo<T>> ISpecification<T>.WhereExpressions
        => SpecificationProbeState.IsProbing(this, SpecificationMemberCache.PropWhereExpressions)
            ? ProbeSentinel<WhereExpressionInfo<T>>.Instance
            : WhereExpressions;

    /// <inheritdoc/>
    public IEnumerable<SearchExpressionInfo<T>> SearchCriterias => _searchExpressions.Values;

    IEnumerable<SearchExpressionInfo<T>> ISpecification<T>.SearchCriterias
        => SpecificationProbeState.IsProbing(this, SpecificationMemberCache.PropSearchCriterias)
            ? ProbeSentinel<SearchExpressionInfo<T>>.Instance
            : SearchCriterias;

    /// <inheritdoc/>
    public IEnumerable<OrderExpressionInfo<T>> OrderExpressions => _orderExpressions.Values;

    IEnumerable<OrderExpressionInfo<T>> ISpecification<T>.OrderExpressions
        => SpecificationProbeState.IsProbing(this, SpecificationMemberCache.PropOrderExpressions)
            ? ProbeSentinel<OrderExpressionInfo<T>>.Instance
            : OrderExpressions;

    /// <inheritdoc/>
    public IEnumerable<IncludeExpressionInfo<T>> IncludeExpressions => _includeExpressions.Values;

    IEnumerable<IncludeExpressionInfo<T>> ISpecification<T>.IncludeExpressions
        => SpecificationProbeState.IsProbing(this, SpecificationMemberCache.PropIncludeExpressions)
            ? ProbeSentinel<IncludeExpressionInfo<T>>.Instance
            : IncludeExpressions;

    /// <inheritdoc/>
    public IEnumerable<string> IncludeStrings => _includeStrings.Values;

    IEnumerable<string> ISpecification<T>.IncludeStrings
        => SpecificationProbeState.IsProbing(this, SpecificationMemberCache.PropIncludeStrings)
            ? ProbeSentinel<string>.Instance
            : IncludeStrings;

    /// <inheritdoc/>
    public IEnumerable<string> QueryTags
        => _queryMetadata is QueryMetadata metadata
            ? metadata.QueryTags.Values
            : OneOrMany<string>.GetValues(ref _queryMetadata);

    IEnumerable<string> ISpecification<T>.QueryTags
        => SpecificationProbeState.IsProbing(this, SpecificationMemberCache.PropQueryTags)
            ? ProbeSentinel<string>.Instance
            : QueryTags;

    /// <inheritdoc/>
    public IEnumerable<string> IgnoredQueryFilters
        => _queryMetadata is QueryMetadata metadata
            ? metadata.IgnoredQueryFilters.Values
            : Enumerable.Empty<string>();

    IEnumerable<string> ISpecification<T>.IgnoredQueryFilters
        => SpecificationProbeState.IsProbing(this, SpecificationMemberCache.PropIgnoredQueryFilters)
            ? ProbeSentinel<string>.Instance
            : IgnoredQueryFilters;

    internal OneOrMany<WhereExpressionInfo<T>> OneOrManyWhereExpressions => _whereExpressions;
    internal OneOrMany<SearchExpressionInfo<T>> OneOrManySearchExpressions => _searchExpressions;
    internal OneOrMany<OrderExpressionInfo<T>> OneOrManyOrderExpressions => _orderExpressions;
    internal OneOrMany<IncludeExpressionInfo<T>> OneOrManyIncludeExpressions => _includeExpressions;
    internal OneOrMany<string> OneOrManyIncludeStrings => _includeStrings;
    internal OneOrMany<string> OneOrManyQueryTags
        => _queryMetadata is QueryMetadata metadata
            ? metadata.QueryTags
            : OneOrMany<string>.FromRaw(_queryMetadata);

    internal OneOrMany<string> OneOrManyIgnoredQueryFilters
        => _queryMetadata is QueryMetadata metadata
            ? metadata.IgnoredQueryFilters
            : default;

    internal bool UsesOwnOrderExpressions()
        => IsExactBuiltInType
            || SpecificationMemberCache.TryResolveOwnCollection<ISpecification<T>, OrderExpressionInfo<T>>(
                this,
                this,
                SpecificationMemberCache.PropOrderExpressions,
                SpecificationMemberCache.ShiftOrderExpressions,
                static s => s.OrderExpressions,
                out _);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryGetOwnWhereExpressions(
        ISpecification<T> specification,
        out OneOrMany<WhereExpressionInfo<T>> own,
        out IEnumerable<WhereExpressionInfo<T>>? fallback)
    {
        if (specification.GetType() == typeof(Specification<T>))
        {
            own = ((Specification<T>)specification)._whereExpressions;
            fallback = null;
            return true;
        }

        return TryGetOwnWhereExpressionsSlow(specification, out own, out fallback);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryGetOwnWhereExpressionsSlow(
        ISpecification<T> specification,
        out OneOrMany<WhereExpressionInfo<T>> own,
        out IEnumerable<WhereExpressionInfo<T>>? fallback)
    {
        if (specification is Specification<T> spec)
        {
            if (SpecificationMemberCache.IsOwnFast(spec.GetType(), SpecificationMemberCache.ShiftWhereExpressions)
                || spec.IsExactBuiltInType
                || SpecificationMemberCache.TryResolveOwnCollection<ISpecification<T>, WhereExpressionInfo<T>>(
                    specification,
                    spec,
                    SpecificationMemberCache.PropWhereExpressions,
                    SpecificationMemberCache.ShiftWhereExpressions,
                    static s => s.WhereExpressions,
                    out fallback))
            {
                own = spec._whereExpressions;
                fallback = null;
                return true;
            }

            own = default;
            return false;
        }

        own = default;
        fallback = specification.WhereExpressions;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryGetOwnSearchExpressions(
        ISpecification<T> specification,
        out OneOrMany<SearchExpressionInfo<T>> own,
        out IEnumerable<SearchExpressionInfo<T>>? fallback)
    {
        if (specification.GetType() == typeof(Specification<T>))
        {
            own = ((Specification<T>)specification)._searchExpressions;
            fallback = null;
            return true;
        }

        return TryGetOwnSearchExpressionsSlow(specification, out own, out fallback);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryGetOwnSearchExpressionsSlow(
        ISpecification<T> specification,
        out OneOrMany<SearchExpressionInfo<T>> own,
        out IEnumerable<SearchExpressionInfo<T>>? fallback)
    {
        if (specification is Specification<T> spec)
        {
            if (SpecificationMemberCache.IsOwnFast(spec.GetType(), SpecificationMemberCache.ShiftSearchCriterias)
                || spec.IsExactBuiltInType
                || SpecificationMemberCache.TryResolveOwnCollection<ISpecification<T>, SearchExpressionInfo<T>>(
                    specification,
                    spec,
                    SpecificationMemberCache.PropSearchCriterias,
                    SpecificationMemberCache.ShiftSearchCriterias,
                    static s => s.SearchCriterias,
                    out fallback))
            {
                own = spec._searchExpressions;
                fallback = null;
                return true;
            }

            own = default;
            return false;
        }

        own = default;
        fallback = specification.SearchCriterias;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryGetOwnOrderExpressions(
        ISpecification<T> specification,
        out OneOrMany<OrderExpressionInfo<T>> own,
        out IEnumerable<OrderExpressionInfo<T>>? fallback)
    {
        if (specification.GetType() == typeof(Specification<T>))
        {
            own = ((Specification<T>)specification)._orderExpressions;
            fallback = null;
            return true;
        }

        return TryGetOwnOrderExpressionsSlow(specification, out own, out fallback);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryGetOwnOrderExpressionsSlow(
        ISpecification<T> specification,
        out OneOrMany<OrderExpressionInfo<T>> own,
        out IEnumerable<OrderExpressionInfo<T>>? fallback)
    {
        if (specification is Specification<T> spec)
        {
            if (SpecificationMemberCache.IsOwnFast(spec.GetType(), SpecificationMemberCache.ShiftOrderExpressions)
                || spec.IsExactBuiltInType
                || SpecificationMemberCache.TryResolveOwnCollection<ISpecification<T>, OrderExpressionInfo<T>>(
                    specification,
                    spec,
                    SpecificationMemberCache.PropOrderExpressions,
                    SpecificationMemberCache.ShiftOrderExpressions,
                    static s => s.OrderExpressions,
                    out fallback))
            {
                own = spec._orderExpressions;
                fallback = null;
                return true;
            }

            own = default;
            return false;
        }

        own = default;
        fallback = specification.OrderExpressions;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryGetOwnIncludeExpressions(
        ISpecification<T> specification,
        out OneOrMany<IncludeExpressionInfo<T>> own,
        out IEnumerable<IncludeExpressionInfo<T>>? fallback)
    {
        if (specification.GetType() == typeof(Specification<T>))
        {
            own = ((Specification<T>)specification)._includeExpressions;
            fallback = null;
            return true;
        }

        return TryGetOwnIncludeExpressionsSlow(specification, out own, out fallback);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryGetOwnIncludeExpressionsSlow(
        ISpecification<T> specification,
        out OneOrMany<IncludeExpressionInfo<T>> own,
        out IEnumerable<IncludeExpressionInfo<T>>? fallback)
    {
        if (specification is Specification<T> spec)
        {
            if (SpecificationMemberCache.IsOwnFast(spec.GetType(), SpecificationMemberCache.ShiftIncludeExpressions)
                || spec.IsExactBuiltInType
                || SpecificationMemberCache.TryResolveOwnCollection<ISpecification<T>, IncludeExpressionInfo<T>>(
                    specification,
                    spec,
                    SpecificationMemberCache.PropIncludeExpressions,
                    SpecificationMemberCache.ShiftIncludeExpressions,
                    static s => s.IncludeExpressions,
                    out fallback))
            {
                own = spec._includeExpressions;
                fallback = null;
                return true;
            }

            own = default;
            return false;
        }

        own = default;
        fallback = specification.IncludeExpressions;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryGetOwnIncludeStrings(
        ISpecification<T> specification,
        out OneOrMany<string> own,
        out IEnumerable<string>? fallback)
    {
        if (specification.GetType() == typeof(Specification<T>))
        {
            own = ((Specification<T>)specification)._includeStrings;
            fallback = null;
            return true;
        }

        return TryGetOwnIncludeStringsSlow(specification, out own, out fallback);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryGetOwnIncludeStringsSlow(
        ISpecification<T> specification,
        out OneOrMany<string> own,
        out IEnumerable<string>? fallback)
    {
        if (specification is Specification<T> spec)
        {
            if (SpecificationMemberCache.IsOwnFast(spec.GetType(), SpecificationMemberCache.ShiftIncludeStrings)
                || spec.IsExactBuiltInType
                || SpecificationMemberCache.TryResolveOwnCollection<ISpecification<T>, string>(
                    specification,
                    spec,
                    SpecificationMemberCache.PropIncludeStrings,
                    SpecificationMemberCache.ShiftIncludeStrings,
                    static s => s.IncludeStrings,
                    out fallback))
            {
                own = spec._includeStrings;
                fallback = null;
                return true;
            }

            own = default;
            return false;
        }

        own = default;
        fallback = specification.IncludeStrings;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryGetOwnQueryTags(
        ISpecification<T> specification,
        out OneOrMany<string> own,
        out IEnumerable<string>? fallback)
    {
        if (specification.GetType() == typeof(Specification<T>))
        {
            own = ((Specification<T>)specification).OneOrManyQueryTags;
            fallback = null;
            return true;
        }

        return TryGetOwnQueryTagsSlow(specification, out own, out fallback);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryGetOwnQueryTagsSlow(
        ISpecification<T> specification,
        out OneOrMany<string> own,
        out IEnumerable<string>? fallback)
    {
        if (specification is Specification<T> spec)
        {
            if (SpecificationMemberCache.IsOwnFast(spec.GetType(), SpecificationMemberCache.ShiftQueryTags)
                || spec.IsExactBuiltInType
                || SpecificationMemberCache.TryResolveOwnCollection<ISpecification<T>, string>(
                    specification,
                    spec,
                    SpecificationMemberCache.PropQueryTags,
                    SpecificationMemberCache.ShiftQueryTags,
                    static s => s.QueryTags,
                    out fallback))
            {
                own = spec.OneOrManyQueryTags;
                fallback = null;
                return true;
            }

            own = default;
            return false;
        }

        own = default;
        fallback = specification.QueryTags;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryGetOwnIgnoredQueryFilters(
        ISpecification<T> specification,
        out OneOrMany<string> own,
        out IEnumerable<string>? fallback)
    {
        if (specification.GetType() == typeof(Specification<T>))
        {
            own = ((Specification<T>)specification).OneOrManyIgnoredQueryFilters;
            fallback = null;
            return true;
        }

        return TryGetOwnIgnoredQueryFiltersSlow(specification, out own, out fallback);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryGetOwnIgnoredQueryFiltersSlow(
        ISpecification<T> specification,
        out OneOrMany<string> own,
        out IEnumerable<string>? fallback)
    {
        if (specification is Specification<T> spec)
        {
            if (SpecificationMemberCache.IsOwnFast(spec.GetType(), SpecificationMemberCache.ShiftIgnoredQueryFilters)
                || spec.IsExactBuiltInType
                || SpecificationMemberCache.TryResolveOwnCollection<ISpecification<T>, string>(
                    specification,
                    spec,
                    SpecificationMemberCache.PropIgnoredQueryFilters,
                    SpecificationMemberCache.ShiftIgnoredQueryFilters,
                    static s => s.IgnoredQueryFilters,
                    out fallback))
            {
                own = spec.OneOrManyIgnoredQueryFilters;
                fallback = null;
                return true;
            }

            own = default;
            return false;
        }

        own = default;
        fallback = specification.IgnoredQueryFilters;
        return false;
    }

    internal void Add(WhereExpressionInfo<T> whereExpression) => _whereExpressions.Add(whereExpression);
    internal void Add(SearchExpressionInfo<T> searchExpression) => _searchExpressions.AddSorted(searchExpression, SearchExpressionComparer<T>.Default);
    internal void Add(OrderExpressionInfo<T> orderExpression) => _orderExpressions.Add(orderExpression);
    internal void Add(IncludeExpressionInfo<T> includeExpression) => _includeExpressions.Add(includeExpression);
    internal void Add(string includeString) => _includeStrings.Add(includeString);
    internal void AddQueryTag(string queryTag)
    {
        if (_queryMetadata is QueryMetadata metadata)
        {
            metadata.QueryTags.Add(queryTag);
            return;
        }

        var tags = OneOrMany<string>.FromRaw(_queryMetadata);
        tags.Add(queryTag);
        _queryMetadata = tags.RawValue;
    }

    internal void AddIgnoredQueryFilter(string filterKey)
    {
        if (_queryMetadata is not QueryMetadata metadata)
        {
            metadata = new QueryMetadata
            {
                QueryTags = OneOrMany<string>.FromRaw(_queryMetadata),
            };
            _queryMetadata = metadata;
        }

        if (metadata.IgnoredQueryFilters.IsEmpty)
        {
            metadata.IgnoredQueryFilters.Add(filterKey);
            return;
        }

        if (metadata.IgnoredQueryFilters.HasSingleItem)
        {
            if (string.Equals(metadata.IgnoredQueryFilters.Single, filterKey, StringComparison.Ordinal))
            {
                return;
            }

            metadata.IgnoredQueryFilters.Add(filterKey);
            return;
        }

        var list = metadata.IgnoredQueryFilters.List;
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], filterKey, StringComparison.Ordinal))
            {
                return;
            }
        }

        list.Add(filterKey);
    }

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
        if (source.IsExactBuiltInType)
        {
            target.PostProcessingAction = source.PostProcessingAction;
            target._hasTake = source._hasTake;
            target._hasSkip = source._hasSkip;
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
            target._queryMetadata = CloneQueryMetadata(source._queryMetadata);
            if (source._items is not null)
            {
                target._items = new Dictionary<string, object>(source._items, source._items.Comparer);
            }
            return;
        }

        ISpecification<T> sourceInterface = source;
        target.PostProcessingAction = sourceInterface.PostProcessingAction;
        var take = sourceInterface.Take;
        var skip = sourceInterface.Skip;
        target._hasTake = take >= 0;
        target._hasSkip = skip >= 0;
        target.Take = take;
        target.Skip = skip;
        target.IgnoreAutoIncludes = sourceInterface.IgnoreAutoIncludes;
        target.IgnoreQueryFilters = sourceInterface.IgnoreQueryFilters;
        target.AsSplitQuery = sourceInterface.AsSplitQuery;
        target.AsNoTracking = sourceInterface.AsNoTracking;
        target.AsTracking = sourceInterface.AsTracking;
        target.AsNoTrackingWithIdentityResolution = sourceInterface.AsNoTrackingWithIdentityResolution;
        target.IsDistinct = sourceInterface.IsDistinct;

        if (TryGetOwnWhereExpressions(source, out var ownWhere, out var fallbackWhere))
        {
            target._whereExpressions = ownWhere.Clone();
        }
        else if (fallbackWhere is not null)
        {
            foreach (var item in fallbackWhere)
            {
                target._whereExpressions.Add(item);
            }
        }

        if (TryGetOwnSearchExpressions(source, out var ownSearch, out var fallbackSearch))
        {
            target._searchExpressions = ownSearch.Clone();
        }
        else if (fallbackSearch is not null)
        {
            foreach (var item in fallbackSearch)
            {
                target.Add(item);
            }
        }

        if (TryGetOwnOrderExpressions(source, out var ownOrders, out var fallbackOrders))
        {
            target._orderExpressions = ownOrders.Clone();
        }
        else if (fallbackOrders is not null)
        {
            foreach (var item in fallbackOrders)
            {
                target._orderExpressions.Add(item);
            }
        }

        if (TryGetOwnIncludeExpressions(source, out var ownIncludes, out var fallbackIncludes))
        {
            target._includeExpressions = ownIncludes.Clone();
        }
        else if (fallbackIncludes is not null)
        {
            foreach (var item in fallbackIncludes)
            {
                target._includeExpressions.Add(item);
            }
        }

        if (TryGetOwnIncludeStrings(source, out var ownIncludeStrings, out var fallbackIncludeStrings))
        {
            target._includeStrings = ownIncludeStrings.Clone();
        }
        else if (fallbackIncludeStrings is not null)
        {
            foreach (var item in fallbackIncludeStrings)
            {
                target._includeStrings.Add(item);
            }
        }

        var ownTagsOk = TryGetOwnQueryTags(source, out var ownTags, out var fallbackTags);
        var ownIgnoredOk = TryGetOwnIgnoredQueryFilters(source, out var ownIgnored, out var fallbackIgnored);
        if (ownTagsOk && ownIgnoredOk)
        {
            target._queryMetadata = CloneQueryMetadata(source._queryMetadata);
        }
        else
        {
            if (ownTagsOk)
            {
                if (!ownTags.IsEmpty)
                {
                    target._queryMetadata = ownTags.Clone().RawValue;
                }
            }
            else if (fallbackTags is not null)
            {
                foreach (var tag in fallbackTags)
                {
                    target.AddQueryTag(tag);
                }
            }

            if (ownIgnoredOk)
            {
                if (!ownIgnored.IsEmpty)
                {
                    if (ownIgnored.HasSingleItem)
                    {
                        target.AddIgnoredQueryFilter(ownIgnored.Single);
                    }
                    else
                    {
                        foreach (var filter in ownIgnored.List)
                        {
                            target.AddIgnoredQueryFilter(filter);
                        }
                    }
                }
            }
            else if (fallbackIgnored is not null)
            {
                foreach (var filter in fallbackIgnored)
                {
                    target.AddIgnoredQueryFilter(filter);
                }
            }
        }

        var sourceItems = source.ReadItemsNonAllocating();
        if (sourceItems is not null)
        {
            target._items = new Dictionary<string, object>(sourceItems, sourceItems.Comparer);
        }
    }

    private static object? CloneQueryMetadata(object? queryMetadata)
        => queryMetadata switch
        {
            null => null,
            QueryMetadata metadata => new QueryMetadata
            {
                QueryTags = metadata.QueryTags.Clone(),
                IgnoredQueryFilters = metadata.IgnoredQueryFilters.Clone(),
            },
            var raw => OneOrMany<string>.FromRaw(raw).Clone().RawValue,
        };

    private sealed class QueryMetadata
    {
        public OneOrMany<string> QueryTags;
        public OneOrMany<string> IgnoredQueryFilters;
    }
}

internal static class SpecificationProbeState
{
    [ThreadStatic]
    internal static object? Target;

    [ThreadStatic]
    internal static byte Property;

    internal static bool IsProbing(object target, byte property)
        => Property == property && ReferenceEquals(Target, target);
}

internal sealed class ProbeSentinel<TElement> : IEnumerable<TElement>
{
    internal static readonly ProbeSentinel<TElement> Instance = new();

    private ProbeSentinel() { }

    public IEnumerator<TElement> GetEnumerator() => throw new UnreachableException();

    IEnumerator IEnumerable.GetEnumerator() => throw new UnreachableException();
}

// Per-derived-Type lazy tri-state bitmask cache for Specification<T> / Specification<T, TResult> collection
// properties and Items. Each 2-bit slot transitions monotonically from Unknown (0) to Own (1) or Reimplemented (2)
// via Interlocked.Or, probed lazily on first access through explicit interface getters without reflection.
internal static class SpecificationMemberCache
{
    internal const byte PropWhereExpressions = 1;
    internal const byte PropSearchCriterias = 2;
    internal const byte PropOrderExpressions = 3;
    internal const byte PropIncludeExpressions = 4;
    internal const byte PropIncludeStrings = 5;
    internal const byte PropQueryTags = 6;
    internal const byte PropIgnoredQueryFilters = 7;
    internal const byte PropResultOrderExpressions = 8;
    internal const byte PropItems = 9;

    internal const int ShiftWhereExpressions = 0;
    internal const int ShiftSearchCriterias = 2;
    internal const int ShiftOrderExpressions = 4;
    internal const int ShiftIncludeExpressions = 6;
    internal const int ShiftIncludeStrings = 8;
    internal const int ShiftQueryTags = 10;
    internal const int ShiftIgnoredQueryFilters = 12;
    internal const int ShiftResultOrderExpressions = 14;
    internal const int ShiftItems = 16;

    internal const int StateUnknown = 0;
    internal const int StateOwn = 1;
    internal const int StateReimplemented = 2;
    private const int StateMask = 0b11;

    internal static readonly Dictionary<string, object> ItemsProbeSentinel = new();

    internal sealed class TypeFlags(Type type)
    {
        internal readonly Type Type = type;
        internal int MemberMask;
        // Lazily populated with ProjectionTypeCache<T>.Entry for this Specification<T> subclass's unique base T.
        internal object? ProjectionEntry;
    }

    private static readonly ConcurrentDictionary<Type, TypeFlags> Cache = new();

    [ThreadStatic]
    private static TypeFlags? _lastTypeFlags;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsOwnFast(Type specType, int shift)
    {
        var last = _lastTypeFlags;
        return last is not null
            && ReferenceEquals(last.Type, specType)
            && ((Volatile.Read(ref last.MemberMask) >> shift) & StateMask) == StateOwn;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static TypeFlags GetOrAdd(Type specType)
    {
        var last = _lastTypeFlags;
        if (last is not null && ReferenceEquals(last.Type, specType))
        {
            return last;
        }

        return GetOrAddSlow(specType);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static TypeFlags GetOrAddSlow(Type specType)
    {
        var entry = Cache.TryGetValue(specType, out var existing)
            ? existing
            : Cache.GetOrAdd(specType, static type => new TypeFlags(type));
        _lastTypeFlags = entry;
        return entry;
    }

    internal static int ReadState(TypeFlags flags, int shift)
        => (Volatile.Read(ref flags.MemberMask) >> shift) & StateMask;

    internal static void SetState(TypeFlags flags, int shift, int state)
        => Interlocked.Or(ref flags.MemberMask, state << shift);

    internal static bool TryResolveOwnCollection<TSpec, TItem>(
        TSpec specification,
        object concrete,
        byte propertyId,
        int shift,
        Func<TSpec, IEnumerable<TItem>> interfaceGetter,
        out IEnumerable<TItem>? fallback)
    {
        var flags = GetOrAdd(concrete.GetType());
        var state = ReadState(flags, shift);
        if (state == StateOwn)
        {
            fallback = null;
            return true;
        }

        if (state == StateReimplemented)
        {
            fallback = interfaceGetter(specification);
            return false;
        }

        var previousTarget = SpecificationProbeState.Target;
        var previousProperty = SpecificationProbeState.Property;
        SpecificationProbeState.Target = concrete;
        SpecificationProbeState.Property = propertyId;
        IEnumerable<TItem> probed;
        try
        {
            probed = interfaceGetter(specification);
        }
        finally
        {
            SpecificationProbeState.Target = previousTarget;
            SpecificationProbeState.Property = previousProperty;
        }

        if (ReferenceEquals(probed, ProbeSentinel<TItem>.Instance))
        {
            SetState(flags, shift, StateOwn);
            fallback = null;
            return true;
        }

        SetState(flags, shift, StateReimplemented);
        fallback = probed;
        return false;
    }
}
