# Grouped projections (GroupBy)

Since #99, #100, #101, and #96, `Query.GroupBy(keySelector)` and the 2-argument shorthand `Query.GroupBy(keySelector, resultSelector)` on `Specification<T, TResult>` execute grouped aggregate projections with optional `Having(...)` filtering, strongly typed post-group `OrderBy`/`OrderByDescending`/`ThenBy`/`ThenByDescending` ordering, group-level `Skip`/`Take`, post-group `Distinct()`, and grouped `PagedListAsync`/`ToPagedListAsync` across In-Memory, EF Core, and EF6 via isolated fluent staged builders (`IGroupedSpecificationBuilder<T, TKey, TResult>`, `IOrderedGroupedSpecificationBuilder<T, TKey, TResult>`, and `IGroupedResultSpecificationBuilder<T, TResult>`) without modifying `ISpecification<T>`, `ISpecification<T, TResult>`, or `IReadRepositoryBase<T>`.

## Sub-features

- `contract-surface`: `IGroupedSpecificationBuilder<T, TKey, TResult>`, `IOrderedGroupedSpecificationBuilder<T, TKey, TResult>` (inheriting `IGroupedSpecificationBuilder<T, TKey, TResult>`), `IGroupedResultSpecificationBuilder<T, TResult>`, and `DuplicateGroupByException` are public and isolated from `ISpecificationBuilder<T, TResult>`; `ISpecification<T>`, `ISpecification<T, TResult>`, `IReadRepositoryBase<T>`, and `void` `Select`/`SelectMany` are unchanged.
- `compile-time-isolation`: 1-arg and 2-arg `Query.GroupBy(...)` fail to compile on `Specification<T>`, entity clauses (`Where`, `Include`, `OrderBy(T)`, `Select(T)`) fail to compile on `IGroupedSpecificationBuilder` and `IOrderedGroupedSpecificationBuilder`, `ThenBy`/`ThenByDescending` fail to compile without `OrderBy`/`OrderByDescending` or after `.Having(...)`, `.Skip(...)`, or `.Take(...)`, `Distinct()` fails to compile on `IGroupedSpecificationBuilder` and `IOrderedGroupedSpecificationBuilder`, and `.Having(...)`, grouped `.OrderBy(...)`, and a second `.Select(...)` fail to compile on `IGroupedResultSpecificationBuilder` (including the result of 2-arg `GroupBy`).
- `groupby-single-and-composite`: single-key, anonymous composite-key, and member-initialized record/DTO composite-key projections with `Count`, `Sum`, `Min`, `Max`, `Average`, pre-group `Where`/`Search`/EF query-shaping flags, and empty input sequences (including constant keys) execute across In-Memory, EF Core, and EF6 via `ListAsync`, `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `AsAsyncEnumerable` (EF Core), `WithSpecification`, `ToListAsync`, `ToEnumerableAsync`, and `Evaluate`.
- `groupby-shorthand`: 2-argument `Query.GroupBy(keySelector, resultSelector)` returns `IGroupedResultSpecificationBuilder<T, TResult>` directly with zero overload ambiguity alongside 1-arg `GroupBy`, supports single-key and composite-key projections, post-projection `.Distinct()`, `.Skip(...)`/`.Take(...)` (including `Skip(n > 0)` in In-Memory and EF Core, while EF6 supports `Skip(0)` and `Take` and throws `NotSupportedException` with 0 SQL on unordered `Skip(n > 0)`), `.PostProcessingAction(...)`, `.EnableCache(...)`, `.WithCacheKey(...)`, `WithProjectionOf`, and EF Core `PagedListAsync`/`ToPagedListAsync`; validates null `builder`/`keySelector`/`resultSelector` atomically without mutating `GroupByPlan`; throws `DuplicateGroupByException` on duplicate calls (2-arg/2-arg, 1-arg/2-arg, 2-arg/1-arg) without mutating the first plan; and fails fast with 0 SQL on entity `Select`/`SelectMany` (`ConcurrentSelectorsException`), pre-group entity `OrderBy`/`Skip`/`Take` (`NotSupportedException`), and EF6 unordered `PagedListAsync` (`NotSupportedException`), while ignoring pre-group `Include`/`IncludeString`.
- `having-and-ordering`: multiple `Having` predicates combine with AND semantics (before or after group `OrderBy`, with `Having(..., false)` as a no-op); strongly typed `OrderBy`/`OrderByDescending`/`ThenBy`/`ThenByDescending` (including conditional overloads) sort by group key, composite key members, and unprojected value-type aggregates (`Count`, `Sum`, `Max`, `Average`) with zero boxing exceptions across In-Memory, EF Core, and EF6; per-builder `IsChainDiscarded` isolates discarded chains and nested `ThenBy(..., false)` chains while keeping saved handles active; two active primary order chains throw `DuplicateOrderChainException` with 0 SQL; null active arguments throw `ArgumentNullException`; and `WithProjectionOf` clones `Having` and order steps without state leakage.
- `skip-take-distinct-paging`: group-level `Skip(int [, bool condition])` and `Take(int [, bool condition])` work pre- and post-`.Select(...)` (`Skip(0)` omitted in SQL; `Take(0)` returns empty; duplicate active group `Skip`/`Take` across either stage throws `DuplicateSkipException`/`DuplicateTakeException`; null `builder` throws `ArgumentNullException`); post-group `.Distinct([bool condition])` and pre-`GroupBy` `Query.Distinct()` deduplicate projected results before group `Skip`/`Take`; active group `OrderBy` + `Distinct()` throws `NotSupportedException` with 0 SQL (inactive `OrderBy(..., false)` succeeds); `EnsurePageable` rejects group `Skip > 0 || Take >= 0` with `ArgumentException` (`paramName: "specification"`, 0 SQL) while `Skip(0)` stays pageable; EF Core `PagedListAsync`/`ToPagedListAsync` accurately counts and pages ordered, unordered, `Having`-filtered, empty, clamped, custom `PaginationSettings`, custom `ApplySpecification`, and post-group `Distinct` grouped specs (ignoring `PostProcessingAction`); EF6 `PagedListAsync`/`ToPagedListAsync` accurately counts and pages ordered non-`Distinct` grouped specs on page 1 and page 2+ (ignoring `PostProcessingAction`, respecting `Having`, custom `PaginationSettings`, and custom `ApplySpecification`) and fails fast with `NotSupportedException` on page 1 and page 2 (0 SQL) for unordered grouped or unordered `Distinct` grouped specs (ordered post-group `Distinct` and ordered 2-arg `GroupBy` paging are supported since #93; see [Post-projection ordering](./post-projection-ordering.md)); and `WithProjectionOf` clones group `Skip`/`Take` and `IsDistinct` without state leakage.
- `postprocessing-and-cache`: `.PostProcessingAction(...)` runs on list-returning methods only; `.EnableCache(...)` and `.WithCacheKey(...)` (with and without `condition`) set `CacheKey`/`CacheEnabled` and reject null/empty active keys with `ArgumentException`.
- `validation-and-conflicts`: second `GroupBy` throws `DuplicateGroupByException` at builder time without mutating the first plan; evaluation throws `SelectorNotFoundException` (missing `.Select`), `ConcurrentSelectorsException` (`GroupBy` mixed with `Select`/`SelectMany`), and `NotSupportedException` (pre-group entity `OrderBy` or entity `Skip`/`Take`) with 0 SQL commands; pre-group `Include`/`IncludeString` are ignored.
- `composition-and-custom-evaluator`: `WithProjectionOf(groupedSpec)` clones `GroupByPlan` without state leakage, ignores `source` includes, and fails fast at evaluation time if `source` carries entity `OrderBy` or `Skip`/`Take`; custom `SpecificationEvaluator` and `InMemorySpecificationEvaluator` subclasses inherit `GroupBy` support; `IsSatisfiedBy(T)` and upcast `CountAsync`/`AnyAsync((ISpecification<T>)groupedSpec)` remain entity-criteria-only.

## How to get to it (user POV)

- Call `Query.GroupBy(x => ...)` (with optional `.Having(...)`, `.OrderBy(...)/.OrderByDescending(...)`, `.ThenBy(...)/.ThenByDescending(...)`, `.Skip(...)/.Take(...)`, and `.Select(g => ...)`) or the 2-argument shorthand `Query.GroupBy(x => ..., g => ...)` (plus optional `.Distinct(...)`, `.Skip(...)/.Take(...)`, `.PostProcessingAction(...)`, `.EnableCache(...)`, or `.WithCacheKey(...)`) on a `Specification<T, TResult>` or `SingleResultSpecification<T, TResult>`, and run it through `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, `DbSetExtensions`, `PagedListAsync`/`ToPagedListAsync`, `WithSpecification`, or `Evaluate`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` of a commit with #96, `B` is a tree of `$(git merge-base origin/HEAD HEAD)`, and `S` is `.agents/skills/verify-specification/groupby`.

- **EF Core driver.** Make an EF Core consumer, replace its `.cs` files with `"$S"/efcore/*.cs`, then build and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-groupby-efcore")
  rm "$C"/*.cs && cp "$S"/efcore/*.cs "$C/"
  verify build "$C" 2>&1
  verify run "$C"
  ```

  Expected lines:

  | Label | Expected result |
  |---|---|
  | `contract-surface` | `grouped=True; ordered=True/True; result=True; dupEx=True; isolated=True; ifacesUntouched=True; selectVoid=True` |
  | `groupby-single-and-composite` | `single=[Cat-1:3/90/10/50/30,Cat-2:4/200/20/80/50]; surfacesMatch=True; tag=True; ignoreFilter=[Cat-1:3/140,Cat-2:2/60]; tracking=[Cat-1:1/50,Cat-2:2/140]; first=Cat-1:50; singleRes=Cat-1:50; composite=[Alpha/Cat-1:2/40,Alpha/Cat-2:2/60,Beta/Cat-1:1/50,Beta/Cat-2:2/140]; compositeMatch=True; empty=0/0/0/0` |
  | `having-and-ordering` | `having=[Beta/Cat-2:2/140,Alpha/Cat-2:2/60]; havingMatch=True; aggOrder=[Alpha/Cat-2,Alpha/Cat-1,Beta/Cat-2,Beta/Cat-1]; aggSurfacesMatch=True; avg=[Alpha/Cat-1,Alpha/Cat-2,Beta/Cat-1,Beta/Cat-2]; max=[Beta/Cat-2,Beta/Cat-1,Alpha/Cat-2,Alpha/Cat-1]; avgMaxMatch=True; discardedPrimary=[Beta/Cat-2,Alpha/Cat-2,Beta/Cat-1,Alpha/Cat-1]; nestedDiscard=[Alpha/Cat-1,Alpha/Cat-2,Beta/Cat-2,Beta/Cat-1]; chainIsolationMatch=True; empty=0/0; dupOrder=True/sql=0; oneActive=[Cat-1,Cat-2]; nullGuards=True/inactiveCount=2; cloneNoLeak=True` |
  | `skip-take-distinct-paging` | `slice=[Alpha/Cat-2,Beta/Cat-1]/match=True; skip0=True; take0=True; dupGuards=True; nullGuards=True; distinct=True; orderDistinctBlocked=True; ensurePageable=True/skip0Pageable=True/blockedSql=0; orderedPaging=True; unorderedPaging=True; distinctPaging=True; clone=True` |
  | `postprocessing-and-cache` | `list=POST:Cat-1; dbSetList=POST:Cat-1; dbSetEnum=POST:Cat-1; mem=POST:Cat-1; first=Cat-1; single=Cat-1; stream=Cat-1; cache=GroupedCat-Beta-1/True; withKey=CustomKey; condFalse=False; emptyThrows=True` |
  | `validation-and-conflicts` | `dup=True/True; missingSelect=True; concurrent=True; preOrder=True; prePaging=True; conflictSql=0; includeIgnored=True` |
  | `composition-and-custom-evaluator` | `composed=[Cat-1,Cat-2]; noLeak=True; composedConflicts=True; customEf=[Cat-1,Cat-2]; customMem=[Cat-1,Cat-2]; upcast=4/True/hasGroupBy=False; isSatisfiedBy=True` |
  | `groupby-shorthand` | `single=[Cat-1:3/90/10/50/30,Cat-2:4/200/20/80/50]; surfacesMatch=True; first=Cat-1:50; singleRes=Cat-1:50; paged=True; composite=[Alpha/Cat-1:2/40,Alpha/Cat-2:2/60,Beta/Cat-1:1/50,Beta/Cat-2:2/140]; compositeMatch=True; postChain=True; composed=True; nullAtomic=True; dup=True; conflicts=True/sql=0; includeIgnored=True` |

- **EF6 driver.** Same with `verify consumer` and `"$S"/ef6/*.cs`:

  ```bash
  C=$(verify consumer "$T" "$(basename "$T")-groupby-ef6")
  rm "$C"/*.cs && cp "$S"/ef6/*.cs "$C/"
  verify build "$C" 2>&1
  verify run "$C"
  ```

  Expected lines:

  | Label | Expected result |
  |---|---|
  | `contract-surface` | `grouped=True; ordered=True/True; result=True; dupEx=True; isolated=True; ifacesUntouched=True; selectVoid=True` |
  | `groupby-single-and-composite` | `single=[Cat-1:3/90/10/50/30,Cat-2:4/200/20/80/50]; surfacesMatch=True; filtered=[Cat-1:2/40,Cat-2:2/60]; first=Cat-1:50; singleRes=Cat-1:50; composite=[Alpha/Cat-1:2/40,Alpha/Cat-2:2/60,Beta/Cat-1:1/50,Beta/Cat-2:2/140]; compositeMatch=True; empty=0/0/0/0` |
  | `having-and-ordering` | `having=[Beta/Cat-2:2/140,Alpha/Cat-2:2/60]; havingMatch=True; aggOrder=[Alpha/Cat-2,Alpha/Cat-1,Beta/Cat-2,Beta/Cat-1]; aggSurfacesMatch=True; avg=[Alpha/Cat-1,Alpha/Cat-2,Beta/Cat-1,Beta/Cat-2]; max=[Beta/Cat-2,Beta/Cat-1,Alpha/Cat-2,Alpha/Cat-1]; avgMaxMatch=True; discardedPrimary=[Beta/Cat-2,Alpha/Cat-2,Beta/Cat-1,Alpha/Cat-1]; nestedDiscard=[Alpha/Cat-1,Alpha/Cat-2,Beta/Cat-2,Beta/Cat-1]; chainIsolationMatch=True; empty=0/0; dupOrder=True/sql=0; oneActive=[Cat-1,Cat-2]; nullGuards=True/inactiveCount=2; cloneNoLeak=True` |
  | `skip-take-distinct-paging` | `slice=[Alpha/Cat-2,Beta/Cat-1]/match=True; skip0=True; take0=True; dupGuards=True; nullGuards=True; distinct=True; orderDistinctBlocked=True; ensurePageable=True/skip0Pageable=True; ef6UnsupportedBlocked=True/blockedSql=0; orderedPaging=True; clone=True` |
  | `postprocessing-and-cache` | `list=POST:Cat-1; dbSetList=POST:Cat-1; dbSetEnum=POST:Cat-1; mem=POST:Cat-1; first=Cat-1; single=Cat-1; cache=GroupedCat-Beta-1/True; withKey=CustomKey; condFalse=False; emptyThrows=True` |
  | `validation-and-conflicts` | `dup=True/True; missingSelect=True; concurrent=True; preOrder=True; prePaging=True; conflictSql=0; includeIgnored=True` |
  | `composition-and-custom-evaluator` | `composed=[Cat-1,Cat-2]; noLeak=True; composedConflicts=True; customEf=[Cat-1,Cat-2]; customMem=[Cat-1,Cat-2]; upcast=4/True/hasGroupBy=False; isSatisfiedBy=True` |
  | `groupby-shorthand` | `single=[Cat-1:3/90/10/50/30,Cat-2:4/200/20/80/50]; surfacesMatch=True; first=Cat-1:50; singleRes=Cat-1:50; composite=[Alpha/Cat-1:2/40,Alpha/Cat-2:2/60,Beta/Cat-1:1/50,Beta/Cat-2:2/140]; compositeMatch=True; postChain=True; composed=True; nullAtomic=True; dup=True; conflicts=True/sql=0; includeIgnored=True` |

- **Compile-time isolation snippet.** Copy `"$S"/compile-fail/GroupByCompileChecks.cs` into a dedicated consumer and build it:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-groupby-compile-fail")
  cp "$S"/compile-fail/GroupByCompileChecks.cs "$C/"
  verify build "$C" 2>&1
  ```

  Expect `build: exit 1` and a compiler error on all twenty-three marked lines (`GROUPBY_ON_ENTITY`, `GROUPBY2_ON_ENTITY`, `WHERE_AFTER_GROUPBY`, `INCLUDE_AFTER_GROUPBY`, `ORDERBY_ENTITY_AFTER_GROUPBY`, `SELECT_ENTITY_AFTER_GROUPBY`, `THENBY_WITHOUT_ORDERBY`, `THENBYDESC_WITHOUT_ORDERBY`, `DISTINCT_ON_GROUPED_BUILDER`, `WHERE_AFTER_ORDERED_GROUPBY`, `INCLUDE_AFTER_ORDERED_GROUPBY`, `SELECT_ENTITY_AFTER_ORDERED_GROUPBY`, `DISTINCT_ON_ORDERED_GROUPED_BUILDER`, `THENBY_AFTER_HAVING`, `THENBYDESC_AFTER_HAVING`, `THENBY_AFTER_GROUP_SKIP`, `THENBYDESC_AFTER_GROUP_SKIP`, `THENBY_AFTER_GROUP_TAKE`, `THENBYDESC_AFTER_GROUP_TAKE`, `SECOND_SELECT_AFTER_RESULT`, `HAVING_AFTER_GROUPBY2`, `ORDERBY_AFTER_GROUPBY2`, `SECOND_SELECT_AFTER_GROUPBY2`).

- **Existing queries.** Drive the default EF Core and EF6 consumers on `$B` and `$T` and `diff` each pair of `verify run` outputs, checking both hold rows.

## Gotchas

- Remove the template's `.cs` files before copying `efcore/GroupByDriver.cs` or `ef6/GroupByDriver.cs` so there is only one top-level statements file (avoids CS8802).
- Each driver creates and drops its own SQL Server database (`VerifySpecificationGroupByEFCore` or `VerifySpecificationGroupByEF6`).
- Put `GroupByCompileChecks.cs` in its own consumer so its expected compile errors do not block the runnable drivers.
- On EF6, `Skip(n > 0)` requires an `OrderBy` in LINQ to Entities, so unordered 2-argument `GroupBy(keySelector, resultSelector)` succeeds on `Skip(0)` and `Take(...)` but throws `NotSupportedException` (0 SQL) on `Skip(n > 0)`. Callers needing `Skip(n > 0)` or paging on EF6 use either 1-argument `GroupBy(keySelector).OrderBy(...).Select(...)` or post-select `.OrderBy(...)` on `IGroupedResultSpecificationBuilder<T, TResult>` (since #93; see [Post-projection ordering](./post-projection-ordering.md)).
