# Reflection-free, AOT-safe generic IncludeEvaluator

Since #132 (v11), `ISpecification<T>.IncludeExpressions` returns `IEnumerable<IncludeExpressionInfo<T>>` backed by an `abstract` generic `IncludeExpressionInfo<T>` with typed static factories (`Include`, `ThenInclude`, `ThenIncludeAfterEnumerable`) and an internal typed dispatch seam. In `OpenSpecification.EntityFrameworkCore`, `IncludeEvaluator` invokes `EntityFrameworkQueryableExtensions.Include` / `ThenInclude` directly through that typed seam with zero `MakeGenericMethod` / `MakeGenericType` reflection, zero runtime `Expression.Compile()`, and zero `ConcurrentDictionary` delegate caching.

## Sub-features

- `aot-trim-cleanliness`: `IncludeEvaluator.cs` contains zero `MakeGenericMethod`, `MakeGenericType`, `GetDeclaredMethods`, `Expression.Compile`, or `ConcurrentDictionary` cache code; both `OpenSpecification` (`IsTrimmable`, `IsAotCompatible`) and `OpenSpecification.EntityFrameworkCore` (`IsTrimmable`) build with 0 `IL2xxx`/`IL3xxx` warnings (enforced as errors in `src/`), and `tests/aot-publish.sh` publishes and executes real NativeAOT and trimmed JIT apps exercising `IncludeEvaluator` (`Include`/`ThenInclude`/`ThenIncludeAfterEnumerable`) plus full-rooted `TrimmerRootAssembly` on `net10.0` and `net11.0` with 0 `OpenSpecification*`-origin `IL*` warnings (0 total on `net11.0` `efcore-include`; upstream EF Core 10 internal warnings reported transparently on `net10.0`).
- `typed-api-surface`: `ISpecification<T>.IncludeExpressions` has type `IEnumerable<IncludeExpressionInfo<T>>`, `IncludeExpressionInfo<T>` is `abstract` with no public constructors, its static factories expose `LambdaExpression`, `PreviousPropertyType`, and `Type`, and removed non-generic `IncludeExpressionInfo` usages fail to compile.
- `custom-ispecification`: custom `ISpecification<T>` implementations using `IncludeExpressionInfo<T>.Include`, `ThenInclude`, and `ThenIncludeAfterEnumerable` compile cleanly, match direct EF Core SQL, and hydrate related entities.
- `include-shapes-core` / `filtered-include-hydration` / `collection-variance-parity`: single/multiple root `Include`s, reference and collection `ThenInclude` across `List<T>`, `ICollection<T>`, `IEnumerable<T>`, `IReadOnlyCollection<T>`, `IReadOnlyList<T>`, filtered includes, inheritance-cast `ThenInclude`, and multi-level chains match direct EF Core `ToQueryString()` and hydrate from SQL Server.
- `mixed-string-projection-clone`: mixed `Include(string)` + typed `Include`/`ThenInclude`, projection `Specification<T, TResult>` identity includes, and `WithProjectionOf(...)` cloning match direct EF Core and hydrate cleanly.
- `conditional-chains`: `Include(..., false).ThenInclude(..., true)` emits no orphan steps and interleaved active/discarded chains hydrate only active navigations.
- `failure-paths`: null `expression` arguments to `IncludeExpressionInfo<T>` factories throw `ArgumentNullException` (`ParamName == "expression"`), and orphan/mismatched `ThenInclude` / `ThenIncludeAfterEnumerable` steps throw an actionable `InvalidCastException` naming the offending specification (`Specification '<TypeName>'`) with 0 SQL sent (`#214`).

## How to get to it (user POV)

- Fluent specifications continue using `Query.Include(...)` and `.ThenInclude(...)` (plus `Include(string)`) unchanged.
- Custom `ISpecification<T>` implementations expose `IEnumerable<IncludeExpressionInfo<T>> IncludeExpressions` and construct entries via `IncludeExpressionInfo<T>.Include(...)`, `IncludeExpressionInfo<T>.ThenInclude(...)`, or `IncludeExpressionInfo<T>.ThenIncludeAfterEnumerable(...)`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` containing #132, and `S` is `.agents/skills/verify-specification/aot-include-evaluator`.

- **Real NativeAOT + trimmed JIT publish-and-run check (`net10.0` and `net11.0`).** Run `verify warnings` on both libraries (`IsTrimmable` and `IsAotCompatible` are enabled in the project files since #186) and run `tests/aot-publish.sh`:

  ```bash
  verify warnings "$T/src/OpenSpecification/OpenSpecification.csproj"
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"
  .agents/skills/verify-specification/tests/aot-publish.sh --root "$T"
  ```

  Both `verify warnings` calls report 0 warnings on `net10.0` and `net11.0`, and `aot-publish.sh` publishes and executes real NativeAOT and trimmed JIT binaries exercising `IncludeEvaluator` (`Include`, `ThenInclude`, `ThenIncludeAfterEnumerable`, and orphan `ThenInclude` `InvalidCastException`) plus `fullroot` (`TrimmerRootAssembly`) with 0 `OpenSpecification*`-origin `IL*` warnings (0 total on `net11.0` `efcore-include`; upstream EF Core 10 internal warnings reported transparently on `net10.0`).

- **EF Core self-checking driver (`net11.0` and `net10.0`).** Replace an EF Core consumer's `.cs` files with `"$S"/efcore/AotIncludeDriver.cs`, build (0 warnings, `build: exit 0`), and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-aot-include-net11")
  verify replace-sources "$C" "$S"/efcore/AotIncludeDriver.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `AotIncludeDriver.cs` asserts every check internally and exits `0` only when all eight checks pass (`typed-api-surface`, `custom-ispecification`, `include-shapes-core`, `filtered-include-hydration`, `collection-variance-parity`, `mixed-string-projection-clone`, `conditional-chains`, `failure-paths`).

- **Legacy v10 compile-failure checks.** Run `tests/compile-fail.sh` for this feature:

  ```bash
  .agents/skills/verify-specification/tests/compile-fail.sh --ref <commit> --fixture aot-include-evaluator
  ```

  Expect exit `0` with `ok: aot-include-evaluator/compile-fail/LegacyIncludeChecks.cs (4/4 marked lines rejected: ...)`. The marked lines and accepted diagnostic codes (`// ACCEPT-CODES:`) live in `aot-include-evaluator/compile-fail/LegacyIncludeChecks.cs`.

- **Multi-TFM warnings and packed `net10.0` / `net11.0` consumers.**

  ```bash
  verify pack "$T"
  .agents/skills/verify-specification/tests/warnings.sh
  verify warnings "$T/src/OpenSpecification/OpenSpecification.csproj"
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"

  for fw in net10.0 net11.0; do
    CP=$(verify efcore-consumer --package --framework "$fw" "$T" "$(basename "$T")-aot-include-pkg-$fw")
    verify replace-sources "$CP" "$S"/efcore/AotIncludeDriver.cs
    verify build "$CP" 2>&1
    verify run "$CP"
  done
  ```

  Both `verify warnings` runs report 0 warnings across `net10.0` and `net11.0`, and both packed consumers finish with `build: exit 0` and `verify run` exit `0`.

## Gotchas

- Remove the template's `.cs` files before copying `efcore/AotIncludeDriver.cs` so there is only one top-level statements file (avoids CS8802).
- `AotIncludeDriver.cs` uses its own database (`VerifySpecificationAotIncludeEFCore`) and drops it in `finally`.
- Run `verify pack "$T"` before `--package` consumers.
- Standalone `net10.0` consumers restoring `Microsoft.EntityFrameworkCore.SqlServer 10.0.14` may emit transitive `NU1902`/`NU1903` advisories for `System.Security.Cryptography.Pkcs 9.0.11`; library builds (`verify warnings`) still report 0 warnings.
