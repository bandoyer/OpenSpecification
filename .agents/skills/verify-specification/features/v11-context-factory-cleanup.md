# v11 ContextFactoryRepositoryBase cleanup

Since #181, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>` is renamed to `ContextFactoryRepositoryBase<TEntity, TContext>` (file `ContextFactoryRepositoryBase.cs`), all 26 factory call sites use `await DbContextFactory.CreateDbContextAsync(cancellationToken)` (including `AsAsyncEnumerableCore`), `DbContextFactory` and `SpecificationEvaluator` are exposed as `protected` get-only properties with constructor `ArgumentNullException` guards, empty `AddRangeAsync([])` and `DeleteRangeAsync([])` short-circuit without creating a `DbContext` or calling `SaveChangesAsync` (after validating non-null `entities` with single-pass materialization), and `ApplySpecification<TResult>` validates `ArgumentNullException.ThrowIfNull(specification)` on both `ContextFactoryRepositoryBase<TEntity, TContext>` and `RepositoryBase<T>`.

## Sub-features

- `async-*`: all 27 public methods on `ContextFactoryRepositoryBase<TEntity, TContext>` (reads, paging, entity and projected `AsAsyncEnumerable`, writes, and bulk operations) invoke `IDbContextFactory<TContext>.CreateDbContextAsync(cancellationToken)` with the caller's exact `CancellationToken`, make 0 synchronous `CreateDbContext()` calls, and dispose every created context.
- `cancel-*` and `cancel-mid-creation-delete-range-spec`: passing a pre-canceled `CancellationToken` across all 27 public methods throws `OperationCanceledException` before DB work with 0 synchronous `CreateDbContext()` calls, 0 contexts created/leaked, and 0 SQL commands sent (`DeleteRangeAsync(ISpecification<TEntity>)` fails fast eagerly before invoking the factory per `#178`, while all other 26 overloads pass the pre-canceled token into `CreateDbContextAsync`), and canceling mid-creation inside `CreateDbContextAsync` on `DeleteRangeAsync(ISpecification<TEntity>, ct)` cancels with 0 SQL and 0 leaked contexts.
- `protected-*` and `ctor-null-guards`: `DbContextFactory` and `SpecificationEvaluator` are `protected` get-only properties usable by derived subclasses for both custom queries (`protected-custom-subclass-query`) and persisted writes (`protected-custom-subclass-write`) against SQL Server, and passing `null` to either constructor parameter throws `ArgumentNullException` (`"dbContextFactory"` or `"specificationEvaluator"`) with 0 factory calls.
- `empty-add-range-*`, `empty-delete-range-*`, `null-range-guards`, `deferred-add-range-single-pass`, `deferred-delete-range-single-pass`: empty `AddRangeAsync([])` and `DeleteRangeAsync([])` (array and single-pass `SinglePassEnumerable<T>` rejecting second `GetEnumerator()` calls) create 0 contexts, send 0 SQL, and call `SaveChangesAsync` 0 times (`AddRangeAsync` preserves empty `ICollection<T>` reference identity); `null` throws `ArgumentNullException("entities")` with 0 contexts; non-empty deferred `AddRangeAsync` and `DeleteRangeAsync` enumerate `SinglePassEnumerable<T>` once (`Enumerations == 1`) and persist/delete rows cleanly.
- `apply-specification-projection-null-guards`: calling `ApplySpecification<TResult>(null!, ...)` on both `ContextFactoryRepositoryBase<TEntity, TContext>` and `RepositoryBase<T>` throws `ArgumentNullException("specification")` before invoking `ISpecificationEvaluator.GetQuery`.
- `compile-fail-context-factory-cleanup`: referencing removed `ContextFactoryRepositoryBaseOfT<TEntity, TContext>` fails with `CS0246`, and assigning to read-only `DbContextFactory` / `SpecificationEvaluator` fails with `CS0200`.

## How to get to it (user POV)

- Derive from `ContextFactoryRepositoryBase<TEntity, TContext>` with an `IDbContextFactory<TContext>`, and access `DbContextFactory` and `SpecificationEvaluator` directly in custom subclass methods.
- Pass a `CancellationToken` to any async repository method or `.WithCancellation(token)` to `AsAsyncEnumerable(...)` so custom async context factories observe cancellation.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` containing #181, and `S` is `.agents/skills/verify-specification/context-factory-cleanup`.

- **EF Core self-checking driver (`net10.0` and `net11.0`).** Replace an EF Core consumer's `.cs` files with `"$S"/efcore/ContextFactoryCleanupDriver.cs`, build, and run:

  ```bash
  for fw in net10.0 net11.0; do
    C=$(verify efcore-consumer --framework "$fw" "$T" "$(basename "$T")-context-factory-cleanup-$fw")
    verify replace-sources "$C" "$S"/efcore/ContextFactoryCleanupDriver.cs
    verify build "$C" 2>&1
    verify run "$C"
  done
  ```

  `ContextFactoryCleanupDriver.cs` prints `PASS` for every check, ends with `ALL CHECKS PASSED`, and exits `0`.

- **Compile-failure and driver compatibility checks.** Run:

  ```bash
  .agents/skills/verify-specification/tests/compile-fail.sh --ref <commit> --fixture context-factory-cleanup
  .agents/skills/verify-specification/tests/feature-compatibility.sh
  ```

  Expect exit `0` with `LegacyContextFactoryNameChecks.cs (1/1 marked lines rejected: CS0246)`, `ReadOnlyProtectedMemberChecks.cs (2/2 marked lines rejected: CS0200)`, and all registered drivers green on `HEAD` and declared historical baselines (`94a3f00`).

- **Docs snippets and multi-TFM warnings.** Run:

  ```bash
  .agents/skills/verify-specification/tests/warnings.sh
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"
  ```

  Expect 0 warnings across `net10.0` and `net11.0`, and drive `.agents/skills/verify-specification/agent-docs/docs-example.sh` for `readme-nuget.md` and `skills/openspecification/SKILL.md` on `net10.0` and `net11.0` ([Agent-facing docs](./agent-docs.md)).

## Gotchas

- `ContextFactoryCleanupDriver.cs` uses its own database (`VerifySpecificationContextFactoryCleanupEFCore`) and drops it in `finally`.
- Standalone `net10.0` consumers restoring `Microsoft.EntityFrameworkCore.SqlServer 10.0.14` may emit transitive `NU1902`/`NU1903` advisories for `System.Security.Cryptography.Pkcs 9.0.11`; C# compiler warnings and `verify warnings` on `OpenSpecification.EntityFrameworkCore.csproj` remain 0.
