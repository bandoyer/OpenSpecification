# Target frameworks

A developer's project gets the build of each package that matches its framework. Since #125 and #75, `OpenSpecification` and `OpenSpecification.EntityFrameworkCore` build for `net10.0` and `net11.0` only (`OpenSpecification.EntityFramework6`, `netstandard2.0`, `net8.0`, and `net9.0` are dropped from v11; EF6 remains on 10.x). The EF Core provider's build for each framework depends on that framework's EF Core: 10.0.x on `net10.0` and 11.0.x on `net11.0`. So a `net10.0` project gets EF Core 10, a `net11.0` project gets EF Core 11, and a `net9.0` project fails restore with `NU1202`.

## Sub-features

- `framework-builds`: the `lib/<framework>/` folders in each package `verify pack` writes (`net10.0` and `net11.0` only, no EF6 package, no `System.Buffers`/`System.Memory`), and the EF Core dependency group for each framework in the EF Core package's nuspec.
- `package-consumers`: the EF Core consumer built and run against the feed's provider package, in place of the provider project, on `net10.0` and `net11.0`, with the package build and EF Core version each restore picks.
- `unsupported-tfm-refused`: a `net9.0` package consumer fails restore with `NU1202` and produces no built binary.

## How to get to it (user POV)

- Run `dotnet add package OpenSpecification.EntityFrameworkCore` in a `net10.0` or `net11.0` project. NuGet picks the package's build for that framework and the matching EF Core version from that build's dependency group.

## Driving it with verify

Preconditions:

- `verify doctor` passes, and nuget.org is reachable.
- `T` is a tree from `verify tree <commit>`, and `F=$(verify pack "$T" | head -1)` is its feed.

- **Framework builds.** List each package's builds and the dependency groups its nuspec declares:

  ```bash
  for p in "$F"/*.nupkg; do echo "== $p"; unzip -Z1 "$p" | grep '^lib/'; unzip -p "$p" '*.nuspec' | grep -E '<group|<dependency '; done
  ```

  Only `OpenSpecification` and `OpenSpecification.EntityFrameworkCore` appear. Each `lib/<framework>/` folder (`lib/net10.0/` and `lib/net11.0/`) holds only the assembly and its `.xml` docs. `OpenSpecification` lists no `System.Buffers` or `System.Memory` dependencies. Since #220, `OpenSpecification.EntityFrameworkCore`'s `<group targetFramework="net10.0">` names `Microsoft.EntityFrameworkCore` and `Microsoft.EntityFrameworkCore.Relational` at `10.0.0` (while `tests/` remains on `10.0.14`, verifiable via `tests/OpenSpecification.EntityFrameworkCore.Tests/obj/project.assets.json`), and `<group targetFramework="net11.0">` names them at `11.0.0`.

- **Package consumers (`net10.0` and `net11.0`).** Make a consumer that references the feed's provider package for each supported framework, build it, run it, and read what its restore picked:

  ```bash
  for fw in net10.0 net11.0; do
    C=$(verify efcore-consumer --package --framework "$fw" "$T" "efcore-package-$fw")
    verify build "$C"; verify run "$C"
    jq -r '.targets | to_entries[] | .key as $fw | .value | to_entries[]
      | select(.key | test("^(OpenSpecification|Microsoft\\.EntityFrameworkCore)(\\.[A-Za-z0-9]+)?/"))
      | "\($fw) \(.key) \((.value.compile // {}) | keys | join(" "))"' "$C/obj/project.assets.json"
  done
  ```

  `verify build` ends `build: exit 0` with no unexpected compiler warnings (the default consumer intentionally emits two `CS8625` probe warnings in `DbSetProbes.cs`, and standalone `net10.0` consumers using `Microsoft.EntityFrameworkCore.SqlServer` `10.0.x` without transitive pinning emit transitive `NU1902`/`NU1903` for `System.Security.Cryptography.Pkcs`), and `verify run` prints the same lines as the consumer built against the provider project. The `jq` lines name `net10.0 OpenSpecification.EntityFrameworkCore/12.0.0 lib/net10.0/OpenSpecification.EntityFrameworkCore.dll` with `Microsoft.EntityFrameworkCore/10.0.0` on `net10.0` (matching `src/`'s minimum floor since #220), and `net11.0 OpenSpecification.EntityFrameworkCore/12.0.0 lib/net11.0/OpenSpecification.EntityFrameworkCore.dll` with `Microsoft.EntityFrameworkCore/11.0.0` on `net11.0`.

- **Unsupported `net9.0` consumer.** Build a `net9.0` package consumer against the feed:

  ```bash
  C9=$(verify efcore-consumer --package --framework net9.0 "$T" efcore-package-net9)
  verify build "$C9" 2>&1
  ```

  Ends `build: exit 1`, with `error NU1202` reporting that `OpenSpecification.EntityFrameworkCore` is not compatible with `net9.0`, and `$C9/bin/Debug/net9.0/Consumer.dll` does not exist.

## Gotchas

- The EF Core consumer also references `Microsoft.EntityFrameworkCore.SqlServer`, at the EF Core version the tree's `Directory.Packages.props` gives the consumer's framework. It depends on EF Core at its own version, so the EF Core version in `project.assets.json` is the higher of the two. The nuspec's dependency group is the package's own claim, and the framework builds recipe reads it.
- `--package` needs the tree's feed, so run `verify pack "$T"` first. The consumer restores into its own `packages/` folder, as each package consumer does, so a feed packed again under the same version reaches it.
