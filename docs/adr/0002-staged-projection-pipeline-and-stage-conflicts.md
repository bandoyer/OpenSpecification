# Separate entity, group, and projected stages and forbid cross-stage ordering or paging

A **Projection Specification** separates **Clauses** into explicit **Pipeline Stages** (entity, group, and projected) backed by distinct state (`OrderExpressions` vs `ResultOrderExpressions`, entity `Skip`/`Take` vs `ResultSkip`/`ResultTake`), and **Evaluators** accept an explicit **Evaluation Stage** (`Full`, `CriteriaOnly`, `ProjectionInput`) instead of a boolean parameter. Combining entity-stage ordering or paging with projected `Distinct`, post-projection ordering, or post-projection paging throws `NotSupportedException` (and triggers an **Analyzer Rule**) rather than silently reinterpreting which stage wins.

## Considered Options

- **Share one `Skip`/`Take` pair and infer stage from other clauses**: what earlier versions did, which caused `SelectMany(...).Take(n)` to silently flip between slicing entities and slicing projected rows whenever `Distinct` or post-projection ordering toggled on or off.
- **Keep `bool evaluateCriteriaOnly` plus thread-static projection state in evaluators**: hid stage coupling inside `SpecificationEvaluator` and made custom evaluators unable to opt in or out of projection-input evaluation cleanly.
- **Explicit Pipeline Stages, separate result paging/ordering state, and explicit Evaluation Stage (chosen)**: makes execution order match the fluent **Builder** chain and fails fast on contradictory cross-stage combinations.

## Consequences

- Post-projection `Skip`/`Take` after `Select`/`SelectMany` always slices projected rows; pre-projection `Skip`/`Take` before `Select`/`SelectMany` always slices entities.
- Every `IEvaluator` and `IInMemoryEvaluator` declares its stage participation through `AppliesTo(SpecificationEvaluationStage)`.
- `PagedListAsync`, `ToPagedListAsync`, and `EvaluatePaged` reject specifications with fixed entity, group, or post-projection `Skip`/`Take` because the **Paging Filter** controls paging.
