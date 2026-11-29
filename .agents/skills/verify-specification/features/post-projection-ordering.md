# Post-projection ordering

Since #93, `OrderByResult`, `OrderByResultDescending`, `ThenByResult`, and `ThenByResultDescending` on `ISpecificationBuilder<T, TResult>` (plus `OrderBy`, `OrderByDescending`, `ThenBy`, and `ThenByDescending` on `IGroupedResultSpecificationBuilder<T, TResult>`) order projected `TResult` rows after `Select`/`SelectMany` (or grouped `Select`) and after `Distinct()` and before `Skip`/`Take` across In-Memory, EF Core, and EF6 without modifying `ISpecification<T>`, `ISpecification<T, TResult>`, `IReadRepositoryBase<T>`, or `void` `Select`/`SelectMany`.

## Sub-features

- `contract-surface`: `IOrderedResultSpecificationBuilder<T, TResult>` (inheriting `ISpecificationBuilder<T, TResult>`) and `IOrderedGroupedResultSpecificationBuilder<T, TResult>` (inheriting `IGroupedResultSpecificationBuilder<T, TResult>`) are public; `ISpecification<T>`, `ISpecification<T, TResult>`, `IReadRepositoryBase<T>`, and `void` `Select`/`SelectMany` remain unchanged.
- `compile-time-isolation`: `OrderByResult`/`OrderByResultDescending` fail to compile on `Specification<T>`; `ThenByResult`/`ThenByResultDescending` fail without `OrderByResult`/`OrderByResultDescending` or after `.Where`, `.Distinct`, `.Skip`, or `.Take`; and `ThenBy`/`ThenByDescending` fail on `IGroupedResultSpecificationBuilder<T, TResult>` without post-select `OrderBy`/`OrderByDescending` or after `.Distinct`, `.Skip`, `.Take`, `.PostProcessingAction`, `.EnableCache`, or `.WithCacheKey`.
- `select-order-result`: `Select` (with and without `Distinct()`) with `OrderByResult`/`OrderByResultDescending`/`ThenByResult`/`ThenByResultDescending`, scalar `TResult` (`x => x`), member-initialized DTOs, `Skip`/`Take` after projection/`DISTINCT`/ordering, `PostProcessingAction`, `WithProjectionOf` cloning, and deterministic SQL `ORDER BY` + `PagedListAsync`/`ToPagedListAsync` (page 1 and page 2+) across In-Memory, EF Core, and EF6.
- `included-identity-projection`: identity projections (`Select(p => p)`) with explicit `Include(...)`, string `Include("Company")`, and `WithProjectionOf` composition + `OrderByResult` preserve included navigations across `ListAsync` and `PagedListAsync`/`ToPagedListAsync` (page 1 and page 2) with lazy loading disabled in EF Core and EF6.
- `selectmany-order-result`: `SelectMany` (with and without `Distinct()`) with `OrderByResult`/`ThenByResult`, `Skip`/`Take`, and `PagedListAsync`/`ToPagedListAsync` (page 1 and page 2+) across In-Memory, EF Core, and EF6.
- `grouped-post-select-order`: post-select `OrderBy`/`OrderByDescending`/`ThenBy`/`ThenByDescending` on `IGroupedResultSpecificationBuilder<T, TResult>` after 1-arg `GroupBy(...).Select(...)`, post-group `Distinct()`, and 2-arg `GroupBy(key, result)`, plus shared `Query.OrderByResult(...)` before `GroupBy`, including `Skip(n > 0)` and `PagedListAsync`/`ToPagedListAsync` (page 1 and page 2+) across In-Memory, EF Core, and EF6.
- `validation-and-conflicts`: null guards (atomic non-mutation), per-builder `IsChainDiscarded` discarding, `DuplicateOrderChainException` (0 SQL), active entity `OrderBy` + active `OrderByResult` (`NotSupportedException`, 0 SQL), active group `OrderBy` + active post-select `OrderBy` (`NotSupportedException`, 0 SQL), and non-conflicting inactive conditional `OrderBy(..., false)` / `OrderByResult(..., false)`.
- `ef6-unordered-paging-refused` (EF6): `PagedListAsync`/`ToPagedListAsync` still fails fast with `NotSupportedException` (0 SQL, page 1 and page 2) for unordered `SelectMany`, unordered `Distinct()` projections, unordered `GroupBy`, and unordered `GroupBy` + `Distinct()` (including when post-projection ordering has `condition: false`).

## How to get to it (user POV)

- Call `Query.OrderByResult(r => ...)` / `OrderByResultDescending(r => ...)` (and chained `.ThenByResult(...)` / `.ThenByResultDescending(...)`) on a `Specification<T, TResult>` with `Select` or `SelectMany`, or call `.OrderBy(r => ...)` / `.OrderByDescending(r => ...)` (and `.ThenBy(...)` / `.ThenByDescending(...)`) on `IGroupedResultSpecificationBuilder<T, TResult>` after `GroupBy(...).Select(...)` or 2-arg `GroupBy(key, result)`, and execute via `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, `DbSetExtensions`, `WithSpecification`, or `Evaluate`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` of a commit with #93, `B` is a tree of `$(git merge-base origin/HEAD HEAD)`, and `S` is `.agents/skills/verify-specification/post-projection-ordering`.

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
  | `contract-surface` | `ordResult=True; ordGroupResult=True; ifacesUntouched=True; selectVoid=True` |
  | `select-order-result` | `select=[*P05,*P01,*P03]; surfacesMatch=True; distinctScalar=[Cat-3,Cat-2]; distinctMemMatch=True; distinctSqlOrdered=True; pagesMatch=True; composed=[Cat-1,Cat-2,Cat-3]` |
  | `included-identity-projection` | `directOk=True; stringIncludeOk=True; withProjectionOfOk=True` |
  | `selectmany-order-result` | `flatSlice=[1:Tag-A,1:Tag-A,2:Tag-C]; flatMatch=True; distinctP1=[Tag-E,Tag-D]; distinctP2=[Tag-C,Tag-B]; distMatch=True` |
  | `grouped-post-select-order` | `stagedMatch=True; distinctPagedMatch=True; shorthandPagedMatch=True; sharedMatch=True` |
  | `validation-and-conflicts` | `nullAtomic=True; discard=True; dup=True; entityConflict=True; groupConflict=True; conflictSql=0; inactiveOk=True` |

- **EF6 driver.** Same with `verify consumer` and `"$S"/ef6/*.cs`:

  ```bash
  C=$(verify consumer "$T" "$(basename "$T")-order-result-ef6")
  rm "$C"/*.cs && cp "$S"/ef6/*.cs "$C/"
  verify build "$C" 2>&1
  verify run "$C"
  ```

  Expected lines:

  | Label | Expected result |
  |---|---|
  | `contract-surface` | `ordResult=True; ordGroupResult=True; ifacesUntouched=True; selectVoid=True` |
  | `select-order-result` | `select=[*P05,*P01,*P03]; surfacesMatch=True; distinctScalar=[Cat-3,Cat-2]; distinctMemMatch=True; distinctSqlOrdered=True; pagesMatch=True; composed=[Cat-1,Cat-2,Cat-3]` |
  | `included-identity-projection` | `directOk=True; stringIncludeOk=True; withProjectionOfOk=True` |
  | `selectmany-order-result` | `flatSlice=[1:Tag-A,1:Tag-A,2:Tag-C]; flatMatch=True; distinctP1=[Tag-E,Tag-D]; distinctP2=[Tag-C,Tag-B]; distMatch=True` |
  | `grouped-post-select-order` | `stagedMatch=True; distinctPagedMatch=True; shorthandPagedMatch=True; sharedMatch=True` |
  | `validation-and-conflicts` | `nullAtomic=True; discard=True; dup=True; entityConflict=True; groupConflict=True; conflictSql=0; inactiveOk=True` |
  | `ef6-unordered-paging-refused` | `selectMany=True; distinct=True; group=True; groupDistinct=True; sqlCommands=0` |

- **Compile-time isolation snippet.** Copy `"$S"/compile-fail/OrderResultCompileChecks.cs` into a dedicated consumer and build it:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-order-result-compile-fail")
  cp "$S"/compile-fail/OrderResultCompileChecks.cs "$C/"
  verify build "$C" 2>&1
  ```

  Expect `build: exit 1` and a compiler error on all sixteen marked lines (`ORDERBYRESULT_ON_ENTITY`, `ORDERBYRESULTDESC_ON_ENTITY`, `THENBYRESULT_WITHOUT_ORDERBYRESULT`, `THENBYRESULTDESC_WITHOUT_ORDERBYRESULT`, `THENBYRESULT_AFTER_WHERE`, `THENBYRESULT_AFTER_DISTINCT`, `THENBYRESULT_AFTER_SKIP`, `THENBYRESULT_AFTER_TAKE`, `THENBY_WITHOUT_GROUPRESULT_ORDERBY`, `THENBYDESC_WITHOUT_GROUPRESULT_ORDERBY`, `THENBY_AFTER_GROUPRESULT_DISTINCT`, `THENBY_AFTER_GROUPRESULT_SKIP`, `THENBY_AFTER_GROUPRESULT_TAKE`, `THENBY_AFTER_GROUPRESULT_POSTPROCESSING`, `THENBY_AFTER_GROUPRESULT_ENABLECACHE`, `THENBY_AFTER_GROUPRESULT_WITHCACHEKEY`).

- **Existing queries.** Drive the default EF Core and EF6 consumers on `$B` and `$T` and `diff` each pair of `verify run` outputs, checking both hold rows.

## Gotchas

- Remove the template's `.cs` files before copying `efcore/OrderResultDriver.cs` or `ef6/OrderResultDriver.cs` so there is only one top-level statements file (avoids CS8802).
- Each driver creates and drops its own SQL Server database (`VerifySpecificationOrderResultEFCore` or `VerifySpecificationOrderResultEF6`).
- Put `OrderResultCompileChecks.cs` in its own consumer so its expected compile errors do not block the runnable drivers.
- Check `flatSlice` carefully: in `OrderResultDriver.cs`, the 10 tags ordered by `Priority ASC, Label DESC` are `[1:Tag-D, 1:Tag-A, 1:Tag-A, 1:Tag-A, 2:Tag-C, 2:Tag-C, 2:Tag-B, 2:Tag-B, 3:Tag-E, 3:Tag-E]`, so `Skip(2).Take(3)` yields `[1:Tag-A, 1:Tag-A, 2:Tag-C]`.
