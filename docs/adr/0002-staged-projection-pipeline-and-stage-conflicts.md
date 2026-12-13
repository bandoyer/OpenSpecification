# Separate entity, group, and projected stages and reject conflicting clauses

A **Projection Specification** stores **Clauses** separately for the entity, group, and projected **Pipeline Stages**. For example, entity paging uses `Skip` and `Take`, while post-projection paging uses `ResultSkip` and `ResultTake`. **Evaluators** accept an explicit **Evaluation Stage** (`Full` or `CriteriaOnly`).

- Entity ordering can accompany post-projection paging, as in `OrderBy(x => x.Id).Select(x => x.Name).Take(10)`. It conflicts with projected `Distinct` and post-projection ordering.
- Entity paging, including `Skip(0)`, conflicts with projected `Distinct`, post-projection ordering, and post-projection paging.

The **Builder** rejects a second active `Skip` or `Take` on the same stage or across an entity `Select` or `SelectMany` immediately with `DuplicateSkipException` or `DuplicateTakeException`. In a **Grouped Projection**, paging before and after the group selector shares the same group limits.

Evaluation throws `NotSupportedException` for conflicting stages, including conflicts introduced by `WithProjectionOf`. **Analyzer Rules** flag common cases at compile time.

## Considered Options

- **Share one `Skip`/`Take` pair and infer stage from other clauses**: what earlier versions did, which caused `SelectMany(...).Take(n)` to silently flip between slicing entities and slicing projected rows whenever `Distinct` or post-projection ordering toggled on or off.
- **Keep `bool evaluateCriteriaOnly` plus thread-static projection state in evaluators**: hid stage coupling inside `SpecificationEvaluator` and made custom evaluators unable to opt in or out of projection-input evaluation cleanly.
- **Explicit Pipeline Stages, separate result paging/ordering state, and explicit Evaluation Stage (chosen)**: makes execution order match the fluent **Builder** chain and fails fast on contradictory cross-stage combinations.

## Consequences

- `Skip` and `Take` before `Select` or `SelectMany` slice entities. After projection they slice projected rows.
- Every `IEvaluator` and `IInMemoryEvaluator` declares its stage participation through `AppliesTo(SpecificationEvaluationStage)`.
- Non-grouped **Projection Specifications** (including `Distinct` and post-projection ordering) evaluate their entity **Clauses** through `SpecificationEvaluationStage.Full` because stage conflict validation already prevents entity ordering and entity paging alongside projected `Distinct` or post-projection ordering, and `DistinctEvaluator` skips projection specifications. **Grouped Projections** evaluate entity **Criteria** through `SpecificationEvaluationStage.CriteriaOnly`.
- The **Paging Filter** controls paging for `PagedListAsync`, `ToPagedListAsync`, and `EvaluatePaged`. These operations reject a positive `Skip` or any `Take`, including `Take(0)`, at any applicable stage. A lone `Skip(0)` is allowed because it leaves the offset unchanged.
