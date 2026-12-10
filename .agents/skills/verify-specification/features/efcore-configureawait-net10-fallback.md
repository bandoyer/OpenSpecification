# EF Core ConfigureAwait(false) and #if NET10_0 CountDistinctAsync fallback (#215)

Since #215, `OpenSpecification.EntityFrameworkCore` uses `.ConfigureAwait(false)` across every internal `await` expression, `await using` `DbContext` disposal, and `AsAsyncEnumerableCore` `await foreach` loop in `RepositoryBase<T>`, `ContextFactoryRepositoryBase<TEntity, TContext>`, `DbSetExtensions`, and `PagedQuery`, avoiding unnecessary synchronization-context hops and deadlocks in `SynchronizationContext`-bound hosts (such as Blazor `RendererSynchronizationContext` or sync-over-async callers). In addition, `PagedQuery.CountDistinctAsync`'s EF Core 10 positional-record `GroupBy(x => x).CountAsync()` fallback and `ParameterizedConstructorFinder` are guarded with `#if NET10_0` so `net11.0` compiles them away completely and executes `Distinct().CountAsync()` directly without retrying on `InvalidOperationException`, while `net10.0` retains the fallback.

## Sub-features

- `repo-*`: all async reads, `DeleteRangeAsync(spec)` (both SQL Server and isolated `SaveChangesAsync` second await), bulk operations, `AutoSaveChanges == false`, and all 7 change-tracked writes via a yielding `DbContext.SaveChangesAsync` override on `RepositoryBase<T>` complete under a blocking single-threaded `SynchronizationContext` with `0` `Post` callbacks and `0` deadlocks; real SQL Server change-tracked writes under a pumping single-threaded `SynchronizationContext` incur `0` extra `SynchronizationContext.Post` hops beyond bare `DbContext.SaveChangesAsync()` (EF Core 10/11's own `StateManager.SaveChangesAsync` calls `.ConfigureAwait(acceptAllChangesOnSuccess: true)`).
- `dbset-*`: all 16 async `DbSetExtensions` overloads (`ToListAsync`, `ToEnumerableAsync`, `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `CountAsync`, `AnyAsync`, `ToPagedListAsync` 4-arg and 5-arg, `ExecuteDeleteAsync`, `ExecuteUpdateAsync`) complete under a blocking single-threaded `SynchronizationContext` with `0` `Post` callbacks.
- `factory-phase1-yield-create-*`, `factory-phase2-sync-create-yield-io-*`, and `factory-phase3-dispose-*`: all 27 public methods on `ContextFactoryRepositoryBase<TEntity, TContext>` (including real SQL Server writes in Phase 1 under a deterministically gated async `CreateDbContextAsync`, all 7 yielding `SaveChangesAsync` hook writes including `DeleteRangeAsync(spec)` in Phase 2 when `CreateDbContextAsync` is synchronous, entity and projected `AsAsyncEnumerable` full enumeration, early break, pre-canceled and live-after-first-item cancellation disposal, and exception-path disposal, plus `SingleOrDefaultAsync` multi-match failure and a hanging-disposal timeout self-check) complete with `0` `SynchronizationContext.Post` callbacks and dispose every created `DbContext` across isolated yielding `CreateDbContextAsync`, yielding query/save, and yielding `DbContext.DisposeAsync()` phases (with Phase 3 asserting `DisposeAsync()` entered on the captured `SynchronizationContext`).
- `pagedquery-*`: `PagedQuery.ToPagedResultAsync` (isolated count await and isolated page await) and, on `net10.0`, `CountDistinctAsync` (both primary and `GroupBy` fallback awaits) complete with `0` `SynchronizationContext.Post` callbacks.
- `positional-distinct-sql-real`, `net10-fallback-runs-*` / `net11-no-fallback-*`, `assembly-net10-has-fallback` / `assembly-net11-compiled-out-fallback`, and `failure-*`: distinct positional-record `CountAsync` and `PagedListAsync` (`Select`, `SelectMany`, `GroupBy`) succeed against SQL Server on both frameworks; an observing `IAsyncQueryProvider` throwing exact `InvalidOperationException` triggers the `GroupBy(x => x).CountAsync()` fallback on `net10.0` (`ExecuteCount == 2`, `GroupByFallbackCount == 1`) and propagates the original exception immediately with `0` fallbacks on `net11.0` (`ExecuteCount == 1`, `GroupByFallbackCount == 0`); `ParameterizedConstructorFinder` / `ContainsParameterizedConstructor` exist only in the `net10.0` assembly; and untranslatable-predicate, disposed-context, and `Skip`/`Take` failure paths pass with `0` SQL.
- `nonbreaking-faulted-task-guards`: async `null` specification guards still return faulted `Task`s across `RepositoryBase<T>`, `ContextFactoryRepositoryBase<TEntity, TContext>`, and `DbSetExtensions`.

## How to get to it (user POV)

- Call any async method on `RepositoryBase<T>`, `ContextFactoryRepositoryBase<TEntity, TContext>`, or `DbSetExtensions` from a `SynchronizationContext`-bound host (such as Blazor) or sync-over-async boundary without incurring synchronization-context hops or deadlocks.
- Call `CountAsync` or `PagedListAsync` / `ToPagedListAsync` with a distinct positional-record projection on `net10.0` (EF Core 10 fallback active) or `net11.0` (native EF Core 11 translation, fallback compiled away).

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` containing #215, and `S` is `.agents/skills/verify-specification/efcore-configureawait-net10-fallback`.

- **EF Core self-checking driver (`net10.0` and `net11.0`, project and packed `--package`).** Pack the tree, build and run the driver on both target frameworks via project reference and `--package`:

  ```bash
  verify pack "$T"
  for fw in net10.0 net11.0; do
    C=$(verify efcore-consumer --framework "$fw" "$T" "$(basename "$T")-efcore-configureawait-$fw")
    verify replace-sources "$C" "$S"/efcore/EfCoreConfigureAwaitNet10FallbackDriver.cs
    verify build "$C" 2>&1
    verify run "$C"

    CP=$(verify efcore-consumer --package --framework "$fw" "$T" "$(basename "$T")-efcore-configureawait-pkg-$fw")
    verify replace-sources "$CP" "$S"/efcore/EfCoreConfigureAwaitNet10FallbackDriver.cs
    verify build "$CP" 2>&1
    verify run "$CP"
  done
  ```

  Every run prints `PASS` for every check, ends with `ALL CHECKS PASSED`, and exits `0`.

- **Multi-TFM warnings and NativeAOT/trim smoke test.** Run:

  ```bash
  .agents/skills/verify-specification/tests/warnings.sh
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"
  .agents/skills/verify-specification/tests/aot-publish.sh --root "$T"
  ```

  Expect 0 warnings from `verify warnings` across `net10.0` and `net11.0`, and `aot-publish.sh` exit `0` with 0 `OpenSpecification*`-origin `IL*` warnings.

## Gotchas

- `EfCoreConfigureAwaitNet10FallbackDriver.cs` uses its own database (`VerifySpecificationEfCoreConfigureAwaitNet10FallbackEFCore`) and drops it in `finally`.
- Run `verify pack "$T"` before `--package` consumers.
- Standalone `net10.0` consumers restoring `Microsoft.EntityFrameworkCore.SqlServer 10.0.14` may emit transitive `NU1902`/`NU1903` advisories for `System.Security.Cryptography.Pkcs 9.0.11`; library builds (`verify warnings`) still report 0 warnings.
- EF Core 10 and 11's own `StateManager.SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken)` internally awaits `SaveChangesAsync(entriesToSave, cancellationToken).ConfigureAwait(acceptAllChangesOnSuccess)` (where `acceptAllChangesOnSuccess` defaults to `true`), so calling `DbContext.SaveChangesAsync()` while a `SynchronizationContext` is still active posts 1 callback inside EF Core itself. `ContextFactoryRepositoryBase` avoids it on real async `CreateDbContextAsync` (Phase 1) and `RepositoryBase<T>.DeleteRangeAsync(spec)` avoids it after `ToListAsync().ConfigureAwait(false)`; direct `RepositoryBase<T>` and sync-factory writes prove `0` `OpenSpecification` captures via a yielding `SaveChangesAsync` override under `BlockingSingleThreadSyncContext` plus `0` extra hops beyond bare `DbContext.SaveChangesAsync()` on real SQL Server under `PumpingSingleThreadSyncContext`.
