# NuGet audit

A contributor who builds the solution sees the NuGet audit's warnings, NU1901 to NU1904, one for each package a project resolves with a known advisory, and any NU1109 transitive downgrade errors. The .NET 10 and 11 SDKs audit transitive packages, so a test, benchmark or sample project also gets the advisories of packages it never names. Since #220 removed AutoMapper from the sample apps and scoped `Analyzer dependencies` in `Directory.Packages.props` to the analyzer and analyzer-test projects (dropping the `Benchmarks/Directory.Build.targets` workaround so transitive pinning stays active outside `src/`), the full `OpenSpecification.sln` solution — library, test, benchmark, and sample projects — builds with 0 `NU1109` errors and 0 `NU190x` warnings.

## Sub-features

- `project-audit`: the audit warnings one project builds with, for every framework it targets.
- `full-solution-restore`: `dotnet build OpenSpecification.sln --configuration Release --no-incremental` restores and builds every project (including benchmarks and samples) with 0 `NU1109` errors and 0 `NU190x` warnings.

## How to get to it (user POV)

- Run `dotnet build OpenSpecification.sln`, or build one project, and read the `warning NU190x` lines.

## Driving it with verify

Preconditions:

- `verify doctor` passes, nuget.org is reachable, and `tests/warnings.sh` passes.
- `T` is a tree from `verify tree <commit>`.

- **Project audit.** Build each test, benchmark and sample project, and keep its audit lines:

  ```bash
  for p in "$T"/src/*/*.csproj "$T"/tests/*/*.csproj "$T"/samples/*/*.csproj; do
    echo "== ${p#"$T"/}"; verify warnings "$p" | grep -E ' NU190[1-4] |^build: exit'
  done
  ```

  Each project ends `build: exit 0` with 0 `NU190x` lines and 0 `NU1109` errors (including `OpenSpecification.Benchmarks` and all three `Sample.App` projects). The packages' own dependencies are the [target frameworks](./target-frameworks.md) feature's framework builds recipe, which reads each nuspec's dependency groups.

- **Full-solution Release build.** Build `OpenSpecification.sln` cleanly with no incremental cache:

  ```bash
  dotnet build "$T/OpenSpecification.sln" --configuration Release --no-incremental --disable-build-servers -p:UseSharedCompilation=false -nologo -tl:off
  ```

  Exits `0` with 0 `NU1109` errors and 0 `NU190x` warnings, no `AutoMapper` reference in `Directory.Packages.props` or `samples/`, and no `tests/OpenSpecification.Benchmarks/Directory.Build.targets` workaround.

## Gotchas

- The audit reads nuget.org's vulnerability data when it restores, so a new advisory can turn a clean commit's report red the day it is published. Compare two commits on the same day.
- An advisory that `NuGetAuditSuppress`, `NoWarn`, `NuGetAudit` set to false, or `NuGetAuditMode` set to `direct` hides prints no line, though the package is still vulnerable. `direct` hides every transitive advisory, #61's included. Before calling a project clean, grep the tree's `Directory.Packages.props`, `Directory.Build.props` files and the project's file for those four.
