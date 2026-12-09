# Named subclass fast paths and AOT-clean untyped sequence counting

Since #216, named `Specification<T>` and `Specification<T, TResult>` subclasses use lazy per-property explicit-interface `[ThreadStatic]` sentinel probing cached per derived `Type` in a tri-state bitmask (`Unknown` / `Own` / `Reimplemented`) rather than gating `OneOrMany<T>` fast paths on `IsExactBuiltInType`, eliminating `T[1]` array allocations and `Interlocked.CompareExchange` on first evaluation or `Describe()` (with single-key EF Core `IgnoreQueryFilters(IReadOnlyCollection<string>)` retaining `#168`'s cached `string[1]` parity with exact built-in `Specification<T>` while keeping `IgnoredQueryFilters` unboxed in `Describe()`) while preserving 100% explicit/implicit `ISpecification` re-implementation fidelity and avoiding eager unrequested getter probing. `IgnoreQueryFiltersEvaluator` and `ResultOrderHelper.HasOwnOrdering` use the same cached bitmask, `ProjectionTypeCache<T>` attaches lazily to the per-`Type` cache entry for named subclasses, and `UntypedSequenceCounter.CountTyped<TElement>` reflection (`MakeGenericMethod`, `[DynamicDependency]`, `IL2060`/`IL3050`) is replaced with direct non-reflecting `IReadOnlyCollection` / `ICollection` / checked LINQ `Count()` counting.

## Sub-features

- `named-entity-*`, `named-projection-*`, `named-ignore-query-filters-parity`: Named `Specification<T>` and `Specification<T, TResult>` subclasses match exact built-in `Specification.For` SQL, hydration, `Describe()`, `HasItems == false`, and `IgnoreQueryFiltersEvaluator` results on SQL Server while showing `0 B` first-vs-second-call allocation deltas on `Describe()` and matching exact `Specification<T>` first-vs-second-call deltas on `SpecificationEvaluator.Default.GetQuery` (no `OneOrMany<T>.GetValues` `T[1]` materialization).
- `lazy-probe-*`: Unrequested getters (throwing `OrderExpressions`, `IncludeExpressions`, `IncludeStrings`) are never invoked during `CriteriaOnly` (`CountAsync`/`AnyAsync`).
- `partial-reimpl-*`, `implicit-new-reimpl-*`, `conditional-base-delegation-*`, `clear-empty-and-null-*`, `throwing-first-probe-*`, `single-pass-reimpl-*`, `invalid-whitespace-ignored-query-filters-*`, `reimpl-items-*`: Explicit and implicit (`: ISpecification<T> + new`) re-implementations, conditional `base.*` delegation, `[]`/`null!`, throwing first-probe `[ThreadStatic]` recovery and `Unknown` bitmask preservation, single-pass ordering ownership, whitespace filter validation (`ArgumentException("specification")`, 0 SQL), and explicit `Items` re-implementations are honored.
- `guards-*`, `distinct-evaluator-*`, `hybrid-describe-parity`, `concurrent-first-use-probing`: Hybrid, cross-entity, and double-projection `PostProcessingGuard`/`BulkSpecificationGuard` (`NotSupportedException`, 0 SQL), `DistinctEvaluator`, `Describe()`, and 16-thread synchronized first-use probing behave consistently.
- `aot-publish` & `benchmark`: `tests/aot-publish.sh` publishes and executes NativeAOT and trimmed JIT consumers on `net10.0` and `net11.0` with 0 `OpenSpecification*` `IL*` warnings, and `verify benchmark` compares merge base vs. `HEAD` with `[MemoryDiagnoser]`.

## How to get to it (user POV)

- Define named `Specification<T>` or `Specification<T, TResult>` subclasses and evaluate them through EF Core repositories, `DbSet.WithSpecification`, `InMemorySpecificationEvaluator`, `InMemoryRepository<T>`, `IgnoreQueryFiltersEvaluator`, `DistinctEvaluator`, `Query.ApplyCriteria`, or `Describe()`, including under NativeAOT (`PublishAot=true`) and trimmed JIT (`PublishTrimmed=true`).

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #216 or later, and `S` is `.agents/skills/verify-specification/named-subclass-fastpath-aot`.

- **EF Core SQL Server and In-Memory self-checking driver (`net11.0` and `net10.0`):**

  ```bash
  for fw in net10.0 net11.0; do
    C=$(verify efcore-consumer --framework "$fw" "$T" "$(basename "$T")-named-subclass-fastpath-$fw")
    verify replace-sources "$C" "$S"/efcore/NamedSubclassFastpathDriver.cs
    verify build "$C" 2>&1
    verify run "$C"
  done
  ```

  `verify build` ends `build: exit 0` with `warnings: 0` on `net11.0` (zero C#/OSPEC warnings on `net10.0`; transitive `NU1902`/`NU1903` advisories may appear on standalone `net10.0` restores). `verify run` exits `0` and prints `named-subclass-fastpath-aot: ALL PASS`.

- **Package consumer check (`net11.0` and `net10.0`):**

  ```bash
  verify pack "$T"
  for fw in net10.0 net11.0; do
    C=$(verify efcore-consumer --framework "$fw" --package "$T" "$(basename "$T")-named-subclass-fastpath-pkg-$fw")
    verify replace-sources "$C" "$S"/efcore/NamedSubclassFastpathDriver.cs
    verify build "$C" 2>&1
    verify run "$C"
  done
  ```

  Expect `build: exit 0` (zero C#/OSPEC warnings) and `named-subclass-fastpath-aot: ALL PASS`.

- **NativeAOT + trimmed JIT publish-and-run and compiler warnings (`net10.0` and `net11.0`):**

  ```bash
  verify warnings "$T/src/OpenSpecification/OpenSpecification.csproj"
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"
  .agents/skills/verify-specification/tests/aot-publish.sh --root "$T"
  ```

  Expect `0` warnings on both projects and `aot-publish.sh` exit `0` with `0` `OpenSpecification*` `IL*` warnings on `net10.0` and `net11.0` (`aot` and `trimmed`).

## Gotchas

- `NamedSubclassFastpathDriver.cs` creates its own SQL Server database (`VerifySpecificationNamedSubclassFastpath`) and drops it in `finally`.
- When running inside a skillflow run, wrap `verify` and `aot-publish.sh` commands with `SOURCES/skillflow/bin/sandbox`.
