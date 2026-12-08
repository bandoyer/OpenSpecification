# v11 interface consolidation

Since #84, the specification and repository interfaces carry what only the concrete classes had in 10.x. `ISpecification<T>` has `bool IsDistinct`, `IEnumerable<string> IgnoredQueryFilters` and both `EvaluatePaged` overloads, so the 10.x side-interfaces `IDistinctSpecification` and `IIgnoredQueryFiltersSpecification` are gone. `ISpecification<T, TResult>` has `IEnumerable<OrderExpressionInfo<TResult>> ResultOrderExpressions` (post-projection `OrderBy`/`ThenBy`), `bool IsGrouped`, and the projection `EvaluatePaged` pair; every evaluator reads them from the interface, so a hand-written specification can order projected results too. `IInMemorySpecificationEvaluator` has the four `EvaluatePaged` overloads. `IReadRepositoryBase<T>` has both `PagedListAsync` overloads and `CountAsync<TResult>` / `AnyAsync<TResult>(ISpecification<T, TResult>)`, which count what `PagedListAsync<TResult>` reports as `TotalItems` (one per entity for `Select`, flattened rows for `SelectMany`, distinct projected values for `Distinct()`, surviving groups for `GroupBy`); the `DbSet` extensions have the matching pair. `IRepositoryBase<T>` has `ExecuteDeleteAsync(ISpecification<T>)`. A custom implementation of any of these interfaces must add the new members.

## Sub-features

Each ID is a label the driver prints after `PASS` or `FAIL`.

- `metadata-*`: builder output read only through `ISpecification<T>` / `ISpecification<T, TResult>`: `IsDistinct`, `IgnoredQueryFilters`, `ResultOrderExpressions` (order type and key type), `IsGrouped` for `Select` and `GroupBy`, and a plain specification's empty values.
- `custom-*` / `built-*`: hand-written `ISpecification<T>` / `ISpecification<T, TResult>` classes (not derived from `Specification<T>`) with `IsDistinct`, `IgnoredQueryFilters` and `ResultOrderExpressions` return the same rows as builder-made specifications through `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT`, the `DbSet` extensions and `InMemorySpecificationEvaluator`.
- `count-*` / `any-*`: projection `CountAsync<TResult>` and `AnyAsync<TResult>` through `IReadRepositoryBase<T>` on `Select` (7), `SelectMany` (9), `Distinct()` `Select` (4), `GroupBy` + `Having` (3) and `Distinct()` `GroupBy` (2) specifications equal `PagedListAsync`'s `TotalItems` and `ListAsync`'s row count, the same through the factory repository and the `DbSet` extensions; `Take` is ignored; a criteria-matching-nothing spec and a `Having` that removes every group give `False`; a `Distinct()` positional-record projection counts 4 on net10.0 and net11.0; `repo.CountAsync(selectManySpec)` binds the projection overload (9) and `CountAsync((ISpecification<Country>)spec)` keeps the entity count (7).
- `failure-*`: each prints its exception, `0 SQL commands`, `0 contexts` and the unchanged row count: a custom spec with `IsGrouped == true` (`ListAsync<TResult>`, `CountAsync<TResult>`, in-memory `Evaluate`); entity-level and projection-level `PostProcessingAction` on `CountAsync<TResult>` / `AnyAsync<TResult>` (both repositories and the `DbSet` extensions); an upcast projection spec to `ExecuteDeleteAsync` through `IRepositoryBase<T>`; a null spec; post-projection ordering plus entity `OrderBy` on a custom spec.
- `evaluatepaged-*`: `EvaluatePaged` through `ISpecification<T>`, `ISpecification<T, TResult>` and `IInMemorySpecificationEvaluator`, with and without `PaginationSettings`, returns the class call's page; a `Specification<T>` whose `Evaluator` is a custom `IInMemorySpecificationEvaluator` routes `EvaluatePaged` to it.
- `paged-*` / `executedelete-*`: `PagedListAsync` (entity and projection) through `IReadRepositoryBase<T>` equals the class call on both repositories; `ExecuteDeleteAsync` through `IRepositoryBase<T>` deletes the visible matching rows (1, then 2, leaving the filtered-out row), which a fresh context no longer finds.
- `reflection-*`: no `IDistinctSpecification`, `IIgnoredQueryFiltersSpecification` or `ResultOrderStep` type exists, and each interface declares exactly the v11 members.
- `interface-consolidation-baseline`: on the merge base and the branch, prints `count-selectmany` (7, then 9), `count-selectmany-cast-to-entity-spec` (7 on both), and `evaluatepaged-custom-evaluator` (`NotSupportedException`, then the page with `marker 1`).
- `compile-fail-interface-consolidation`: naming either removed side-interface, or declaring a custom `ISpecification<T>`, `ISpecification<T, TResult>`, `IInMemorySpecificationEvaluator`, `IReadRepositoryBase<T>` or `IRepositoryBase<T>` with only the 10.x members, fails to compile, while the v11 shapes and the interface-typed calls build.

## How to get to it (user POV)

- Read `IsDistinct`, `IgnoredQueryFilters`, `ResultOrderExpressions` or `IsGrouped` from any `ISpecification<T>` / `ISpecification<T, TResult>`.
- Inject `IReadRepositoryBase<T>` and call `PagedListAsync`, or `CountAsync` / `AnyAsync` with a projection specification; inject `IRepositoryBase<T>` and call `ExecuteDeleteAsync`.
- Call `EvaluatePaged` through `ISpecification<T>`, `ISpecification<T, TResult>` or an `IInMemorySpecificationEvaluator`.
- Implement any of these interfaces by hand, adding the new members.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #84 or later, `B` the merge base's tree (`verify tree "$(git merge-base origin/HEAD HEAD)"`), and `S` is `.agents/skills/verify-specification/interface-consolidation`.

Recipes:

- **Self-checking EF Core driver.** Replace a consumer's `.cs` files with `"$S"/efcore/*.cs`, then build and run, on net11.0 and again on net10.0:

  ```bash
  for fw in net11.0 net10.0; do
    C=$(verify efcore-consumer --framework "$fw" "$T" "$(basename "$T")-interface-consolidation-$fw")
    verify replace-sources "$C" "$S"/efcore/*.cs
    verify build "$C" 2>&1
    verify run "$C"
  done
  ```

  `verify build` ends `build: exit 0`. `verify run` prints `PASS` on every line, ends `interface-consolidation: ALL PASS`, and exits 0 on both frameworks; `count-distinct-positional-record` names the runtime's major version.

- **Merge-base comparison.** Run the baseline driver on both trees and diff:

  ```bash
  for tree in "$B" "$T"; do
    C=$(verify efcore-consumer "$tree" "$(basename "$tree")-interface-consolidation-baseline")
    verify replace-sources "$C" "$S"/baseline/*.cs
    verify build "$C" 2>&1
    verify run "$C" > "$(basename "$tree")-baseline.txt"
  done
  diff "$(basename "$B")-baseline.txt" "$(basename "$T")-baseline.txt"
  ```

  The merge base prints `count-selectmany: 7`, `count-selectmany-cast-to-entity-spec: 7` and `evaluatepaged-custom-evaluator: NotSupportedException: ...`; the branch prints `9`, `7`, and `[Chile, Egypt, Fiji] page 2 of 3, marker 1`.

- **Compile-failure checks.** Run:

  ```bash
  .agents/skills/verify-specification/tests/compile-fail.sh --ref <commit> --fixture interface-consolidation
  ```

  Expect exit `0` with `ok: interface-consolidation/compile-fail/InterfaceConsolidationChecks.cs (7/7 marked lines rejected: ...)`.

- **Release notes.** Read `CHANGELOG.md`'s `## Unreleased` → `### Breaking changes`: entries ending with a #84 link for the side-interface removal (read the `ISpecification<T>` members instead), the members custom implementers must add, and the `CountAsync` / `AnyAsync` overload rebind with the `(ISpecification<T>)spec` migration.

## Gotchas

- Remove the template's `.cs` files before copying a driver, so there is only one top-level statements file (avoids `CS8802`).
- A tree before #84 builds neither the self-checking driver nor the compile-fail fixture's unmarked lines: the interfaces lack the new members. The baseline driver builds on both, since its custom evaluator's `EvaluatePaged` methods are plain public methods before #84.
- The `LegacyProjectionSpec` marked line reports `CS0738` as well as `CS0535`: its base class's entity `EvaluatePaged` has the projection overload's parameters but the wrong return type.
- Once declarations have errors, the compiler skips method bodies, so `compile-fail.sh` can't see an error in `InterfaceConsolidationChecks.Calls`. That is why the removed side-interfaces are named in field declarations, not in `Calls`. To check `Calls` itself, build the fixture once with the marked declarations (and their class bodies) deleted, beside a one-line `Program.cs` (`return 0;`): it ends `build: exit 0`.
- In memory there is no query filter, so in-memory results include the row the named `Tenant` filter hides in SQL Server (8 countries, not 7).
