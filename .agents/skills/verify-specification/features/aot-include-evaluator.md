# Reflection-free, AOT-safe generic IncludeEvaluator

Since #132 (v11), `ISpecification<T>.IncludeExpressions` returns `IEnumerable<IncludeExpressionInfo<T>>` backed by an `abstract` generic `IncludeExpressionInfo<T>` with typed static factories (`Include`, `ThenInclude`, `ThenIncludeAfterEnumerable`) and an internal typed dispatch seam. In `OpenSpecification.EntityFrameworkCore`, `IncludeEvaluator` invokes `EntityFrameworkQueryableExtensions.Include` / `ThenInclude` directly through that typed seam with zero `MakeGenericMethod` / `MakeGenericType` reflection, zero runtime `Expression.Compile()`, and zero `ConcurrentDictionary` delegate caching.

## Sub-features

- `aot-trim-cleanliness`: `IncludeEvaluator.cs` contains zero `MakeGenericMethod`, `MakeGenericType`, `GetDeclaredMethods`, `Expression.Compile`, or `ConcurrentDictionary` cache code, and building `OpenSpecification` and `OpenSpecification.EntityFrameworkCore` with `-p:EnableAotAnalyzer=true -p:EnableTrimAnalyzer=true --no-incremental` produces 0 `IL2xxx`/`IL3xxx` warnings from `IncludeEvaluator.cs`, `IncludeExpressionInfo.cs`, `Builder_Include.cs`, and `IncludableSpecificationBuilder.cs`.
- `typed-api-surface`: `ISpecification<T>.IncludeExpressions` has type `IEnumerable<IncludeExpressionInfo<T>>`, `IncludeExpressionInfo<T>` is `abstract` with no public constructors, its static factories expose `LambdaExpression`, `PreviousPropertyType`, and `Type`, and removed non-generic `IncludeExpressionInfo` usages fail to compile.
- `custom-ispecification`: custom `ISpecification<T>` implementations using `IncludeExpressionInfo<T>.Include`, `ThenInclude`, and `ThenIncludeAfterEnumerable` compile cleanly, match direct EF Core SQL, and hydrate related entities.
- `include-shapes-core` / `filtered-include-hydration` / `collection-variance-parity`: single/multiple root `Include`s, reference and collection `ThenInclude` across `List<T>`, `ICollection<T>`, `IEnumerable<T>`, `IReadOnlyCollection<T>`, `IReadOnlyList<T>`, filtered includes, inheritance-cast `ThenInclude`, and multi-level chains match direct EF Core `ToQueryString()` and hydrate from SQL Server.
- `mixed-string-projection-clone`: mixed `Include(string)` + typed `Include`/`ThenInclude`, projection `Specification<T, TResult>` identity includes, and `WithProjectionOf(...)` cloning match direct EF Core and hydrate cleanly.
- `conditional-chains`: `Include(..., false).ThenInclude(..., true)` emits no orphan steps and interleaved active/discarded chains hydrate only active navigations.
- `failure-paths`: null `expression` arguments to `IncludeExpressionInfo<T>` factories throw `ArgumentNullException` (`ParamName == "expression"`), and orphan/mismatched `ThenInclude` / `ThenIncludeAfterEnumerable` steps throw `InvalidCastException` with 0 SQL sent.

## How to get to it (user POV)

- Fluent specifications continue using `Query.Include(...)` and `.ThenInclude(...)` (plus `Include(string)`) unchanged.
- Custom `ISpecification<T>` implementations expose `IEnumerable<IncludeExpressionInfo<T>> IncludeExpressions` and construct entries via `IncludeExpressionInfo<T>.Include(...)`, `IncludeExpressionInfo<T>.ThenInclude(...)`, or `IncludeExpressionInfo<T>.ThenIncludeAfterEnumerable(...)`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` containing #132, and `S` is `.agents/skills/verify-specification/aot-include-evaluator`.

- **AOT/trim analyzer check on include files (compare merge base vs branch).** Build both libraries with AOT and trim analyzers enabled:

  ```bash
  dotnet build "$T/src/OpenSpecification/OpenSpecification.csproj" -c Release -p:EnableAotAnalyzer=true -p:EnableTrimAnalyzer=true --no-incremental
  dotnet build "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj" -c Release -p:EnableAotAnalyzer=true -p:EnableTrimAnalyzer=true --no-incremental
  ```

  Confirm 0 `IL2xxx`/`IL3xxx` warnings from `IncludeEvaluator.cs`, `IncludeExpressionInfo.cs`, `Builder_Include.cs`, and `IncludableSpecificationBuilder.cs`.

- **EF Core self-checking driver (`net11.0` and `net10.0`).** Replace an EF Core consumer's `.cs` files with `"$S"/efcore/AotIncludeDriver.cs`, build (0 warnings, `build: exit 0`), and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-aot-include-net11")
  rm "$C"/*.cs && cp "$S"/efcore/AotIncludeDriver.cs "$C/"
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `AotIncludeDriver.cs` asserts every check internally and exits `0` only when all eight checks pass (`typed-api-surface`, `custom-ispecification`, `include-shapes-core`, `filtered-include-hydration`, `collection-variance-parity`, `mixed-string-projection-clone`, `conditional-chains`, `failure-paths`).

- **Legacy v10 compile-failure checks.** Overlay `"$S"/compile-fail/LegacyIncludeChecks.cs` into a dedicated consumer:

  ```bash
  CF=$(verify efcore-consumer "$T" "$(basename "$T")-aot-include-compile-fail")
  cp "$S"/compile-fail/LegacyIncludeChecks.cs "$CF/"
  verify build "$CF" 2>&1
  ```

  Expect `build: exit 1` with compiler errors on all four marked lines (`LEGACY_NONGENERIC_TYPE`, `LEGACY_INCLUDE_CTOR`, `LEGACY_THENINCLUDE_CTOR`, `LEGACY_GENERIC_CTOR`).

- **Multi-TFM warnings and packed `net10.0` / `net11.0` consumers.**

  ```bash
  verify pack "$T"
  .agents/skills/verify-specification/tests/warnings.sh
  verify warnings "$T/src/OpenSpecification/OpenSpecification.csproj"
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"

  for fw in net10.0 net11.0; do
    CP=$(verify efcore-consumer --package --framework "$fw" "$T" "$(basename "$T")-aot-include-pkg-$fw")
    rm "$CP"/*.cs && cp "$S"/efcore/AotIncludeDriver.cs "$CP/"
    verify build "$CP" 2>&1
    verify run "$CP"
  done
  ```

  Both `verify warnings` runs report 0 warnings across `net10.0` and `net11.0`, and both packed consumers finish with `build: exit 0` and `verify run` exit `0`.

## Gotchas

- Remove the template's `.cs` files before copying `efcore/AotIncludeDriver.cs` so there is only one top-level statements file (avoids CS8802).
- Put `LegacyIncludeChecks.cs` in its own consumer so its expected compile errors do not block the runnable driver.
- `AotIncludeDriver.cs` uses its own database (`VerifySpecificationAotIncludeEFCore`) and drops it in `finally`.
- Run `verify pack "$T"` before `--package` consumers.
- Standalone `net10.0` consumers restoring `Microsoft.EntityFrameworkCore.SqlServer 10.0.14` may emit transitive `NU1902`/`NU1903` advisories for `System.Security.Cryptography.Pkcs 9.0.11`; library builds (`verify warnings`) still report 0 warnings.
