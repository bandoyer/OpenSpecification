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
    /// Initializes a new instance of the <see cref="InMemorySpecificationEvaluator"/> class  with the specified
    /// collection of in-memory evaluators.
    /// </summary>
    /// <param name="evaluators">A collection of <see cref="IInMemoryEvaluator"/> instances used to evaluate specifications.</param>
    public InMemorySpecificationEvaluator(IEnumerable<IInMemoryEvaluator> evaluators)
    {
        Evaluators = evaluators.ToList();
    }

    /// <inheritdoc/>
    public virtual IEnumerable<TResult> Evaluate<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification)
    {
        if (GroupByHelper.GetPlan(specification) is { } groupByPlan)
        {
            GroupByHelper.Validate(specification, groupByPlan);

            var criteriaSource = source;
            foreach (var evaluator in Evaluators)
            {
                if (evaluator is IEvaluator { IsCriteriaEvaluator: false } or DistinctEvaluator)
                    continue;

                criteriaSource = evaluator.Evaluate(criteriaSource, specification);
            }

            var groupedQuery = groupByPlan.Apply(
                criteriaSource,
                DistinctEvaluator.IsDistinctSpecification(specification),
                ResultOrderHelper.GetSteps(specification));

            return specification.PostProcessingAction is null
                ? groupedQuery
                : specification.PostProcessingAction(groupedQuery);
        }

        if (specification.Selector is null && specification.SelectorMany is null) throw new SelectorNotFoundException();
        if (specification.Selector != null && specification.SelectorMany != null) throw new ConcurrentSelectorsException();

        if (DistinctEvaluator.IsDistinctSpecification(specification) || ResultOrderHelper.HasOrdering(specification))
        {
            ResultOrderHelper.ValidateNonGroupedProjection(specification);

            var projectionInput = EvaluateProjectionInput(source, specification);

            if (((ISpecification<T>)specification).PostProcessingAction is { } entityPostProcessing)
            {
                projectionInput = entityPostProcessing(projectionInput);
            }

            var postProjected = ResultOrderHelper.ApplyPostProjection(projectionInput, specification);

            return specification.PostProcessingAction is null
                ? postProjected
                : specification.PostProcessingAction(postProjected);
        }

        var baseQuery = Evaluate(source, (ISpecification<T>)specification);

        var resultQuery = specification.Selector != null
          ? baseQuery.Select(specification.Selector.Compile())
          : baseQuery.SelectMany(specification.SelectorMany!.Compile());

        return specification.PostProcessingAction is null
            ? resultQuery
            : specification.PostProcessingAction(resultQuery);
    }

    /// <inheritdoc/>
    public virtual IEnumerable<T> Evaluate<T>(IEnumerable<T> source, ISpecification<T> specification)
    {
        foreach (var evaluator in Evaluators)
        {
            source = evaluator.Evaluate(source, specification);
        }

        return specification.PostProcessingAction is null
            ? source
            : specification.PostProcessingAction(source);
    }

    private IEnumerable<T> EvaluateProjectionInput<T>(IEnumerable<T> source, ISpecification<T> specification)
    {
        foreach (var evaluator in Evaluators)
        {
            if (evaluator is DistinctEvaluator or OrderEvaluator or PaginationEvaluator)
                continue;

            source = evaluator.Evaluate(source, specification);
        }

        return source;
    }
}
