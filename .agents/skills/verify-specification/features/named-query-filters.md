# Named query filters

Since #72, `Query.IgnoreQueryFilters(params string[] filterKeys)` and `Query.IgnoreQueryFilters(bool condition, params string[] filterKeys)` selectively disable named EF Core 10 global query filters on `Specification<T>` and `Specification<T, TResult>` via `IIgnoredQueryFiltersSpecification` and `Specification<T>.IgnoredQueryFilters` without modifying `ISpecification<T>` or `ISpecification<T, TResult>`.

## Sub-features

- `contract-surface`: `IIgnoredQueryFiltersSpecification` (`IEnumerable<string> IgnoredQueryFilters`), `Specification<T>.IgnoredQueryFilters`, and all four `params string[]` builder overloads are public; `ISpecification<T>` and `ISpecification<T, TResult>` remain unchanged; plain custom `ISpecification<T>` implementations compile and run; `IgnoreQueryFilters()` and `IgnoreQueryFilters(bool)` remain unambiguous alongside named calls and C# collection expressions.
- `efcore-selective-filters`: `Query.IgnoreQueryFilters("SoftDelete")` bypasses only `"SoftDelete"` while keeping `"MultiTenant"` active in SQL and rows; chained and multi-key calls accumulate and deduplicate keys in order while keeping `IgnoreQueryFilters == false`.
- `efcore-repos-dbset-projections`: named filter bypassing works across `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT`, `DbSetExtensions`, multi-page `PagedListAsync`/`ToPagedListAsync`, `Select`/`SelectMany`/`GroupBy`/`Distinct` projections, and `Clone`/`WithProjectionOf` isolation.
- `efcore-precedence-unnamed-unknown-custom`: parameterless `IgnoreQueryFilters()` takes precedence over named keys in either call order; unnamed entity query filters stay active under named ignores; unknown and wrong-case keys leave filters active without throwing; custom `IIgnoredQueryFiltersSpecification` bypasses its named keys.
- `builder-validation-failures`: null `filterKeys` throws `ArgumentNullException`; null or whitespace elements throw `ArgumentException` atomically; empty array and `condition: false` are no-ops; custom `IIgnoredQueryFiltersSpecification` with null or whitespace keys throws `ArgumentException` in `IgnoreQueryFiltersEvaluator.GetQuery` with 0 SQL commands sent.
- `legacy-named-refused` / `legacy-allowed-paths`: `net9.0` and `net8.0` consumers compile named `IgnoreQueryFilters` calls cleanly; on `net9.0` at runtime, non-empty `IgnoredQueryFilters` with `IgnoreQueryFilters == false` throws `NotSupportedException` mentioning EF Core 10 with 0 SQL commands sent, while parameterless `IgnoreQueryFilters()` (alone or combined), empty arrays, and `condition: false` succeed.
- `ef6-noop` / `inmemory-noop`: EF6 and In-Memory evaluation treat named `IgnoreQueryFilters` as documented no-ops without throwing.

## How to get to it (user POV)

- Call `Query.IgnoreQueryFilters("SoftDelete")` or `Query.IgnoreQueryFilters(condition, "SoftDelete", "MultiTenant")` on a `Specification<T>` or `Specification<T, TResult>`, and run it through EF Core 10 repositories, `DbSet` extensions, or `WithSpecification`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` of a commit with #72, `B` is a tree of `$(git merge-base origin/HEAD HEAD)`, and `S` is `.agents/skills/verify-specification/named-query-filters`.

- **EF Core 10 driver (`net10.0`).** Build and run against SQL Server:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-named-filters-efcore10")
  rm "$C"/*.cs && cp "$S"/efcore/*.cs "$C/"
  verify build "$C" 2>&1
  verify run "$C"
  ```

  Expected lines:

  | Label | Expected result |
  |---|---|
  | `contract-surface` | `iface=True; prop=True; untouched=True; namedOverloads=4; overloadsOk=True; plainCustomCount=3` |
  | `efcore-selective-filters` | `default=[T1-A1,T1-A2,T1-A3]; softDelete=[T1-A1,T1-A2,T1-A3,T1-D1,T1-D2]; sqlMatch=True; chained=7; multiKey=7; dedup=[SoftDelete,MultiTenant]; flagFalse=True` |
  | `efcore-repos-dbset-projections` | `list=5; count=5; any=True; first=T1-D1; single=T1-D2; stream=5; pages=2/2/1/5/3; factory=5/2; dbSet=5/5/5/2; select=5; selectMany=5; group=[Alpha:2,Beta:2,Gamma:1]; distinct=[Alpha,Beta,Gamma]; cloneIsolated=True` |
  | `efcore-precedence-unnamed-unknown-custom` | `namedThenAll=7; allThenNamed=7; unnamed=2; unknown=3; wrongCase=3; customCount=5; customSqlMatch=True` |
  | `builder-validation-failures` | `null=True; condNull=True; atomicNull=True; atomicEmpty=True; atomicWs=True; emptyArrOk=True; falseCondOk=True; customNull=True; customWs=True; customSql=0` |
  | `inmemory-noop` | `count=2` |

- **Older EF Core TFM drivers (`net9.0` build + run; `net8.0` build).**

  ```bash
  C9=$(verify efcore-consumer --framework net9.0 "$T" "$(basename "$T")-named-filters-efcore9")
  rm "$C9"/*.cs && cp "$S"/efcore-legacy/*.cs "$C9/"
  verify build "$C9" 2>&1
  verify run "$C9"

  C8=$(verify efcore-consumer --framework net8.0 "$T" "$(basename "$T")-named-filters-efcore8")
  rm "$C8"/*.cs && cp "$S"/efcore-legacy/*.cs "$C8/"
  verify build "$C8" 2>&1
  ```

  Expected `net9.0` lines (and `build: exit 0` with `warnings: 0` on both `net9.0` and `net8.0`):

  | Label | Expected result |
  |---|---|
  | `legacy-named-refused` | `specThrows=True; msgMentionsEf10=True; customThrows=True; sqlCommands=0` |
  | `legacy-allowed-paths` | `all=3; combined=3; empty=2; falseCond=2` |

- **EF6 driver (`net10.0`).**

  ```bash
  C6=$(verify consumer "$T" "$(basename "$T")-named-filters-ef6")
  rm "$C6"/*.cs && cp "$S"/ef6/*.cs "$C6/"
  verify build "$C6" 2>&1
  verify run "$C6"
  ```

  Expected line: `ef6-noop: repo=2; dbSet=2; mem=2; keys=[SoftDelete,MultiTenant]`.

- **Existing queries.** Drive the default EF Core and EF6 consumers on `$B` and `$T` and `diff` each pair of `verify run` outputs, checking both hold rows.

## Gotchas

- Remove the template's `.cs` files before copying a driver so only one top-level statements file exists (avoids CS8802).
- Each driver creates and drops its own SQL Server database (`VerifySpecificationNamedFiltersEFCore`, `VerifySpecificationNamedFiltersLegacy`, or `VerifySpecificationNamedFiltersEF6`).
- On a machine without the .NET 8 runtime, the `net8.0` consumer stops after `verify build`; the `net9.0` consumer drives the pre-EF-Core-10 runtime `NotSupportedException` path.
