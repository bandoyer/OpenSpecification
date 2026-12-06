# EF Core bulk operations (ExecuteDeleteAsync and ExecuteUpdateAsync)

Since #73, `OpenSpecification.EntityFrameworkCore` exposes specification-backed set-based bulk writes (`ExecuteDeleteAsync` and `ExecuteUpdateAsync`) on `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, and `DbSetExtensions`, without modifying `IRepositoryBase<T>`. Both evaluate the full specification (`evaluateCriteriaOnly: false`, preserving `OrderBy`/`Skip`/`Take` batch limits, `Where`, `Search`, `IgnoreQueryFilters`, and `TagWith`, tolerating `Include`, and ignoring `PostProcessingAction`), bypass the `ChangeTracker` and `AutoSaveChanges`, enlist in ambient `DbContext` transactions, and validate `specification` and `setPropertyCalls` eagerly. On `net10.0+`, `ExecuteUpdateAsync` takes `Action<UpdateSettersBuilder<T>>`; on `net8.0` and `net9.0`, it takes `Expression<Func<SetPropertyCalls<T>, SetPropertyCalls<T>>>`.

## Sub-features

- `repo-bulk`: `RepositoryBase<T>.ExecuteDeleteAsync` and `ExecuteUpdateAsync` across `Where`, zero matches, `Search`, `OrderBy` + `Skip`/`Take`, `IgnoreQueryFilters`, `Include`, `TagWith` (verified in executed SQL), ignored `PostProcessingAction`, zero tracked entities, and zero `SaveChangesAsync` calls.
- `factory-and-dbset-bulk`: `ContextFactoryRepositoryBaseOfT<TEntity, TContext>` (creating and disposing one `DbContext` per call) and `DbSetExtensions` (`ExecuteDeleteAsync`/`ExecuteUpdateAsync`, plus EF Core's built-in `ExecuteDeleteAsync()` and `ExecuteDeleteAsync(CancellationToken.None)` overload preservation).
- `autosave-override-transaction`: `RepositoryBase<T>` subclass overriding `AutoSaveChanges => false` and `ApplySpecification` persists immediately without calling `SaveChangesAsync`, honors the override, and rolls back cleanly inside an uncommitted `BeginTransactionAsync()`.
- `null-guards-and-default-probe`: eager `ArgumentNullException` (`"specification"` / `"setPropertyCalls"`) before SQL or `CreateDbContext()` on all three types and `dbSet.ExecuteDeleteAsync(default!)`, plus `CS8625` probe for `dbSet.ExecuteDeleteAsync(default)`.
- `multi-tfm-and-compat`: `verify warnings` across `net8.0`, `net9.0`, `net10.0`, packed `net9.0` (build + run) and `net8.0` (build) consumers compiling `Expression<Func<SetPropertyCalls<T>, SetPropertyCalls<T>>>` and a direct `IRepositoryBase<T>` implementation without bulk methods.

## How to get to it (user POV)

- Call `await repository.ExecuteDeleteAsync(spec, ct)` or `await repository.ExecuteUpdateAsync(spec, setters, ct)` on a `RepositoryBase<T>` or `ContextFactoryRepositoryBaseOfT<TEntity, TContext>` subclass.
- Or import `OpenSpecification.EntityFrameworkCore` and call `await dbContext.Set<T>().ExecuteDeleteAsync(spec, ct)` or `await dbContext.Set<T>().ExecuteUpdateAsync(spec, setters, ct)` directly on a `DbSet<T>`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` containing #73, and `S` is `.agents/skills/verify-specification/bulk-operations`.

- **EF Core `net10.0` runtime driver.** Replace the EF Core consumer's `.cs` files with `"$S"/efcore/BulkOperations.cs`, then build (expecting 0 C# compiler warnings and `build: exit 0`; transitive `NU1902`/`NU1903` audit warnings on `Consumer.csproj` from `SqlServer` 10.0.14 are expected) and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-bulk-net10")
  rm "$C"/*.cs && cp "$S"/efcore/BulkOperations.cs "$C/"
  verify build "$C" 2>&1
  verify run "$C"
  ```

  Expected lines from `verify run "$C"`:

  | Label | Expected result |
  |---|---|
  | `repo-delete-where` | `count=1; tracked=0; saveCalls=0; db=[Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]` |
  | `repo-delete-zero` | `count=0; db=[Alpha:10:act, Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]` |
  | `repo-delete-search` | `count=1; db=[Alpha:10:act, Archive:5:del, Beta:20:act, Delta:40:act]` |
  | `repo-delete-ordered-paged` | `count=2; db=[Alpha:10:act, Archive:5:del, Delta:40:act]` |
  | `repo-delete-ignore-query-filters` | `count=1; db=[Alpha:10:act, Beta:20:act, Delta:40:act, Gamma:30:act]` |
  | `repo-delete-include-tag-post` | `count=1; tagInSql=True; postCalled=False; db=[Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]` |
  | `repo-update-where-tag-post` | `count=1; tracked=0; saveCalls=0; tagInQuery=True; postCalled=False; db=[Alpha:15:act, Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]` (on `net9.0`: includes `tagInSql=True`) |
  | `repo-update-zero` | `count=0; db=[Alpha:10:act, Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]` |
  | `repo-update-search` | `count=1; db=[Alpha:10:act, Archive:5:del, Beta:20:act, Delta:40:act, Gamma:35:act]` |
  | `repo-update-ordered-paged` | `count=2; db=[Alpha:10:act, Archive:5:del, Beta:120:act, Delta:40:act, Gamma:130:act]` |
  | `repo-update-ignore-query-filters` | `count=1; db=[Alpha:10:act, Archive:55:del, Beta:20:act, Delta:40:act, Gamma:30:act]` |
  | `repo-update-tfm-setter` | `tfm=net10+; count=1; category=Featured; db=[Alpha:77:act, Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]` (on `net9.0`: `tfm=net8-9; ...`) |
  | `factory-delete` | `count=1; created=1; disposed=1; db=[Alpha:10:act, Archive:5:del, Delta:40:act, Gamma:30:act]` |
  | `factory-update` | `count=1; created=1; disposed=1; db=[Alpha:10:act, Archive:5:del, Beta:22:act, Delta:40:act, Gamma:30:act]` |
  | `dbset-update` | `count=1; db=[Alpha:10:act, Archive:5:del, Beta:25:act, Delta:40:act, Gamma:30:act]` |
  | `dbset-delete` | `count=1; db=[Alpha:10:act, Archive:5:del, Delta:40:act, Gamma:30:act]` |
  | `dbset-efcore-noarg` | `count=4; db=[Archive:5:del]` |
  | `dbset-efcore-ct` | `count=4; db=[Archive:5:del]` |
  | `deferred-override-update` | `count=3; saveCalls=0; db=[Alpha:11:act, Archive:5:del, Beta:21:act, Delta:40:act, Gamma:31:act]` |
  | `deferred-override-delete` | `count=3; saveCalls=0; db=[Archive:5:del, Delta:40:act]` |
  | `transaction-rollback` | `upd=1; del=1; db=[Alpha:10:act, Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]` |
  | `null-guards-repo` | `delNull=ArgumentNullException(specification); updSpecNull=ArgumentNullException(specification); updSetNull=ArgumentNullException(setPropertyCalls); sqlCount=0; unchanged=True` |
  | `null-guards-factory` | `delNull=ArgumentNullException(specification); updSpecNull=ArgumentNullException(specification); updSetNull=ArgumentNullException(setPropertyCalls); created=0; sqlCount=0; unchanged=True` |
  | `null-guards-dbset` | `delNull=ArgumentNullException(specification); delDefault=ArgumentNullException(specification); updSpecNull=ArgumentNullException(specification); updSetNull=ArgumentNullException(setPropertyCalls); sqlCount=0; unchanged=True` |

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

  `verify warnings` reports 0 warnings across `net8.0`, `net9.0`, and `net10.0`. `C8` and `C9` both finish `warnings: 0` and `build: exit 0`, and `verify run "$C9"` prints the same table as `net10.0` (with `repo-update-where-tag-post` also printing `tagInSql=True`, proving `TagWith` is emitted in executed `UPDATE` SQL on EF Core 9, and `repo-update-tfm-setter` printing `tfm=net8-9`, proving the `#else` `Expression<Func<SetPropertyCalls<T>, SetPropertyCalls<T>>>` overload at runtime on SQL Server).

## Gotchas

- Remove the template's `.cs` files before copying `efcore/BulkOperations.cs` so there is only one top-level statements file (avoids CS8802).
- `BulkOperations.cs` compiles cleanly on `net8.0`, `net9.0`, and `net10.0` because C# binds `s => s.SetProperty(...)` to `Expression<Func<SetPropertyCalls<T>, SetPropertyCalls<T>>>` on `net8.0`/`net9.0` and to `Action<UpdateSettersBuilder<T>>` on `net10.0` without changing call-site syntax.
- EF Core 10.0.x drops `TagWith` comments during `UpdateExpression` SQL generation upstream (`dotnet/efcore#36908`), whereas `ExecuteDeleteAsync` emits them on both EF Core 9 and 10 and `ExecuteUpdateAsync` emits them on EF Core 9.
- `BulkOperations.cs` uses its own database (`VerifySpecificationBulkOpsEFCore`) and drops it in `finally`.
- Run `verify pack "$T"` before `--package` consumers. On a machine without a .NET 8 runtime, `net8.0` stops after `verify build "$C8"`, while `net9.0` runs end-to-end against SQL Server.
