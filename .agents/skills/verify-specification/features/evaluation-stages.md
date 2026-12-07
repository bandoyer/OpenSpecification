# Evaluation stages (SpecificationEvaluationStage)

Since #126 (v11), `ISpecificationEvaluator.GetQuery<T>`, `SpecificationEvaluator.GetQuery<T>`, `RepositoryBase<T>.ApplySpecification`, and `ContextFactoryRepositoryBaseOfT<TEntity, TContext>.ApplySpecification` accept an explicit non-flags `SpecificationEvaluationStage` enum (`Full = 0`, `CriteriaOnly = 1`, `ProjectionInput = 2`, defaulting to `Full`) in place of `bool evaluateCriteriaOnly = false`, removing `SpecificationEvaluator`'s `[ThreadStatic]` projection-input shim. Both `IEvaluator` (replacing `bool IsCriteriaEvaluator`) and `IInMemoryEvaluator` declare `bool AppliesTo(SpecificationEvaluationStage stage)`, while `IInMemorySpecificationEvaluator` keeps its two 2-argument `Evaluate` methods.

## Sub-features

- `contract-surface`: `SpecificationEvaluationStage` (`Full = 0`, `CriteriaOnly = 1`, `ProjectionInput = 2`, non-flags) in `OpenSpecification`; `GetQuery<T>` and `ApplySpecification` default to `SpecificationEvaluationStage.Full`; `IEvaluator` and `IInMemoryEvaluator` declare `bool AppliesTo(SpecificationEvaluationStage)` with `IsCriteriaEvaluator` removed; `IInMemorySpecificationEvaluator` keeps its two 2-arg `Evaluate` methods; and `SpecificationEvaluator` has zero `[ThreadStatic]` fields or projection-input shim methods.
- `builtin-stage-matrix`: built-in evaluators match the stage matrix (`Where`, `Search`, `SearchMemory`, and all EF query-shaping flags apply to `Full`, `CriteriaOnly`, and `ProjectionInput`; `Distinct` applies to `Full` and `CriteriaOnly`; `Include` and `IncludeString` apply to `Full` and `ProjectionInput`; `Order` and `Pagination` apply to `Full` only).
- `efcore-stage-queries`: SQL Server execution through `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT`, and `DbSetExtensions` for entity `ListAsync`/`CountAsync`/`AnyAsync`/`PagedListAsync`, `GroupBy` projections, identity-projection `Include` + post-projection `OrderBy` (`ProjectionInput`), and `Distinct` + post-projection `OrderBy`.
- `custom-ef-evaluators` / `custom-inmemory-evaluators`: custom `IEvaluator` and `IInMemoryEvaluator` implementations run in registered order only for stages where `AppliesTo(stage)` returns `true` across EF Core (`Full`, `CriteriaOnly`, `ProjectionInput`, post-projection `OrderBy`, `GroupBy`) and In-Memory (`Evaluate` and `EvaluatePaged`).
- `reentrant-getquery-override` / `repository-apply-overrides`: derived `SpecificationEvaluator.GetQuery<T>` (including nested/re-entrant calls across stages on the same specification) and `RepositoryBase<T>` / `ContextFactoryRepositoryBaseOfT.ApplySpecification` overrides observe exact stages with zero cross-call interference.
- `invalid-stage-failure`: out-of-range `(SpecificationEvaluationStage)99` throws `ArgumentOutOfRangeException` (`paramName: "stage"`) with 0 SQL commands sent across `SpecificationEvaluator.GetQuery<T>`, `RepositoryBase<T>.ApplySpecification`, and `ContextFactoryRepositoryBaseOfT.ApplySpecification`.
- `legacy-compile-failures`: removed v10 `evaluateCriteriaOnly: true` arguments, `ApplySpecification(..., bool)` overrides, `IEvaluator.IsCriteriaEvaluator`, and `IInMemoryEvaluator` without `AppliesTo` fail to compile.

## How to get to it (user POV)

- Pass `SpecificationEvaluationStage.CriteriaOnly` or `SpecificationEvaluationStage.ProjectionInput` (or omit for `Full`) to `ISpecificationEvaluator.GetQuery<T>` or overridden `ApplySpecification`.
- Implement `bool AppliesTo(SpecificationEvaluationStage stage)` on custom `IEvaluator` and `IInMemoryEvaluator` classes.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` containing #126, and `S` is `.agents/skills/verify-specification/evaluation-stages`.

- **EF Core and In-Memory self-checking driver (`net11.0` and `net10.0`).** Replace an EF Core consumer's `.cs` files with `"$S"/efcore/EvaluationStagesDriver.cs`, build (0 warnings, `build: exit 0`), and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-stages-net11")
  rm "$C"/*.cs && cp "$S"/efcore/EvaluationStagesDriver.cs "$C/"
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `EvaluationStagesDriver.cs` asserts every check internally and exits `0` only when all eight checks pass (`contract-surface`, `builtin-stage-matrix`, `efcore-stage-queries`, `custom-ef-evaluators`, `custom-inmemory-evaluators`, `reentrant-getquery-override`, `repository-apply-overrides`, `invalid-stage-failure`).

- **Legacy v10 compile-failure checks.** Build each compile-failure file in its own consumer (Roslyn stops before method-body binding when declaration errors are present):

  ```bash
  CF1=$(verify efcore-consumer "$T" "$(basename "$T")-stages-compile-fail-calls")
  cp "$S"/compile-fail/LegacyCallSiteChecks.cs "$CF1/"
  verify build "$CF1" 2>&1

  CF2=$(verify efcore-consumer "$T" "$(basename "$T")-stages-compile-fail-decls")
  cp "$S"/compile-fail/LegacyDeclarationChecks.cs "$CF2/"
  verify build "$CF2" 2>&1
  ```

  Expect `build: exit 1` on both: `LegacyCallSiteChecks.cs` fails on all three marked lines (`LEGACY_GETQUERY_BOOL_NAMED`, `LEGACY_GETQUERY_BOOL_POS`, `LEGACY_READ_ISCRITERIAEVALUATOR`), and `LegacyDeclarationChecks.cs` fails on all four marked lines (`LEGACY_APPLYSPEC_BOOL_REPO`, `LEGACY_APPLYSPEC_BOOL_FACTORY`, `LEGACY_ISCRITERIAEVALUATOR`, `MISSING_INMEMORY_APPLIESTO`).

- **Multi-TFM warnings and packed `net10.0` / `net11.0` consumers.** Pack the tree, check warnings on both libraries across `net10.0` and `net11.0`, then drive packed consumers:

  ```bash
  verify pack "$T"
  .agents/skills/verify-specification/tests/warnings.sh
  verify warnings "$T/src/OpenSpecification/OpenSpecification.csproj"
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"

  for fw in net10.0 net11.0; do
    CP=$(verify efcore-consumer --package --framework "$fw" "$T" "$(basename "$T")-stages-pkg-$fw")
    rm "$CP"/*.cs && cp "$S"/efcore/EvaluationStagesDriver.cs "$CP/"
    verify build "$CP" 2>&1
    verify run "$CP"
  done
  ```

  Both `verify warnings` runs report 0 warnings across `net10.0` and `net11.0`, and both packed consumers finish with `build: exit 0` and `verify run` exit `0`.

## Gotchas

- Remove the template's `.cs` files before copying `efcore/EvaluationStagesDriver.cs` so there is only one top-level statements file (avoids CS8802).
- Put `LegacyCallSiteChecks.cs` and `LegacyDeclarationChecks.cs` in separate dedicated consumers so declaration-phase errors do not suppress body-phase binding errors, and neither blocks the runnable driver.
- `EvaluationStagesDriver.cs` uses its own database (`VerifySpecificationEvaluationStagesEFCore`) and drops it in `finally`.
- Run `verify pack "$T"` before `--package` consumers.
