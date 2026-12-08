# Bundled analyzer (OSPEC rules)

A developer who references `OpenSpecification`, or only `OpenSpecification.EntityFrameworkCore`, from the package feed gets #135's Roslyn analyzer with it: `dotnet build` prints `warning OSPEC00n` for six specifications that compile but throw at their first query, with a help link into `docs/usage/analyzers.md`. A project reference carries no analyzer, so only a package consumer shows them.

## Sub-features

- `pack`: `OpenSpecification.nupkg` holds `analyzers/dotnet/cs/OpenSpecification.Analyzers.dll`; the EF Core provider's package holds no analyzer and its dependency on `OpenSpecification` doesn't exclude analyzers.
- `rules`: OSPEC001 (projection without a selector, including 1-arg `GroupBy` without a grouped `Select`), OSPEC002 (entity `OrderBy` with `Distinct()` or post-projection ordering, and `GroupBy` ordering/paging conflicts, including across chained constructors and after parameter-guard `throw`s), OSPEC003 (`Skip`/`Take` on a paged query, including implicit `base()`, C# 12 primary constructors, and single-assignment `Specification.For`/`new` locals), OSPEC004 (`PostProcessingAction` on a path that rejects it, including single-assignment locals), OSPEC005 (duplicate `Skip`, `Take`, `GroupBy` or primary `OrderBy`), OSPEC006 (conflicting `Select`, `SelectMany`, and `GroupBy` selectors, including across chained constructors), on subclasses and `Specification.For` lambdas, through `RepositoryBase<T>`, `InMemoryRepository<T>`, the `DbSet` extensions and `EvaluatePaged`.
- `quiet`: `bool condition` overloads, `if`/`else` flags, early `return` guards, `Skip(0)`, helper methods, `ApplyCriteria`, valid `Specification.For<T, TResult>`, valid grouped specs (including 2-arg `GroupBy(key, result)` and `GroupBy(...).Select(...).Distinct().OrderBy(...)`), post-projection ordering, upcast grouped/projected `Skip`/`Take` specs on `ISpecification<T>` paged calls, reassigned locals, non-trapping primary-constructor `base(...)` chains, `ISpecification<T>` arguments and supported `PostProcessingAction` paths give no warning.
- `severity`: `#pragma warning disable`, `.editorconfig` `dotnet_diagnostic.OSPEC00n.severity`, and a spec declared in a referenced class library.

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

  It ends `build: exit 0` with `warnings: 52`, every one an OSPEC code in `RuleProbes.cs`, each line's message naming the specification, the method and the fix, followed by its help link. Every `probe` line's `got` equals what it expects: OSPEC001 to OSPEC006 for the `ospec*` probes in `RuleProbes.cs`, and `none` for the `quiet-*` probes in `QuietProbes.cs`. No warning names `QuietProbes.cs`.

- **Severity.** In the same consumer, wrap `NoSelector` in `#pragma warning disable OSPEC001` / `restore`: the build loses only that warning. Add an `.editorconfig` beside `Consumer.csproj` with `[*.cs]` and `dotnet_diagnostic.OSPEC003.severity = none`: the 14 OSPEC003 warnings go. Set `dotnet_diagnostic.OSPEC004.severity = error` instead: the build ends `build: exit 1` with `error OSPEC004` lines.

- **Existing drivers as package consumers.** Replace a `--package` consumer's sources with `inline-specification/efcore` (and its probes) or `criteria-composition/efcore` and build: no OSPEC warning appears.

## Gotchas

- `verify efcore-consumer` without `--package` references the provider's project, which carries no analyzer: every `ospec*` probe then gets `none`. `tests/feature-compatibility.sh` compiles only `efcore/`, never the probes, for that reason.
- The analyzer reads only unconditional calls in a specification's own constructors or `Specification.For` lambda; a specification from a referenced assembly, or held as `ISpecification<T>`, is never checked where it's executed.
