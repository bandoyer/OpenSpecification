# v11 DeleteRangeAsync async materialization, projection guard, and AddRangeAsync materialization

Since #178, `DeleteRangeAsync(ISpecification<T>)` on `RepositoryBase<T>` and `ContextFactoryRepositoryBaseOfT<TEntity, TContext>` materializes matching entities asynchronously via `await ApplySpecification(...).ToListAsync(cancellationToken)` before calling `RemoveRange(entities)`, observing `cancellationToken` with zero synchronous `ReaderExecuting` DB calls; across `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, and `InMemoryRepository<T>`, it also rejects projection specifications (`ISpecification<T, TResult>` upcast to `ISpecification<T>`) with `NotSupportedException` before executing SQL or creating a factory `DbContext` (while preserving `PostProcessingAction` guard precedence and cross-entity acceptance). `AddRangeAsync(IEnumerable<T>)` on both EF Core repository bases throws `ArgumentNullException` eagerly on `null` (before creating a factory `DbContext`), materializes deferred sequences once (`entities as ICollection<T> ?? entities.ToList()`), passes the materialized collection to `AddRange`, and returns it with DB-generated keys populated (preserving `ICollection<T>` reference identity).

## Sub-features

- `async-delete-range`: `RepositoryBase<T>.DeleteRangeAsync(spec)` and `ContextFactoryRepositoryBaseOfT.DeleteRangeAsync(spec)` run `SELECT` exclusively via `ReaderExecutingAsync` (0 sync `ReaderExecuting` calls), delete matching rows, and dispose factory contexts.
- `canceled-delete-range`: `DeleteRangeAsync(spec, canceledToken)` throws `OperationCanceledException` across `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT`, and `InMemoryRepository<T>` with 0 SQL commands sent, 0 rows deleted, 0 `SaveChangesAsync` calls, and any created factory context disposed.
- `projection-guard-delete-range`: `Select`, `SelectMany`, `GroupBy`, and custom `ISpecification<T, TResult>` upcast to `ISpecification<T>` throw `NotSupportedException` naming the specification type with 0 SQL, 0 factory contexts created, and 0 rows deleted; `PostProcessingAction` throws its own `NotSupportedException` first; cross-entity `Specification<T>` also implementing `ISpecification<TOther, TResult>` still deletes matching `T` rows.
- `add-range-materialization`: deferred `Select(...)` passed to `AddRangeAsync` on `RepositoryBase<T>` (`AutoSaveChanges` true and false), `ContextFactoryRepositoryBaseOfT`, and `InMemoryRepository<T>` enumerates once and returns the actual saved instances with DB-generated keys populated on EF Core; passing an `ICollection<T>` (`T[]`) to the EF Core repositories returns that same instance.
- `add-range-null-guard`: `AddRangeAsync(null!)` throws `ArgumentNullException` (`entities`) eagerly across all three repositories with 0 SQL, 0 factory contexts created, and 0 rows added.
- `multi-tfm-and-docs`: `verify warnings` across `net10.0` and `net11.0`, packed `net10.0`/`net11.0` consumers, packed XML docs on `IRepositoryBase<T>`, and `CHANGELOG.md` `## Unreleased` entries.

## How to get to it (user POV)

- Call `await repository.DeleteRangeAsync(entitySpec, cancellationToken)` with an entity specification (`ISpecification<T>`).
- Call `var saved = await repository.AddRangeAsync(dtos.Select(d => new Entity { ... }), cancellationToken)` and iterate `saved` to read DB-generated keys without re-evaluating the projection.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` containing #178, and `S` is `.agents/skills/verify-specification/deleterange-addrange`.

- **EF Core and In-Memory self-checking driver (`net11.0`).** Replace an EF Core consumer's `.cs` files with `"$S"/efcore/DeleteRangeAddRangeDriver.cs`, build (0 warnings, `build: exit 0`), and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-deleterange-addrange-net11")
  verify replace-sources "$C" "$S"/efcore/DeleteRangeAddRangeDriver.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `DeleteRangeAddRangeDriver.cs` asserts every check internally and exits `0` only when all checks pass and prints `ALL CHECKS PASSED`.

- **Multi-TFM warnings, packed `net10.0` / `net11.0` consumers, and XML docs.** Pack the tree, check warnings on both libraries across `net10.0` and `net11.0`, drive packed consumers, and inspect `OpenSpecification.xml` inside the packed `.nupkg`:

  ```bash
  verify pack "$T"
  .agents/skills/verify-specification/tests/warnings.sh
  verify warnings "$T/src/OpenSpecification/OpenSpecification.csproj"
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"

  for fw in net10.0 net11.0; do
    CP=$(verify efcore-consumer --package --framework "$fw" "$T" "$(basename "$T")-deleterange-addrange-pkg-$fw")
    verify replace-sources "$CP" "$S"/efcore/DeleteRangeAddRangeDriver.cs
    verify build "$CP" 2>&1
    verify run "$CP"
  done
  ```

  Both `verify warnings` runs report 0 warnings across `net10.0` and `net11.0`, and both packed consumers finish with `build: exit 0` and `verify run` exit `0` (`ALL CHECKS PASSED`).

## Gotchas

- `DeleteRangeAddRangeDriver.cs` uses its own database (`VerifySpecificationDeleteRangeAddRangeEFCore`) and drops it in `finally`.
- Run `verify pack "$T"` before `--package` consumers.
