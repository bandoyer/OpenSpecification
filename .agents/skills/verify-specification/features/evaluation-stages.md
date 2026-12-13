# Evaluation stages (SpecificationEvaluationStage)

`ISpecificationEvaluator.GetQuery<T>`, `SpecificationEvaluator.GetQuery<T>`, `RepositoryBase<T>.ApplySpecification`, and `ContextFactoryRepositoryBase<TEntity, TContext>.ApplySpecification` accept an explicit non-flags two-value `SpecificationEvaluationStage` enum (`Full = 0`, `CriteriaOnly = 1`, defaulting to `Full`) in place of v10's `bool evaluateCriteriaOnly = false` (v11's `ProjectionInput = 2` was removed; all non-grouped projections now evaluate entity clauses through `Full`). Both `IEvaluator` (replacing `bool IsCriteriaEvaluator`) and `IInMemoryEvaluator` declare `bool AppliesTo(SpecificationEvaluationStage stage)`, while `IInMemorySpecificationEvaluator` keeps its two 2-argument `Evaluate` methods.

## Sub-features

- `contract-surface`: `SpecificationEvaluationStage` (`Full = 0`, `CriteriaOnly = 1`, non-flags) in `OpenSpecification`; `GetQuery<T>` and `ApplySpecification` default to `SpecificationEvaluationStage.Full`; `IEvaluator` and `IInMemoryEvaluator` declare `bool AppliesTo(SpecificationEvaluationStage)` with `IsCriteriaEvaluator` removed; and `IInMemorySpecificationEvaluator` keeps its two 2-arg `Evaluate` methods.
- `builtin-stage-matrix`: built-in evaluators match the two-stage matrix (`Where`, `Search`, `SearchMemory`, `Distinct`, and all EF query-shaping flags apply to `Full` and `CriteriaOnly`; `Include`, `IncludeString`, `Order`, and `Pagination` apply to `Full` only; invalid stages including former numeric `2` and `99` return `false`).
- `efcore-stage-queries`: SQL Server execution through `RepositoryBase<T>`, `ContextFactoryRepositoryBase`, and `DbSetExtensions` for entity `ListAsync`/`CountAsync`/`AnyAsync`/`PagedListAsync`, `GroupBy` projections (`CriteriaOnly`), identity-projection `Include` + post-projection `OrderBy` (`Full`), and `Distinct` + post-projection `OrderBy` (`Full`).
- `custom-ef-evaluators` / `custom-inmemory-evaluators`: custom `IEvaluator` and `IInMemoryEvaluator` implementations run in registered order only for stages where `AppliesTo(stage)` returns `true` across EF Core (`Full`, `CriteriaOnly`, ordinary `Select`, `Distinct`, post-projection `OrderBy`, `GroupBy`) and In-Memory (`Evaluate` and `EvaluatePaged`), and derived `InMemorySpecificationEvaluator.Evaluate<T>` overrides intercept ordinary, `Distinct`, and post-projection ordered non-grouped projections.
- `reentrant-getquery-override` / `repository-apply-overrides`: derived `SpecificationEvaluator.GetQuery<T>` (including nested/re-entrant calls across stages on the same specification) and `RepositoryBase<T>` / `ContextFactoryRepositoryBase.ApplySpecification` overrides observe exact stages (`Full`, `CriteriaOnly`) with zero cross-call interference.
- `invalid-stage-failure`: out-of-range `(SpecificationEvaluationStage)2` (former `ProjectionInput`) and `(SpecificationEvaluationStage)99` throw `ArgumentOutOfRangeException` (`paramName: "stage"`) with 0 SQL commands sent across `SpecificationEvaluator.GetQuery<T>`, `RepositoryBase<T>.ApplySpecification`, and `ContextFactoryRepositoryBase.ApplySpecification`.
- `legacy-compile-failures`: removed v10 `evaluateCriteriaOnly: true` arguments, `ApplySpecification(..., bool)` overrides, `IEvaluator.IsCriteriaEvaluator`, `IInMemoryEvaluator` without `AppliesTo`, and removed `SpecificationEvaluationStage.ProjectionInput` fail to compile.

## How to get to it (user POV)

- Pass `SpecificationEvaluationStage.CriteriaOnly` (or `SpecificationEvaluationStage.Full` / omit for `Full`) to `ISpecificationEvaluator.GetQuery<T>` or overridden `ApplySpecification`.
- Implement `bool AppliesTo(SpecificationEvaluationStage stage)` on custom `IEvaluator` and `IInMemoryEvaluator` classes.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` containing the two-stage `SpecificationEvaluationStage` contract, and `S` is `.agents/skills/verify-specification/evaluation-stages`.

- **EF Core and In-Memory self-checking driver (`net11.0` and `net10.0`).** Replace an EF Core consumer's `.cs` files with `"$S"/efcore/EvaluationStagesDriver.cs`, build (0 warnings, `build: exit 0`), and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-stages-net11")
  verify replace-sources "$C" "$S"/efcore/EvaluationStagesDriver.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `EvaluationStagesDriver.cs` asserts every check internally and exits `0` only when all eight checks pass (`contract-surface`, `builtin-stage-matrix`, `efcore-stage-queries`, `custom-ef-evaluators`, `custom-inmemory-evaluators`, `reentrant-getquery-override`, `repository-apply-overrides`, `invalid-stage-failure`).

- **Legacy compile-failure checks.** Run `tests/compile-fail.sh` for this feature (each file builds in its own isolated consumer because Roslyn stops before method-body binding when declaration errors are present):

  ```bash
  .agents/skills/verify-specification/tests/compile-fail.sh --ref <commit> --fixture evaluation-stages
  ```

  Expect exit `0` with `ok:` lines for `evaluation-stages/compile-fail/LegacyCallSiteChecks.cs` (`4/4`) and `evaluation-stages/compile-fail/LegacyDeclarationChecks.cs` (`4/4`). The marked lines and accepted diagnostic codes (`// ACCEPT-CODES:`) live in those two files.

- **Multi-TFM warnings and packed `net10.0` / `net11.0` consumers.** Pack the tree, check warnings on both libraries across `net10.0` and `net11.0`, then drive packed consumers:

  ```bash
  verify pack "$T"
  .agents/skills/verify-specification/tests/warnings.sh
  verify warnings "$T/src/OpenSpecification/OpenSpecification.csproj"
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"

  for fw in net10.0 net11.0; do
    CP=$(verify efcore-consumer --package --framework "$fw" "$T" "$(basename "$T")-stages-pkg-$fw")
    verify replace-sources "$CP" "$S"/efcore/EvaluationStagesDriver.cs
    verify build "$CP" 2>&1
    verify run "$CP"
  done
  ```

  Both `verify warnings` runs report 0 warnings across `net10.0` and `net11.0`, and both packed consumers finish with `build: exit 0` and `verify run` exit `0`.

## Gotchas

- Remove the template's `.cs` files before copying `efcore/EvaluationStagesDriver.cs` so there is only one top-level statements file (avoids CS8802).
- Keep `LegacyCallSiteChecks.cs` and `LegacyDeclarationChecks.cs` as separate files so declaration-phase errors do not suppress body-phase binding errors.
- `EvaluationStagesDriver.cs` uses its own database (`VerifySpecificationEvaluationStagesEFCore`) and drops it in `finally`.
- Run `verify pack "$T"` before `--package` consumers.
