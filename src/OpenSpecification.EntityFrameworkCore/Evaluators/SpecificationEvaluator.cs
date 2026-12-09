namespace OpenSpecification.EntityFrameworkCore;

/// <inheritdoc/>
public class SpecificationEvaluator : ISpecificationEvaluator
{
    // Will use singleton for default configuration. Yet, it can be instantiated if necessary, with default or provided evaluators.

    /// <summary>
    /// Gets the default <see cref="SpecificationEvaluator" /> instance configured with the built-in EF Core evaluators.
    /// </summary>
    public static SpecificationEvaluator Default { get; } = new SpecificationEvaluator();

    /// <summary>
    /// Gets the ordered list of partial evaluators applied when building EF Core queries.
    /// </summary>
    protected List<IEvaluator> Evaluators { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="SpecificationEvaluator"/> class with the default EF Core evaluators.
    /// </summary>
    public SpecificationEvaluator()
    {
        Evaluators =
        [
            WhereEvaluator.Instance,
            SearchEvaluator.Instance,
            DistinctEvaluator.Instance,
            IncludeStringEvaluator.Instance,
            IncludeEvaluator.Instance,
            OrderEvaluator.Instance,
            PaginationEvaluator.Instance,
            AsNoTrackingEvaluator.Instance,
            AsNoTrackingWithIdentityResolutionEvaluator.Instance,
            AsTrackingEvaluator.Instance,
            IgnoreQueryFiltersEvaluator.Instance,
            IgnoreAutoIncludesEvaluator.Instance,
            AsSplitQueryEvaluator.Instance,
            QueryTagEvaluator.Instance,
        ];
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SpecificationEvaluator"/> class with the specified evaluators.
    /// </summary>
    /// <param name="evaluators">The partial evaluators to apply when building EF Core queries.</param>
    /// <exception cref="ArgumentNullException">If <paramref name="evaluators"/> is <see langword="null"/> or contains a <see langword="null"/> element.</exception>
    public SpecificationEvaluator(IEnumerable<IEvaluator> evaluators)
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
    public virtual IQueryable<TResult> GetQuery<T, TResult>(IQueryable<T> query, ISpecification<T, TResult> specification) where T : class
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(specification);

        if (GroupByHelper.GetPlan(specification) is { } groupByPlan)
        {
            var resultOrderSteps = GroupByHelper.ValidateAndGetResultOrderSteps(specification, groupByPlan);
            query = GetQuery(query, (ISpecification<T>)specification, SpecificationEvaluationStage.CriteriaOnly);
            return groupByPlan.Apply(
                query,
                DistinctEvaluator.IsDistinctSpecification(specification),
                resultOrderSteps,
                specification);
        }

        if (specification.Selector is null && specification.SelectorMany is null) throw SpecificationErrors.SelectorNotFound(specification);
        if (specification.Selector is not null && specification.SelectorMany is not null) throw SpecificationErrors.ConcurrentSelectors(specification);

        var orderSteps = ResultOrderHelper.GetSteps(specification);
        var hasResultOrdering = ResultOrderHelper.HasOrdering(orderSteps);
        ResultOrderHelper.ValidateNonGroupedProjection(specification, hasResultOrdering);

        if (DistinctEvaluator.IsDistinctSpecification(specification) || hasResultOrdering)
        {
            query = GetQuery(query, (ISpecification<T>)specification, SpecificationEvaluationStage.ProjectionInput);
            return ResultOrderHelper.ApplyPostProjection(query, specification, orderSteps);
        }

        query = GetQuery(query, (ISpecification<T>)specification);

        var projected = specification.Selector is not null
          ? query.Select(specification.Selector)
          : query.SelectMany(specification.SelectorMany!);

        return ResultOrderHelper.ApplyResultPaging(projected, specification.ResultSkip, specification.ResultTake);
    }

    /// <inheritdoc/>
    public virtual IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full) where T : class
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(specification);
        ThrowIfInvalidStage(stage);

        foreach (var evaluator in Evaluators)
        {
            if (evaluator.AppliesTo(stage))
            {
                query = evaluator.GetQuery(query, specification);
            }
        }

        return query;
    }

    internal static void ThrowIfInvalidStage(SpecificationEvaluationStage stage)
    {
        if (stage is not (SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput))
        {
            throw new ArgumentOutOfRangeException(nameof(stage), stage, $"Unknown evaluation stage '{stage}'.");
        }
    }
}
