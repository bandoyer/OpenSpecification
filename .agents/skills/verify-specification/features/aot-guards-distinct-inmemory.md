# AOT-clean guards, DistinctEvaluator cross-entity/hybrid fixes, and in-memory grouped Count/Any

Since #183, `OpenSpecification` caches projection-interface inspection per `(specType, typeof(T))` across `PostProcessingGuard`, `BulkSpecificationGuard`, and `DistinctEvaluator` (short-circuiting exact `Specification<T>` and `Specification<T, TResult>` without reflection), fixes `DistinctEvaluator` on cross-entity (`ISpecification<T>, ISpecification<TOther, TResult>`) and hybrid (`Specification<T>, ISpecification<T, TResult>`) specifications, replaces `criteria.AsQueryable()` in `InMemorySpecificationEvaluator.CountProjected`/`AnyProjected` with compiled in-memory `IGroupByPlan<T, TResult>.Count`/`Any` methods, and compiles with zero `IL2026`, `IL2070`, `IL2075`, and `IL3050` warnings under trim and NativeAOT analyzers.

## Sub-features

- `trim-aot-publish`: `OpenSpecification` builds cleanly with `<IsTrimmable>true</IsTrimmable>` and `<IsAotCompatible>true</IsAotCompatible>` (with `IL2xxx`/`IL3xxx` treated as errors in `src/`), and `tests/aot-publish.sh` publishes and runs real NativeAOT (`PublishAot=true`) and trimmed JIT (`PublishTrimmed=true`, `SelfContained=true`, `TrimmerSingleWarn=false`) consumers on `net10.0` and `net11.0` with zero `IL*` warnings.
- `distinct-cross-entity-and-hybrid`: `DistinctEvaluator` applies entity `Distinct()` for `CrossEntityCustomSpec` and `CrossEntityHybridSpec` evaluated as `ISpecification<Customer>`, and skips entity `Distinct()` for `HybridProjectionPostSpec` (deduplicating once post-projection), across both In-Memory and EF Core SQL Server.
- `guards-parity`: `PostProcessingGuard` and `BulkSpecificationGuard` fail fast with `NotSupportedException` (0 SQL, 0 enumerations, 0 deletions) for named, upcast, custom, and hybrid projections/post-processing actions while allowing cross-entity specs on the non-projection entity.
- `inmemory-grouped-count-any`: `InMemoryRepository<T>` grouped `CountAsync`, `AnyAsync`, and `PagedListAsync` match EF Core `RepositoryBase<T>` across non-distinct, distinct (including colliding projected values), single/multiple `Having`, all-filtered `Having`, ignored group `Skip`/`Take`, empty sources, selector non-invocation on non-distinct `CountAsync`/`AnyAsync`, and invalid grouped spec fail-fast, with zero `AsQueryable()` calls in `InMemorySpecificationEvaluator.cs`.

## How to get to it (user POV)

- Use named `Specification<T>` / `Specification<T, TResult>`, custom, hybrid, or cross-entity specifications with `Distinct()`, `PostProcessingAction`, `RepositoryBase<T>`, `InMemoryRepository<T>`, or `InMemorySpecificationEvaluator`.
- Run grouped `CountAsync`, `AnyAsync`, and `PagedListAsync` on `InMemoryRepository<T>`.
- Build `OpenSpecification` with trim and NativeAOT analyzers enabled.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #183 or later, and `S` is `.agents/skills/verify-specification/aot-guards-distinct-inmemory`.

- **EF Core and In-Memory self-checking driver (`net11.0`):**

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-aot-guards-distinct-inmemory")
  verify replace-sources "$C" "$S"/efcore/AotGuardsDistinctInMemoryDriver.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `verify build` ends `build: exit 0` with `warnings: 0`. `verify run` exits `0` and prints `aot-guards-distinct-inmemory: ALL PASS`.

- **Real NativeAOT + trimmed JIT publish-and-run check (`net10.0` and `net11.0`):**

  ```bash
  verify warnings "$T/src/OpenSpecification/OpenSpecification.csproj"
  .agents/skills/verify-specification/tests/aot-publish.sh --root "$T"
  ```

  `verify warnings` reports 0 warnings on `net10.0` and `net11.0` (`IsTrimmable` and `IsAotCompatible` are enabled in `OpenSpecification.csproj` since #186). `aot-publish.sh` publishes and executes real NativeAOT and trimmed JIT binaries on both `net10.0` and `net11.0` exercising `PostProcessingGuard`, `BulkSpecificationGuard`, `DistinctEvaluator`, `InMemorySpecificationEvaluator`/`InMemoryRepository<T>`, and `Describe()`, exiting `0` with zero `IL*` publish warnings.

## Gotchas

- `AotGuardsDistinctInMemoryDriver.cs` uses its own database (`VerifySpecificationAotGuardsDistinctInMemory`) and drops it in `finally`.
- When running inside a skillflow run, wrap `verify` and `dotnet` commands with `SOURCES/skillflow/bin/sandbox`.
