# Post-projection paging and guards

Since #182, post-projection `Skip` and `Take` on `IProjectedSpecificationBuilder<T, TResult>` are stored separately from entity `Skip` and `Take`, exposed as `ResultSkip` and `ResultTake` (defaulting to `-1`) on `ISpecification<T, TResult>` and `Specification<T, TResult>`. Post-projection `Skip` and `Take` always slice after `Select`/`SelectMany`, `Distinct`, and post-projection `OrderBy`, regardless of whether `Distinct()` or post-projection `OrderBy` is active. Pre-projection `Skip` and `Take` continue to slice entities before projection and cannot be combined with post-projection `Skip`/`Take`, `Distinct()`, post-projection `OrderBy`, or `GroupBy`. Negative `Skip`/`Take` counts throw `ArgumentOutOfRangeException` across entity, projected, and grouped builders when `condition` is `true`, and `WithProjectionOf` validates null arguments and preserves post-projection paging.

## Sub-features

Each ID is a label the driver prints.

- `stage-isolation-*`: `SelectMany(...).OrderBy(..., false).Take(2)` vs `OrderBy(..., true).Take(2)`, plain `SelectMany(...).Take(2)` and `.Skip(1).Take(2)`, pre-projection `Take(2).SelectMany(...)`, entity `OrderBy(...).Select(...).OrderBy(..., false).Take(2)`, `ResultSkip`/`ResultTake` metadata isolation from entity `Skip`/`Take`, and hand-written `ISpecification<T, TResult>` post-projection paging, across EF Core (`RepositoryBase<T>`, `DbSetExtensions`) and in memory (`Evaluate`).
- `conflicts-*`: same-stage and cross-stage duplicate `Skip`/`Take` (`DuplicateSkipException`/`DuplicateTakeException` at builder time), mixed cross-stage paging (`Skip` + `Take`), entity `Skip`/`Take` (including `Skip(0)`) with `Distinct()`, post-projection `OrderBy`, or `GroupBy` (`NotSupportedException` naming the specification type, with 0 SQL across `ListAsync`, `CountAsync`, `AnyAsync`, `PagedListAsync`, and in memory).
- `paged-rejection-*`: `PagedListAsync`, `ToPagedListAsync`, and `EvaluatePaged` reject `ResultSkip > 0` and `ResultTake >= 0` (including `ResultTake(0)`, builder and hand-written `ISpecification<T, TResult>`) with `ArgumentException` and 0 SQL / 0 enumerations, while allowing `ResultSkip(0)`.
- `negative-guards-*`: `Skip(-1)` / `Take(-1)` with `condition: true` (and default) throw `ArgumentOutOfRangeException` (`ParamName` `skip` / `take`) atomically across entity, projected, and grouped builders so a subsequent valid call succeeds; `condition: false` is a no-op that still strips ordered builders on projected and grouped stages.
- `with-projection-of-*`: `WithProjectionOf` throws `ArgumentNullException` for null `source` or `projectionSpec`, copies post-projection `ResultSkip`/`ResultTake` and duplicate guards in isolation, and fails fast with `NotSupportedException` (0 SQL) when combining entity paging with `Distinct()`, post-projection `OrderBy`, or post-projection paging.
- `describe-*`: `Specification<T, TResult>.Describe()` lists entity `Skip(n)`/`Take(n)` before `Select`/`SelectMany` and post-projection `ResultSkip(n)`/`ResultTake(n)` after `ResultOrderBy(n)`, leaving entity-only and `GroupBy(...)` descriptions unchanged.

## How to get to it (user POV)

- Call `.Skip(n)` / `.Take(n)` after `.Select(...)` / `.SelectMany(...)` to slice projected results, or before `.Select(...)` / `.SelectMany(...)` to slice entities.
- Inspect `ISpecification<T, TResult>.ResultSkip` / `ResultTake` or `spec.Describe()`.
- Compose criteria and projections with `source.WithProjectionOf(projectionSpec)`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #182 or later, and `S` is `.agents/skills/verify-specification/post-projection-paging-and-guards`.

Recipe:

```bash
C=$(verify efcore-consumer "$T" "$(basename "$T")-post-projection-paging")
verify replace-sources "$C" "$S"/efcore/*.cs
verify build "$C" 2>&1
verify run "$C"
```

`verify build` ends `build: exit 0` with `warnings: 0`. `verify run` prints `PASS` on every `stage-isolation-*`, `conflicts-*`, `paged-rejection-*`, `negative-guards-*`, `with-projection-of-*`, and `describe-*` line, then `post-projection-paging-and-guards: ALL PASS`, and exits 0.

## Gotchas

- The driver does not compile before #182 because it reads `ISpecification<T, TResult>.ResultSkip` and `ISpecification<T, TResult>.ResultTake`.
- SQL Server assertions run against `VerifySpecificationEFCoreConsumer` via `verify run`, which holds the shared `spec-sql` lock and drops the database afterwards.
