using OpenSpecification.Paging;

namespace OpenSpecification;

/// <summary>
/// Represents a specification with a selector for projecting entities of type <typeparamref name="T"/> to <typeparamref name="TResult"/>.
/// </summary>
/// <remarks>
/// Configure a projection through <see cref="Specification{T, TResult}"/> and its builder, or implement this
/// interface directly. Adding a projection interface to a different specification base triggers OSPEC008.
/// The projection contract retains its result type for guards and description even when passed
/// as <see cref="ISpecification{T}"/>. Implement one projection result type per entity type.
/// Custom implementations must return repeatable <see cref="ResultOrderExpressions"/> under the
/// same rules as the clause collections on <see cref="ISpecification{T}"/>.
/// </remarks>
/// <typeparam name="T">The type being queried against.</typeparam>
/// <typeparam name="TResult">The type of the result.</typeparam>
public interface ISpecification<T, TResult> : ISpecification<T>
{
    bool ISpecification<T>.IsProjection => true;
    bool ISpecification<T>.HasResultAction => this.GetAction() is not null;
    void ISpecification<T>.DescribeCustomQuery(SpecificationDescription description) => description.Projection(this);

    /// <summary>
    /// The Select transform function to apply to the <typeparamref name="T"/> element.
    /// </summary>
    Expression<Func<T, TResult>>? Selector { get; }

    /// <summary>
    /// The SelectMany transform function to apply to the <typeparamref name="T"/> element.
    /// </summary>
    Expression<Func<T, IEnumerable<TResult>>>? SelectorMany { get; }

    /// <summary>
    /// The transform function to apply to the result of the query encapsulated by the <see cref="ISpecification{T, TResult}"/>.
    /// </summary>
    new Func<IEnumerable<TResult>, IEnumerable<TResult>>? PostProcessingAction { get; }

    /// <summary>
    /// The post-projection ordering (<c>OrderBy</c>/<c>OrderByDescending</c>, then <c>ThenBy</c>/<c>ThenByDescending</c>)
    /// applied to the projected <typeparamref name="TResult"/> values, after <c>Distinct</c> and before <see cref="ResultSkip"/>/<see cref="ResultTake"/>.
    /// Evaluators read it from this interface, so a custom implementation can order its projected results too.
    /// It can't be combined with entity <see cref="ISpecification{T}.OrderExpressions"/> or entity <see cref="ISpecification{T}.Skip"/>/<see cref="ISpecification{T}.Take"/>.
    /// </summary>
    IEnumerable<OrderExpressionInfo<TResult>> ResultOrderExpressions { get; }

    /// <summary>
    /// The number of projected <typeparamref name="TResult"/> elements to skip after projection, <c>Distinct</c>, and
    /// <see cref="ResultOrderExpressions"/>, or <c>-1</c> when unset.
    /// Cannot be combined with entity <see cref="ISpecification{T}.Skip"/> or <see cref="ISpecification{T}.Take"/>.
    /// </summary>
    int ResultSkip { get; }

    /// <summary>
    /// The number of projected <typeparamref name="TResult"/> elements to take after projection, <c>Distinct</c>, and
    /// <see cref="ResultOrderExpressions"/>, or <c>-1</c> when unset.
    /// Cannot be combined with entity <see cref="ISpecification{T}.Skip"/> or <see cref="ISpecification{T}.Take"/>.
    /// </summary>
    int ResultTake { get; }

    /// <summary>
    /// Returns whether the specification groups its entities with <c>Query.GroupBy(...)</c> before projecting them.
    /// Only <see cref="Specification{T, TResult}"/> can define a grouping; evaluators throw
    /// <see cref="NotSupportedException"/> for any other implementation that returns <see langword="true"/>.
    /// </summary>
    bool IsGrouped { get; }

    /// <summary>
    /// Applies the specification to the given entities and returns the filtered results.
    /// </summary>
    /// <param name="entities">The entities to evaluate.</param>
    /// <returns>The filtered results after applying the specification.</returns>
    /// <remarks>It applies the projection-level <c>PostProcessingAction</c>, if any, to the projected rows. An entity-level one (as <c>WithProjectionOf</c> can copy) runs on the entities before a <c>Select</c> or <c>SelectMany</c>; with <c>GroupBy</c> it throws <see cref="NotSupportedException"/>, as projected <c>ListAsync</c> does for any entity-level one.</remarks>
    new IEnumerable<TResult> Evaluate(IEnumerable<T> entities);

    /// <summary>
    /// Evaluates the specification against an in-memory sequence and returns the requested page of projected results
    /// and its pagination details.
    /// </summary>
    /// <param name="entities">The entities to evaluate.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <returns>The page's projected items and pagination details.</returns>
    /// <remarks>Uses <see cref="PaginationSettings.Default"/> for the default page size and limit.</remarks>
    /// <exception cref="ArgumentException">If the specification has a <c>Skip</c> above 0 or any <c>Take</c>, including post-projection <see cref="ResultSkip"/>/<see cref="ResultTake"/> or group <c>Skip</c>/<c>Take</c> (analyzer rule OSPEC003): the filter sets the page.</exception>
    /// <exception cref="NotSupportedException">If the specification defines an entity-level or projection-level <c>PostProcessingAction</c>, before the source is enumerated (OSPEC004).</exception>
    new PagedResult<TResult> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter);

    /// <summary>
    /// Evaluates the specification against an in-memory sequence and returns the requested page of projected results
    /// and its pagination details.
    /// </summary>
    /// <param name="entities">The entities to evaluate.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <param name="settings">The default page size and the page size limit.</param>
    /// <returns>The page's projected items and pagination details.</returns>
    /// <exception cref="ArgumentException">If the specification has a <c>Skip</c> above 0 or any <c>Take</c>, including post-projection <see cref="ResultSkip"/>/<see cref="ResultTake"/> or group <c>Skip</c>/<c>Take</c> (analyzer rule OSPEC003): the filter sets the page.</exception>
    /// <exception cref="NotSupportedException">If the specification defines an entity-level or projection-level <c>PostProcessingAction</c>, before the source is enumerated (OSPEC004).</exception>
    new PagedResult<TResult> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter, PaginationSettings settings);
}

/// <summary>
/// Represents a specification for querying entities of type <typeparamref name="T"/>.
/// </summary>
/// <remarks>
/// Use the builder on <see cref="Specification{T}"/> for named specifications. To supply your own property
/// implementations, implement this interface directly. Reimplementing inherited specification properties
/// in a subclass triggers migration warning OSPEC008. Built-in evaluators use the builder state for every clause.
/// Evaluators and diagnostics may read and enumerate any clause collection more than once.
/// Custom implementations must supply equivalent clauses on each read until explicitly modified.
/// Keep the specification stable throughout each operation. Repeatable lazy iterators are supported.
/// The input rows for in-memory evaluation may still come from a single-pass sequence.
/// </remarks>
/// <typeparam name="T">The type being queried against.</typeparam>
public interface ISpecification<T>
{
    // Closed projection interfaces supply these operations for their own entity type.
    // This keeps an upcast projection identifiable without inspecting runtime metadata.
    internal bool IsProjection => false;
    internal bool HasResultAction => false;
    internal void DescribeCustomQuery(SpecificationDescription description) => description.Entity(this);

    /// <summary>
    /// Arbitrary state to be accessed from builders and evaluators.
    /// </summary>
    Dictionary<string, object> Items { get; }

    /// <summary>
    /// The collection of filters.
    /// </summary>
    IEnumerable<WhereExpressionInfo<T>> WhereExpressions { get; }

    /// <summary>
    /// The collections of functions used to determine the sorting (and subsequent sorting),
    /// to apply to the result of the query encapsulated by the <see cref="ISpecification{T}"/>.
    /// </summary>
    IEnumerable<OrderExpressionInfo<T>> OrderExpressions { get; }

    /// <summary>
    /// The collection of <see cref="IncludeExpressionInfo{T}"/>s describing each include expression.
    /// This information is utilized to build Include/ThenInclude functions in the query.
    /// </summary>
    IEnumerable<IncludeExpressionInfo<T>> IncludeExpressions { get; }

    /// <summary>
    /// The collection of navigation properties, as strings, to include in the query.
    /// </summary>
    IEnumerable<string> IncludeStrings { get; }

    /// <summary>
    /// The collection of 'SQL LIKE' operations.
    /// </summary>
    IEnumerable<SearchExpressionInfo<T>> SearchCriterias { get; }

    /// <summary>
    /// The number of elements to return.
    /// </summary>
    int Take { get; }

    /// <summary>
    /// The number of elements to skip before returning the remaining elements.
    /// </summary>
    int Skip { get; }

    /// <summary>
    /// The transform function to apply to the result of the query encapsulated by the <see cref="ISpecification{T}"/>.
    /// </summary>
    Func<IEnumerable<T>, IEnumerable<T>>? PostProcessingAction { get; }

    /// <summary>
    /// Query tags to help correlate specification with generated SQL queries captured in logs.
    /// </summary>
    IEnumerable<string> QueryTags { get; }

    /// <summary>
    /// Returns whether or not the change tracker will track any of the entities
    /// that are returned.
    /// </summary>
    bool AsTracking { get; }

    /// <summary>
    /// Returns whether or not the change tracker will track any of the entities
    /// that are returned. When true, if the entity instances are modified, this will not be detected
    /// by the change tracker.
    /// </summary>
    bool AsNoTracking { get; }

    /// <summary>
    /// Returns whether or not the generated sql query should be split into multiple SQL queries
    /// </summary>
    /// <remarks>
    /// This feature was introduced in EF Core 5.0. It only works when using Include
    /// for more info: https://learn.microsoft.com/en-us/ef/core/querying/single-split-queries
    /// </remarks>
    bool AsSplitQuery { get; }

    /// <summary>
    /// Returns whether or not the query will then keep track of returned instances 
    /// (without tracking them in the normal way) 
    /// and ensure no duplicates are created in the query results
    /// </summary>
    /// <remarks>
    /// for more info: https://learn.microsoft.com/en-us/ef/core/change-tracking/identity-resolution#identity-resolution-and-queries
    /// </remarks>
    bool AsNoTrackingWithIdentityResolution { get; }

    /// <summary>
    /// Returns whether or not the query should ignore the defined global query filters 
    /// </summary>
    /// <remarks>
    /// for more info: https://learn.microsoft.com/en-us/ef/core/querying/filters
    /// </remarks>
    bool IgnoreQueryFilters { get; }

    /// <summary>
    /// Returns whether or not the query should ignore the defined AutoInclude configurations. 
    /// </summary>
    bool IgnoreAutoIncludes { get; }

    /// <summary>
    /// The keys of the named query filters to ignore (EF Core 10 and later), in the order they were added.
    /// Empty when no named filter is ignored. Ignored by in-memory evaluation.
    /// </summary>
    IEnumerable<string> IgnoredQueryFilters { get; }

    /// <summary>
    /// Returns whether the specification deduplicates its results with <c>Distinct()</c>. For an
    /// <see cref="ISpecification{T, TResult}"/>, the projected values are deduplicated after <c>Select</c>/<c>SelectMany</c>.
    /// </summary>
    bool IsDistinct { get; }

    /// <summary>
    /// Applies the specification to the given entities and returns the filtered results.
    /// </summary>
    /// <param name="entities">The entities to evaluate.</param>
    /// <returns>The filtered results after applying the specification.</returns>
    /// <remarks>It applies the specification's <c>PostProcessingAction</c>, if any, to the evaluated rows, as <c>ListAsync</c> does.</remarks>
    IEnumerable<T> Evaluate(IEnumerable<T> entities);

    /// <summary>
    /// Determines whether the given entity satisfies the specification.
    /// </summary>
    /// <param name="entity">The entity to validate.</param>
    /// <returns><c>true</c> if the entity satisfies the specification; otherwise, <c>false</c>.</returns>
    bool IsSatisfiedBy(T entity);

    /// <summary>
    /// Evaluates the specification against an in-memory sequence and returns the requested page and its pagination details.
    /// </summary>
    /// <param name="entities">The entities to evaluate.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <returns>The page's items and pagination details.</returns>
    /// <remarks>Uses <see cref="PaginationSettings.Default"/> for the default page size and limit.</remarks>
    /// <exception cref="ArgumentException">If the specification has a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003): the filter sets the page.</exception>
    /// <exception cref="NotSupportedException">If the specification defines an entity-level or projection-level <c>PostProcessingAction</c>, before the source is enumerated (OSPEC004).</exception>
    PagedResult<T> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter);

    /// <summary>
    /// Evaluates the specification against an in-memory sequence and returns the requested page and its pagination details.
    /// </summary>
    /// <param name="entities">The entities to evaluate.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <param name="settings">The default page size and the page size limit.</param>
    /// <returns>The page's items and pagination details.</returns>
    /// <exception cref="ArgumentException">If the specification has a <c>Skip</c> above 0 or any <c>Take</c> (analyzer rule OSPEC003): the filter sets the page.</exception>
    /// <exception cref="NotSupportedException">If the specification defines an entity-level or projection-level <c>PostProcessingAction</c>, before the source is enumerated (OSPEC004).</exception>
    PagedResult<T> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter, PaginationSettings settings);
}
