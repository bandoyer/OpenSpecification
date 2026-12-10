# Packages

A developer installs the library from NuGet: `OpenSpecification` and `OpenSpecification.EntityFrameworkCore`, each at the version centralized in `src/Directory.Build.props` (`OpenSpecification.EntityFramework6` is frozen on the 10.x line). Each package holds its assembly and XML docs for each target framework (`net10.0` and `net11.0`), and its nuspec names the author, copyright, license, project and repository URLs, readme, release notes, non-duplicated tags, and description (with no ignored `<summary>`). Since #220, `src/Directory.Build.props` also sets `<PackageValidationBaselineVersion>12.0.0</PackageValidationBaselineVersion>` so `dotnet pack` enforces public API compatibility against NuGet's `12.0.0` baseline. #47 renamed the packages from `Ardalis.Specification*`, so a project moving from 9.x swaps its package references and its using directives, and an app can load Ardalis.Specification 9.3.1 and OpenSpecification side by side.

## Sub-features

- `pack`: the packages `verify pack` writes (with `EnablePackageValidation=true` and `PackageValidationBaselineVersion=12.0.0` running `ValidatePackageTask` on both packable libraries), their nuspecs (centralized version, non-duplicated `<tags>`, non-empty `<description>`, no `<summary>`) and file lists, and `tests/package-contents.sh`'s layout, metadata, and transitive `OSPEC001` packed-consumer check on `net10.0` and `net11.0`.
- `workflow-gates`: `.github/workflows/{ci,build,release}.yml` run without narrow `src/**`+`tests/**` `paths:` filters, execute `dotnet pack ci.slnf --configuration Release --no-build`, `./tests/package-contents.sh`, `python3 scripts/generate-llms-full.py --check`, `./tests/llms-full.sh`, and `dotnet build OpenSpecification.sln --configuration Release` in `ci.yml`/`build.yml`, and run `./tests/package-contents.sh` before `dotnet nuget push` in `release.yml`.
- `migration`: a project written against `Ardalis.Specification.EntityFrameworkCore` 9.3.1 from nuget.org, moved to the feed's `OpenSpecification.EntityFrameworkCore` by CHANGELOG.md's two migration steps, and with only the first step done.
- `side-by-side`: an app that references the feed's `OpenSpecification.EntityFrameworkCore` and a class library of its own that references `Ardalis.Specification` 9.3.1 from nuget.org, evaluating one specification from each in one process.

## How to get to it (user POV)

- Run `dotnet add package OpenSpecification.EntityFrameworkCore`, which brings `OpenSpecification` with it, then import `OpenSpecification` and `OpenSpecification.EntityFrameworkCore`.
- From 9.x, replace the `Ardalis.Specification*` package reference with the `OpenSpecification*` one of the same provider, then replace `Ardalis.Specification` with `OpenSpecification` in the using directives.

## Driving it with verify

Preconditions:

- `verify doctor` passes, and nuget.org is reachable.
- `T` is a tree from `verify tree <commit>`, and `F=$(verify pack "$T")` is its feed. `verify package-consumer "$T" <template> [<name>]` copies `package-consumer-templates/<template>/` into a consumer, `<name>` defaulting to the template's name.

- **Pack.** `verify pack "$T"` prints the feed folder on stdout and lists one `.nupkg` and one `.snupkg` for each package on stderr. To read a package's nuspec and file list:

  ```bash
  for p in "$F"/*.nupkg; do echo "== $p"; unzip -p "$p" '*.nuspec'; unzip -Z1 "$p"; done
  ```

  `unzip -p "$p" LICENSE` and `unzip -p "$p" readme-nuget.md` print the two text files the packages carry. `<tags>` contains no duplicated tokens (`OpenSpecification.EntityFrameworkCore` has `spec specification repository ddd ef ef-core entity-framework entity-framework-core`), `<summary>` is absent, and `<description>` is non-empty. An assembly's version is in its name as the runtime sees it: build any package consumer that loads it and print `typeof(<a type in it>).Assembly.FullName`, as the side-by-side app does. Running `dotnet build "$T/ci.slnf" -c Release` followed by `"$T/tests/package-contents.sh"` validates package layout, metadata, readme, `EnablePackageValidation` + `PackageValidationBaselineVersion=12.0.0`, and transitive `OSPEC001` execution from the packed `OpenSpecification.EntityFrameworkCore` `.nupkg` on `net10.0` and `net11.0`.

- **Workflow gates.** Parse `.github/workflows/{ci,build,release}.yml` as YAML and verify their triggers and commands on `$T`:

  ```bash
  ruby -ryaml -e 'ARGV.each { |f| d = YAML.safe_load(File.read(f)); raise "bad #{f}" unless d.is_a?(Hash) && d["jobs"]; puts "ok #{f}" }' \
    "$T/.github/workflows/ci.yml" "$T/.github/workflows/build.yml" "$T/.github/workflows/release.yml"
  (cd "$T" && python3 scripts/generate-llms-full.py --check && ./tests/llms-full.sh)
  ```

  Neither `ci.yml` nor `build.yml` restricts triggers with narrow `src/**`+`tests/**` `paths:` filters; both run `dotnet pack ci.slnf --configuration Release --no-build`, `./tests/package-contents.sh`, `python3 scripts/generate-llms-full.py --check`, `./tests/llms-full.sh`, and `dotnet build OpenSpecification.sln --configuration Release`; and `release.yml` runs `./tests/package-contents.sh` before `dotnet nuget push`.

- **Migration.** Make a package consumer from the template `package-consumer-templates/migration/`, a 9.x project that lists rows through a `RepositoryBase<T>` subclass on EF Core's in-memory database:

  ```bash
  C=$(verify package-consumer "$T" migration)
  verify build "$C"; verify run "$C"
  ```

  It prints `rows: Albania, Austria` and `library: Ardalis.Specification 9.3.1.0`. Then do only the first migration step, and build:

  ```bash
  sed -i 's/Include="Ardalis.Specification.EntityFrameworkCore" Version="9.3.1"/Include="OpenSpecification.EntityFrameworkCore" Version="12.0.0"/' "$C/Consumer.csproj"
  verify build "$C" 2>&1
  ```

  It ends `build: exit 1`, with `error CS0246` for the namespace `Ardalis`. Then the second step:

  ```bash
  sed -i 's/\bArdalis\.Specification\b/OpenSpecification/g' "$C/Program.cs"
  verify build "$C"; verify run "$C"
  ```

  It prints `rows: Albania, Austria` and `library: OpenSpecification 12.0.0.0`.

- **Side by side.** Make a package consumer from the template `package-consumer-templates/side-by-side/`, an app with a class library of its own in `Legacy/`:

  ```bash
  C=$(verify package-consumer "$T" side-by-side)
  verify build "$C"; verify run "$C"
  ```

  `verify build` ends `build: exit 0`, with no CS0433 and no MSB3277 among its warnings. The run prints `legacy: Albania, Austria`, `open: Norway`, and the two assemblies, `Ardalis.Specification, Version=9.3.1.0` and `OpenSpecification, Version=12.0.0.0`, each with `Culture=neutral, PublicKeyToken=null`.

## Gotchas

- Each package consumer restores into its own `packages/` folder. A project restored with the default `~/.nuget/packages` would keep the first `OpenSpecification` 12.0.0 it saw there, so a later pack under the same version would never reach it, and an unpublished package would sit in the user's cache.
- `verify run` takes the shared SQL Server lock, though these consumers use no database. It only waits on a test run.
- The side-by-side app's `Compile Remove="Legacy/**"` keeps the app from compiling the library's files a second time, since the SDK globs every `.cs` file under the project's folder.
