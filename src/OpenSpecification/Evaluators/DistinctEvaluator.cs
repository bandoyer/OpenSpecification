namespace OpenSpecification;

/// <summary>
/// Represents an evaluator that applies <c>Distinct()</c> for entity specifications.
/// Projection specifications apply <c>Distinct()</c> after projection in the specification evaluator.
/// </summary>
public class DistinctEvaluator : IEvaluator, IInMemoryEvaluator
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="DistinctEvaluator"/> class.
    /// </summary>
    public static DistinctEvaluator Instance { get; } = new DistinctEvaluator();
    private DistinctEvaluator() { }

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
        => ShouldApplyEntityDistinct(specification) ? query.Distinct() : query;

    /// <inheritdoc/>
    public IEnumerable<T> Evaluate<T>(IEnumerable<T> query, ISpecification<T> specification)
        => ShouldApplyEntityDistinct(specification) ? query.Distinct() : query;

    internal static bool IsDistinctSpecification<T>(ISpecification<T> specification)
        => specification is Specification<T> builtIn ? builtIn.IsDistinct : specification.IsDistinct;

    private static bool ShouldApplyEntityDistinct<T>(ISpecification<T> specification)
        => IsDistinctSpecification(specification) && !specification.IsProjection;
}
