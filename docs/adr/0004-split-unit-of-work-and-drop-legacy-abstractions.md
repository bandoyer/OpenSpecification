# Split Unit of Work from repositories and remove caching flags and single-result base types

v11 removed `SaveChangesAsync` from `IRepositoryBase<T>` in favor of a separate `IUnitOfWork` interface, and removed `EnableCache`/`WithCacheKey` and `SingleResultSpecification<T>` entirely. **Factory Repositories** create a fresh `DbContext` per call and cannot defer commits, `EnableCache` was a metadata flag the library never cached against, and `SingleResultSpecification<T>` duplicated `Specification<T>` solely to gate `SingleOrDefaultAsync`.

## Considered Options

- **Keep `SaveChangesAsync` on `IRepositoryBase<T>`**: forces **Factory Repositories** to implement a method that either throws or does nothing, violating interface substitutability.
- **Ship a built-in query cache**: couples the specification library to a specific caching backend, serialization format, and invalidation policy.
- **Keep `SingleResultSpecification<T>`**: splits specification inheritance into parallel hierarchies for a guarantee the database or `SingleOrDefaultAsync` already enforces at execution time.
- **Separate `IUnitOfWork` and drop unused abstractions (chosen)**: **Scoped Repositories** and the **Test Repository** implement `IUnitOfWork`, **Factory Repositories** do not, `SingleOrDefaultAsync` accepts any **Specification**, and applications handle caching in their own layer (such as `HybridCache`).

## Consequences

- Handlers that stage multiple writes under `AutoSaveChanges = false` inject `IUnitOfWork` alongside `IRepositoryBase<T>` (registered to the same scoped repository instance).
- Custom metadata that previously rode on `CacheKey` belongs in `Specification<T>.Items` (read non-allocatingly via `HasItems`/`TryGetItem`).
