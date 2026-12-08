# EF Core bulk operations (ExecuteDeleteAsync and ExecuteUpdateAsync)

Since #73, `OpenSpecification.EntityFrameworkCore` exposes specification-backed set-based bulk writes (`ExecuteDeleteAsync` and `ExecuteUpdateAsync`) on `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, and `DbSetExtensions`; since #84, `IRepositoryBase<T>` declares `ExecuteDeleteAsync` too, while `ExecuteUpdateAsync` stays off the interface. Both require an entity specification (`ISpecification<T>`) and throw `NotSupportedException` eagerly for projection specifications (`ISpecification<T, TResult>` for the same entity type `T`, while still accepting an `ISpecification<T>` that happens to implement `ISpecification<TOther, TResult>` for a different entity type). Both evaluate the full entity specification (`SpecificationEvaluationStage.Full`, preserving `Where`, `Search`, `OrderBy`/`Skip`/`Take` batch limits, `IgnoreQueryFilters`, and `TagWith`, while ignoring `PostProcessingAction`), bypass the `ChangeTracker` and `AutoSaveChanges`, enlist in ambient `DbContext` transactions, and validate `source`, `specification`, and `setPropertyCalls` eagerly. `Include` does not throw, though EF Core can emit an `INNER JOIN` when an included required navigation targets an entity with a global query filter (`ExecuteDeleteAsync` emits the join while `ExecuteUpdateAsync` omits it). `ExecuteUpdateAsync` takes `Action<UpdateSettersBuilder<T>>` across `net10.0` and `net11.0`.

## Sub-features

- `repo-bulk`: `RepositoryBase<T>.ExecuteDeleteAsync` and `ExecuteUpdateAsync` across `Where`, zero matches, `Search`, `OrderBy` + `Skip`/`Take`, `IgnoreQueryFilters`, `Include`, `TagWith` (verified in executed SQL on `DELETE` and on the evaluated `IQueryable` for `UPDATE`), ignored `PostProcessingAction`, zero tracked entities, and zero `SaveChangesAsync` calls.
- `factory-and-dbset-bulk`: `ContextFactoryRepositoryBaseOfT<TEntity, TContext>` (creating and disposing one `DbContext` per call) and `DbSetExtensions` (`ExecuteDeleteAsync`/`ExecuteUpdateAsync`, plus EF Core's built-in `ExecuteDeleteAsync()` and `ExecuteDeleteAsync(CancellationToken.None)` overload preservation).
- `autosave-override-transaction`: `RepositoryBase<T>` subclass overriding `AutoSaveChanges => false` and `ApplySpecification` persists immediately without calling `SaveChangesAsync`, honors the override, and rolls back cleanly inside an uncommitted `BeginTransactionAsync()`.
- `null-guards-and-default-probe`: eager `ArgumentNullException` (`"specification"` / `"setPropertyCalls"`) before SQL or `CreateDbContext()` on all three types and `dbSet.ExecuteDeleteAsync(default!)`, plus `CS8625` probe for `dbSet.ExecuteDeleteAsync(default)`.
- `projection-guard-and-include`: eager `NotSupportedException` (0 SQL, 0 factory contexts, rows untouched) when passing grouped (`GroupBy`/`Having`), post-projection ordered (`Select(...).OrderBy(...)`), or `Select` projection specifications to all six bulk methods; cross-entity acceptance when a `Specification<T>` also implements `ISpecification<TOther, TResult>`; and required-navigation `Include` join behavior on `ExecuteDeleteAsync` vs `ExecuteUpdateAsync`.
- `multi-tfm-and-compat`: `verify warnings` across `net10.0` and `net11.0`, packed `net10.0` and `net11.0` consumers compiling `Action<UpdateSettersBuilder<T>>` and a direct `IRepositoryBase<T>` implementation without bulk methods.

## How to get to it (user POV)

- Call `await repository.ExecuteDeleteAsync(spec, ct)` or `await repository.ExecuteUpdateAsync(spec, setters, ct)` on a `RepositoryBase<T>` or `ContextFactoryRepositoryBaseOfT<TEntity, TContext>` subclass.
- Or import `OpenSpecification.EntityFrameworkCore` and call `await dbContext.Set<T>().ExecuteDeleteAsync(spec, ct)` or `await dbContext.Set<T>().ExecuteUpdateAsync(spec, setters, ct)` directly on a `DbSet<T>`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at v11 (#126+ and #127+, containing #73), and `S` is `.agents/skills/verify-specification/bulk-operations`.

- **EF Core self-checking runtime driver (`net10.0` and `net11.0`).** Replace the EF Core consumer's `.cs` files with `"$S"/efcore/BulkOperations.cs`, then build (expecting 0 C# compiler warnings and `build: exit 0`) and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-bulk-net11")
  verify replace-sources "$C" "$S"/efcore/BulkOperations.cs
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

- **Multi-TFM warnings and packed `net10.0` / `net11.0` consumers.** Pack the tree, check warnings across both frameworks, then drive packed `net10.0` and `net11.0` consumers:

  ```bash
  verify pack "$T"
  .agents/skills/verify-specification/tests/warnings.sh
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"

  for fw in net10.0 net11.0; do
    CP=$(verify efcore-consumer --package --framework "$fw" "$T" "$(basename "$T")-bulk-pkg-$fw")
    verify replace-sources "$CP" "$S"/efcore/BulkOperations.cs
    verify build "$CP" 2>&1
    verify run "$CP"
  done
  ```

  `verify warnings` reports 0 warnings across `net10.0` and `net11.0`. Both packed consumers finish with `build: exit 0` and `verify run` exits `0` asserting all 29 checks with `tfm=net10+` on `repo-update-tfm-setter`.

## Gotchas

- Remove the template's `.cs` files before copying `efcore/BulkOperations.cs` so there is only one top-level statements file (avoids CS8802).
- EF Core 10.0.x drops `TagWith` comments during `UpdateExpression` SQL generation upstream (`dotnet/efcore#36908`), whereas `ExecuteDeleteAsync` emits them.
- `BulkOperations.cs` uses its own database (`VerifySpecificationBulkOpsEFCore`) and drops it in `finally`.
- Run `verify pack "$T"` before `--package` consumers.
