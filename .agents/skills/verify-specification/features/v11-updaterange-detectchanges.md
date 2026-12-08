# v11 UpdateRangeAsync batch change-detection suppression

Since #179, `EntityUpdateHelper.StageUpdateRange` uses a homogeneous-batch fast path for multi-entity `UpdateRangeAsync` batches (`entities.Count > 1`) when `ChangeTracker.AutoDetectChangesEnabled` is `true`: all-detached batches (and leading detached prefixes) are staged root-only (`entry.State = EntityState.Modified`) under `AutoDetectChangesEnabled = false` inside a `try`/`finally` block with zero `DetectChanges()` calls and zero per-item `HashSet` allocations; all-tracked batches restore `AutoDetectChangesEnabled = true` and call `ChangeTracker.DetectChanges()` once; and mixed tracked/detached batches fall back to exact per-item `StageUpdate`. This eliminates `O(N^2)` shared-principal collection-navigation scans while preserving root-only detached semantics (even when tracked entities precede a detached batch root reachable from a tracked navigation), call-time change detection (including `Added` parents), linear interleaved mixed-batch scaling, `AutoDetectChangesEnabled = false` per-entry detection, and exception safety.

## Sub-features

- `shared-principal-deferred`: `RepositoryBase<T>.UpdateRangeAsync` (`AutoSaveChanges = false`, `AutoDetectChangesEnabled = true`) over 20 tracked `Store`s sharing a tracked `Company` triggers `1` `DetectingAllChanges` and `1` `Company` detection (`21` entity detections) during staging, marks a held `EntityEntry.State == Modified`, restores `AutoDetectChangesEnabled = true`, and emits minimal column SQL on `SaveChangesAsync()`.
- `shared-principal-autosave`: `RepositoryBase<T>.UpdateRangeAsync` (`AutoSaveChanges = true`, `AutoDetectChangesEnabled = true`) over 50 tracked `Store`s sharing a tracked `Company` triggers `2` `DetectingAllChanges` and `2` `Company` detections (`102` entity detections total, down from `51` `Company` detections / `151` total on `main`), persists modified rows, and sends `0` SQL on an unchanged follow-up call.
- `flat-tracked-batch-detect`: `RepositoryBase<T>.UpdateRangeAsync` (`AutoSaveChanges = true`, `AutoDetectChangesEnabled = true`) over 50 tracked `Depot`s (each with an `OwnsOne` owned entry) triggers `2` `DetectingAllChanges` (`200` entity detections across the all-tracked pass + `SaveChangesAsync`, with zero per-item `entry.DetectChanges()` calls; baseline fired `50` per-item root detections + `100` in `SaveChangesAsync` = `150`).
- `detached-repo-and-factory`: detached 50-item `UpdateRangeAsync` through `RepositoryBase<T>` and `ContextFactoryRepositoryBaseOfT<TEntity, TContext>` fires `1` `DetectingAllChanges` (`SaveChangesAsync` only — zero upfront `DetectChanges()` during staging), persists all 50 roots without touching navigation rows, and preserves the detached `ComplexProperty` vs separate `OwnsOne` root-only boundary.
- `mixed-states-batch`: `AutoSaveChanges = false` mixed batch combining tracked `Modified`, tracked `Unchanged`, tracked `Added`, and detached entities falls back to per-item `StageUpdate` (`0` `DetectingAllChanges`, `3` tracked entity detections) during staging, marks the held modified entry `Modified`, and commits all expected mutations on `SaveChangesAsync()`.
- `mixed-reparenting-preserved`: assigning a tracked child's parent navigation to parent `2` and passing `[child, detachedFormerParent1]` to `UpdateRangeAsync` detects the tracked child's reparenting before attaching parent `1`, persisting `ParentId = 2` and the detached parent's update.
- `detached-reachable-grandchild-protected`: passing a detached root reachable from a tracked parent's collection (`parent.Children.Add(detached)`) alongside a stale detached grandchild (`detached.Children`) stages detached roots without triggering global `DetectChanges()`—both in all-detached batches and when 2+ tracked roots precede the detached root (`[tracked1, tracked2, detached]`)—leaving the grandchild `"protected"`.
- `detached-new-parent-before-tracked-child`: passing `[detachedNewParent2, trackedChild]` and `[tracked4, tracked5, detachedNewParent2, trackedChild]` (client-set keys) stages `detachedNewParent2` as `Modified` before detecting `trackedChild`, writing `2` updates with zero duplicate-key insert error.
- `added-parent-new-child-detected`: passing `[addedParent, newChild]` or `[addedParent, detachedExisting]` (with `AutoDetectChangesEnabled` disabled before `SaveChangesAsync()`) detects `addedParent` at call time so `newChild` is tracked as `Added` and persisted.
- `interleaved-mixed-linear`: repeating `[tracked, tracked, detached] × 50` (150 flat nodes) runs `0` `DetectingAllChanges` and `100` entity detections (linear, matching baseline).
- `deferred-disable-autodetect-persists`: staging a mutated tracked entity in a single-item or multi-item `AutoSaveChanges = false` `UpdateRangeAsync` with `AutoDetectChangesEnabled = true` marks the held `EntityEntry.State == Modified` at call time and persists the update even if `AutoDetectChangesEnabled` is set to `false` before `SaveChangesAsync()`.
- `auto-detect-false-preserved`: `AutoDetectChangesEnabled = false` keeps `AutoDetectChangesEnabled == false` with `0` `DetectingAllChanges`, runs `entry.DetectChanges()` only on passed tracked entities (`2` detections), and leaves an unrelated mutated tracked entity `Unchanged` and unsaved.
- `duplicate-key-restores-flag`: duplicate-key `InvalidOperationException` mid-staging restores `AutoDetectChangesEnabled` to `true` when it started `true`, leaves it `false` when it started `false`, and executes `0` SQL.
- `null-element-eager`: `[validDetached, null!]` throws `ArgumentNullException` eagerly across both repositories with `0` SQL, `0` factory contexts created, and `AutoDetectChangesEnabled` untouched.
- `multi-tfm-and-packed`: `verify warnings` on `OpenSpecification.EntityFrameworkCore` (`net10.0` and `net11.0`) reports `0` warnings and packed `net10.0`/`net11.0` consumers build and pass.

## How to get to it (user POV)

- Call `await repository.UpdateRangeAsync(entities, cancellationToken)` on `RepositoryBase<T>` (with `AutoSaveChanges` `true` or `false`) or `ContextFactoryRepositoryBaseOfT<TEntity, TContext>` with `ChangeTracker.AutoDetectChangesEnabled` either `true` (default) or `false`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` containing #179, and `S` is `.agents/skills/verify-specification/updaterange-detectchanges`.

- **EF Core self-checking driver (`net11.0`).** Replace an EF Core consumer's `.cs` files with `"$S"/efcore/UpdateRangeDetectChangesDriver.cs`, build (0 warnings, `build: exit 0`), and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-updaterange-detectchanges-net11")
  verify replace-sources "$C" "$S"/efcore/UpdateRangeDetectChangesDriver.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `UpdateRangeDetectChangesDriver.cs` asserts every check internally and exits `0` only when all checks pass and prints `ALL CHECKS PASSED`.

- **Multi-TFM warnings and packed `net10.0` / `net11.0` consumers.** Pack the tree, check warnings on `OpenSpecification.EntityFrameworkCore` across `net10.0` and `net11.0`, and drive packed consumers:

  ```bash
  verify pack "$T"
  .agents/skills/verify-specification/tests/warnings.sh
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"

  for fw in net10.0 net11.0; do
    CP=$(verify efcore-consumer --package --framework "$fw" "$T" "$(basename "$T")-updaterange-detectchanges-pkg-$fw")
    verify replace-sources "$CP" "$S"/efcore/UpdateRangeDetectChangesDriver.cs
    verify build "$CP" 2>&1
    verify run "$CP"
  done
  ```

  `verify warnings` reports 0 warnings across `net10.0` and `net11.0`, and both packed consumers finish with `build: exit 0` and `verify run` exit `0` (`ALL CHECKS PASSED`).

## Gotchas

- `UpdateRangeDetectChangesDriver.cs` uses its own database (`VerifySpecificationUpdateRangeDetectChangesEFCore`) and drops it in `finally`.
- Run `verify pack "$T"` before `--package` consumers.
