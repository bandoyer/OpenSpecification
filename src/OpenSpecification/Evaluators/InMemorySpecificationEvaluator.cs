using OpenSpecification.Paging;

namespace OpenSpecification;

/// <inheritdoc cref="IInMemorySpecificationEvaluator"/>
public class InMemorySpecificationEvaluator : IInMemorySpecificationEvaluator
{
    /// <summary>
    /// Gets the default singleton instance of the <see cref="InMemorySpecificationEvaluator"/> class.
    /// </summary>
    /// <remarks>This instance is a singleton and is intended for scenarios where a shared, default
    /// configuration is sufficient. If customization is required, a new instance of <see
    /// cref="InMemorySpecificationEvaluator"/> can be created.</remarks>
    public static InMemorySpecificationEvaluator Default { get; } = new InMemorySpecificationEvaluator();

    /// <summary>
    /// List of partial evaluators that will be used to evaluate specifications in memory.
    /// </summary>
    protected List<IInMemoryEvaluator> Evaluators { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="InMemorySpecificationEvaluator"/> class.
    /// </summary>
    /// <remarks>This constructor sets up the evaluator with a predefined set of in-memory evaluators.</remarks> 
    public InMemorySpecificationEvaluator()
    {
        Evaluators =
        [
            WhereEvaluator.Instance,
            SearchMemoryEvaluator.Instance,
            DistinctEvaluator.Instance,
            OrderEvaluator.Instance,
            PaginationEvaluator.Instance
        ];
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="InMemorySpecificationEvaluator"/> class with the specified
    /// collection of in-memory evaluators.
    /// </summary>
    /// <param name="evaluators">A collection of <see cref="IInMemoryEvaluator"/> instances used to evaluate specifications.</param>
    /// <exception cref="ArgumentNullException">If <paramref name="evaluators"/> is <see langword="null"/> or contains a <see langword="null"/> element.</exception>
    public InMemorySpecificationEvaluator(IEnumerable<IInMemoryEvaluator> evaluators)
    {
        ArgumentNullException.ThrowIfNull(evaluators);
        var list = evaluators.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is null)
            {
                throw new ArgumentNullException(nameof(evaluators), "The evaluators collection cannot contain null elements.");
            }
        }

        Evaluators = list;
    }

    /// <inheritdoc/>
    public virtual IEnumerable<TResult> Evaluate<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);

        if (GroupByHelper.GetPlan(specification) is { } groupByPlan)
        {
            PostProcessingGuard.EnsureEntityActionNotSet(specification, nameof(Evaluate));
            var resultOrderSteps = GroupByHelper.ValidateAndGetResultOrderSteps(specification, groupByPlan);

            var criteriaSource = EvaluateStage(source, specification, SpecificationEvaluationStage.CriteriaOnly);

            var groupedQuery = groupByPlan.Apply(
                criteriaSource,
                DistinctEvaluator.IsDistinctSpecification(specification),
                resultOrderSteps,
                specification);

            return specification.PostProcessingAction is null
                ? groupedQuery
                : specification.PostProcessingAction(groupedQuery);
        }

        if (specification.Selector is null && specification.SelectorMany is null) throw SpecificationErrors.SelectorNotFound(specification);
        if (specification.Selector != null && specification.SelectorMany != null) throw SpecificationErrors.ConcurrentSelectors(specification);

        var orderSteps = ResultOrderHelper.GetSteps(specification);
        var hasResultOrdering = ResultOrderHelper.HasOrdering(orderSteps);
        ResultOrderHelper.ValidateNonGroupedProjection(specification, hasResultOrdering);

        if (DistinctEvaluator.IsDistinctSpecification(specification) || hasResultOrdering)
        {
            var projectionInput = EvaluateStage(source, specification, SpecificationEvaluationStage.ProjectionInput);

            if (((ISpecification<T>)specification).PostProcessingAction is { } entityPostProcessing)
            {
                projectionInput = entityPostProcessing(projectionInput);
            }

            var postProjected = ResultOrderHelper.ApplyPostProjection(projectionInput, specification, orderSteps);

            return specification.PostProcessingAction is null
                ? postProjected
                : specification.PostProcessingAction(postProjected);
        }

        var baseQuery = Evaluate(source, (ISpecification<T>)specification);

        var resultQuery = specification.Selector != null
          ? baseQuery.Select(ProjectionSelectors.Selector(specification))
          : baseQuery.SelectMany(ProjectionSelectors.SelectorMany(specification));

        resultQuery = ResultOrderHelper.ApplyResultPaging(resultQuery, specification.ResultSkip, specification.ResultTake);

        return specification.PostProcessingAction is null
            ? resultQuery
            : specification.PostProcessingAction(resultQuery);
    }

    /// <inheritdoc/>
    public virtual IEnumerable<T> Evaluate<T>(IEnumerable<T> source, ISpecification<T> specification)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);

        source = EvaluateStage(source, specification, SpecificationEvaluationStage.Full);

        return specification.PostProcessingAction is null
            ? source
            : specification.PostProcessingAction(source);
    }

    /// <summary>
    /// Evaluates the projection specification against an in-memory sequence and returns the requested page and its pagination details.
    /// <para>
    /// <see cref="Pagination.TotalItems"/> counts the rows the pages hold: one per matching entity for <c>Select</c>,
    /// flattened rows for <c>SelectMany</c>, deduplicated projected values when <c>Distinct</c> is enabled, and surviving
    /// (or distinct projected) groups for <c>GroupBy</c>. Specifications with an entity-level or projection-level
    /// <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before enumerating the source.
    /// </para>
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <param name="source">The enumerable source.</param>
    /// <param name="specification">The specification to evaluate. It cannot define <c>Skip</c> (&gt; 0) or <c>Take</c> (&gt;= 0), including post-projection <see cref="ISpecification{T, TResult}.ResultSkip"/>/<see cref="ISpecification{T, TResult}.ResultTake"/> or group-level <c>Skip</c> or <c>Take</c>, nor a <c>PostProcessingAction</c>.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <returns>The page's projected items and pagination details.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="source"/>, <paramref name="specification"/>, or <paramref name="filter"/> is null.</exception>
    /// <exception cref="ArgumentException">If <paramref name="specification"/> defines <c>Skip</c> (&gt; 0) or <c>Take</c> (&gt;= 0), including post-projection <see cref="ISpecification{T, TResult}.ResultSkip"/>/<see cref="ISpecification{T, TResult}.ResultTake"/> or group-level <c>Skip</c> or <c>Take</c>.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines an entity-level or projection-level <c>PostProcessingAction</c>.</exception>
    /// <remarks>Uses <see cref="PaginationSettings.Default"/> for the default page size and limit.</remarks>
    public virtual PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter)
        => EvaluatePaged(source, specification, filter, PaginationSettings.Default);

    /// <summary>
    /// Evaluates the projection specification against an in-memory sequence and returns the requested page and its pagination details.
    /// <para>
    /// <see cref="Pagination.TotalItems"/> counts the rows the pages hold: one per matching entity for <c>Select</c>,
    /// flattened rows for <c>SelectMany</c>, deduplicated projected values when <c>Distinct</c> is enabled, and surviving
    /// (or distinct projected) groups for <c>GroupBy</c>. Specifications with an entity-level or projection-level
    /// <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before enumerating the source.
    /// </para>
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the projected result.</typeparam>
    /// <param name="source">The enumerable source.</param>
    /// <param name="specification">The specification to evaluate. It cannot define <c>Skip</c> (&gt; 0) or <c>Take</c> (&gt;= 0), including post-projection <see cref="ISpecification{T, TResult}.ResultSkip"/>/<see cref="ISpecification{T, TResult}.ResultTake"/> or group-level <c>Skip</c> or <c>Take</c>, nor a <c>PostProcessingAction</c>.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <param name="settings">The default page size and the page size limit.</param>
    /// <returns>The page's projected items and pagination details.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="source"/>, <paramref name="specification"/>, <paramref name="filter"/>, or <paramref name="settings"/> is null.</exception>
    /// <exception cref="ArgumentException">If <paramref name="specification"/> defines <c>Skip</c> (&gt; 0) or <c>Take</c> (&gt;= 0), including post-projection <see cref="ISpecification{T, TResult}.ResultSkip"/>/<see cref="ISpecification{T, TResult}.ResultTake"/> or group-level <c>Skip</c> or <c>Take</c>.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines an entity-level or projection-level <c>PostProcessingAction</c>.</exception>
    public virtual PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter, PaginationSettings settings)
    {
        _ = source ?? throw new ArgumentNullException(nameof(source));
        specification.EnsurePageable(filter, settings, nameof(EvaluatePaged));
        return EvaluatePagedCore(source, specification, filter, settings);
    }

    internal PagedResult<TResult> EvaluatePagedCore<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter, PaginationSettings settings)
    {
        if (GroupByHelper.GetPlan(specification) is { } groupByPlan)
        {
            var resultOrderSteps = GroupByHelper.ValidateAndGetResultOrderSteps(specification, groupByPlan);

            var criteriaSource = EvaluateStage(source, specification, SpecificationEvaluationStage.CriteriaOnly);

            var groupedQuery = groupByPlan.Apply(
                criteriaSource,
                DistinctEvaluator.IsDistinctSpecification(specification),
                resultOrderSteps,
                specification);

            return SlicePage(groupedQuery, filter, settings);
        }

        if (specification.Selector is null && specification.SelectorMany is null) throw SpecificationErrors.SelectorNotFound(specification);
        if (specification.Selector != null && specification.SelectorMany != null) throw SpecificationErrors.ConcurrentSelectors(specification);

        var orderSteps = ResultOrderHelper.GetSteps(specification);
        var hasResultOrdering = ResultOrderHelper.HasOrdering(orderSteps);
        ResultOrderHelper.ValidateNonGroupedProjection(specification, hasResultOrdering);

        if (DistinctEvaluator.IsDistinctSpecification(specification) || hasResultOrdering)
        {
            var projectionInput = EvaluateStage(source, specification, SpecificationEvaluationStage.ProjectionInput);
            var postProjected = ResultOrderHelper.ApplyPostProjection(projectionInput, specification, orderSteps);

            return SlicePage(postProjected, filter, settings);
        }

        var baseQuery = EvaluateStage(source, (ISpecification<T>)specification, SpecificationEvaluationStage.Full);

        if (specification.Selector is not null)
        {
            return SliceProjectedPage(baseQuery, ProjectionSelectors.Selector(specification), filter, settings);
        }

        var flattened = baseQuery.SelectMany(ProjectionSelectors.SelectorMany(specification));
        return SlicePage(flattened, filter, settings);
    }

    /// <summary>
    /// Evaluates the specification against an in-memory sequence and returns the requested page and its pagination details.
    /// <para>
    /// Specifications that define <see cref="ISpecification{T}.PostProcessingAction"/> throw <see cref="NotSupportedException"/> before enumerating the source.
    /// </para>
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="source">The enumerable source.</param>
    /// <param name="specification">The specification to evaluate. It cannot define <c>Skip</c> (&gt; 0) or <c>Take</c> (&gt;= 0), nor a <c>PostProcessingAction</c>.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <returns>The page's items and pagination details.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="source"/>, <paramref name="specification"/>, or <paramref name="filter"/> is null.</exception>
    /// <exception cref="ArgumentException">If <paramref name="specification"/> defines <c>Skip</c> (&gt; 0) or <c>Take</c> (&gt;= 0).</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>.</exception>
    /// <remarks>Uses <see cref="PaginationSettings.Default"/> for the default page size and limit.</remarks>
    public virtual PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter)
        => EvaluatePaged(source, specification, filter, PaginationSettings.Default);

    /// <summary>
    /// Evaluates the specification against an in-memory sequence and returns the requested page and its pagination details.
    /// <para>
    /// Specifications that define <see cref="ISpecification{T}.PostProcessingAction"/> throw <see cref="NotSupportedException"/> before enumerating the source.
    /// </para>
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="source">The enumerable source.</param>
    /// <param name="specification">The specification to evaluate. It cannot define <c>Skip</c> (&gt; 0) or <c>Take</c> (&gt;= 0), nor a <c>PostProcessingAction</c>.</param>
    /// <param name="filter">The page and page size requested.</param>
    /// <param name="settings">The default page size and the page size limit.</param>
    /// <returns>The page's items and pagination details.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="source"/>, <paramref name="specification"/>, <paramref name="filter"/>, or <paramref name="settings"/> is null.</exception>
    /// <exception cref="ArgumentException">If <paramref name="specification"/> defines <c>Skip</c> (&gt; 0) or <c>Take</c> (&gt;= 0).</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>.</exception>
    public virtual PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter, PaginationSettings settings)
    {
        _ = source ?? throw new ArgumentNullException(nameof(source));
        specification.EnsurePageable(filter, settings, nameof(EvaluatePaged));
        return EvaluatePagedCore(source, specification, filter, settings);
    }

    internal PagedResult<T> EvaluatePagedCore<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter, PaginationSettings settings)
    {
        var query = EvaluateStage(source, specification, SpecificationEvaluationStage.Full);
        return SlicePage(query, filter, settings);
    }

    private IEnumerable<T> EvaluateStage<T>(IEnumerable<T> source, ISpecification<T> specification, SpecificationEvaluationStage stage)
    {
        foreach (var evaluator in Evaluators)
        {
            if (evaluator.AppliesTo(stage))
            {
                source = evaluator.Evaluate(source, specification);
            }
        }

        return source;
    }

    // The entities a count reads: the criteria-only stage, which skips ordering, Skip and Take, as EF Core's count does.
    internal IEnumerable<T> EvaluateCriteria<T>(IEnumerable<T> source, ISpecification<T> specification)
        => EvaluateStage(source, specification, SpecificationEvaluationStage.CriteriaOnly);

    internal bool UsesDefaultEvaluators =>
        GetType() == typeof(InMemorySpecificationEvaluator)
        && Evaluators.Count == 5
        && ReferenceEquals(Evaluators[0], WhereEvaluator.Instance)
        && ReferenceEquals(Evaluators[1], SearchMemoryEvaluator.Instance)
        && ReferenceEquals(Evaluators[2], DistinctEvaluator.Instance)
        && ReferenceEquals(Evaluators[3], OrderEvaluator.Instance)
        && ReferenceEquals(Evaluators[4], PaginationEvaluator.Instance);

    // The in-memory twin of EF Core's PagedQuery.CountAsync: the rows a projection's pages hold, from its criteria only.
    // One per entity for Select, the flattened rows for SelectMany, distinct projected rows with Distinct(), and the
    // surviving groups (or their distinct results) for GroupBy, whose own Skip and Take don't change it.
    internal int CountProjected<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification)
    {
        var criteria = EvaluateCriteria(source, specification);
        var isDistinct = DistinctEvaluator.IsDistinctSpecification(specification);

        if (GroupByHelper.GetPlan(specification) is { } groupByPlan)
        {
            GroupByHelper.Validate(specification, groupByPlan);
            return groupByPlan.Count(criteria, isDistinct, specification);
        }

        ValidateProjection(specification);

        if (isDistinct)
        {
            return specification.Selector is not null
                ? criteria.Select(ProjectionSelectors.Selector(specification)).Distinct().Count()
                : criteria.SelectMany(ProjectionSelectors.SelectorMany(specification)).Distinct().Count();
        }

        // As EF Core's count, a Select counts the entities without running its selector.
        return specification.SelectorMany is null
            ? criteria.Count()
            : criteria.SelectMany(ProjectionSelectors.SelectorMany(specification)).Count();
    }

    // The in-memory twin of EF Core's PagedQuery.AnyAsync: whether CountProjected would be greater than zero, without
    // running a Select's selector. Distinct() doesn't change the answer.
    internal bool AnyProjected<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification)
    {
        var criteria = EvaluateCriteria(source, specification);

        if (GroupByHelper.GetPlan(specification) is { } groupByPlan)
        {
            GroupByHelper.Validate(specification, groupByPlan);
            return groupByPlan.Any(criteria);
        }

        ValidateProjection(specification);

        return specification.SelectorMany is null
            ? criteria.Any()
            : criteria.SelectMany(ProjectionSelectors.SelectorMany(specification)).Any();
    }

    // The checks a non-grouped projection's evaluation runs, so a count fails as a list would.
    private static void ValidateProjection<T, TResult>(ISpecification<T, TResult> specification)
    {
        if (specification.Selector is null && specification.SelectorMany is null) throw SpecificationErrors.SelectorNotFound(specification);
        if (specification.Selector is not null && specification.SelectorMany is not null) throw SpecificationErrors.ConcurrentSelectors(specification);

        ResultOrderHelper.ValidateNonGroupedProjection(specification);
    }

    private static PagedResult<TItem> SlicePage<TItem>(IEnumerable<TItem> sequence, IPagingFilter filter, PaginationSettings settings)
    {
        if (sequence is List<TItem> concreteList)
        {
            var pagination = Pagination.Create(concreteList.Count, filter, settings);
            return new PagedResult<TItem>(CopySlice(concreteList, pagination), pagination);
        }

        if (sequence is IList<TItem> list)
        {
            var pagination = Pagination.Create(list.Count, filter, settings);
            return new PagedResult<TItem>(CopySlice(list, pagination), pagination);
        }

        if (sequence is IReadOnlyList<TItem> readOnlyList)
        {
            var pagination = Pagination.Create(readOnlyList.Count, filter, settings);
            return new PagedResult<TItem>(CopySlice(readOnlyList, pagination), pagination);
        }

        var (requestedPage, pageSize) = Pagination.ResolveRequest(filter, settings);
        var requestedSkip = (long)(requestedPage - 1) * pageSize;
        var requestedEnd = requestedSkip + pageSize;

        List<TItem>? pageItems = null;
        List<TItem>? lastChunk = null;
        var totalItems = 0;

        foreach (var item in sequence)
        {
            var index = totalItems;
            totalItems = checked(totalItems + 1);
            if (index >= requestedSkip && index < requestedEnd)
            {
                if (pageItems is null)
                {
                    pageItems = [];
                    lastChunk = null;
                }

                pageItems.Add(item);
            }
            else if (pageItems is null)
            {
                if (index % pageSize == 0)
                {
                    lastChunk ??= [];
                    lastChunk.Clear();
                }

                lastChunk!.Add(item);
            }
        }

        var page = Pagination.CreateFromResolved(totalItems, requestedPage, pageSize);
        var items = totalItems == 0
            ? []
            : pageItems ?? lastChunk ?? [];
        return new PagedResult<TItem>(items, page);
    }

    private static PagedResult<TResult> SliceProjectedPage<T, TResult>(
        IEnumerable<T> sequence,
        Func<T, TResult> selector,
        IPagingFilter filter,
        PaginationSettings settings)
    {
        if (sequence is IList<T> list)
        {
            var pagination = Pagination.Create(list.Count, filter, settings);
            if (pagination.TotalItems == 0)
                return new PagedResult<TResult>([], pagination);

            var start = pagination.Skip;
            var count = Math.Min(pagination.PageSize, list.Count - start);
            var items = new List<TResult>(count);
            for (var i = 0; i < count; i++)
            {
                items.Add(selector(list[start + i]));
            }

            return new PagedResult<TResult>(items, pagination);
        }

        if (sequence is IReadOnlyList<T> readOnlyList)
        {
            var pagination = Pagination.Create(readOnlyList.Count, filter, settings);
            if (pagination.TotalItems == 0)
                return new PagedResult<TResult>([], pagination);

            var start = pagination.Skip;
            var count = Math.Min(pagination.PageSize, readOnlyList.Count - start);
            var items = new List<TResult>(count);
            for (var i = 0; i < count; i++)
            {
                items.Add(selector(readOnlyList[start + i]));
            }

            return new PagedResult<TResult>(items, pagination);
        }

        var (requestedPage, pageSize) = Pagination.ResolveRequest(filter, settings);
        var requestedSkip = (long)(requestedPage - 1) * pageSize;
        var requestedEnd = requestedSkip + pageSize;

        List<TResult>? pageItems = null;
        List<T>? lastChunk = null;
        var totalItems = 0;

        foreach (var item in sequence)
        {
            var index = totalItems;
            totalItems = checked(totalItems + 1);
            if (index >= requestedSkip && index < requestedEnd)
            {
                if (pageItems is null)
                {
                    pageItems = [];
                    lastChunk = null;
                }

                pageItems.Add(selector(item));
            }
            else if (pageItems is null)
            {
                if (index % pageSize == 0)
                {
                    lastChunk ??= [];
                    lastChunk.Clear();
                }

                lastChunk!.Add(item);
            }
        }

        var page = Pagination.CreateFromResolved(totalItems, requestedPage, pageSize);
        if (totalItems == 0)
            return new PagedResult<TResult>([], page);

        if (pageItems is not null)
            return new PagedResult<TResult>(pageItems, page);

        var fallback = new List<TResult>(lastChunk!.Count);
        foreach (var item in lastChunk)
        {
            fallback.Add(selector(item));
        }

        return new PagedResult<TResult>(fallback, page);
    }

    private static List<TItem> CopySlice<TItem>(List<TItem> items, Pagination pagination)
    {
        if (pagination.TotalItems == 0)
            return [];

        var start = pagination.Skip;
        var count = Math.Min(pagination.PageSize, items.Count - start);
        return items.GetRange(start, count);
    }

    private static List<TItem> CopySlice<TItem>(IList<TItem> items, Pagination pagination)
    {
        if (pagination.TotalItems == 0)
            return [];

        var start = pagination.Skip;
        var count = Math.Min(pagination.PageSize, items.Count - start);
        var result = new List<TItem>(count);
        for (var i = 0; i < count; i++)
        {
            result.Add(items[start + i]);
        }

        return result;
    }

    private static List<TItem> CopySlice<TItem>(IReadOnlyList<TItem> items, Pagination pagination)
    {
        if (pagination.TotalItems == 0)
            return [];

        var start = pagination.Skip;
        var count = Math.Min(pagination.PageSize, items.Count - start);
        var result = new List<TItem>(count);
        for (var i = 0; i < count; i++)
        {
            result.Add(items[start + i]);
        }

        return result;
    }
}
