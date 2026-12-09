# EF Core repository and evaluator hardening (#214)

Since #214, `OpenSpecification.EntityFrameworkCore` fixes five non-breaking hardening issues across EF Core 10 and 11: `DeleteRangeAsync(ISpecification<T>)` appends `.AsTracking()` on both `RepositoryBase<T>` and `ContextFactoryRepositoryBase<TEntity, TContext>` so `AsNoTracking()`, `AsNoTrackingWithIdentityResolution()`, and default-no-tracking contexts no longer crash with duplicate-key `InvalidOperationException` on tracked entities or `.Include(...)` shared principals; `AddAsync`, `DeleteAsync`, `AddRangeAsync`, and `DeleteRangeAsync(IEnumerable<T>)` eagerly validate `null` and `null` elements before staging or creating factory contexts (preserving `AddRangeAsync` collection identity); all 9 write methods on both repositories check `cancellationToken.ThrowIfCancellationRequested()` immediately after argument/guard validation (before touching `ChangeTracker`, before empty-range short-circuits, and before `CreateDbContextAsync`, including when `AutoSaveChanges == false`); missing `ArgumentNullException` guards with accurate parameter names cover `RepositoryBase<T>` ctors and `ListAsync(spec)`, `ContextFactoryRepositoryBase` protected `SaveChangesAsync`/`ApplySpecification`, `DbSetExtensions.WithSpecification`, `SearchExtension`, `ParameterReplacerVisitor`, and `SpecificationEvaluator(IEnumerable<IEvaluator>)`; and `IncludeEvaluator` throws an actionable `InvalidCastException` naming the offending specification on malformed `ThenInclude`/`ThenIncludeAfterEnumerable` chains.

## Sub-features

- `delete-spec-asnotracking-*` and `delete-spec-default-notracking-context`: `DeleteRangeAsync(ISpecification<T>)` deletes cleanly without duplicate-key crashes for `AsNoTracking()` / `AsNoTrackingWithIdentityResolution()` on already-tracked entities, `.Include(...)` + `.AsNoTracking()` shared principals on both `RepositoryBase<T>` and `ContextFactoryRepositoryBase`, and contexts defaulting to `QueryTrackingBehavior.NoTracking`.
- `null-add-delete-single`, `null-element-addrange-atomic`, `null-element-deleterange-atomic`, `addrange-collection-identity`, `readonlylist-view-snapshot`, `covariant-readonlylist-enumerates-target-t`: `AddAsync(null!)` and `DeleteAsync(null!)` throw `ArgumentNullException("entity")` with 0 factory contexts and 0 SQL; `[entity, null!]` across arrays, `HashSet<T>`, and deferred sequences throws `ArgumentNullException("entities")` atomically with 0 `ChangeTracker` mutations and 0 factory contexts; valid `AddRangeAsync` preserves `ICollection<T>` reference identity, snapshots non-`ICollection<T>` `IReadOnlyList<T>` views, and enumerates `IEnumerable<T>` / `ICollection<T>` rather than indexing covariant `IReadOnlyList<TDerived>`.
- `cancel-repo-autosave-*`, `cancel-factory-empty-ranges`, `cancel-factory-all-writes-pre-factory`, `guard-precedence-before-cancel`: all 9 write methods on both repositories observe pre-canceled `CancellationToken` before mutating `ChangeTracker` (under `AutoSaveChanges` true and false), before empty-range short-circuits, and before `CreateDbContextAsync`, while argument/guard validation takes precedence over cancellation.
- `null-guard-*`: `RepositoryBase<T>` ctors (`dbContext`, `specificationEvaluator`) and `ListAsync(null!)` (before `ApplySpecification`), `ContextFactoryRepositoryBase` protected `SaveChangesAsync`/`ApplySpecification` (`dbContext`), `DbSetExtensions.WithSpecification` (`source`, `specification`, before custom evaluator), `SearchExtension` (`source`, `searchExpression`, `searchExpressions`, null elements), `ParameterReplacerVisitor` (`oldParameter`, `newExpression`), and `SpecificationEvaluator(IEnumerable<IEvaluator>)` (`evaluators`, null elements) all throw `ArgumentNullException` with accurate parameter names.
- `include-evaluator-actionable-invalidcast` and `nonbreaking-v12-guardrails`: malformed `ThenInclude` / `ThenIncludeAfterEnumerable` throws exact `InvalidCastException` naming `Specification '<TypeName>'` and the step kind; `RepositoryBase<T>` protected setters, empty-range `AutoSaveChanges` saves, and `StageUpdateRange`'s `DetectChanges()` pass under `AutoSaveChanges == true` remain intact.

## How to get to it (user POV)

- Pass any entity specification (including `AsNoTracking()` with `Include(...)`) to `DeleteRangeAsync(spec)` on `RepositoryBase<T>` or `ContextFactoryRepositoryBase<TEntity, TContext>`.
- Pass `CancellationToken` to any repository write method (even with `AutoSaveChanges == false` or empty factory ranges) and rely on atomic `ArgumentNullException` guards and actionable `IncludeEvaluator` `InvalidCastException` diagnostics.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` containing #214, and `S` is `.agents/skills/verify-specification/efcore-repo-hardening`.

- **EF Core self-checking driver (`net10.0` and `net11.0`, project and packed `--package`).** Pack the tree, build and run the driver on both target frameworks via project reference and `--package`:

  ```bash
  verify pack "$T"
  for fw in net10.0 net11.0; do
    C=$(verify efcore-consumer --framework "$fw" "$T" "$(basename "$T")-efcore-repo-hardening-$fw")
    verify replace-sources "$C" "$S"/efcore/EfCoreRepoHardeningDriver.cs
    verify build "$C" 2>&1
    verify run "$C"

    CP=$(verify efcore-consumer --package --framework "$fw" "$T" "$(basename "$T")-efcore-repo-hardening-pkg-$fw")
    verify replace-sources "$CP" "$S"/efcore/EfCoreRepoHardeningDriver.cs
    verify build "$CP" 2>&1
    verify run "$CP"
  done
  ```

  Every run prints `PASS` for every check, ends with `ALL CHECKS PASSED`, and exits `0`.

- **Multi-TFM warnings, NativeAOT/trim smoke test, and companion drivers.** Run:

  ```bash
  .agents/skills/verify-specification/tests/warnings.sh
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"
  .agents/skills/verify-specification/tests/aot-publish.sh --root "$T"
  ```

  Expect 0 warnings from `verify warnings` across `net10.0` and `net11.0`, and `aot-publish.sh` exit `0` with 0 `OpenSpecification*`-origin `IL*` warnings (including actionable `InvalidCastException` naming `CustomIncludeSpec` under NativeAOT).

## Gotchas

- `EfCoreRepoHardeningDriver.cs` uses its own database (`VerifySpecificationEfCoreRepoHardeningEFCore`) and drops it in `finally`.
- Run `verify pack "$T"` before `--package` consumers.
- Standalone `net10.0` consumers restoring `Microsoft.EntityFrameworkCore.SqlServer 10.0.14` may emit transitive `NU1902`/`NU1903` advisories for `System.Security.Cryptography.Pkcs 9.0.11`; library builds (`verify warnings`) still report 0 warnings.
