# Bundled analyzer (OSPEC rules)

A developer who references `OpenSpecification`, or only `OpenSpecification.EntityFrameworkCore`, from the package feed gets #135's and #219's Roslyn analyzer with it: `dotnet build` prints `warning OSPEC00n` for seven specifications or execution calls that compile but throw at their first query, with a help link into `docs/usage/analyzers.md`. A project reference carries no analyzer, so only a package consumer shows them.

## Sub-features

- `pack`: `OpenSpecification.nupkg` holds `analyzers/dotnet/cs/OpenSpecification.Analyzers.dll`; the EF Core provider's package holds no analyzer and its dependency on `OpenSpecification` doesn't exclude analyzers.
- `rules`: OSPEC001 (projection without a selector, including 1-arg `GroupBy` without a grouped `Select` and non-chaining constructors in multi-constructor subclasses), OSPEC002 (entity `OrderBy` or entity `Skip`/`Take` including `Skip(0)` with `Distinct()` or post-projection ordering, mixed cross-stage entity `Skip` + projected `Take` / entity `Take` + projected `Skip`, and `GroupBy` ordering/paging conflicts, including across chained constructors and after parameter-guard `throw`s), OSPEC003 (`Skip`/`Take` on a paged query, including implicit `base()`, C# 12 primary constructors, `WithProjectionOf`, and single-assignment `Specification.For`/`new`/`WithProjectionOf` locals), OSPEC004 (`PostProcessingAction` on a path that rejects it, including `WithProjectionOf`, grouped `Evaluate` with entity-level `PostProcessingAction`, and single-assignment locals), OSPEC005 (duplicate `Skip`, `Take`, `GroupBy` or primary `OrderBy`, including same-kind cross-stage `Skip`/`Take` without duplicating OSPEC002), OSPEC006 (conflicting `Select`, `SelectMany`, and `GroupBy` selectors, including across chained constructors), and OSPEC007 (projection specifications passed to `DeleteRangeAsync(ISpecification<T>)`, `ExecuteDeleteAsync`, or `ExecuteUpdateAsync`, including `ISpecification<T, TResult>` parameters, custom implementations, `WithProjectionOf`, upcasts, and single-assignment locals), on subclasses and `Specification.For` lambdas, through `IReadRepositoryBase<T>` / `IRepositoryBase<T>` (`RepositoryBase<T>`, `ContextFactoryRepositoryBase<TEntity, TContext>`, `InMemoryRepository<T>`), `IInMemorySpecificationEvaluator` (`InMemorySpecificationEvaluator`), `DbSetExtensions`, and `Evaluate`/`EvaluatePaged`.
- `quiet`: `bool condition` overloads, `if`/`else` flags, early `return` guards, `Skip(0)`, helper methods, `this.ExtensionMethod(...)` escaping, explicit/implicit `ISpecification<T, TResult>.Selector`/`SelectorMany` re-implementations, static factory configuration of `type.Query`, private helper constructors chained from selector-setting constructors, `ApplyCriteria`, valid `Specification.For<T, TResult>`, valid grouped specs (including 2-arg `GroupBy(key, result)` and `GroupBy(...).Select(...).Distinct().OrderBy(...)`), post-projection ordering, upcast grouped/projected `Skip`/`Take` specs on `ISpecification<T>` paged calls, uncopied `WithProjectionOf` sides, non-grouped projection `Evaluate` with entity `PostProcessingAction`, entity/cross-entity/reassigned bulk calls, reassigned locals, non-trapping primary-constructor `base(...)` chains, `ISpecification<T>` arguments, supported `PostProcessingAction` paths, and unrelated user service/extension methods with matching names give no warning.
- `severity`: `#pragma warning disable`, `.editorconfig` `dotnet_diagnostic.OSPEC00n.severity` (including `OSPEC007`), and a spec declared in a referenced class library.

## How to get to it (user POV)

`dotnet add package OpenSpecification.EntityFrameworkCore` (or `OpenSpecification`), write a specification, and build. The warnings appear in the build output and the IDE's error list.

## Driving it with verify

Preconditions:

- `verify doctor` passes, and nuget.org is reachable.
- `T` is a tree from `verify tree <commit>` at #135 or later, `verify pack "$T"` has made its feed, and `S` is `.agents/skills/verify-specification/analyzers`.

Recipes:

- **Pack.** `F=$(verify pack "$T" | head -1)`, then `unzip -Z1 "$F"/OpenSpecification.[0-9]*.nupkg | grep ^analyzers/` prints only `analyzers/dotnet/cs/OpenSpecification.Analyzers.dll`, the same for the EF Core package prints nothing, and `unzip -p "$F"/OpenSpecification.EntityFrameworkCore.[0-9]*.nupkg '*.nuspec' | grep '"OpenSpecification"'` shows `exclude="Build"`, without `Analyzers`. `tests/package-contents.sh`, run after a Release build of the checkout, prints `ok OpenSpecification analyzers: analyzers/dotnet/cs/OpenSpecification.Analyzers.dll` and exits 0.

- **Rules and quiet set.** Build a package consumer, which references the EF Core provider's package, from the driver and both probe files:

  ```bash
  C=$(verify efcore-consumer --package "$T" "$(basename "$T")-analyzers")
  verify replace-sources "$C" "$S"/efcore/*.cs "$S"/probes/*.cs
  verify build "$C" 2>&1
  ```

  It ends `build: exit 0` with `warnings: 84`, every one an OSPEC code in `RuleProbes.cs`, each line's message naming the specification, the method and the fix, followed by its help link. Every `probe` line's `got` equals what it expects: OSPEC001 to OSPEC007 for the `ospec*` probes in `RuleProbes.cs` (plus `none` for the two same-kind cross-stage `Skip`/`Take` no-OSPEC002 probes), and `none` for the `quiet-*` probes in `QuietProbes.cs`. No warning names `QuietProbes.cs`.

- **Severity.** In the same consumer, wrap `NoSelector` in `#pragma warning disable OSPEC001` / `restore`: the build loses only that warning. Add an `.editorconfig` beside `Consumer.csproj` with `[*.cs]` and `dotnet_diagnostic.OSPEC003.severity = none`: the 17 OSPEC003 warnings go. Set `dotnet_diagnostic.OSPEC007.severity = error` instead: the build ends `build: exit 1` with `error OSPEC007` lines (and `dotnet_diagnostic.OSPEC007.severity = none` removes all 14 OSPEC007 warnings). Set `dotnet_diagnostic.OSPEC004.severity = error` instead: the build ends `build: exit 1` with `error OSPEC004` lines.

- **Existing drivers as package consumers.** Replace a `--package` consumer's sources with `inline-specification/efcore` (and its probes) or `criteria-composition/efcore` and build: no OSPEC warning appears.

## Gotchas

- `verify efcore-consumer` without `--package` references the provider's project, which carries no analyzer: every `ospec*` probe then gets `none`. `tests/feature-compatibility.sh` compiles only `efcore/`, never the probes, for that reason.
- The analyzer reads only unconditional calls in a specification's own constructors or `Specification.For` lambda; a specification from a referenced assembly, or held as `ISpecification<T>`, is never checked where it's executed.
