namespace OpenSpecification;

/// <summary>
/// Represents an evaluator for order expressions.
/// </summary>
public class OrderEvaluator : IEvaluator, IInMemoryEvaluator
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="OrderEvaluator"/> class.
    /// </summary>
    public static OrderEvaluator Instance { get; } = new OrderEvaluator();
    private OrderEvaluator() { }

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage == SpecificationEvaluationStage.Full;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
        => OrderChain.Apply(query, GetSteps(specification), specification, "OrderExpressions");

    /// <inheritdoc/>
    public IEnumerable<T> Evaluate<T>(IEnumerable<T> query, ISpecification<T> specification)
        => OrderChain.Apply(query, GetSteps(specification), specification, "OrderExpressions");

    private static OneOrMany<OrderExpressionInfo<T>> GetSteps<T>(ISpecification<T> specification)
        => specification is Specification<T> builtIn
            ? builtIn.OneOrManyOrderExpressions
            : OrderChain.Collect(specification.OrderExpressions);
}
