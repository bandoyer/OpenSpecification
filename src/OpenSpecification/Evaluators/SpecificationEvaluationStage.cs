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

    /// <summary>
    /// Evaluates the pre-projection input before <c>Select</c>/<c>SelectMany</c> when <c>Distinct</c>, ordering, and pagination are applied after projection.
    /// </summary>
    ProjectionInput = 2,
}
