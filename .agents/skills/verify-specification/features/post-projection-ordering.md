# Staged projection builders and post-projection ordering

Since #95 (v11), `Select` and `SelectMany` on `ISpecificationBuilder<T, TResult>` validate `builder` and `selector` for `null` and return `IProjectedSpecificationBuilder<T, TResult>` (with `IOrderedProjectedSpecificationBuilder<T, TResult> : IProjectedSpecificationBuilder<T, TResult>`), mirroring `IGroupedResultSpecificationBuilder<T, TResult>` / `IOrderedGroupedResultSpecificationBuilder<T, TResult>`. Post-projection `.Distinct([condition])`, `.OrderBy`/`.OrderByDescending`/`.ThenBy`/`.ThenByDescending` (directly on `TResult`), `.Skip([condition])`, `.Take([condition])`, and `.PostProcessingAction(...)` chain in natural LINQ order after `.Select(...)` or `.SelectMany(...)`, while legacy `OrderByResult`, `OrderByResultDescending`, `ThenByResult`, `ThenByResultDescending`, and `IOrderedResultSpecificationBuilder<T, TResult>` are removed. Pre-projection `Distinct<T, TResult>`, `Skip<T, TResult>`, `Take<T, TResult>`, and `PostProcessingAction<T, TResult>` remain on `ISpecificationBuilder<T, TResult>`.

## Sub-features

- `contract-surface`: `IProjectedSpecificationBuilder<T, TResult>` (isolated from `ISpecificationBuilder<T, TResult>` and `ISpecificationBuilder<T>`) and `IOrderedProjectedSpecificationBuilder<T, TResult>` (inheriting `IProjectedSpecificationBuilder<T, TResult>`) are public alongside `IOrderedGroupedResultSpecificationBuilder<T, TResult>`; `Select`/`SelectMany` on `ISpecificationBuilder<T, TResult>` return `IProjectedSpecificationBuilder<T, TResult>`; `IOrderedResultSpecificationBuilder<T, TResult>` and `OrderByResult`/`ThenByResult` methods are removed; and pre-projection `Distinct`/`Skip`/`Take`/`PostProcessingAction` remain on `ISpecificationBuilder<T, TResult>`.
- `compile-time-isolation`: removed `OrderByResult`/`ThenByResult`/`IOrderedResultSpecificationBuilder<T, TResult>` fail to compile; pre-projection methods (`Where`, `Search`, `Include`, `Select`, `SelectMany`, `GroupBy`, entity `OrderBy`, `AsNoTracking`, `TagWith`) fail on `IProjectedSpecificationBuilder` / `IOrderedProjectedSpecificationBuilder`; `ThenBy`/`ThenByDescending` fail without post-projection `OrderBy`/`OrderByDescending` or after `.Distinct`, `.Skip`, `.Take`, or `.PostProcessingAction` on both `IOrderedProjectedSpecificationBuilder` and `IOrderedGroupedResultSpecificationBuilder`.
- `select-order-result`: natural LINQ-order `Select` (with and without `Distinct()`) chaining `OrderBy`/`OrderByDescending`/`ThenBy`/`ThenByDescending`, scalar `TResult` (`x => x`), member-initialized DTOs, conditional `Distinct(bool)`/`Skip(int, bool)`/`Take(int, bool)`, `PostProcessingAction`, pre-projection `Distinct().Select(...)` and `PostProcessingAction(...).Select(...)` compatibility, `WithProjectionOf` cloning, and deterministic SQL `ORDER BY` + `PagedListAsync`/`ToPagedListAsync` (page 1, 2, 3) across In-Memory and EF Core.
- `included-identity-projection`: identity projections (`Select(p => p).OrderBy(...)`) with explicit `Include(...)`, string `Include("Company")`, and `WithProjectionOf` composition preserve included navigations across `ListAsync` and `PagedListAsync`/`ToPagedListAsync` (page 1 and page 2) with lazy loading disabled in EF Core.
- `selectmany-order-result`: `SelectMany` (with and without `Distinct()`) with post-projection `OrderBy`/`ThenBy`, `Skip`/`Take`, and `PagedListAsync`/`ToPagedListAsync` (page 1 and page 2+) across In-Memory and EF Core.
- `grouped-post-select-order`: post-select `OrderBy`/`OrderByDescending`/`ThenBy`/`ThenByDescending` on `IGroupedResultSpecificationBuilder<T, TResult>` after 1-arg `GroupBy(...).Select(...)`, post-group `Distinct()`, and 2-arg `GroupBy(key, result)`, including `Skip(n > 0)` and `PagedListAsync`/`ToPagedListAsync` (page 1 and page 2+) across In-Memory and EF Core.
- `validation-and-conflicts`: atomic null guards on `Select`, `SelectMany`, and `IProjectedSpecificationBuilder` / `IOrderedProjectedSpecificationBuilder` methods (with inactive `null` key selectors not throwing), per-builder `IsChainDiscarded` discarding and branched-handle isolation, cross-stage duplicate `Skip`/`Take` (`DuplicateSkipException`/`DuplicateTakeException`), `DuplicateOrderChainException` (0 SQL), active entity `OrderBy` + post-projection `OrderBy` (`NotSupportedException`, 0 SQL, message referencing post-projection `OrderBy` rather than `OrderByResult`), active group `OrderBy` + post-select `OrderBy` (`NotSupportedException`, 0 SQL), and non-conflicting inactive conditional `OrderBy(..., false)`.

## How to get to it (user POV)

- Call `Query.Where(...).Select(e => ...)` or `.SelectMany(e => ...)` on a `Specification<T, TResult>` and chain `.Distinct([condition])`, `.OrderBy(r => ...)` / `.OrderByDescending(r => ...)` / `.ThenBy(r => ...)` / `.ThenByDescending(r => ...)`, `.Skip(...)`, `.Take(...)`, and `.PostProcessingAction(...)` in natural LINQ order (or after `GroupBy(...).Select(...)` / 2-arg `GroupBy(key, result)`), and execute via `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, `DbSetExtensions`, `WithSpecification`, or `Evaluate`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` of a v11 commit with #95, `B` is a tree of `$(git merge-base origin/HEAD HEAD)`, and `S` is `.agents/skills/verify-specification/post-projection-ordering`.

- **EF Core driver.** Make an EF Core consumer, replace its `.cs` files with `"$S"/efcore/*.cs`, then build and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-order-result-efcore")
  rm "$C"/*.cs && cp "$S"/efcore/*.cs "$C/"
  verify build "$C" 2>&1
  verify run "$C"
  ```

  Expected lines:

  | Label | Expected result |
  |---|---|
  | `contract-surface` | `proj=True; ordProj=True; ordGroupResult=True; selectStaged=True; legacyRemoved=True; preProjCompat=True` |
  | `select-order-result` | `select=[*P05,*P01,*P03]; surfacesMatch=True; distinctScalar=[Cat-3,Cat-2]; distinctMemMatch=True; distinctSqlOrdered=True; pagesMatch=True; composed=[Cat-1,Cat-2,Cat-3]` |
  | `included-identity-projection` | `directOk=True; stringIncludeOk=True; withProjectionOfOk=True` |
  | `selectmany-order-result` | `flatSlice=[1:Tag-A,1:Tag-A,2:Tag-C]; flatMatch=True; distinctP1=[Tag-E,Tag-D]; distinctP2=[Tag-C,Tag-B]; distMatch=True` |
  | `grouped-post-select-order` | `stagedMatch=True; distinctPagedMatch=True; shorthandPagedMatch=True` |
  | `validation-and-conflicts` | `nullAtomic=True; discard=True; dupSlice=True; dup=True; entityConflict=True; groupConflict=True; conflictSql=0; inactiveOk=True` |

- **Compile-time isolation snippet.** Copy `"$S"/compile-fail/OrderResultCompileChecks.cs` into a dedicated consumer and build it:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-order-result-compile-fail")
  cp "$S"/compile-fail/OrderResultCompileChecks.cs "$C/"
  verify build "$C" 2>&1
  ```

  Expect `build: exit 1` and a compiler error (`CS0246`, `CS1061`, `CS0411`, or `CS1929`) on all thirty-five marked lines (`LEGACY_IFACE`, `LEGACY_ORDERBYRESULT`, `LEGACY_ORDERBYRESULTDESC`, `LEGACY_THENBYRESULT`, `LEGACY_THENBYRESULTDESC`, `WHERE_AFTER_SELECT`, `SEARCH_AFTER_SELECT`, `INCLUDE_AFTER_SELECT`, `SELECT_AFTER_SELECT`, `SELECTMANY_AFTER_SELECT`, `GROUPBY_AFTER_SELECT`, `ENTITY_ORDERBY_AFTER_SELECT`, `ASNOTRACKING_AFTER_SELECT`, `TAGWITH_AFTER_SELECT`, `THENBY_WITHOUT_PROJ_ORDERBY`, `THENBYDESC_WITHOUT_PROJ_ORDERBY`, `WHERE_AFTER_ORDERED_SELECT`, `THENBY_AFTER_PROJ_DISTINCT`, `THENBYDESC_AFTER_PROJ_DISTINCT`, `THENBY_AFTER_PROJ_SKIP`, `THENBYDESC_AFTER_PROJ_SKIP`, `THENBY_AFTER_PROJ_TAKE`, `THENBYDESC_AFTER_PROJ_TAKE`, `THENBY_AFTER_PROJ_POSTPROCESSING`, `THENBYDESC_AFTER_PROJ_POSTPROCESSING`, `THENBY_WITHOUT_GROUPRESULT_ORDERBY`, `THENBYDESC_WITHOUT_GROUPRESULT_ORDERBY`, `THENBY_AFTER_GROUPRESULT_DISTINCT`, `THENBYDESC_AFTER_GROUPRESULT_DISTINCT`, `THENBY_AFTER_GROUPRESULT_SKIP`, `THENBYDESC_AFTER_GROUPRESULT_SKIP`, `THENBY_AFTER_GROUPRESULT_TAKE`, `THENBYDESC_AFTER_GROUPRESULT_TAKE`, `THENBY_AFTER_GROUPRESULT_POSTPROCESSING`, `THENBYDESC_AFTER_GROUPRESULT_POSTPROCESSING`).

- **Existing queries.** Drive the default EF Core consumer on `$B` and `$T` and `diff` their `verify run` outputs, checking both hold rows.

## Gotchas

- Remove the template's `.cs` files before copying `efcore/OrderResultDriver.cs` so there is only one top-level statements file (avoids CS8802).
- The driver creates and drops its own SQL Server database (`VerifySpecificationOrderResultEFCore`).
- Put `OrderResultCompileChecks.cs` in its own consumer so its expected compile errors do not block the runnable driver.
- Check `flatSlice` carefully: in `OrderResultDriver.cs`, the 10 tags ordered by `Priority ASC, Label DESC` are `[1:Tag-D, 1:Tag-A, 1:Tag-A, 1:Tag-A, 2:Tag-C, 2:Tag-C, 2:Tag-B, 2:Tag-B, 3:Tag-E, 3:Tag-E]`, so `Skip(2).Take(3)` yields `[1:Tag-A, 1:Tag-A, 2:Tag-C]`.
