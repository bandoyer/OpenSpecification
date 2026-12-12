# OneOrMany<T>.Values caching and hot-path allocation reductions

The public collection view caches single-item arrays. Internal evaluators use builder storage directly on named and inline specifications. Direct custom implementations supply collections through the interface.

## Sub-features

- `oneormany-values-cache`: Exhaustively verifies every public `IEnumerable<T>` collection property on `Specification<T, TResult>` (checked for completeness against reflection) through concurrent single-item cached reference stability, `1→2→3` transitions, and `Clone()` / `WithProjectionOf` isolation, plus direct `_queryMetadata` `QueryTags` caching and `AddSorted` search-group ordering.
- `ignore-query-filters-fastpath` checks SQL and rows for zero, one and multiple named filters, parameterless precedence and invalid custom keys.
- `order-evaluator-multi-clause`: `OrderEvaluator` (`GetQuery` and `Evaluate`) matches EF Core SQL and LINQ ordering across 0, 1, and 2+ clauses (`OrderBy`/`OrderByDescending` + `ThenBy`/`ThenByDescending`), throws `DuplicateOrderChainException` on duplicate primary chains, and throws `ArgumentException` naming the specification type on 2-clause leading `ThenBy`.
- `apply-criteria-zero-search` checks built-in and custom criteria, self-application, argument validation and atomic search group overflow.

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
