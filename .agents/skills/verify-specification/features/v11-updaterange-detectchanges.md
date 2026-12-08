# v11 UpdateRangeAsync batch change-detection suppression

Since #179, `EntityUpdateHelper.StageUpdateRange` temporarily suppresses `ChangeTracker.AutoDetectChangesEnabled` inside a `try`/`finally` block while staging `UpdateRangeAsync` batches when `AutoDetectChangesEnabled` is `true`, avoiding per-item `entry.DetectChanges()` calls (`O(N^2)` shared-principal collection-navigation scans, double change detection on `AutoSaveChanges = true`, and per-item `HashSet` allocations on detached batches) while restoring `AutoDetectChangesEnabled = true` even when staging throws (e.g. duplicate key). When `AutoDetectChangesEnabled` is already `false`, `StageUpdateRange` preserves existing per-entry `entry.DetectChanges()` behavior on passed tracked entities without scanning unrelated tracked entities or toggling the flag.

## Sub-features

- `shared-principal-deferred`: `RepositoryBase<T>.UpdateRangeAsync` (`AutoSaveChanges = false`, `AutoDetectChangesEnabled = true`) over 20 tracked `Store`s sharing a tracked `Company` triggers `0` `DetectingEntityChanges` during staging, restores `AutoDetectChangesEnabled = true`, and on `SaveChangesAsync()` scans `Company` once with minimal column SQL.
- `shared-principal-autosave`: `RepositoryBase<T>.UpdateRangeAsync` (`AutoSaveChanges = true`, `AutoDetectChangesEnabled = true`) over 50 tracked `Store`s sharing a tracked `Company` triggers `1` `DetectingAllChanges`, `1` `Company` detection (`51` entity detections total, not `151`), persists modified rows, and sends `0` SQL on an unchanged follow-up call.
- `flat-tracked-no-double-detect`: `RepositoryBase<T>.UpdateRangeAsync` (`AutoSaveChanges = true`, `AutoDetectChangesEnabled = true`) over 50 tracked `Depot`s (each with an `OwnsOne` owned entry) triggers `1` `DetectingAllChanges` and `100` `DetectingEntityChanges` (once in `SaveChangesAsync`, not `200`).
- `detached-repo-and-factory`: detached 50-item `UpdateRangeAsync` through `RepositoryBase<T>` and `ContextFactoryRepositoryBaseOfT<TEntity, TContext>` fires `1` `DetectingAllChanges`, persists all 50 roots without touching navigation rows, and preserves the detached `ComplexProperty` vs separate `OwnsOne` root-only boundary.
- `mixed-states-batch`: `AutoSaveChanges = false` batch combining tracked `Modified`, tracked `Unchanged`, tracked `Added`, and detached entities triggers `0` `DetectingEntityChanges` during staging and commits all expected mutations on `SaveChangesAsync()`.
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
