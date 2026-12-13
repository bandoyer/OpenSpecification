// Body-level compile-failure checks proving removed v10 bool evaluateCriteriaOnly arguments,
// IEvaluator.IsCriteriaEvaluator, and removed SpecificationEvaluationStage.ProjectionInput fail to compile.
// Kept separate from declaration-level checks so Roslyn binds method bodies and reports every error.
// ACCEPT-CODES: CS0117, CS1061, CS1503, CS1739
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;

namespace EvaluationStagesCompileChecks;

public sealed class Item
{
    public int Id { get; set; }
}

public static class LegacyCallSites
{
    public static IQueryable<Item> NamedBoolArg(IQueryable<Item> query, ISpecification<Item> spec)
        => SpecificationEvaluator.Default.GetQuery(query, spec, evaluateCriteriaOnly: true); // LEGACY_GETQUERY_BOOL_NAMED

    public static IQueryable<Item> PositionalBoolArg(IQueryable<Item> query, ISpecification<Item> spec)
        => SpecificationEvaluator.Default.GetQuery(query, spec, true); // LEGACY_GETQUERY_BOOL_POS

    public static bool ReadRemovedProperty()
        => WhereEvaluator.Instance.IsCriteriaEvaluator; // LEGACY_READ_ISCRITERIAEVALUATOR

    public static SpecificationEvaluationStage RemovedProjectionInputStage()
        => SpecificationEvaluationStage.ProjectionInput; // REMOVED_PROJECTION_INPUT_STAGE
}
