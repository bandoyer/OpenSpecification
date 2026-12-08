# Post-projection paging and guards

Since #182, post-projection `Skip` and `Take` on `IProjectedSpecificationBuilder<T, TResult>` are stored separately from entity `Skip` and `Take`, exposed as `ResultSkip` and `ResultTake` (defaulting to `-1`) on `ISpecification<T, TResult>` and `Specification<T, TResult>`. Post-projection `Skip` and `Take` always slice after `Select`/`SelectMany`, `Distinct`, and post-projection `OrderBy`, regardless of whether `Distinct()` or post-projection `OrderBy` is active. Pre-projection `Skip` and `Take` continue to slice entities before projection and cannot be combined with post-projection `Skip`/`Take`, `Distinct()`, post-projection `OrderBy`, or `GroupBy`. Negative `Skip`/`Take` counts throw `ArgumentOutOfRangeException` across entity, projected, and grouped builders when `condition` is `true`, and `WithProjectionOf` validates null arguments and preserves post-projection paging.

## Sub-features

Case definitions and the full entry-point conflict/paging matrices live in `post-projection-paging-and-guards/efcore/PostProjectionPagingDriver.cs`:

- Stage isolation between post-projection `ResultSkip`/`ResultTake` and entity `Skip`/`Take` (including conditional post-projection `OrderBy(..., false).Take(n)`, entity `OrderBy` + post-projection `Take(n)`, and hand-written `ISpecification<T, TResult>`).
- Builder duplicate guards (`DuplicateSkipException`/`DuplicateTakeException`) and evaluation conflict matrix (`NotSupportedException` with 0 SQL and 0 source enumerations across every List, Count, Any, and Paged entry point for EF Core `RepositoryBase<T>`, `DbSetExtensions`, `ContextFactoryRepositoryBaseOfT`, in-memory `Evaluate`/`EvaluatePaged`, and `InMemoryRepository<T>`).
- Paged query rejection of `ResultSkip > 0` and `ResultTake >= 0` (`ArgumentException` with 0 SQL and 0 enumerations across all paged entry points, while `ResultSkip(0)` succeeds).
- Atomic negative `Skip`/`Take` `ArgumentOutOfRangeException` guards and `condition: false` no-op/stripping across entity, projected, and grouped builders.
- `WithProjectionOf` null guards, isolated `ResultSkip`/`ResultTake` and duplicate-guard copying, and conflict fail-fast.
- `Specification<T, TResult>.Describe()` stage ordering (`Skip`/`Take` before `Select`/`SelectMany`, `ResultSkip`/`ResultTake` after `ResultOrderBy`).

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

`verify build` ends `build: exit 0` with `warnings: 0`. `PostProjectionPagingDriver.cs` asserts every check and matrix cell internally, prints `post-projection-paging-and-guards: ALL PASS` with exit `0` when all pass, and exits `1` naming every failing case and entry point on any regression.

## Gotchas

- The driver does not compile before #182 because it reads `ISpecification<T, TResult>.ResultSkip` and `ISpecification<T, TResult>.ResultTake`.
- SQL Server assertions run against `VerifySpecificationEFCoreConsumer` via `verify run`, which holds the shared `spec-sql` lock and drops the database afterwards.
