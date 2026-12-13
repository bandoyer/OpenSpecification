---
name: openspecification
description: Writes and reviews query code that uses the OpenSpecification NuGet packages (v12) - Specification<T>, the Query builder, RepositoryBase<T>, IReadRepositoryBase<T>, DbSet extensions, paging, projections, InMemoryRepository<T> tests. Use when code references OpenSpecification, when an OSPEC00n warning appears, or when moving code from Ardalis.Specification.
---

# OpenSpecification v12

OpenSpecification continues Ardalis.Specification under the MIT license. Most specification code an agent has seen was written for Ardalis.Specification 6 to 9, and much of it no longer compiles or no longer behaves the same here. Trust this file, the package's XML docs, and the build's OSPEC warnings over remembered Ardalis APIs.

- Packages: `OpenSpecification` (core, in-memory evaluation, testing, analyzers; trim- and NativeAOT-compatible via `IsTrimmable`/`IsAotCompatible`) and `OpenSpecification.EntityFrameworkCore` (EF Core repositories and `DbSet` extensions; trim-compatible via `IsTrimmable`). Both target `net10.0` (EF Core 10) and `net11.0` (EF Core 11) only. Use matching package versions. EF6, `netstandard2.0`, `net8.0` and `net9.0` stay on the 10.x line.
- Namespaces: `OpenSpecification` (specifications, builder, repository interfaces, `IUnitOfWork`), `OpenSpecification.EntityFrameworkCore` (`RepositoryBase<T>`, `ContextFactoryRepositoryBase<TEntity, TContext>`, `DbSetExtensions`), `OpenSpecification.Paging` (`PagingFilter`, `PagedResult<T>`, `PaginationSettings`), `OpenSpecification.Testing` (`InMemoryRepository<T>`).
- Custom evaluators: read custom metadata through `Specification<T>.HasItems` / `TryGetItem` (falling back to `ISpecification<T>.Items` for custom implementations) so specifications without custom items don't allocate a dictionary. `IncludeEvaluator.Instance` is a read-only property.

## Write a specification

One class per reusable query. Build it in the constructor through `Query`; each call adds a clause, and a `bool condition` overload adds it only when true.

```csharp
using OpenSpecification;

public class ActiveCustomersSpec : Specification<Customer>
{
    public ActiveCustomersSpec(string? city = null)
    {
        Query.Where(c => c.IsActive)
             .Where(c => c.City == city, city is not null)
             .Include(c => c.Orders)
             .OrderBy(c => c.Name)
             .ThenBy(c => c.Id)
             .AsNoTracking();
    }
}
```

- `Search(c => c.Name, "%ann%")` adds a SQL `LIKE`; searches in one group are ORed, groups are ANDed.
- A second `OrderBy` on the same stage throws; chain `ThenBy`/`ThenByDescending` for secondary keys.
- `Query.ApplyCriteria(new ActiveCustomersSpec())` copies another specification's `Where` and `Search` only (not its ordering, paging, includes or flags).
- For a query used once, build it inline:

```csharp
var adults = Specification.For<Customer>(q => q.Where(c => c.Age >= 18).OrderBy(c => c.Name));
var page = await repository.PagedListAsync(adults, filter, cancellationToken);
```

- `spec.Describe()` (available on `Specification<T>` and on any `ISpecification<T>`) returns a one-line summary such as `ActiveCustomersSpec: Where(2), Include(1), OrderBy(2), AsNoTracking`; the debugger shows it too. Use it in logs and test messages.

## Project with Select, SelectMany or GroupBy

Derive from `Specification<T, TResult>`. A projection specification needs one selector: `Select`, `SelectMany`, or `GroupBy(...).Select(...)`. After `Select`/`SelectMany`, the builder moves to the projected stage, where `Distinct()`, `OrderBy`/`ThenBy` on `TResult`, `Skip`, `Take` and `PostProcessingAction` chain and always run on the projected values (so `SelectMany(...).Take(2)` returns at most two flattened rows; place `Skip`/`Take` before `Select`/`SelectMany` to slice entities first, and don't combine pre- and post-projection `Skip`/`Take`). Negative active `Skip`/`Take` values throw `ArgumentOutOfRangeException` across entity, projected, and grouped builders.

```csharp
using OpenSpecification;

public class CustomerCitiesSpec : Specification<Customer, string>
{
    public CustomerCitiesSpec()
    {
        Query.Where(c => c.IsActive)
             .Select(c => c.City)
             .Distinct()
             .OrderBy(city => city);
    }
}

public record CityCount(string City, int Customers);

public class CustomersPerCitySpec : Specification<Customer, CityCount>
{
    public CustomersPerCitySpec(int minimum)
    {
        Query.GroupBy(c => c.City)
             .Having(g => g.Count() >= minimum)
             .OrderByDescending(g => g.Count())
             .Select(g => new CityCount(g.Key, g.Count()));
    }
}
```

- Entity `OrderBy` or entity `Skip`/`Take` before `Select` can't be combined with a projected `Distinct()`, post-projection `OrderBy`, mixed cross-stage `Skip`/`Take`, or `GroupBy`; order or slice after the projection instead. (On an entity specification, `OrderBy` with `Distinct()` is fine.)
- EF Core can't translate an `OrderBy` on a positional record's member after `Select`, such as `Select(c => new CustomerDto(c.Id, c.Name)).OrderBy(d => d.Name)`. Order the entities before a plain `Select`, or project to a scalar or a member-initialized DTO.
- `GroupBy(key, result)` is a shorthand when you need no `Having` or group ordering.

## Run it

Through the EF Core repository (inject `IReadRepositoryBase<T>` for reads, `IRepositoryBase<T>` for writes, `IUnitOfWork` to commit):

```csharp
using OpenSpecification.EntityFrameworkCore;

public class EfRepository<T>(AppDbContext dbContext) : RepositoryBase<T>(dbContext) where T : class;
```

```csharp
List<Customer> active = await repository.ListAsync(new ActiveCustomersSpec(), cancellationToken);
Customer? first = await repository.FirstOrDefaultAsync(new ActiveCustomersSpec("Oslo"), cancellationToken);
List<string> cities = await repository.ListAsync(new CustomerCitiesSpec(), cancellationToken);
int matching = await repository.CountAsync(new ActiveCustomersSpec(), cancellationToken);
await foreach (var customer in repository.AsAsyncEnumerable(new ActiveCustomersSpec()))
{
    Console.WriteLine(customer.Name);
}
```

Directly on a `DbSet` (with `using OpenSpecification.EntityFrameworkCore;`):

```csharp
using OpenSpecification.EntityFrameworkCore;

var list = await dbContext.Customers.ToListAsync(new ActiveCustomersSpec(), cancellationToken);
var one = await dbContext.Customers.FirstOrDefaultAsync(new ActiveCustomersSpec("Oslo"), cancellationToken);
IQueryable<Customer> query = dbContext.Customers.WithSpecification(new ActiveCustomersSpec());
```

In memory, with no database: `spec.Evaluate(customers)`, `spec.EvaluatePaged(customers, filter)`, `spec.IsSatisfiedBy(customer)` (`Where` and `Search` only).

- `ContextFactoryRepositoryBase<TEntity, TContext>` takes an `IDbContextFactory<TContext>` and creates a context per call, so every write saves at once and it is not an `IUnitOfWork`.
- For several writes in one transaction, use `RepositoryBase<T>` over a scoped `DbContext`, override `protected override bool AutoSaveChanges => false;`, and call `IUnitOfWork.SaveChangesAsync` once.

## Page

Pass an `IPagingFilter` to `PagedListAsync` (repository), `ToPagedListAsync` (`DbSet`) or `EvaluatePaged` (in memory). The filter sets the page; the specification sets criteria and order, and never `Skip` or `Take`.

```csharp
using OpenSpecification.Paging;

var request = new PagingFilter { Page = 2, PageSize = 20 };
PagedResult<Customer> result = await repository.PagedListAsync(new ActiveCustomersSpec(), request, cancellationToken);
Console.WriteLine($"{result.Items.Count} of {result.Pagination.TotalItems}, page {result.Pagination.Page}/{result.Pagination.TotalPages}");
```

Out-of-range pages and sizes are clamped (defaults 10 per page, at most 100; override `PaginationSettings` on the repository). `CountAsync` and `AnyAsync` evaluate criteria only and ignore paging. On a projection specification they count what `PagedListAsync` reports as `TotalItems`: projected rows for `SelectMany`, distinct values for `Distinct()`, groups for `GroupBy`. Cast to `ISpecification<T>` to count entities.

## PostProcessingAction

`Query.PostProcessingAction(items => ...)` runs in memory on the returned rows, and only these methods apply it: `ListAsync`, `DbSet` `ToListAsync`/`ToEnumerableAsync`, and `Evaluate`. Every other path (`FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `CountAsync`, `AnyAsync`, `AsAsyncEnumerable`, `PagedListAsync`, `ToPagedListAsync`, `EvaluatePaged`, `DeleteRangeAsync(spec)`, `ExecuteDeleteAsync`, `ExecuteUpdateAsync`) throws `NotSupportedException` before sending SQL. `WithSpecification(spec)` and `SpecificationEvaluator.GetQuery` ignore it, so a query composed from them returns unprocessed rows even once materialized. Put filters in `Where`.

## Write

- `AddAsync`, `UpdateAsync`, `DeleteAsync` and their `Range` forms save immediately unless `AutoSaveChanges` is `false`.
- `UpdateAsync` on a tracked entity saves only changed properties. On a detached entity it marks only the root `Modified`; navigations and `OwnsOne` entries are left alone. Load the aggregate tracked, change it, then save.
- Bulk: `DeleteRangeAsync(spec)`, `ExecuteDeleteAsync(spec)`, and `ExecuteUpdateAsync(spec, setters)` accept entity specifications only (projection specs throw `NotSupportedException`, OSPEC007). `ExecuteDeleteAsync` and `ExecuteUpdateAsync` run one SQL statement and skip the change tracker and `AutoSaveChanges`.

```csharp
using OpenSpecification.EntityFrameworkCore;

int deleted = await repository.ExecuteDeleteAsync(Specification.For<Customer>(q => q.Where(c => !c.IsActive)), cancellationToken);
int renamed = await dbContext.Customers.ExecuteUpdateAsync(
    Specification.For<Customer>(q => q.Where(c => c.City == "Oslo")),
    setters => setters.SetProperty(c => c.City, "OSLO"),
    cancellationToken);
```

## Test a handler

Give it an `InMemoryRepository<T>` (`OpenSpecification.Testing`), which runs the handler's real specifications, in place of a repository mock, which never does. It is also an `IUnitOfWork`.

```csharp
using OpenSpecification;
using OpenSpecification.Testing;

public class DeactivateCityHandler(IRepositoryBase<Customer> customers, IUnitOfWork unitOfWork)
{
    public async Task<int> HandleAsync(string city, CancellationToken cancellationToken = default)
    {
        var inCity = await customers.ListAsync(new ActiveCustomersSpec(city), cancellationToken);
        foreach (var customer in inCity) customer.IsActive = false;
        await customers.UpdateRangeAsync(inCity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return inCity.Count;
    }
}

public static class DeactivateCityHandlerTest
{
    public static async Task Run()
    {
        var repository = new InMemoryRepository<Customer>(
        [
            new Customer { Id = 1, Name = "Ann", City = "Oslo", IsActive = true },
            new Customer { Id = 2, Name = "Bob", City = "Rome", IsActive = true },
        ]);
        var changed = await new DeactivateCityHandler(repository, repository).HandleAsync("Oslo");
        if (changed != 1) throw new Exception($"expected 1, got {changed}");
    }
}
```

## Pitfalls

Each line: what fails, what it throws, the build warning the bundled analyzer (`OSPEC001`–`OSPEC007`) shows, and the fix. `OSPEC001`–`OSPEC006` check unconditional calls in constructors, `Specification.For` lambdas, and (`OSPEC003`/`OSPEC004`) `WithProjectionOf` compositions; `OSPEC007` checks `ISpecification<T, TResult>` types at bulk call sites.

1. `Query.PostProcessingAction(...)` on a spec passed to `FirstOrDefaultAsync` (or any path outside the list above): `NotSupportedException`, OSPEC004. Use `ListAsync`, or move the logic into `Where`.
2. `Query.OrderBy(c => c.Name).Take(10)` on a spec passed to `PagedListAsync`: `ArgumentException`, OSPEC003. Drop `Skip`/`Take`; the `IPagingFilter` sets the page.
3. `Query.OrderBy(c => c.Name); Query.Select(c => c.City).Distinct();` (also entity `Skip`/`Take` — including `Skip(0)` — with `Distinct()`, post-projection `OrderBy`, or mixed cross-stage `Skip`/`Take`, and entity/group ordering or paging conflicts with `GroupBy`): `NotSupportedException`, OSPEC002. Order or slice after the projection (`Query.Select(c => c.City).Distinct().OrderBy(city => city)`) or on the grouped builder.
4. A `Specification<Customer, string>` that never calls `Select`, `SelectMany`, `GroupBy(...).Select(...)`, or `GroupBy(key, result)` (calling 1-arg `GroupBy` alone has no selector): `SelectorNotFoundException`, OSPEC001. Add the selector.
5. `Query.OrderBy(c => c.Name); Query.OrderBy(c => c.City);`: `DuplicateOrderChainException`, OSPEC005 (also a second `Skip`, `Take` or `GroupBy`). Use `ThenBy`.
6. Combining any two of `Query.Select(...)`, `Query.SelectMany(...)`, and `Query.GroupBy(...)` in one spec: `ConcurrentSelectorsException`, OSPEC006. Keep one selector.
7. Passing a projection spec (`ISpecification<Customer, string>`) to `DeleteRangeAsync(spec)`, `ExecuteDeleteAsync(spec)`, or `ExecuteUpdateAsync(spec, ...)`: `NotSupportedException`, OSPEC007. Pass an entity specification (`ISpecification<Customer>`).

OSPEC008 is a migration warning. Configure a `Specification<T>` or `Specification<T, TResult>` subclass through `Query`. For custom getters, implement the interface directly. Each clause collection must yield equivalent clauses on repeated reads. When migrating a subclass that reimplements properties or adds a projection interface, preserve the effective filters and projection. Built-in evaluators read builder collections. Check the rows selected for both reads and writes before upgrading.

From Ardalis.Specification (each fails to compile, or names a removed API):

| Remembered | v12 |
|---|---|
| `using Ardalis.Specification;` | `using OpenSpecification;` (and `OpenSpecification.EntityFrameworkCore`) |
| `GetBySpecAsync(spec)` | `FirstOrDefaultAsync(spec)` or `SingleOrDefaultAsync(spec)` |
| `SingleResultSpecification<T>`, `ISingleResultSpecification<T>` | `Specification<T>`; `SingleOrDefaultAsync` takes any `ISpecification<T>` |
| `Query.OrderByResult(...)`, `ThenByResult(...)` | `Query.Select(...).OrderBy(...).ThenBy(...)` |
| `Query.EnableCache(...)`, `WithCacheKey`, `CacheKey` | Removed (never cached). Cache in your own layer, e.g. `HybridCache`. |
| `repository.SaveChangesAsync()` through `IRepositoryBase<T>` | Inject `IUnitOfWork` (the same `RepositoryBase<T>` instance) |
| `EFRepositoryFactory`, `IRepositoryFactory`, `ContextFactoryRepositoryBaseOfT` | Inject `IDbContextFactory<TContext>`, or derive from `ContextFactoryRepositoryBase<TEntity, TContext>` |
| `Specification<T>.IsChainDiscarded` | Removed; delete the reference (builders track discarded chains themselves) |
| `IDistinctSpecification`, `IIgnoredQueryFiltersSpecification` | Read `ISpecification<T>.IsDistinct` and `ISpecification<T>.IgnoredQueryFilters` |
| `new OrderExpressionInfo<T>(...)`, `new IncludeExpressionInfo(...)` | `OrderExpressionInfo<T>.Create(...)`, `IncludeExpressionInfo<T>.Include(...)` |

## More

- Docs: https://bandoyer.github.io/OpenSpecification/ (link map for agents: https://bandoyer.github.io/OpenSpecification/llms.txt)
- Breaking changes and migrations: https://github.com/bandoyer/OpenSpecification/blob/main/CHANGELOG.md
- Analyzer rules: https://bandoyer.github.io/OpenSpecification/usage/analyzers.html
