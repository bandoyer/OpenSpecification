# Distinct specifications

Since #98, `Query.Distinct()` and `Query.Distinct(bool condition)` deduplicate results on both entity specifications (`Specification<T>`) and `Select`/`SelectMany` projection specifications (`Specification<T, TResult>`) across In-Memory and EF Core. Since #84, `ISpecification<T>` declares `bool IsDistinct` and the 10.x side-interface `IDistinctSpecification` is gone; `IReadRepositoryBase<T>` has no `Distinct` member.

## Sub-features

- `contract-surface`: no `IDistinctSpecification` type exists; `Specification<T>.IsDistinct` and `DistinctEvaluator` (`AppliesTo(SpecificationEvaluationStage.CriteriaOnly) == true`) are public; `ISpecification<T>` declares `bool IsDistinct`, `ISpecification<T, TResult>` inherits it without redeclaring, and `IReadRepositoryBase<T>` has no `Distinct` member.
- `inmemory-value-types`: `Distinct()` and `Distinct(bool condition)` run unconstrained on `Specification<int>` in memory (`Distinct(false)` leaves duplicates intact and does not clear an earlier `Distinct(true)`).
- `entity-distinct`: Entity `Distinct()` runs after `Where`/`Search` and before `Include`/`OrderBy`/`Skip`/`Take` across `ListAsync`, `CountAsync`, `AnyAsync`, `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `AsAsyncEnumerable` (EF Core), `WithSpecification`, `PagedListAsync`, and `ToPagedListAsync`.
- `projection-select-distinct`: Projection `Select` + `Distinct()` deduplicates projected values, applies `Skip`/`Take` after `Distinct()` (omitting `Skip(0)` on `IQueryable`), and applies `PostProcessingAction` last on list-returning methods only.
- `projection-selectmany-distinct`: Projection `SelectMany` + `Distinct()` deduplicates flattened projected values, applies `Skip`/`Take` after `Distinct()`, and applies `PostProcessingAction` last on list-returning methods.
- `conflict-orderby-distinct`: Combining entity `OrderBy`/`OrderByDescending` with projection `Distinct()` throws `NotSupportedException` across In-Memory and EF Core without sending SQL.
- `upcast-criteria-only`: Upcast `CountAsync`/`AnyAsync((ISpecification<T>)distinctProjectionSpec)` counts entities without emitting `SELECT DISTINCT` in SQL, `IsSatisfiedBy` checks entity predicates only, and `WithProjectionOf` sets `IsDistinct` from `projectionSpec.IsDistinct`.
- `paged-distinct-select` / `paged-distinct-selectmany` (EF Core): `PagedListAsync` / `ToPagedListAsync` counts and pages distinct `Select` and `SelectMany` projections (including past one page, clamping out-of-range pages, preserving custom `ApplySpecification` overrides, ignoring `PostProcessingAction`, and rejecting `Skip`/`Take` with `ArgumentException` before sending SQL).
- `paged-distinct-positional-select` / `paged-distinct-positional-selectmany-groupby` (EF Core, since #94): `PagedListAsync` / `ToPagedListAsync` counts and pages distinct positional-record projections across `Select` (with duplicates, `NULL`s, clamped out-of-range page, empty query, custom `ApplySpecification`, `ContextFactoryRepositoryBaseOfT`, and `DbSet.ToPagedListAsync`), `SelectMany`, and `GroupBy` + `Distinct()` on EF Core 10 (via targeted `GroupBy(x => x).CountAsync()` fallback) and EF Core 11 (natively).
- `paged-distinct-nonparam-regressions` (EF Core, since #94): `PagedListAsync` / `ToPagedListAsync` keeps non-parameterized `Distinct()` projections (`OwnsOne` owned entities, anonymous types containing a navigation entity, member-initialized DTOs, nullable scalars) on `.Distinct().CountAsync()` without regressing.
- `paged-distinct-positional-failures` (EF Core, since #94): paging a distinct positional record embedding a navigation entity succeeds natively on EF Core 11 and rethrows the original `InvalidOperationException` with `0` SQL commands on EF Core 10; an untranslatable predicate on a distinct positional record rethrows the original `InvalidOperationException` (not a `GroupBy` error) with `0` SQL commands on both EF Core 10 and 11; a disposed `DbContext` throws `ObjectDisposedException` without invoking the fallback; `Skip`/`Take` throws `ArgumentException` with `0` SQL commands.

## How to get to it (user POV)

- Call `Query.Distinct()` or `Query.Distinct(condition)` on a `Specification<T>` or `Specification<T, TResult>`, and run it through `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, `DbSetExtensions`, `WithSpecification`, or `Specification<T>.Evaluate`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at v11 (#126+ and #127+, containing #98), `B` is a tree of `$(git merge-base origin/HEAD HEAD)`, and `S` is `.agents/skills/verify-specification/distinct`.

- **EF Core driver.** Make an EF Core consumer, replace its `.cs` files with `"$S"/efcore/*.cs`, then build and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-distinct-efcore")
  verify replace-sources "$C" "$S"/efcore/*.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  Expected lines:

  | Label | Expected result |
  |---|---|
  | `contract-surface` | `sideInterfaceRemoved=True; prop=True; evalPublic=True; evalCriteria=True; onInterface=True` |
  | `inmemory-value-types` | `distinct=[1,2,3]; condFalse=[1,1,2]; sticky=[1,2]` |
  | `entity-distinct` | `list=[P02(Alpha),P03(Alpha)]; count=9; any=True; first=P02; single=P01; stream=[P02,P03]; withSpecCount=2; repoPage=[P07]/3; dbSetPage=[P01,P02]/3` |
  | `projection-select-distinct` | `repoCount=2; postPrefix=True; dbSetMatch=True; firstNoPost=True; single=Cat-1; streamNoPost=True; skipZero=[Cat-1,Cat-2,Cat-3,Cat-4]; skipZeroHasOffset=False; withSpecCount=4; memCount=2` |
  | `projection-selectmany-distinct` | `all=[Tag-A,Tag-B,Tag-C,Tag-D,Tag-E]; slicedCount=2; slicedPost=True; withSpecCount=5; memAll=[Tag-A,Tag-B,Tag-C,Tag-D,Tag-E]; memSlicedCount=2` |
  | `conflict-orderby-distinct` | `mem=True; repoSelect=True; repoSelectMany=True; dbSet=True; sqlCommands=0` |
  | `upcast-criteria-only` | `count=6; any=True; sqlHasDistinct=False; isSatisfiedBy=True; withProjFalseToTrue=True; withProjTrueToFalse=False` |
  | `paged-distinct-select` | `p1=2/6/tp3; p2=2/p2; p99=p3/2; factoryTotal=6; dbSetTotal=6; tenantTotal=4/tp2; noPost=True; skipRejected=True; skipSql=0` |
  | `paged-distinct-selectmany` | `p1=2/5/tp3; p2=2; p3=1/hasNext=False; factoryTotal=5; dbSetP3=1/5` |
  | `paged-distinct-positional-select` | `p1=3/7/tp3; p2=3/p2; p99=p3/1; empty=0/0; factoryTotal=7; dbSetP2=3/7; tenantTotal=4/tp2` |
  | `paged-distinct-positional-selectmany-groupby` | `smP1=3/8/tp3; smP2=3; smP3=2/hasNext=False; smFactory=8; smDbSet=2/8; gbP1=2/3/tp2; gbP2=1/hasNext=False; gbFactory=3; gbDbSet=1/3` |
  | `paged-distinct-nonparam-regressions` | `owned=2/9; anonEntity=3/7; initDto=3/7; scalarNull=3/5` |
  | `paged-distinct-positional-failures` | `entityInPosOk=True; untranslatableOriginal=True; untranslatableSql=0; disposed=True; disposedSql=0; skipRejected=True; skipSql=0` |

- **Existing queries.** Drive the default EF Core consumer on `$B` and `$T` and `diff` their `verify run` outputs, checking both hold rows.

## Gotchas

- Remove the template's `.cs` files before copying `efcore/DistinctDriver.cs` so there is only one top-level statements file (avoids CS8802).
- The driver creates and drops its own SQL Server database (`VerifySpecificationDistinctEFCore`).
