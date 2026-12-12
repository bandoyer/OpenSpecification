using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;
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

    private bool _hasResultSkip;
    private bool _hasResultTake;

    /// <inheritdoc/>
    public int ResultSkip { get; internal set; } = -1;

    /// <inheritdoc/>
    public int ResultTake { get; internal set; } = -1;

    internal override bool HasResultSkip => _hasResultSkip;

    internal override bool HasResultTake => _hasResultTake;

    internal override bool IsExactBuiltInType => GetType() == typeof(Specification<T, TResult>);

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

    internal void CopyProjectionFrom(Specification<T, TResult> source)
    {
        Selector = source.Selector;
        SelectorMany = source.SelectorMany;
        PostProcessingAction = source.PostProcessingAction;
        IsDistinct = source.IsDistinct;
        GroupByPlan = source.GroupByPlan?.Clone();
        _resultOrderSteps = source._resultOrderSteps.Clone();
        _hasResultSkip = source._hasResultSkip;
        _hasResultTake = source._hasResultTake;
        ResultSkip = source.ResultSkip;
        ResultTake = source.ResultTake;
    }

    /// <inheritdoc/>
    public bool IsGrouped => GroupByPlan is not null;

    internal IGroupByPlan<T, TResult>? GroupByPlan { get; set; }

    internal OneOrMany<OrderExpressionInfo<TResult>> OneOrManyResultOrderSteps => _resultOrderSteps;

    internal void AddResultOrderStep<TOrderKey>(Expression<Func<TResult, TOrderKey>> keySelector, OrderTypeEnum orderType)
    {
        _resultOrderSteps.Add(OrderExpressionInfo<TResult>.Create(keySelector, orderType));
    }

    internal Func<T, TResult> CompileSelector() => Compile(Selector!, ref _compiledSelector);

    internal Func<T, IEnumerable<TResult>> CompileSelectorMany() => Compile(SelectorMany!, ref _compiledSelectorMany);

    private static TDelegate Compile<TDelegate>(Expression<TDelegate> selector, ref Tuple<Expression<TDelegate>, TDelegate>? cache)
        where TDelegate : Delegate
    {
        var cached = cache;
        if (cached is not null && ReferenceEquals(cached.Item1, selector))
        {
            return cached.Item2;
        }

        var compiled = selector.Compile();
        cache = Tuple.Create(selector, compiled);
        return compiled;
    }

    internal override void DescribeQuery(SpecificationDescription description)
    {
        description.Count("Skip", Skip, HasSkip);
        description.Count("Take", Take, HasTake);
        GroupByPlan?.Describe(description);
        description.Flag("Select", Selector is not null);
        description.Flag("SelectMany", SelectorMany is not null);
        description.Flag("Distinct", IsDistinct);
        description.Count("ResultOrderBy", _resultOrderSteps.Count);
        description.Count("ResultSkip", ResultSkip, _hasResultSkip);
        description.Count("ResultTake", ResultTake, _hasResultTake);
        description.Flag("PostProcessingAction(entity)", base.PostProcessingAction is not null);
        description.Flag("PostProcessingAction(result)", PostProcessingAction is not null);
    }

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

        description.Count("Where", _whereExpressions.Count);
        description.Count("Search", _searchExpressions.Count);
        var thenIncludes = CountThenIncludes(_includeExpressions);
        description.Count("Include", _includeExpressions.Count - thenIncludes);
        description.Count("ThenInclude", thenIncludes);
        description.Count("IncludeString", _includeStrings.Count);
        description.Count("OrderBy", _orderExpressions.Count);

        DescribeQuery(description);
        description.Flag("AsTracking", AsTracking);
        description.Flag("AsNoTracking", AsNoTracking);
        description.Flag("AsNoTrackingWithIdentityResolution", AsNoTrackingWithIdentityResolution);
        description.Flag("AsSplitQuery", AsSplitQuery);
        description.Flag("IgnoreQueryFilters", IgnoreQueryFilters);
        description.Count("IgnoreQueryFilters", OneOrManyIgnoredQueryFilters.Count);
        description.Flag("IgnoreAutoIncludes", IgnoreAutoIncludes);
        description.Count("TagWith", OneOrManyQueryTags.Count);
        description.Count("Items", _items?.Count ?? 0);

        if (!description.HasClauses)
        {
            builder.Append(" (empty)");
        }

        return builder.ToString();
    }

    internal virtual void DescribeQuery(SpecificationDescription description)
    {
        description.Flag("Distinct", IsDistinct);
        description.Count("Skip", Skip, _hasSkip);
        description.Count("Take", Take, _hasTake);
        description.Flag("PostProcessingAction(entity)", PostProcessingAction is not null);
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

        specification.DescribeCustomQuery(description);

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

    private static int CountSequence<TItem>(IEnumerable<TItem>? sequence)
        => sequence is null ? 0 : sequence.TryGetNonEnumeratedCount(out var count) ? count : sequence.Count();

    /// <inheritdoc/>
    public Dictionary<string, object> Items => _items ??= [];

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

    /// <inheritdoc/>
    public IEnumerable<SearchExpressionInfo<T>> SearchCriterias => _searchExpressions.Values;

    /// <inheritdoc/>
    public IEnumerable<OrderExpressionInfo<T>> OrderExpressions => _orderExpressions.Values;

    /// <inheritdoc/>
    public IEnumerable<IncludeExpressionInfo<T>> IncludeExpressions => _includeExpressions.Values;

    /// <inheritdoc/>
    public IEnumerable<string> IncludeStrings => _includeStrings.Values;

    /// <inheritdoc/>
    public IEnumerable<string> QueryTags
        => _queryMetadata is QueryMetadata metadata
            ? metadata.QueryTags.Values
            : OneOrMany<string>.GetValues(ref _queryMetadata);

    /// <inheritdoc/>
    public IEnumerable<string> IgnoredQueryFilters
        => _queryMetadata is QueryMetadata metadata
            ? metadata.IgnoredQueryFilters.Values
            : Enumerable.Empty<string>();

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

    // The released EF Core 12.0.0 IgnoreQueryFiltersEvaluator calls this getter.
    internal virtual bool IsExactBuiltInType => GetType() == typeof(Specification<T>);

    // These signatures are also used by the released EF Core 12.0.0 provider.
    // Named and inline specifications both own their builder collections.
    internal static bool TryGetOwnSearchExpressions(ISpecification<T> specification,
        out OneOrMany<SearchExpressionInfo<T>> own, out IEnumerable<SearchExpressionInfo<T>>? fallback)
    {
        var builtIn = specification as Specification<T>;
        own = builtIn?._searchExpressions ?? default;
        fallback = builtIn is null ? specification.SearchCriterias : null;
        return builtIn is not null;
    }

    internal static bool TryGetOwnIncludeExpressions(ISpecification<T> specification,
        out OneOrMany<IncludeExpressionInfo<T>> own, out IEnumerable<IncludeExpressionInfo<T>>? fallback)
    {
        var builtIn = specification as Specification<T>;
        own = builtIn?._includeExpressions ?? default;
        fallback = builtIn is null ? specification.IncludeExpressions : null;
        return builtIn is not null;
    }

    internal static bool TryGetOwnIncludeStrings(ISpecification<T> specification,
        out OneOrMany<string> own, out IEnumerable<string>? fallback)
    {
        var builtIn = specification as Specification<T>;
        own = builtIn?._includeStrings ?? default;
        fallback = builtIn is null ? specification.IncludeStrings : null;
        return builtIn is not null;
    }

    internal static bool TryGetOwnQueryTags(ISpecification<T> specification,
        out OneOrMany<string> own, out IEnumerable<string>? fallback)
    {
        var builtIn = specification as Specification<T>;
        own = builtIn?.OneOrManyQueryTags ?? default;
        fallback = builtIn is null ? specification.QueryTags : null;
        return builtIn is not null;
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
