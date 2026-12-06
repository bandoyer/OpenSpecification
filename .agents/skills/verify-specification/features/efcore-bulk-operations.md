# EF Core bulk operations (ExecuteDeleteAsync and ExecuteUpdateAsync)

Since #73, `OpenSpecification.EntityFrameworkCore` exposes specification-backed set-based bulk writes (`ExecuteDeleteAsync` and `ExecuteUpdateAsync`) on `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, and `DbSetExtensions`, without modifying `IRepositoryBase<T>`. Both require an entity specification (`ISpecification<T>`) and throw `NotSupportedException` eagerly for projection specifications (`ISpecification<T, TResult>` for the same entity type `T`, while still accepting an `ISpecification<T>` that happens to implement `ISpecification<TOther, TResult>` for a different entity type). Both evaluate the full entity specification (`evaluateCriteriaOnly: false`, preserving `Where`, `Search`, `OrderBy`/`Skip`/`Take` batch limits, `IgnoreQueryFilters`, and `TagWith`, while ignoring `PostProcessingAction`), bypass the `ChangeTracker` and `AutoSaveChanges`, enlist in ambient `DbContext` transactions, and validate `source`, `specification`, and `setPropertyCalls` eagerly. `Include` does not throw, though EF Core can emit an `INNER JOIN` when an included required navigation targets an entity with a global query filter (on EF Core 10, `ExecuteDeleteAsync` emits the join while `ExecuteUpdateAsync` omits it; on EF Core 9, both emit it). On `net10.0+`, `ExecuteUpdateAsync` takes `Action<UpdateSettersBuilder<T>>`; on `net8.0` and `net9.0`, it takes `Expression<Func<SetPropertyCalls<T>, SetPropertyCalls<T>>>`.

## Sub-features

- `repo-bulk`: `RepositoryBase<T>.ExecuteDeleteAsync` and `ExecuteUpdateAsync` across `Where`, zero matches, `Search`, `OrderBy` + `Skip`/`Take`, `IgnoreQueryFilters`, `Include`, `TagWith` (verified in executed SQL on `DELETE` and `net9.0` `UPDATE`, and on the evaluated `IQueryable` for `net10.0` `UPDATE`), ignored `PostProcessingAction`, zero tracked entities, and zero `SaveChangesAsync` calls.
- `factory-and-dbset-bulk`: `ContextFactoryRepositoryBaseOfT<TEntity, TContext>` (creating and disposing one `DbContext` per call) and `DbSetExtensions` (`ExecuteDeleteAsync`/`ExecuteUpdateAsync`, plus EF Core's built-in `ExecuteDeleteAsync()` and `ExecuteDeleteAsync(CancellationToken.None)` overload preservation).
- `autosave-override-transaction`: `RepositoryBase<T>` subclass overriding `AutoSaveChanges => false` and `ApplySpecification` persists immediately without calling `SaveChangesAsync`, honors the override, and rolls back cleanly inside an uncommitted `BeginTransactionAsync()`.
- `null-guards-and-default-probe`: eager `ArgumentNullException` (`"specification"` / `"setPropertyCalls"`) before SQL or `CreateDbContext()` on all three types and `dbSet.ExecuteDeleteAsync(default!)`, plus `CS8625` probe for `dbSet.ExecuteDeleteAsync(default)`.
- `projection-guard-and-include`: eager `NotSupportedException` (0 SQL, 0 factory contexts, rows untouched) when passing grouped (`GroupBy`/`Having`), post-projection ordered (`OrderByResult`), or `Select` projection specifications to all six bulk methods; cross-entity acceptance when a `Specification<T>` also implements `ISpecification<TOther, TResult>`; and required-navigation `Include` join behavior on `ExecuteDeleteAsync` vs `ExecuteUpdateAsync`.
- `multi-tfm-and-compat`: `verify warnings` across `net8.0`, `net9.0`, `net10.0`, packed `net9.0` (build + run) and `net8.0` (build) consumers compiling `Expression<Func<SetPropertyCalls<T>, SetPropertyCalls<T>>>` and a direct `IRepositoryBase<T>` implementation without bulk methods.

## How to get to it (user POV)

- Call `await repository.ExecuteDeleteAsync(spec, ct)` or `await repository.ExecuteUpdateAsync(spec, setters, ct)` on a `RepositoryBase<T>` or `ContextFactoryRepositoryBaseOfT<TEntity, TContext>` subclass.
- Or import `OpenSpecification.EntityFrameworkCore` and call `await dbContext.Set<T>().ExecuteDeleteAsync(spec, ct)` or `await dbContext.Set<T>().ExecuteUpdateAsync(spec, setters, ct)` directly on a `DbSet<T>`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` containing #73, and `S` is `.agents/skills/verify-specification/bulk-operations`.

- **EF Core `net10.0` self-checking runtime driver.** Replace the EF Core consumer's `.cs` files with `"$S"/efcore/BulkOperations.cs`, then build (expecting 0 C# compiler warnings and `build: exit 0`; transitive `NU1902`/`NU1903` audit warnings on `Consumer.csproj` from `SqlServer` 10.0.14 are expected) and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-bulk-net10")
  rm "$C"/*.cs && cp "$S"/efcore/BulkOperations.cs "$C/"
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `BulkOperations.cs` asserts every check internally and exits `0` only when all 29 checks match (and exits `1` naming the failing label, expected value, and actual value on any regression, such as unsafe projected writes or cross-entity false rejections).

- **Nullable `ExecuteDeleteAsync(default)` probe.** Copy `"$S"/probes/BulkProbes.cs` into the consumer and rebuild:

  ```bash
  cp "$S"/probes/BulkProbes.cs "$C/"
  verify build "$C" 2>&1
  ```

  Prints `probe efcore-dbset-execute-delete-default (BulkProbes.cs:9): got CS8625; an annotated provider gives CS8625` and `build: exit 0`.

- **Multi-TFM warnings and packed `net9.0` / `net8.0` consumers.** Pack the tree, check warnings across all three frameworks, then drive packed `net9.0` (build + run) and `net8.0` (build):

  ```bash
  verify pack "$T"
  .agents/skills/verify-specification/tests/warnings.sh
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"

  C9=$(verify efcore-consumer --package --framework net9.0 "$T" "$(basename "$T")-bulk-net9")
  rm "$C9"/*.cs && cp "$S"/efcore/BulkOperations.cs "$C9/"
  verify build "$C9" 2>&1
  verify run "$C9"

  C8=$(verify efcore-consumer --package --framework net8.0 "$T" "$(basename "$T")-bulk-net8")
  rm "$C8"/*.cs && cp "$S"/efcore/BulkOperations.cs "$C8/"
  verify build "$C8" 2>&1
  ```

  `verify warnings` reports 0 warnings across `net8.0`, `net9.0`, and `net10.0`. `C8` and `C9` both finish `warnings: 0` and `build: exit 0`, and `verify run "$C9"` exits `0` asserting all 29 checks including `tagInSql=True` on `repo-update-where-tag-post` and `tfm=net8-9` on `repo-update-tfm-setter`.

## Gotchas

- Remove the template's `.cs` files before copying `efcore/BulkOperations.cs` so there is only one top-level statements file (avoids CS8802).
- `BulkOperations.cs` compiles cleanly on `net8.0`, `net9.0`, and `net10.0` because C# binds `s => s.SetProperty(...)` to `Expression<Func<SetPropertyCalls<T>, SetPropertyCalls<T>>>` on `net8.0`/`net9.0` and to `Action<UpdateSettersBuilder<T>>` on `net10.0` without changing call-site syntax.
- EF Core 10.0.x drops `TagWith` comments during `UpdateExpression` SQL generation upstream (`dotnet/efcore#36908`), whereas `ExecuteDeleteAsync` emits them on both EF Core 9 and 10 and `ExecuteUpdateAsync` emits them on EF Core 9.
- `BulkOperations.cs` uses its own database (`VerifySpecificationBulkOpsEFCore`) and drops it in `finally`.
- Run `verify pack "$T"` before `--package` consumers. On a machine without a .NET 8 runtime, `net8.0` stops after `verify build "$C8"`, while `net9.0` runs end-to-end against SQL Server.
