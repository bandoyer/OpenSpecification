# OneOrMany<T>.Values caching and hot-path allocation reductions

Since #168, `OneOrMany<T>.Values` lazily caches its single-item array with `Interlocked.CompareExchange` (including `QueryTags` in `_queryMetadata` and `ResultOrderExpressions` on `Specification<T, TResult>`), `IgnoreQueryFiltersEvaluator` fast-paths own `Specification<T>` collections without re-validating keys or boxing `List<string>.Enumerator`, `OrderEvaluator` iterates `spec.OneOrManyOrderExpressions.List` directly for 2+ order clauses in both `GetQuery` and `Evaluate`, and `Builder_ApplyCriteria` skips `.ToArray()`, `Dictionary<int, int>`, and LINQ allocations when applying zero-`Search` criteria while preserving explicit `ISpecification<T>` re-implementations, self-application, and atomic `int.MaxValue` overflow handling.

## Sub-features

- `oneormany-values-cache`: Exhaustively verifies every public `IEnumerable<T>` collection property on `Specification<T, TResult>` (checked for completeness against reflection) through concurrent single-item cached reference stability, `1→2→3` transitions, and `Clone()` / `WithProjectionOf` isolation, plus direct `_queryMetadata` `QueryTags` caching and `AddSorted` search-group ordering.
- `ignore-query-filters-fastpath`: `IgnoreQueryFiltersEvaluator` produces matching SQL and rows for 0, 1 (repeated), 2+, and parameterless `IgnoreQueryFilters()` precedence, and preserves validation (`ArgumentException`, `ParamName: "specification"`) for custom and explicitly re-implemented `ISpecification<T>.IgnoredQueryFilters`.
- `order-evaluator-multi-clause`: `OrderEvaluator` (`GetQuery` and `Evaluate`) matches EF Core SQL and LINQ ordering across 0, 1, and 2+ clauses (`OrderBy`/`OrderByDescending` + `ThenBy`/`ThenByDescending`), throws `DuplicateOrderChainException` on duplicate primary chains, and throws `ArgumentException` naming the specification type on 2-clause leading `ThenBy`.
- `apply-criteria-zero-search`: `Query.ApplyCriteria` matches EF Core SQL and in-memory evaluation across 0-Search, 1-Search, multi-Search, self-application, custom `ISpecification<T>`, and explicitly re-implemented `ISpecification<T>` subclasses, with eager `ArgumentNullException` and atomic `int.MaxValue` search-group overflow.

## How to get to it (user POV)

- Read specification collection properties repeatedly or concurrently, evaluate specifications with named `IgnoreQueryFilters(...)` or multi-clause `OrderBy(...).ThenBy(...)`, or compose specifications via `Query.ApplyCriteria(...)`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #168 or later, and `S` is `.agents/skills/verify-specification/oneormany-and-hotpath-allocs`.

- **EF Core and In-Memory self-checking driver (`net11.0`):**

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-oneormany-and-hotpath-allocs")
  verify replace-sources "$C" "$S"/efcore/OneOrManyAndHotpathAllocsDriver.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `verify build` ends `build: exit 0` with `warnings: 0`. `verify run` exits `0` and prints `oneormany-and-hotpath-allocs: ALL PASS`.

- **Before/after BenchmarkDotNet `[MemoryDiagnoser]` comparison (run folder workload):**

  ```bash
  verify benchmark "$B" "$BENCH" OneOrMany_SingleItem_Values IgnoreQueryFilters_OneFilter IgnoreQueryFilters_TwoFilters OrderEvaluator_GetQuery_TwoClauses OrderEvaluator_Evaluate_TwoClauses ApplyCriteria_ZeroSearch
  verify benchmark "$T" "$BENCH" OneOrMany_SingleItem_Values IgnoreQueryFilters_OneFilter IgnoreQueryFilters_TwoFilters OrderEvaluator_GetQuery_TwoClauses OrderEvaluator_Evaluate_TwoClauses ApplyCriteria_ZeroSearch
  ```

  Each exits `0` with allocation figures for every named method; `HEAD` allocates strictly less than `$B` (`git merge-base origin/HEAD HEAD`) on every measured path and runs no slower.

## Gotchas

- `OneOrManyAndHotpathAllocsDriver.cs` uses its own database (`VerifySpecificationOneOrManyAndHotpathAllocs`) and drops it in `finally`.
- When running inside a skillflow run, wrap `verify` commands with `SOURCES/skillflow/bin/sandbox`.
