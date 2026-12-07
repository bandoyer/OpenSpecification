# v11 caching, SingleResultSpecification, and IsChainDiscarded removals

Since #127, `EnableCache`, `WithCacheKey`, `CacheKey`, `CacheEnabled`, `ICacheSpecificationBuilder<T>`, `ICacheSpecificationBuilder<T, TResult>`, `SingleResultSpecification<T>`, `SingleResultSpecification<T, TResult>`, `ISingleResultSpecification`, `ISingleResultSpecification<T>`, `ISingleResultSpecification<T, TResult>`, and the obsolete static `Specification<T>.IsChainDiscarded` tombstone are removed. `SingleOrDefaultAsync` on `IReadRepositoryBase<T>`, `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, and `DbSetExtensions` accepts `ISpecification<T>` and `ISpecification<T, TResult>` directly.

## Sub-features

- `compile-fail-removals`: a consumer referencing any of the 16 removed API forms fails to compile (`CS1061`, `CS0246`, or `CS0117`).
- `reflection-surface`: reflection over the `OpenSpecification` assembly finds none of the removed types, properties, methods, or fields, and confirms `IReadRepositoryBase<T>.SingleOrDefaultAsync` takes `ISpecification<T>` and `ISpecification<T, TResult>`.
- `single-or-default-direct`: plain `Specification<T>` / `Specification<T, TResult>` (including typed as `ISpecification<T>` / `ISpecification<T, TResult>`) work with `SingleOrDefaultAsync` across `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>` (disposing every created context), and `DbSetExtensions` for 1 match, 0 matches (`null`), 2 matches (`InvalidOperationException`), and cancelled tokens (`TaskCanceledException`).
- `dbset-single-null-guards`: `DbSet.SingleOrDefaultAsync(default)` and `DbSet.SingleOrDefaultAsync(null)` warn `CS8625` under nullable and throw `ArgumentNullException` naming `specification`.
- `custom-ispecification`: a custom `ISpecification<T>` class omitting `CacheKey`, `CacheEnabled`, and `Query` builds and executes through `SingleOrDefaultAsync`.

## How to get to it (user POV)

- Derive specifications directly from `Specification<T>` or `Specification<T, TResult>` and pass them to `SingleOrDefaultAsync` on a repository or `DbSet<T>`.
- Implement `ISpecification<T>` without `CacheKey`, `CacheEnabled`, or `Query`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #127 or later, `B` is `verify tree $(git merge-base origin/HEAD HEAD)`, and `S` is `.agents/skills/verify-specification/v11-removals`.

- **Self-checking EF Core driver and nullable probes.** Replace a consumer's `.cs` files with `"$S"/efcore/*.cs` and `"$S"/probes/*.cs`, then build and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-v11-removals")
  rm "$C"/*.cs && cp "$S"/efcore/*.cs "$S"/probes/*.cs "$C/"
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `verify build` prints `probe efcore-dbset-single-default (SingleOrDefaultProbes.cs:10): got CS8625; an annotated provider gives CS8625`, `probe efcore-dbset-single-null (SingleOrDefaultProbes.cs:11): got CS8625; an annotated provider gives CS8625`, and ends `build: exit 0`. `verify run` prints `PASS` on every check, ends `v11-removals: ALL PASS`, and exits 0.

- **Compile-failure checks for removed APIs.** Copy `"$S"/compile-fail/RemovedApiChecks.cs` into a dedicated consumer and build it:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-v11-removals-compile-fail")
  cp "$S"/compile-fail/RemovedApiChecks.cs "$C/"
  verify build "$C" 2>&1
  ```

  Expect `build: exit 1` and a compiler error on all 16 marked lines (`ENABLECACHE_ENTITY`, `ENABLECACHE_PROJ`, `ENABLECACHE_GROUPED`, `WITHCACHEKEY_ENTITY`, `WITHCACHEKEY_PROJ`, `WITHCACHEKEY_GROUPED`, `CACHEKEY_PROP`, `CACHEENABLED_PROP`, `ICACHEBUILDER_ENTITY`, `ICACHEBUILDER_PROJ`, `SINGLERESULT_CLASS_ENTITY`, `SINGLERESULT_CLASS_PROJ`, `ISINGLERESULT_NONGENERIC`, `ISINGLERESULT_ENTITY`, `ISINGLERESULT_PROJ`, `ISCHAINDISCARDED_FIELD`).

- **Default consumer diff and historical probes.** Run `verify run` on default EF Core consumers for `$B` and `$T` and `diff` their outputs (confirming both hold all expected query rows), and run `.agents/skills/verify-specification/tests/probes.sh` (which builds both `HEAD` and pre-#11 `9fb6d84` on LF and CRLF probe files).

## Gotchas

- Remove the template's `.cs` files before copying `efcore/V11RemovalsDriver.cs` so there is only one top-level statements file (avoids `CS8802`).
- Put `RemovedApiChecks.cs` in its own consumer so its expected compiler errors do not block the runnable driver.
- `bin/verify` defines `HAS_SINGLE_RESULT_SPEC` when a tree still has `src/<library>/SingleResultSpecification.cs`, so the default consumer and `tests/probes.sh` continue building historical trees alongside v11 trees.
