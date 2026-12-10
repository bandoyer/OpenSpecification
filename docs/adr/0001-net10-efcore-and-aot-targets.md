# Target .NET 10+, EF Core only, and trimming/NativeAOT compatibility

From v11 onward, OpenSpecification targets `net10.0` (EF Core 10) and `net11.0` (EF Core 11) only, drops Entity Framework 6 and older frameworks (`netstandard2.0`, `net8.0`, `net9.0`), and treats trimming and NativeAOT diagnostics (`IL2xxx`/`IL3xxx`) as build errors in `src/`. Keeping legacy TFMs and EF6 forced conditional compilation, reflection-based evaluators, and multi-target shims across the core library; freezing EF6 and pre-.NET 10 support on `release/10.x` (`v10.3.0`) lets `main` use modern EF Core APIs, typed expression infos without `MakeGenericMethod`, and clean trim/AOT packages.

## Considered Options

- **Keep multi-targeting `netstandard2.0` / `net8.0` / `net9.0` and EF6 on `main`**: preserves in-place upgrades for legacy apps, but blocks `IsAotCompatible`, forces dual EF Core `ExecuteUpdateAsync` overloads, and keeps EF6 maintenance on every change.
- **Target `net10.0` and `net11.0` only on `main` (chosen)**: concentrates maintenance on current .NET and EF Core releases while leaving `release/10.x` intact for legacy consumers.

## Consequences

- `OpenSpecification` ships with `IsTrimmable=true` and `IsAotCompatible=true`; `OpenSpecification.EntityFrameworkCore` ships with `IsTrimmable=true` and propagates EF Core's `[DynamicallyAccessedMembers]` annotations onto open-generic repository and extension type parameters.
- Internal hot paths must avoid `MakeGenericMethod`, `Type.GetInterfaceMap`, and other reflection patterns that fail under NativeAOT.
- `OpenSpecification.Analyzers` remains `netstandard2.0` because Roslyn requires it for compiler host compatibility.
