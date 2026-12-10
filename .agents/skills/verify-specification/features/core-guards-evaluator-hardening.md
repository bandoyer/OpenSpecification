# Core guards and evaluator hardening (#218)

Since #218, `OpenSpecification` and `OpenSpecification.EntityFrameworkCore` harden ten non-breaking edge cases across `net10.0` and `net11.0`: `GroupBy` rejects post-projection `ResultSkip`/`ResultTake` consistently with `NotSupportedException` (0 SQL, 0 enumerations) across evaluation and paging; `OrderExpressionInfo<T>.Create` rejects undefined `OrderTypeEnum` values with `ArgumentOutOfRangeException`; custom `ISpecification` implementations and explicit re-implementations returning `null` for collection properties succeed safely across Core evaluators/validators/`ApplyCriteria` and EF Core SQL Server evaluators; `WithProjectionOf` copies explicit `ISpecification` re-implementations consistently from both `source` and `projectionSpec`; `Describe()` shows concurrent `Select`/`SelectMany` on grouped specs and reports explicit `ISpecification<T, TResult>.IsGrouped => true`; `EnsurePageable` validates missing or concurrent `Selector`/`SelectorMany` before `ValidateNonGroupedProjection` and `PagedWithSkipOrTake`; `SearchMemoryEvaluator` and `SearchValidator` validate LIKE patterns eagerly and cache validation on `SearchExpressionInfo<T>`; `ApplyCriteria` overflow reports `initialMaxGroup` and formatted generic type names; Core public validators, evaluators, `PagedResult<T>`, and all four `PostProcessingAction` overloads throw `ArgumentNullException` with accurate parameter names; and `Specification<T>.TryGetItem` upholds `[NotNullWhen(true)]` when a stored entry is `null!`.

## Sub-features

- `groupby-result-paging-inmemory` and `groupby-result-paging-efcore-zero-sql`: grouped specs with `ResultSkip >= 0` or `ResultTake >= 0` (including `ResultSkip == 0` with custom `ResultOrderExpressions` and `ResultTake == 0`) throw `NotSupportedException` naming the specification type with 0 SQL and 0 enumerations across `Evaluate`, `EvaluatePaged`, `ListAsync`, `CountAsync`, `AnyAsync`, `PagedListAsync`, and `ToPagedListAsync`.
- `order-enum-validation`: `OrderExpressionInfo<T>.Create` throws `ArgumentOutOfRangeException("orderType")` for undefined enum values (`0`, `5`, `-1`) while preserving `ArgumentNullException("keySelector")` precedence.
- `null-collection-efcore-sql` and `null-collection-core`: custom `ISpecification<T, TResult>` and explicit `Specification<T>` re-implementations returning `null!` for collection properties execute cleanly on SQL Server (`RepositoryBase<T>.ListAsync`, `PagedListAsync`, `DbSet.WithSpecification`) and across Core evaluators, validators, `ResultOrderHelper`, and `ApplyCriteria`.
- `withprojectionof-reimpl-efcore-and-inmemory`: `WithProjectionOf` honors explicit `ISpecification<T>` and `ISpecification<T, TResult>` re-implementations on SQL Server and in memory, handles explicit `Skip => -1` overrides without emitting `Skip(-1)` in `Describe()`, and tolerates `null!` collection re-implementations.
- `describe-grouped`: `Describe()` reports concurrent `Select`/`SelectMany` alongside `GroupBy(...)` and emits `GroupBy` when `ISpecification<T, TResult>.IsGrouped => true` without a `GroupByPlan`.
- `ensurepageable-selector-order`: missing or concurrent `Selector`/`SelectorMany` alongside `Skip`/`Take`/`Distinct` throws `SelectorNotFoundException`/`ConcurrentSelectorsException` with 0 SQL across `PagedListAsync`, `ToPagedListAsync`, and `EvaluatePaged`.
- `like-eager-validation`: invalid LIKE patterns (`"[abc"`, `"[]"`) throw `InvalidSearchPatternException` upfront on empty sequences, `null` property values, short-circuited OR/AND clauses, and custom `ISpecification<T>` fallbacks in both `SearchMemoryEvaluator` and `SearchValidator`, while valid patterns reuse cached validation.
- `applycriteria-overflow-and-guardrails`: `ApplyCriteria` overflow when target's max group is `int.MaxValue - 1` reports `2147483646` and formatted generic type names (`Specification<Customer>`) on both own-storage and fallback paths; `ApplyCriteria(null!, false)` keeps its eager `ArgumentNullException("specification")` and mixed cross-stage `Skip`+`Take` keeps evaluation-time `NotSupportedException` (0 SQL).
- `core-null-guards` and `trygetitem-null-value`: `SpecificationValidator` ctor/null-element/`IsValid`, `WhereValidator.IsValid`, `SearchValidator.IsValid`, `InMemorySpecificationEvaluator` ctor/null-element, `PagedResult<T>` ctor, and all four `PostProcessingAction` overloads throw `ArgumentNullException` with accurate parameter names; `TryGetItem` returns `false` with `null` out-value when `Items["k"] = null!`.

## How to get to it (user POV)

- Build, compose (`WithProjectionOf`, `ApplyCriteria`), describe (`Describe()`), validate (`IsSatisfiedBy`, `SpecificationValidator`), and evaluate (`Evaluate`, `EvaluatePaged`, `RepositoryBase<T>`, `DbSetExtensions`) specifications on `net10.0` and `net11.0`, including custom or explicitly re-implemented `ISpecification` types.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` containing #218, and `S` is `.agents/skills/verify-specification/core-guards-evaluator-hardening`.

- **EF Core + In-Memory self-checking driver (`net10.0` and `net11.0`, project and packed `--package`).** Pack the tree, then build and run the driver on both target frameworks via project reference and `--package`:

  ```bash
  verify pack "$T"
  for fw in net10.0 net11.0; do
    C=$(verify efcore-consumer --framework "$fw" "$T" "$(basename "$T")-core-guards-hardening-$fw")
    verify replace-sources "$C" "$S"/efcore/CoreGuardsEvaluatorHardeningDriver.cs
    verify build "$C" 2>&1
    verify run "$C"

    CP=$(verify efcore-consumer --package --framework "$fw" "$T" "$(basename "$T")-core-guards-hardening-pkg-$fw")
    verify replace-sources "$CP" "$S"/efcore/CoreGuardsEvaluatorHardeningDriver.cs
    verify build "$CP" 2>&1
    verify run "$CP"
  done
  ```

  Every run prints `PASS` for every check, ends with `ALL CHECKS PASSED`, and exits `0`.

- **Multi-TFM warnings, NativeAOT/trim smoke test, and formal builder chains.** Run:

  ```bash
  .agents/skills/verify-specification/tests/warnings.sh
  verify warnings "$T/src/OpenSpecification/OpenSpecification.csproj"
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"
  .agents/skills/verify-specification/tests/aot-publish.sh --root "$T"
  .agents/skills/formal-builder-chains/scripts/check regressions
  ```

  Expect 0 library warnings across `net10.0` and `net11.0`, `aot-publish.sh` exit `0` with 0 `OpenSpecification*` `IL2xxx`/`IL3xxx` warnings, and all `formal-builder-chains` regression checks passing.

## Gotchas

- `CoreGuardsEvaluatorHardeningDriver.cs` uses its own database (`VerifySpecificationCoreGuardsHardening`) and drops it in `finally`.
- Run `verify pack "$T"` before `--package` consumers.
- Standalone `net10.0` consumers restoring `Microsoft.EntityFrameworkCore.SqlServer 10.0.14` may emit transitive `NU1902`/`NU1903` advisories for `System.Security.Cryptography.Pkcs 9.0.11`; library builds (`verify warnings`) still report 0 warnings.
