namespace OpenSpecification.EntityFrameworkCore;

/// <inheritdoc/>
public class SpecificationEvaluator : ISpecificationEvaluator
{
    [ThreadStatic]
    private static object? _projectionInputSpecification;

    // Will use singleton for default configuration. Yet, it can be instantiated if necessary, with default or provided evaluators.

    /// <summary>
    /// <see cref="SpecificationEvaluator" /> instance with default evaluators..
    /// </summary>
    public static SpecificationEvaluator Default { get; } = new SpecificationEvaluator();

    protected List<IEvaluator> Evaluators { get; }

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

    public SpecificationEvaluator(IEnumerable<IEvaluator> evaluators)
    {
        Evaluators = evaluators.ToList();
    }

    /// <inheritdoc/>
    public virtual IQueryable<TResult> GetQuery<T, TResult>(IQueryable<T> query, ISpecification<T, TResult> specification) where T : class
    {
        ArgumentNullException.ThrowIfNull(specification);

        if (GroupByHelper.GetPlan(specification) is { } groupByPlan)
        {
            GroupByHelper.Validate(specification, groupByPlan);
            query = GetQuery(query, (ISpecification<T>)specification, evaluateCriteriaOnly: true);
            return groupByPlan.Apply(
                query,
                DistinctEvaluator.IsDistinctSpecification(specification),
                ResultOrderHelper.GetSteps(specification));
        }

        if (specification.Selector is null && specification.SelectorMany is null) throw new SelectorNotFoundException();
        if (specification.Selector is not null && specification.SelectorMany is not null) throw new ConcurrentSelectorsException();

        if (DistinctEvaluator.IsDistinctSpecification(specification) || ResultOrderHelper.HasOrdering(specification))
        {
            ResultOrderHelper.ValidateNonGroupedProjection(specification);
            query = EvaluateProjectionInput(query, (ISpecification<T>)specification);
            return ResultOrderHelper.ApplyPostProjection(query, specification);
        }

        query = GetQuery(query, (ISpecification<T>)specification);

        return specification.Selector is not null
          ? query.Select(specification.Selector)
          : query.SelectMany(specification.SelectorMany!);
    }

    /// <inheritdoc/>
    public virtual IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification, bool evaluateCriteriaOnly = false) where T : class
    {
        ArgumentNullException.ThrowIfNull(specification);

        if (evaluateCriteriaOnly)
        {
            foreach (var evaluator in Evaluators)
            {
                if (evaluator.IsCriteriaEvaluator)
                {
                    query = evaluator.GetQuery(query, specification);
                }
            }

            return query;
        }

        if (ReferenceEquals(specification, _projectionInputSpecification))
        {
            foreach (var evaluator in Evaluators)
            {
                if (IsDeferredProjectionTailEvaluator(evaluator))
                {
                    continue;
                }

                query = evaluator.GetQuery(query, specification);
            }

            return query;
        }

        foreach (var evaluator in Evaluators)
        {
            query = evaluator.GetQuery(query, specification);
        }

        return query;
    }

    private IQueryable<T> EvaluateProjectionInput<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        var previous = _projectionInputSpecification;
        _projectionInputSpecification = specification;
        try
        {
            return GetQuery(query, specification, evaluateCriteriaOnly: false);
        }
        finally
        {
            _projectionInputSpecification = previous;
        }
    }

    private static bool IsDeferredProjectionTailEvaluator(IEvaluator evaluator)
        => evaluator is DistinctEvaluator or OrderEvaluator or PaginationEvaluator;
}
