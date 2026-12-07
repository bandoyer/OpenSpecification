namespace OpenSpecification;

/// <summary>
/// Represents an evaluator that processes a specification.
/// </summary>
public interface IEvaluator
{
    /// <summary>
    /// Returns whether this evaluator participates in the given <paramref name="stage"/>.
    /// </summary>
    /// <param name="stage">The evaluation stage being executed.</param>
    /// <returns><see langword="true"/> if this evaluator should run in <paramref name="stage"/>; otherwise, <see langword="false"/>.</returns>
    bool AppliesTo(SpecificationEvaluationStage stage);

    /// <summary>
    /// Evaluates the given specification on the provided queryable source.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="query">The queryable source.</param>
    /// <param name="specification">The specification to evaluate.</param>
    /// <returns>The evaluated queryable source.</returns>
    IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class;
}
