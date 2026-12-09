---
layout: default
title: How to use the Built In Abstract Repository
parent: Usage
nav_order: 4
---

# How to use the Built In Abstract Repository

This library primarily provides facilities for creating and evaluating specifications. However, because specifications are often used alongside the repository pattern, it also includes base repository implementations.

It's important to note that application requirements can vary widely, so this library does not attempt to offer a one-size-fits-all solution. Instead, the base implementations are designed to serve as reference points or starting templates for your own customized repositories.

Define your `IRepository<>` and `Repository<>` by inheriting from the base constructs as shown below.

```csharp
public interface IRepository<T> : IRepositoryBase<T> where T : class
{
    // Define additional contracts if necessary.
}

public class Repository<T> : RepositoryBase<T>, IRepository<T> where T : class
{
    public Repository(SampleDbContext dbContext) : base(dbContext)
    {
    }

    // Implement additional behavior if necessary.
    // All base methods are marked as virtual and can be overloaded.
}
```

Then register the repository in your dependency injection container.

```csharp
builder.Services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
```

That’s it! You can now inject `IRepository<>` into your services and use it to query your data. The base repository exposes methods with canonical naming conventions that should be self-explanatory.

### Example usage.

```csharp
public class CustomerByLastNameSpec : Specification<Customer>
{
    public CustomerByLastNameSpec(string lastName)
    {
        Query.Where(c => c.LastName == lastName)
             .Include(x => x.Addresses)
             .OrderBy(x => x.FirstName);
    }
}
```

```csharp
app.MapGet("/customers/{lastName}", 
    async (IRepository<Customer> customerRepo, string lastName, CancellationToken cancellationToken) =>
{
    var spec = new CustomerByLastNameSpec(lastName);
    var customers = await customerRepo.ListAsync(spec, cancellationToken);
    return customers;
});
```

### SingleOrDefaultAsync method

`SingleOrDefaultAsync` accepts any `ISpecification<T>` or `ISpecification<T, TResult>` directly (matching `FirstOrDefaultAsync`). It returns the single matching element or `default` when no rows match (`null` for reference types and nullable value types; project to a nullable type such as `int?` when you need to distinguish an empty result from a default value like `0`), and throws `InvalidOperationException` if more than one row matches.

```csharp
public class CustomerByIdSpec : Specification<Customer>
{
    public CustomerByIdSpec(int id)
    {
        Query.Where(c => c.Id == id);
    }
}
```

```csharp
var spec = new CustomerByIdSpec(101);
var customer = await customerRepo.SingleOrDefaultAsync(spec, cancellationToken);
```


### CountAsync and AnyAsync methods

The `ISpecificationEvaluator.GetQuery()` method accepts an optional `SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full` parameter (`Full`, `CriteriaOnly`, or `ProjectionInput`). Passing `SpecificationEvaluationStage.CriteriaOnly` omits `Take`, `Skip`, `OrderBy`, and `Include` evaluators. For paginated results, commonly we'd like to retrieve items in a given page, but also the total number of items. The `CountAsync` and `AnyAsync` repository methods evaluate the specification in `SpecificationEvaluationStage.CriteriaOnly`, therefore we can reuse the same specification and avoid having unnecessary duplicates (one with pagination and another one without it).

```csharp
public class CustomerSpec : Specification<Customer>
{
    public CustomerSpec(string lastName, int skip, int take)
    {
        Query.Where(c => c.LastName == lastName)
             .Include(x => x.Addresses)
             .OrderBy(x => x.FirstName)
             .Skip(skip)
             .Take(take);
    }
}
```

```csharp
var spec = new CustomerSpec("Smith", 10, 10);
var totalItems = await customerRepo.CountAsync(spec, cancellationToken);
var customers = await customerRepo.ListAsync(spec, cancellationToken);
```

### Deferring `SaveChangesAsync` (Unit of Work)

By default, every write method on `RepositoryBase<T>` (`AddAsync`, `AddRangeAsync`, `UpdateAsync`, `UpdateRangeAsync`, `DeleteAsync`, and both `DeleteRangeAsync` overloads) calls `SaveChangesAsync` immediately. To batch multiple writes across one or more repositories sharing a scoped `DbContext` into a single atomic Unit of Work, override `AutoSaveChanges` to return `false` in your repository subclass:

```csharp
public class Repository<T> : RepositoryBase<T>, IRepository<T> where T : class
{
    public Repository(SampleDbContext dbContext) : base(dbContext)
    {
    }

    protected override bool AutoSaveChanges => false;
}
```

`IRepositoryBase<T>` has no `SaveChangesAsync`: committing is the job of `OpenSpecification.IUnitOfWork`, which `RepositoryBase<T>` implements. To commit through your own repository interface, compose both:

```csharp
public interface IRepository<T> : IRepositoryBase<T>, IUnitOfWork where T : class
{
}
```

or inject `IUnitOfWork` beside `IRepositoryBase<T>`, registered to the same scoped repository.

With `AutoSaveChanges` set to `false`, write methods stage changes on the shared `DbContext` without calling `SaveChangesAsync`: `AddAsync` and `AddRangeAsync` still return the entity or entities, while `UpdateAsync`, `UpdateRangeAsync`, `DeleteAsync`, and both `DeleteRangeAsync` overloads return `0` (since no state entries have been written to the database yet). Commit the Unit of Work with a single `SaveChangesAsync` call:

```csharp
await orderRepo.AddAsync(order, cancellationToken);
await customerRepo.UpdateAsync(customer, cancellationToken);

// Commits both writes atomically on the shared DbContext.
// If any write fails, none of the staged changes are persisted.
await orderRepo.SaveChangesAsync(cancellationToken);
```

### Repositories over a `DbContext` factory (`ContextFactoryRepositoryBase`)

`ContextFactoryRepositoryBase<TEntity, TContext>` takes an `IDbContextFactory<TContext>` and creates a `DbContext` for each call, disposing it when the call ends (for `AsAsyncEnumerable`, one per enumeration, disposed when the enumeration ends), which suits long-lived consumers such as Blazor components. Each write saves on its own context before it returns, so the repository has no `AutoSaveChanges` and no unit of work: it implements `IRepositoryBase<TEntity>` but not `IUnitOfWork`. Use `RepositoryBase<T>` over a scoped `DbContext` when several writes must commit together.

Every public method is `virtual`, and `DbContextFactory` and `SpecificationEvaluator` are exposed as `protected` get-only properties for custom subclass methods. All operations create contexts asynchronously via `DbContextFactory.CreateDbContextAsync(cancellationToken)`. The change-tracked writes (`AddAsync`, `AddRangeAsync`, `UpdateAsync`, `UpdateRangeAsync`, `DeleteAsync`, and both `DeleteRangeAsync` overloads) save through `protected virtual Task<int> SaveChangesAsync(TContext dbContext, CancellationToken cancellationToken = default)` once, on the context they created, when they reach their save step. `AddRangeAsync`, `UpdateRangeAsync`, and `DeleteRangeAsync(IEnumerable<TEntity>)` with no entities return without creating a context or calling the save hook, and a failure while staging the changes (such as two instances with the same key) disposes the context without calling it. `ExecuteDeleteAsync` and `ExecuteUpdateAsync` send their SQL directly without the change tracker, so they don't call it. Override it to run code around each save; an exception it throws reaches the caller, and the context is still disposed:

```csharp
public class AuditedCountryRepository(IDbContextFactory<SampleDbContext> factory)
    : ContextFactoryRepositoryBase<Country, SampleDbContext>(factory)
{
    protected override async Task<int> SaveChangesAsync(SampleDbContext dbContext, CancellationToken cancellationToken = default)
    {
        StampAuditColumns(dbContext.ChangeTracker);
        return await base.SaveChangesAsync(dbContext, cancellationToken);
    }
}
```

v11 removed `EFRepositoryFactory<TRepository, TConcreteRepository, TContext>` and `IRepositoryFactory<TRepository>`. To get a `RepositoryBase<T>` over a fresh context, inject `IDbContextFactory<TContext>` and own the context yourself:

```csharp
await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
var repo = new CountryRepository(db);
await repo.AddAsync(country, cancellationToken);
```

### Updating entities (`UpdateAsync` and `UpdateRangeAsync`)

`RepositoryBase<T>` and `ContextFactoryRepositoryBase<TEntity, TContext>` do **not** call EF Core's whole-graph `DbSet<T>.Update(entity)` / `UpdateRange(entities)` (which recursively marks every reachable untracked navigation property as `EntityState.Modified` and can cause unintended updates or duplicate-key tracking errors):

- **Tracked entities (`RepositoryBase<T>`)**: When an entity is already tracked by `DbContext.ChangeTracker`, `UpdateAsync` / `UpdateRangeAsync` preserves its change-tracker state so `SaveChangesAsync` updates only the properties that actually changed. Unchanged tracked entities emit no SQL (`0` rows written), `EntityState.Added` entities stay `Added`, and mutations to the root entity (including inline `ComplexProperty` values) made while `ChangeTracker.AutoDetectChangesEnabled` is `false` are detected via `entry.DetectChanges()` without forcing unchanged columns modified; in-place mutations to related or `OwnsOne` entries while `AutoDetectChangesEnabled` is `false` require calling `DbContext.ChangeTracker.DetectChanges()` (or replacing the owned instance) before calling `UpdateAsync` / `SaveChangesAsync`.
- **Detached entities (`RepositoryBase<T>` and all calls on `ContextFactoryRepositoryBase<TEntity, TContext>`)**: Only the root entity is marked `EntityState.Modified` (`DbContext.Entry(entity).State = EntityState.Modified`). Navigation properties (reference/collection navigations) and separate `OwnsOne` / `OwnsMany` owned entity entries are not attached or modified, so stale or duplicate navigation instances on a detached entity will not trigger unintended updates or duplicate-key tracking exceptions. Detached entities always issue an `UPDATE` rather than silently inserting when the primary key is unset (use `AddAsync`/`AddRangeAsync` for new entities). Passing a detached entity whose own root primary key is already tracked by another instance in `DbContext` throws EF Core's standard `InvalidOperationException` before sending SQL.
- **Updating an aggregate graph or `OwnsOne` values**: Because EF Core models `OwnsOne` as a separate `EntityEntry` rather than inline scalar properties on the root entry, detached `UpdateAsync`/`UpdateRangeAsync` does not attach or mark `OwnsOne` entries modified. To persist changes to child/related entities or `OwnsOne` owned values using a scoped `DbContext` (`RepositoryBase<T>`), load the aggregate tracked (`AsTracking`, EF Core's default), apply domain mutations (calling `DbContext.ChangeTracker.DetectChanges()` or replacing the owned instance if `AutoDetectChangesEnabled` is `false`), and call `UpdateAsync` / `SaveChangesAsync`. Because `ContextFactoryRepositoryBase<TEntity, TContext>` creates a fresh `DbContext` per call, callers needing tracked aggregate or `OwnsOne` updates must save through the `DbContext` that tracked the aggregate, migrate owned value objects to EF Core `ComplexProperty`, or call `DbContext.Set<T>().Update(entity)` in a custom repository method when recursive detached graph attachment is specifically required.
- **Validation**: Passing `null` for `entity`, `entities`, or any element inside `entities` throws `ArgumentNullException` eagerly before creating a `DbContext` or staging any entries in `ChangeTracker`.

### Bulk operations

`RepositoryBase<T>.DeleteRangeAsync(ISpecification<T>)` loads every matching entity into memory before removing them. In `OpenSpecification.EntityFrameworkCore`, both `RepositoryBase<T>` and `ContextFactoryRepositoryBase<TEntity, TContext>` also expose set-based `ExecuteDeleteAsync` and `ExecuteUpdateAsync` methods that run directly in the database without loading entities into the change tracker. Since v11, `IRepositoryBase<T>` declares `ExecuteDeleteAsync`; `ExecuteUpdateAsync` stays on the EF Core classes, since its setter builder is an EF Core type:

```csharp
var expiredSpec = new ExpiredSessionsSpec(cutoffUtc);

int deleted = await sessionRepo.ExecuteDeleteAsync(expiredSpec, cancellationToken);

// Action<UpdateSettersBuilder<T>> across net10.0 (EF Core 10) and net11.0 (EF Core 11).
int updated = await sessionRepo.ExecuteUpdateAsync(
    expiredSpec,
    setters =>
    {
        setters.SetProperty(s => s.IsArchived, true);
        if (stampTime)
        {
            setters.SetProperty(s => s.ArchivedAtUtc, nowUtc);
        }
    },
    cancellationToken);
```

- **Specification semantics**: Both methods require an entity specification (`ISpecification<T>`); passing a projection specification (`ISpecification<T, TResult>`, such as one using `Select`, `SelectMany`, `GroupBy`/`Having`, or post-projection `OrderBy`) or a specification with `PostProcessingAction` throws `NotSupportedException` before executing SQL or creating a `DbContext` so projection stages and post-processing delegates are never silently dropped. They evaluate the full specification (`SpecificationEvaluationStage.Full`, matching `DeleteRangeAsync(ISpecification<T>)`) so `Where`, `Search`, `OrderBy`, `Skip`, `Take` (for batched bulk writes), `IgnoreQueryFilters`, `TagWith`, and custom `ApplySpecification` overrides or evaluators apply in SQL. `Include` does not throw, but EF Core can still emit an `INNER JOIN` on `ExecuteDeleteAsync` for an included required navigation whose target entity has a global query filter (narrowing the deleted row set compared to `ExecuteUpdateAsync`); omit `Include` from bulk specifications unless you intend that join. Note that EF Core 10.0.x drops `TagWith` comments on `ExecuteUpdateAsync` SQL upstream (`dotnet/efcore#36908`), while emitting them on `ExecuteDeleteAsync`.
- **`AutoSaveChanges` and transactions**: Because EF Core's `ExecuteDeleteAsync` and `ExecuteUpdateAsync` execute SQL immediately and bypass the change tracker, `RepositoryBase<T>` executes them immediately even when `AutoSaveChanges` is overridden to `false`, and never calls `SaveChangesAsync`. They still enlist in any active `DbContext.Database.BeginTransactionAsync()` transaction, so rolling back the transaction rolls back the bulk writes.
- **Validation**: Passing `null` for `specification` or `setPropertyCalls` throws `ArgumentNullException` eagerly before executing SQL or calling `IDbContextFactory<TContext>.CreateDbContextAsync(CancellationToken)`.

## Resources

An in-depth demo of a similar implementation of the Repository Pattern and `RepositoryBase<T>` can be found in the Repositories section of this [Pluralsight course](https://www.pluralsight.com/courses/domain-driven-design-fundamentals).
