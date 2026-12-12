# Projection guards, distinct queries and grouped counts under NativeAOT

The closed projection interface identifies the projected entity and result type after an upcast. The guards and `DistinctEvaluator` use this information without inspecting runtime metadata. Grouped count and existence checks use the in-memory group plan.

## Sub-features

- `trim-aot-publish`: `OpenSpecification` builds cleanly with `<IsTrimmable>true</IsTrimmable>` and `<IsAotCompatible>true</IsAotCompatible>` (with `IL2xxx`/`IL3xxx` treated as errors in `src/`), and `tests/aot-publish.sh` publishes and runs real NativeAOT (`PublishAot=true`) and trimmed JIT (`PublishTrimmed=true`, `SelfContained=true`, `TrimmerSingleWarn=false`) consumers on `net10.0` and `net11.0` with zero `IL*` warnings.
- The distinct queries apply entity `Distinct()` when the projection targets a different entity. A direct custom projection deduplicates only after projecting, both in memory and on SQL Server.
- The bulk and post-processing guards reject unsupported operations before SQL, enumeration or deletion. The tests include upcasts, a builder action hidden by an interface property, and projections for a different entity.
- `inmemory-grouped-count-any`: `InMemoryRepository<T>` grouped `CountAsync`, `AnyAsync`, and `PagedListAsync` match EF Core `RepositoryBase<T>` across non-distinct, distinct (including colliding projected values), single/multiple `Having`, all-filtered `Having`, ignored group `Skip`/`Take`, empty sources, selector non-invocation on non-distinct `CountAsync`/`AnyAsync`, and invalid grouped spec fail-fast, with zero `AsQueryable()` calls in `InMemorySpecificationEvaluator.cs`.

## How to get to it (user POV)

- Use builder specifications and direct custom implementations with `Distinct()`, `PostProcessingAction`, `RepositoryBase<T>`, `InMemoryRepository<T>` or `InMemorySpecificationEvaluator`.
- Run grouped `CountAsync`, `AnyAsync`, and `PagedListAsync` on `InMemoryRepository<T>`.
- Build `OpenSpecification` with trim and NativeAOT analyzers enabled.

## Driving it with verify

Preconditions:

- Use the driver and library from the same revision. The driver includes deliberate OSPEC008 migration cases.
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
