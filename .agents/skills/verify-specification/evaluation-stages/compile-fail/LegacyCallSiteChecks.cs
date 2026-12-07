// Body-level compile-failure checks proving removed v10 bool evaluateCriteriaOnly arguments and
// IEvaluator.IsCriteriaEvaluator property fail to compile on v11 (#126).
// Kept separate from declaration-level checks so Roslyn binds method bodies and reports every error.
// ACCEPT-CODES: CS1061, CS1503, CS1739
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
}
