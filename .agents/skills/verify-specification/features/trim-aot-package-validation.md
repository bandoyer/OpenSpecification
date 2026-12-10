# Trim & NativeAOT compatibility, PackageValidation, and packed transitive analyzer check

Since #186 (v11), `OpenSpecification` sets `<IsTrimmable>true</IsTrimmable>` and `<IsAotCompatible>true</IsAotCompatible>`, `OpenSpecification.EntityFrameworkCore` sets `<IsTrimmable>true</IsTrimmable>` and propagates EF Core's `[DynamicallyAccessedMembers]` annotations onto `RepositoryBase<T>`'s `T`, `ContextFactoryRepositoryBase<TEntity, TContext>`'s `TEntity` and `TContext`, and `DbSetExtensions`'s 20 `DbSet<TSource>` methods, `src/.editorconfig` promotes `Trimming`, `AOT`, and `SingleFile` (`IL2xxx`/`IL3xxx`) analyzer diagnostics to build errors in `src/`, and `src/Directory.Build.props` enables `<EnablePackageValidation>true</EnablePackageValidation>` for packable libraries. `tests/package-contents.sh` smoke-tests transitive `OSPEC001` emission from the packed `OpenSpecification.EntityFrameworkCore` `.nupkg` on `net10.0` and `net11.0` with an isolated `NUGET_PACKAGES` cache, and `tests/aot-publish.sh` publishes and executes real NativeAOT and trimmed JIT consumers (`core`, `efcore-include`, and full-rooted `TrimmerRootAssembly`) on both frameworks.

## Sub-features

- `trim-aot-metadata-and-warnings`: `OpenSpecification` (`IsTrimmable=True`, `IsAotCompatible=True`) and `OpenSpecification.EntityFrameworkCore` (`IsTrimmable=True`) build with 0 warnings across `net10.0` and `net11.0`, and `OpenSpecification.Analyzers` (`netstandard2.0`) builds with 0 `NETSDK1210`/`NETSDK1212` warnings.
- `efcore-repo-dam-propagation`: `RepositoryBase<T>`, `ContextFactoryRepositoryBase<TEntity, TContext>` (`TEntity` and `TContext`), and `DbSetExtensions`'s 20 `DbSet<TSource>` methods carry EF Core's matching `[DynamicallyAccessedMembers]` flags (`DbContext.Set<TEntity>`/`DbSet<TEntity>` 7 flags; `IDbContextFactory<TContext>` 3 flags), giving 0 `OpenSpecification*` `IL2091` warnings on closed or matching open-generic subclasses/callers and emitting `IL2091` on unannotated open-generic subclasses under trim analysis.
- `il-warnings-as-errors`: `src/.editorconfig` upgrades `Trimming`, `AOT`, and `SingleFile` diagnostics to errors in `src/` without turning on AOT analysis for `OpenSpecification.EntityFrameworkCore` (`IsTrimmable` only).
- `package-validation`: `dotnet pack` runs `RunPackageValidation` (`Microsoft.DotNet.ApiCompat.ValidatePackageTask`) on `OpenSpecification` and `OpenSpecification.EntityFrameworkCore` against `<PackageValidationBaselineVersion>12.0.0</PackageValidationBaselineVersion>` (under both `--no-build` and `--no-build --no-restore` with a fresh `NUGET_PACKAGES` cache), skips non-packable `OpenSpecification.Analyzers`, succeeds cleanly on non-breaking builds, and fails with `CP0002` when a public member is removed from a scratch copy.
- `packed-transitive-ospec001`: `tests/package-contents.sh` compiles an isolated consumer (with `NUGET_PACKAGES` pinned to the temporary smoke folder) referencing only the packed `OpenSpecification.EntityFrameworkCore` `.nupkg` on `net10.0` and `net11.0` and verifies `warning OSPEC001` fires transitively on a missing-selector projection spec while a valid spec stays quiet.
- `real-aot-and-trimmed-publish`: `tests/aot-publish.sh` (auto-run by `tests/check.sh`) publishes and runs real `PublishAot=true` and `PublishTrimmed=true` apps (`TrimmerSingleWarn=false`) on `net10.0` and `net11.0` across three probes: `core` (0 total `IL*` warnings on both TFMs covering `Describe()`, `PostProcessingGuard`, `BulkSpecificationGuard`, `DistinctEvaluator`, `InMemorySpecificationEvaluator`/`InMemoryRepository<T>`), `efcore-include` (0 total `IL*` warnings on `net11.0`; 0 `OpenSpecification*`/unexpected `IL*` warnings on `net10.0` with upstream EF Core 10 internal warnings reported transparently), and `fullroot` (`TrimmerRootAssembly` on both `OpenSpecification` and `OpenSpecification.EntityFrameworkCore`, 0 `OpenSpecification*`-origin `IL*` warnings on both TFMs).

## How to get to it (user POV)

- Reference `OpenSpecification` (or `OpenSpecification.EntityFrameworkCore`) in a trimmed or NativeAOT `.NET 10` / `.NET 11` project: trimming/AOT compatibility metadata is embedded automatically and `OpenSpecification.Analyzers` runs transitively from `OpenSpecification.EntityFrameworkCore`.
- Closed repository subclasses (`class CustomerRepository : RepositoryBase<Customer>`) compile cleanly under trim analysis; open-generic subclasses (`class Repo<T> : RepositoryBase<T>`) add EF Core's matching `[DynamicallyAccessedMembers]` attribute on `T` (see `CHANGELOG.md`).

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #186 or later.

- **Zero library warnings across `net10.0` and `net11.0`:**

  ```bash
  .agents/skills/verify-specification/tests/warnings.sh
  verify warnings "$T/src/OpenSpecification/OpenSpecification.csproj"
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"
  ```

  Both report 0 warnings across `net10.0` and `net11.0`.

- **Package validation and packed transitive `OSPEC001` smoke test:**

  ```bash
  dotnet build "$T/ci.slnf" --configuration Release --disable-build-servers -p:UseSharedCompilation=false
  "$T/tests/package-contents.sh"
  verify pack "$T"
  ```

  `tests/package-contents.sh` prints `ok` lines for layout, analyzers, readme, metadata, and transitive `OSPEC001` on `net10.0` and `net11.0`, exiting `0`. Running `dotnet pack "$T/ci.slnf" -c Release --no-build --no-restore -v:normal` against a fresh `NUGET_PACKAGES` cache (populated by `dotnet build "$T/ci.slnf" -c Release`) shows `APICompat ran successfully without finding any breaking changes.` and `Microsoft.NET.ApiCompat.ValidatePackage.semaphore` for both `OpenSpecification` and `OpenSpecification.EntityFrameworkCore`. Changing a public member on a scratch copy (e.g., making `SpecificationExtensions.Describe<T>` `internal`) causes `dotnet pack` to fail (`exit 1`) with `error CP0002` citing `[Baseline] lib/net10.0/OpenSpecification.dll` and `[Baseline] lib/net11.0/OpenSpecification.dll`.

- **Real NativeAOT + trimmed JIT publish-and-run smoke test (`net10.0` and `net11.0`):**

  ```bash
  .agents/skills/verify-specification/tests/aot-publish.sh --root "$T"
  ```

  Publishes and executes NativeAOT (`PublishAot=true`) and trimmed JIT (`PublishTrimmed=true`, `SelfContained=true`) apps on `net10.0` and `net11.0` with `TrimmerSingleWarn=false` across `core`, `efcore-include`, and `fullroot`, exiting `0` with 0 total `IL*` warnings on `core` (`net10.0`/`net11.0`) and `efcore-include` (`net11.0`), 0 `OpenSpecification*`-origin `IL*` warnings on `efcore-include` (`net10.0`) and `fullroot` (`net10.0`/`net11.0`), and all runtime checks passing.

## Gotchas

- Do not pass `-p:PublishTrimmed=true` or `-p:IsAotCompatible=true` as global MSBuild CLI properties when building a project with `<ProjectReference>` to `OpenSpecification.csproj`, because MSBuild forwards global properties to `OpenSpecification.Analyzers.csproj` (`netstandard2.0`, causing `NETSDK1124`/`NETSDK1210`). Set those properties in the consumer `.csproj` instead.
- Inside a skillflow run, wrap `verify`, `dotnet`, and test script commands with `SOURCES/skillflow/bin/sandbox`.
