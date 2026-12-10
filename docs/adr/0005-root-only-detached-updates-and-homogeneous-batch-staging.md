# Update detached entities root-only and fast-path only homogeneous update batches

`UpdateAsync` and `UpdateRangeAsync` never call whole-graph `DbSet.Update`/`UpdateRange`. Already-tracked entities keep their `ChangeTracker` state so only modified properties generate SQL; detached entities mark only the root `EntityState.Modified` without attaching or overwriting navigation properties or separate `OwnsOne` graphs. In `UpdateRangeAsync`, when `AutoDetectChangesEnabled` is enabled, only homogeneous batches take the fast path (all-detached roots staged with `AutoDetectChangesEnabled = false`, or all-tracked batches followed by one global `DetectChanges()`), while mixed tracked-and-detached batches fall back to per-item staging.

## Considered Options

- **Call `DbSet.Update` / `DbSet.UpdateRange`**: silently overwrites unmodified related rows and owned graphs on detached updates and marks unchanged tracked properties as modified.
- **Run global `ChangeTracker.DetectChanges()` once up front or between contiguous tracked runs in mixed batches**: corrupts real mixed batches. Running `DetectChanges()` before staging a trailing detached root lets EF Core discover that detached root through an existing tracked navigation and run whole-graph attach, overwriting stale grandchildren or triggering duplicate-key inserts; running it after every tracked sub-run degrades interleaved batches to O(N²).
- **Homogeneous-batch fast path with per-item mixed fallback (chosen)**: eliminates O(N²) shared-principal change-detection scans on normal homogeneous batches without violating reparenting or detached-root isolation on mixed batches.

## Consequences

- To update related entities or `OwnsOne` navigations, callers load the aggregate tracked, mutate it, and save.
- Do not reintroduce a global `DetectChanges()` pass before unstaged detached items in `EntityUpdateHelper.StageUpdateRange`.
- Mixed tracked-and-detached batches intentionally keep per-item staging instead of the homogeneous fast path.
