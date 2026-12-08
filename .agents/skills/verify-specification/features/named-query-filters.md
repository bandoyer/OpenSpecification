# Named query filters

Since #72, `Query.IgnoreQueryFilters(params string[] filterKeys)` and `Query.IgnoreQueryFilters(bool condition, params string[] filterKeys)` selectively disable named EF Core 10+ global query filters on `Specification<T>` and `Specification<T, TResult>` via `Specification<T>.IgnoredQueryFilters`. Since #84, `ISpecification<T>` declares `IEnumerable<string> IgnoredQueryFilters` and the 10.x side-interface `IIgnoredQueryFiltersSpecification` is gone.

## Sub-features

- `contract-surface`: no `IIgnoredQueryFiltersSpecification` type exists; `Specification<T>.IgnoredQueryFilters` and all four `params string[]` builder overloads are public; `ISpecification<T>` declares `IEnumerable<string> IgnoredQueryFilters` and `ISpecification<T, TResult>` inherits it without redeclaring; plain custom `ISpecification<T>` implementations compile and run; `IgnoreQueryFilters()` and `IgnoreQueryFilters(bool)` remain unambiguous alongside named calls and C# collection expressions.
- `efcore-selective-filters`: `Query.IgnoreQueryFilters("SoftDelete")` bypasses only `"SoftDelete"` while keeping `"MultiTenant"` active in SQL and rows; chained and multi-key calls accumulate and deduplicate keys in order while keeping `IgnoreQueryFilters == false`.
- `efcore-repos-dbset-projections`: named filter bypassing works across `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT`, `DbSetExtensions`, multi-page `PagedListAsync`/`ToPagedListAsync`, `Select`/`SelectMany`/`GroupBy`/`Distinct` projections, and `Clone`/`WithProjectionOf` isolation.
- `efcore-precedence-unnamed-unknown-custom`: parameterless `IgnoreQueryFilters()` takes precedence over named keys in either call order; unnamed entity query filters stay active under named ignores; unknown and wrong-case keys leave filters active without throwing; a custom `ISpecification<T>` returning `IgnoredQueryFilters` bypasses its named keys.
- `builder-validation-failures`: null `filterKeys` throws `ArgumentNullException`; null or whitespace elements throw `ArgumentException` atomically; empty array and `condition: false` are no-ops; a custom `ISpecification<T>` whose `IgnoredQueryFilters` has null or whitespace keys throws `ArgumentException` in `IgnoreQueryFiltersEvaluator.GetQuery` with 0 SQL commands sent.
- `inmemory-noop`: In-Memory evaluation treats named `IgnoreQueryFilters` as a documented no-op without throwing.

## How to get to it (user POV)

- Call `Query.IgnoreQueryFilters("SoftDelete")` or `Query.IgnoreQueryFilters(condition, "SoftDelete", "MultiTenant")` on a `Specification<T>` or `Specification<T, TResult>`, and run it through EF Core 10 or 11 repositories, `DbSet` extensions, or `WithSpecification`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` of a commit with #72, `B` is a tree of `$(git merge-base origin/HEAD HEAD)`, and `S` is `.agents/skills/verify-specification/named-query-filters`.

- **EF Core driver (`net10.0` and `net11.0`).** Build and run against SQL Server:

  ```bash
  for fw in net10.0 net11.0; do
    C=$(verify efcore-consumer --framework "$fw" "$T" "$(basename "$T")-named-filters-$fw")
    verify replace-sources "$C" "$S"/efcore/*.cs
    verify build "$C" 2>&1
    verify run "$C"
  done
  ```

  Expected lines:

  | Label | Expected result |
  |---|---|
  | `contract-surface` | `sideInterfaceRemoved=True; prop=True; onInterface=True; namedOverloads=4; overloadsOk=True; plainCustomCount=3` |
  | `efcore-selective-filters` | `default=[T1-A1,T1-A2,T1-A3]; softDelete=[T1-A1,T1-A2,T1-A3,T1-D1,T1-D2]; sqlMatch=True; chained=7; multiKey=7; dedup=[SoftDelete,MultiTenant]; flagFalse=True` |
  | `efcore-repos-dbset-projections` | `list=5; count=5; any=True; first=T1-D1; single=T1-D2; stream=5; pages=2/2/1/5/3; factory=5/2; dbSet=5/5/5/2; select=5; selectMany=5; group=[Alpha:2,Beta:2,Gamma:1]; distinct=[Alpha,Beta,Gamma]; cloneIsolated=True` |
  | `efcore-precedence-unnamed-unknown-custom` | `namedThenAll=7; allThenNamed=7; unnamed=2; unknown=3; wrongCase=3; customCount=5; customSqlMatch=True` |
  | `builder-validation-failures` | `null=True; condNull=True; atomicNull=True; atomicEmpty=True; atomicWs=True; emptyArrOk=True; falseCondOk=True; customNull=True; customWs=True; customSql=0` |
  | `inmemory-noop` | `count=2` |

- **Existing queries.** Drive the default EF Core consumer on `$B` and `$T` and `diff` their `verify run` outputs, checking both hold rows.

## Gotchas

- Remove the template's `.cs` files before copying a driver so only one top-level statements file exists (avoids CS8802).
- The driver creates and drops its own SQL Server database (`VerifySpecificationNamedFiltersEFCore`).
