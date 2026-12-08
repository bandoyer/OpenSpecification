# v11 PostProcessingAction fail-fast and UpdateAsync tracking

Since #129 (v11), `PostProcessingAction` fails fast with `NotSupportedException` (0 SQL, 0 factory `DbContext` instances, 0 in-memory source enumerations) whenever a specification carrying entity-level or projection-level `PostProcessingAction` is passed to an unsupported execution path—including EF Core projection list methods (`ListAsync<TResult>`, `ToListAsync<TSource, TResult>`, `ToEnumerableAsync<TSource, TResult>`) and in-memory `GroupBy` `Evaluate<T, TResult>` when entity-level `PostProcessingAction` is set—while continuing to run on `ListAsync`, `DbSetExtensions.ToListAsync`, `DbSetExtensions.ToEnumerableAsync`, and `InMemorySpecificationEvaluator.Evaluate`. In the same release, `RepositoryBase<T>` and `ContextFactoryRepositoryBaseOfT<TEntity, TContext>` no longer call whole-graph `DbSet.Update`/`UpdateRange` in `UpdateAsync`/`UpdateRangeAsync`: tracked entities keep their change-tracker state (minimal column updates, 0 SQL when unchanged, `AutoDetectChangesEnabled = false` root/inline `ComplexProperty` detection via `entry.DetectChanges()`, and `Added` state preservation), and detached entities mark only the root entity `EntityState.Modified` (`DbContext.Entry(entity).State = EntityState.Modified`), persisting inline `ComplexProperty` values while leaving reference/collection navigations and separate `OwnsOne`/`OwnsMany` owned entity entries detached and unchanged (and working cleanly on non-relational EF Core providers such as `InMemory`).

## Sub-features

- `unsupported-postprocessing`: `NotSupportedException` naming the offending specification type and advising callers to remove `PostProcessingAction` or use `ListAsync`/`ToListAsync`/`ToEnumerableAsync`/`Evaluate`, with 0 SQL, 0 factory contexts, 0 source enumerations, and 0 DB mutations across `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `CountAsync`, `AnyAsync`, `AsAsyncEnumerable` (at call time before enumeration), `PagedListAsync`, `ToPagedListAsync`, `EvaluatePaged`, `ExecuteDeleteAsync`, `ExecuteUpdateAsync`, and `DeleteRangeAsync(ISpecification<T>)` (entity, projection, upcast `ISpecification<T>`, and custom `ISpecification<T, TResult>`).
- `entity-postprocessing-on-projections`: `NotSupportedException` (0 SQL, 0 factory contexts, 0 source enumerations) when entity-level `((ISpecification<T>)spec).PostProcessingAction` (including via `WithProjectionOf`) is passed to EF Core `ListAsync<TResult>`, `ToListAsync<TSource, TResult>`, `ToEnumerableAsync<TSource, TResult>`, or in-memory `GroupBy` `Evaluate<T, TResult>`.
- `supported-postprocessing`: `ListAsync`, `ToListAsync`, `ToEnumerableAsync`, and `Evaluate` continue applying `PostProcessingAction` (including projection `GroupBy` and non-grouped in-memory `Evaluate<T, TResult>` with entity+projection delegates), and `WithSpecification`, `SpecificationEvaluator.GetQuery`, and `IsSatisfiedBy` stay unaffected.
- `null-precedence`: eager `ArgumentNullException` before SQL, `CreateDbContext()`, or enumeration on guarded query, paging, bulk, and update methods, including `null` elements after valid entities in `UpdateRangeAsync` (no partial writes or tracking).
- `tracked-updates`: `RepositoryBase<T>.UpdateAsync`/`UpdateRangeAsync` on tracked entities emits SQL `UPDATE` for modified root columns only (no navigation updates), emits 0 SQL for unchanged entities, detects root/inline `ComplexProperty` mutations when `AutoDetectChangesEnabled == false` via `entry.DetectChanges()` (in-place mutations to related or `OwnsOne` entries under `AutoDetectChangesEnabled == false` require `DbContext.ChangeTracker.DetectChanges()` or replacing the owned instance), and preserves `EntityState.Added` under `AutoSaveChanges => false`.
- `detached-updates`: `RepositoryBase<T>` and `ContextFactoryRepositoryBaseOfT` `UpdateAsync`/`UpdateRangeAsync` (including `AutoSaveChanges => false` and mixed tracked+detached batches) mark only the detached root entity `EntityState.Modified`, persisting inline `ComplexProperty` values while leaving reference/collection navigations and separate `OwnsOne`/`OwnsMany` owned entity entries (including table-sharing `OwnsOne`) detached and unchanged; succeed on non-relational providers (`InMemory`); succeed when a detached navigation shares a PK with an already-tracked entity; and throw `InvalidOperationException` with 0 SQL on a conflicting tracked root PK.

## How to get to it (user POV)

- Use `ListAsync`, `DbSetExtensions.ToListAsync`, `DbSetExtensions.ToEnumerableAsync`, or `Specification.Evaluate` / `InMemorySpecificationEvaluator.Evaluate` for specifications with `PostProcessingAction`; remove `PostProcessingAction` before passing a specification to single-row, count, existence, streaming, paged, or bulk methods.
- Call `UpdateAsync` / `UpdateRangeAsync` with tracked entities on a scoped `DbContext` (`RepositoryBase<T>`) for change-tracked aggregate/`OwnsOne` updates (or save through the tracking `DbContext` rather than a fresh `ContextFactoryRepositoryBaseOfT` call), or with detached root entities for root-only `EntityState.Modified` updates (persisting inline `ComplexProperty` values without attaching navigations or separate `OwnsOne` entries).

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` containing #129, and `S` is `.agents/skills/verify-specification/postprocessing-update-tracking`.

- **EF Core and In-Memory self-checking driver (`net11.0` and `net10.0`).** Replace an EF Core consumer's `.cs` files with `"$S"/efcore/PostProcessingAndUpdateDriver.cs`, build (0 warnings, `build: exit 0`), and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-postproc-update-net11")
  verify replace-sources "$C" "$S"/efcore/PostProcessingAndUpdateDriver.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `PostProcessingAndUpdateDriver.cs` asserts every check internally and exits `0` only when all checks pass (`unsupported-postprocessing`, `entity-postprocessing-on-projections`, `supported-postprocessing`, `null-precedence`, `tracked-updates`, `detached-updates`).

- **Multi-TFM warnings and packed `net10.0` / `net11.0` consumers.** Pack the tree, check warnings on both libraries across `net10.0` and `net11.0`, then drive packed consumers:

  ```bash
  verify pack "$T"
  .agents/skills/verify-specification/tests/warnings.sh
  verify warnings "$T/src/OpenSpecification/OpenSpecification.csproj"
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"

  for fw in net10.0 net11.0; do
    CP=$(verify efcore-consumer --package --framework "$fw" "$T" "$(basename "$T")-postproc-update-pkg-$fw")
    verify replace-sources "$CP" "$S"/efcore/PostProcessingAndUpdateDriver.cs
    verify build "$CP" 2>&1
    verify run "$CP"
  done
  ```

  Both `verify warnings` runs report 0 warnings across `net10.0` and `net11.0`, and both packed consumers finish with `build: exit 0` and `verify run` exit `0`.

## Gotchas

- Remove the template's `.cs` files before copying `efcore/PostProcessingAndUpdateDriver.cs` so there is only one top-level statements file (avoids CS8802).
- `PostProcessingAndUpdateDriver.cs` uses its own database (`VerifySpecificationPostProcessingUpdateEFCore`) and drops it in `finally`.
- Run `verify pack "$T"` before `--package` consumers.
- `Repository_UpdateTrackingTests.DetachedUpdates_UpdateInlineComplexProperty_WhileLeavingTableSharingOwnsOneDetachedAndUnchanged` and `DetachedUpdates_OnNonRelationalInMemoryProvider_PersistRootWithoutError` lock the `ComplexProperty` vs `OwnsOne` root-only boundary and non-relational provider compatibility in `tests/check.sh`.
