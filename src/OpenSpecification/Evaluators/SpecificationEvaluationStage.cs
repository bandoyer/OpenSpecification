namespace OpenSpecification;

/// <summary>
/// Identifies the stage at which an entity specification is being evaluated.
/// </summary>
public enum SpecificationEvaluationStage
{
    /// <summary>
    /// Evaluates the full entity specification, including criteria, includes, distinct, ordering, pagination, and query-shaping flags.
    /// </summary>
    Full = 0,

    /// <summary>
    /// Evaluates only criteria and query-shaping flags (used for <c>CountAsync</c>, <c>AnyAsync</c>, paged total counts, and pre-<c>GroupBy</c> inputs).
    /// </summary>
    CriteriaOnly = 1,
}
