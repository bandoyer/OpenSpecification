# Core API polish and guards

Since #184, `IncludeEvaluator.Instance` is a read-only static property (`{ get; }`, binary breaking change from a mutable static field), `Specification<T>` exposes zero-allocation `HasItems` and `TryGetItem(string key, out object? value)`, `SpecificationExtensions.Describe<T>(this ISpecification<T>)` formats both `Specification<T>` and custom `ISpecification<T>` / `ISpecification<T, TResult>` implementations, `InMemoryRepository<T>` observes `CancellationToken` on all 16 read methods, avoids double `EnsurePageable` on `PagedListAsync`, and matches case-insensitive `Id` / `<TypeName>Id` keys, and missing argument guards (`SpecificationEvaluator.GetQuery` `query`, `SearchExpressionInfo<T>` `searchTerm` `ParamName`, entity `SpecificationBuilderExtensions` `builder`, and `Include(string)` / `TagWith(string)` null/whitespace) and cleanups (`InMemorySpecificationEvaluator.EvaluatePaged`, `SearchExtension.cs`, `CollectionsMarshal.AsSpan` in `SearchMemoryEvaluator` / `SearchValidator`) are in place.

## Sub-features

- `include-evaluator-instance-*`: `IncludeEvaluator.Instance` is a public static get-only property (no public static field), hydrates EF Core `Include`/`ThenInclude` queries against SQL Server, and assigning to it fails compilation with `CS0200` (`compile-fail/ReadOnlyIncludeEvaluatorInstanceChecks.cs`).
- `items-*`: `Specification<T>.HasItems` and `TryGetItem` allocate 0 bytes and do not mutate `_items` on empty `Specification<T>` and `Specification<T>` subclasses (including concurrent reads and after `Describe()`), return stored values on populated specs, reject `null` keys with `ArgumentNullException("key")`, and preserve explicit `ISpecification<T>.Items` re-implementations in `Describe()`.
- `describe-extension-*`: `ISpecification<T>.Describe()` rejects `null` with `ArgumentNullException("specification")`, delegates to `Specification<T>.Describe()` for `Specification<T>` / `Specification<T, TResult>` (including upcast projections), and formats custom `ISpecification<T>` and custom `ISpecification<T, TResult>` (direct and upcast) while tolerating `null` collections and preserving non-enumerating count semantics.
- `inmem-*`: all 16 `InMemoryRepository<T>` read methods throw `OperationCanceledException` without evaluating the specification when given a pre-canceled token; `PagedListAsync` validates pageability once on the default evaluator with operation name `"PagedListAsync"` while preserving custom `InMemorySpecificationEvaluator` overrides; and `FindConventionKey()` matches `ID` / `<TypeName>ID` case-insensitively with exact-case and `Id`-first precedence.
- `speceval-*`, `searchinfo-*`, `inmem-evalpaged-*`, `search-sql-inmemory-validator-parity`, `builder-*`: `SpecificationEvaluator.GetQuery` rejects `null` `query`; `SearchExpressionInfo<T>` passes `nameof(searchTerm)` to `ArgumentException`; `InMemorySpecificationEvaluator.EvaluatePaged` rejects grouped entity `PostProcessingAction` naming `"EvaluatePaged"`; multi-clause/multi-group `Search` matches identically across SQL Server, `SearchMemoryEvaluator`, and `SearchValidator`; entity builders reject `null` `builder` regardless of `condition`; and `Include(string, bool)` / `TagWith(string, bool)` reject `null`/whitespace when `condition` is `true` while remaining no-ops when `condition` is `false`.

## How to get to it (user POV)

- Read `IncludeEvaluator.Instance` without mutating it, inspect `spec.HasItems` / `spec.TryGetItem(key, out value)` without allocating `_items`, call `specification.Describe()` on any `ISpecification<T>`, pass `CancellationToken` to `InMemoryRepository<T>` reads, and rely on consistent `ArgumentNullException` / `ArgumentException` guards across evaluators and builders.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #184 or later, and `S` is `.agents/skills/verify-specification/core-api-polish-and-guards`.

- **EF Core SQL Server and In-Memory self-checking driver (`net11.0` and `net10.0`):**

  ```bash
  for fw in net10.0 net11.0; do
    C=$(verify efcore-consumer --framework "$fw" "$T" "$(basename "$T")-core-api-polish-$fw")
    verify replace-sources "$C" "$S"/efcore/CoreApiPolishDriver.cs
    verify build "$C" 2>&1
    verify run "$C"
  done
  ```

  `verify build` ends `build: exit 0` with `warnings: 0` on `net11.0` (zero C#/OSPEC warnings on `net10.0`; transitive `NU1902`/`NU1903` advisories may appear on standalone `net10.0` restores). `verify run` exits `0` and prints `core-api-polish-and-guards: ALL PASS`.

- **Compile-failure check (`IncludeEvaluator.Instance` read-only):**

  ```bash
  .agents/skills/verify-specification/tests/compile-fail.sh --ref <commit> --fixture core-api-polish-and-guards
  ```

  Expect exit `0` with `ReadOnlyIncludeEvaluatorInstanceChecks.cs (1/1 marked lines rejected: CS0200)`.

- **Package consumer check (`net11.0` and `net10.0`):**

  ```bash
  verify pack "$T"
  for fw in net10.0 net11.0; do
    C=$(verify efcore-consumer --framework "$fw" --package "$T" "$(basename "$T")-core-api-polish-pkg-$fw")
    verify replace-sources "$C" "$S"/efcore/CoreApiPolishDriver.cs
    verify build "$C" 2>&1
    verify run "$C"
  done
  ```

  Expect `build: exit 0` (zero C#/OSPEC warnings) and `core-api-polish-and-guards: ALL PASS`.

## Gotchas

- `CoreApiPolishDriver.cs` creates its own SQL Server database (`VerifySpecificationCoreApiPolish`) and drops it in `finally`.
- When running inside a skillflow run, wrap `verify` commands with `SOURCES/skillflow/bin/sandbox`.
