# v11 unit-of-work split and context-factory repository contract

Since #128, `IRepositoryBase<T>` has no `SaveChangesAsync`. A caller that commits staged writes injects the new non-generic `OpenSpecification.IUnitOfWork` (`Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)`), which `RepositoryBase<T>` implements, or composes `IRepository<T> : IRepositoryBase<T>, IUnitOfWork`. `ContextFactoryRepositoryBaseOfT<TEntity, TContext>` implements `IRepositoryBase<TEntity>` only, saves each write on the context it makes for that call, has every public method `virtual`, and keeps its per-call save helper `SaveChangesAsync(TContext, CancellationToken)` as a `protected virtual` hook. `EFRepositoryFactory<TRepository, TConcreteRepository, TContext>` and `IRepositoryFactory<TRepository>` are removed: a caller injects `IDbContextFactory<TContext>`, makes and disposes the context, and constructs the repository over it.

## Sub-features

Each ID is a label the driver prints after `PASS` or `FAIL`.

- `uow-*`: a `RepositoryBase<T>` subclass with `AutoSaveChanges => false` stages two adds through `IRepositoryBase<T>` (nothing in the table yet), then `IUnitOfWork.SaveChangesAsync` returns 2 and a fresh context reads both rows; the same through a composite `IRepository<T>`.
- `factory-*`: the context-factory repository injected as `IRepositoryBase<T>` is not an `IUnitOfWork`, and `AddAsync` persists at once with `1 context made, 1 disposed`.
- `override-*`: a subclass overriding all 27 public methods (25 before #84 added the projection `CountAsync<TResult>` / `AnyAsync<TResult>`) records each one it reaches and returns what a plain factory repository returns, for every read (including `PagedListAsync` and both `AsAsyncEnumerable` overloads) and every write (including `ExecuteUpdateAsync` and `ExecuteDeleteAsync`), disposing every context.
- `reflection-*`: 27 public methods declared on `ContextFactoryRepositoryBaseOfT<,>`, none non-virtual or sealed; its only `SaveChangesAsync` is `protected virtual SaveChangesAsync(TContext, CancellationToken)`; `IRepositoryBase<T>` and its base interfaces declare no `SaveChangesAsync`; `IUnitOfWork` is a public non-generic interface in `OpenSpecification` with one member; `RepositoryBase<T>` implements it and the factory repository doesn't; no `EFRepositoryFactory` or `IRepositoryFactory` type exists in either assembly.
- `hook-*`: a subclass overriding the protected save hook sees it called once per write (`AddAsync`, `AddRangeAsync`, `UpdateAsync`, `UpdateRangeAsync`, `DeleteAsync`, both `DeleteRangeAsync` overloads), on the context made for that call, which is disposed afterwards.
- `failure-*`: `AddAsync` with a key that already exists throws `DbUpdateException`, and a hook override that throws `InvalidOperationException("audit failed")` surfaces it from `AddAsync`; each disposes its one context and leaves the table unchanged.
- `migration-*`: `await using var db = await dbContextFactory.CreateDbContextAsync(); var repo = new CountryRepository(db);` then a commit through `IUnitOfWork` persists the row with `1 context made, 1 disposed`.
- `compile-fail-unit-of-work-split`: a consumer calling `SaveChangesAsync` through `IRepositoryBase<T>`, assigning the factory repository to `IUnitOfWork`, calling its protected save helper or a token-only `SaveChangesAsync` from outside, or naming `EFRepositoryFactory<,,>` / `IRepositoryFactory<>` fails to compile, while `IUnitOfWork u = repositoryBase;`, `IRepositoryBase<T> r = factoryRepo;`, and the composite interface build.

## How to get to it (user POV)

- Inject `IUnitOfWork` (or a composite `IRepository<T> : IRepositoryBase<T>, IUnitOfWork`) where code calls `SaveChangesAsync`, backed by a `RepositoryBase<T>` subclass.
- Derive from `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, override any public method or the protected `SaveChangesAsync(TContext, CancellationToken)` hook, and inject it as `IRepositoryBase<T>`.
- Replace `EFRepositoryFactory` with `IDbContextFactory<TContext>` and a repository constructed over a context the caller disposes.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #128 or later, and `S` is `.agents/skills/verify-specification/unit-of-work-split`.

- **Self-checking EF Core driver.** Replace a consumer's `.cs` files with `"$S"/efcore/*.cs`, then build and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-unit-of-work-split")
  verify replace-sources "$C" "$S"/efcore/*.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `verify build` ends `build: exit 0`. `verify run` prints `PASS` on every line, ends `unit-of-work-split: ALL PASS`, and exits 0.

- **Compile-failure checks.** Run:

  ```bash
  .agents/skills/verify-specification/tests/compile-fail.sh --ref <commit> --fixture unit-of-work-split
  ```

  Expect exit `0` with `ok: unit-of-work-split/compile-fail/UnitOfWorkSplitChecks.cs (7/7 marked lines rejected: ...)`.

- **Release notes.** Read `CHANGELOG.md`'s `## Unreleased` → `### Breaking changes`: `#### OpenSpecification` has the `IRepositoryBase<T>.SaveChangesAsync` removal with the `IUnitOfWork` / composite-interface migration, and `#### OpenSpecification.EntityFrameworkCore` has the context-factory repository's virtual methods and `protected` save helper and the `EFRepositoryFactory` / `IRepositoryFactory` removal with the `IDbContextFactory<TContext>` snippet, each ending with a #128 link.

## Gotchas

- Remove the template's `.cs` files before copying `efcore/UnitOfWorkSplitDriver.cs`, so there is only one top-level statements file (avoids `CS8802`).
- A tree before #128 builds neither the driver nor the compile-fail fixture: `IUnitOfWork` doesn't exist there (`CS0246` on unmarked lines too), and the `protected` hook overrides fail with `CS0507`. To compare with such a tree, diff the default EF Core consumers' `verify run` output, which neither side's `SaveChangesAsync` shape changes.
- The reflection checks read methods declared on `ContextFactoryRepositoryBaseOfT<,>` only (`BindingFlags.DeclaredOnly`), so `Object.GetType()` isn't counted.
