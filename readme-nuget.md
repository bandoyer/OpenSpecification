A .NET library for building query specifications: reusable, testable query objects for EF Core and in-memory collections. OpenSpecification continues Ardalis.Specification under the MIT license.

- `OpenSpecification`: specifications, the `Query` builder, repository interfaces, in-memory evaluation, `InMemoryRepository<T>` for tests, and build-time analyzers (OSPEC001 to OSPEC008). Trim- and NativeAOT-compatible (`IsTrimmable`, `IsAotCompatible`).
- `OpenSpecification.EntityFrameworkCore`: `RepositoryBase<T>`, `ContextFactoryRepositoryBase<TEntity, TContext>` and `DbSet` extensions. Trim-compatible (`IsTrimmable`).
- Targets `net10.0` (EF Core 10) and `net11.0` (EF Core 11). EF6 and older frameworks stay on 10.x.
- Install with `dotnet add package OpenSpecification.EntityFrameworkCore` (it brings `OpenSpecification`). If you reference both packages, keep their versions identical. Namespaces: `OpenSpecification`, `OpenSpecification.EntityFrameworkCore`, `OpenSpecification.Paging`, `OpenSpecification.Testing`.

Docs: [bandoyer.github.io/OpenSpecification](https://bandoyer.github.io/OpenSpecification/) · Agent link map: [llms.txt](https://bandoyer.github.io/OpenSpecification/llms.txt) · Agent skill: [skills/openspecification/SKILL.md](https://github.com/bandoyer/OpenSpecification/blob/main/skills/openspecification/SKILL.md) · Changes and migrations: [CHANGELOG.md](https://github.com/bandoyer/OpenSpecification/blob/main/CHANGELOG.md)

## Define a specification

Configure subclasses through `Query`. If you need custom getters, implement the specification interface directly. Each clause collection must yield equivalent clauses on repeated reads. [OSPEC008](https://bandoyer.github.io/OpenSpecification/usage/analyzers.html#ospec008) warns about subclasses that replace inherited specification properties or add a projection interface. Built-in evaluators now use the builder collections. Migrate interface filters before upgrading to avoid reading or modifying unintended rows.

```csharp
using OpenSpecification;

public class ActiveCustomersSpec : Specification<Customer>
{
    public ActiveCustomersSpec(string? city = null)
    {
        Query.Where(c => c.IsActive)
             .Where(c => c.City == city, city is not null) // added only when the condition is true
             .Include(c => c.Orders)
             .OrderBy(c => c.Name)
             .ThenBy(c => c.Id);
    }
}

// A projection: one Select, SelectMany or GroupBy(...).Select(...).
// Ordering the entities before a plain Select keeps the SQL translatable for a positional record such as CustomerDto.
public class CustomerNamesSpec : Specification<Customer, CustomerDto>
{
    public CustomerNamesSpec()
    {
        Query.Where(c => c.IsActive)
             .OrderBy(c => c.Name)
             .Select(c => new CustomerDto(c.Id, c.Name));
    }
}
```

Group with `Query.GroupBy(c => c.City).Having(g => g.Count() > 1).Select(g => new CityCount(g.Key, g.Count()))` in a `Specification<Customer, CityCount>`. Inline, for a query used once: `Specification.For<Customer>(q => q.Where(c => c.Age >= 18))`. Reuse another specification's `Where`/`Search` with `Query.ApplyCriteria(spec)`. `spec.Describe()` prints a one-line summary of its clauses on any `ISpecification<T>`. Custom evaluators can read `Specification<T>.HasItems` / `TryGetItem` without allocating `Items`.

After `Select`/`SelectMany`, `Distinct()`, `OrderBy`, and `Skip`/`Take` always run on the projected values (so `SelectMany(...).Take(2)` returns at most two flattened rows; place `Take(2)` before `SelectMany(...)` to take two entities first, and don't combine pre- and post-projection `Skip`/`Take`). Negative active `Skip`/`Take` values throw `ArgumentOutOfRangeException`. EF Core can't translate an `OrderBy` on a positional record's member after `Select`; order the entities first, as above, or project to a scalar or a member-initialized DTO.

## Run it

```csharp
using OpenSpecification.EntityFrameworkCore;

public class EfRepository<T>(AppDbContext dbContext) : RepositoryBase<T>(dbContext) where T : class;
```

```csharp
using OpenSpecification.EntityFrameworkCore;

var active = await repository.ListAsync(new ActiveCustomersSpec("Oslo"), cancellationToken);
var names = await repository.ListAsync(new CustomerNamesSpec(), cancellationToken);
var first = await repository.FirstOrDefaultAsync(new ActiveCustomersSpec(), cancellationToken);
var fromDbSet = await dbContext.Customers.ToListAsync(new ActiveCustomersSpec(), cancellationToken);
var inMemory = new ActiveCustomersSpec().Evaluate(customers);
```

Inject `IReadRepositoryBase<T>` for reads and `IRepositoryBase<T>` for writes. `SaveChangesAsync` is on `IUnitOfWork`, which `RepositoryBase<T>` implements; writes save at once unless the repository overrides `AutoSaveChanges` to `false`.

## Page

```csharp
using OpenSpecification.Paging;

var page = await repository.PagedListAsync(new ActiveCustomersSpec(), new PagingFilter { Page = 2, PageSize = 20 }, cancellationToken);
// page.Items, page.Pagination.TotalItems, TotalPages, HasNext ...
```

The `IPagingFilter` sets the page, so a paged specification has no `Skip > 0` or `Take >= 0` (including post-projection `ResultSkip`/`ResultTake` or group `Skip`/`Take` on projection overloads; `Skip(0)` is accepted, otherwise it throws `ArgumentException`, OSPEC003). Also `ToPagedListAsync` on a `DbSet` and `EvaluatePaged` in memory.

## Test without a mock

```csharp
using OpenSpecification.Testing;

var repo = new InMemoryRepository<Customer>([new Customer { Id = 1, Name = "Ann", City = "Oslo", IsActive = true }]);
var found = await repo.ListAsync(new ActiveCustomersSpec("Oslo"));
```

`InMemoryRepository<T>` is an `IRepositoryBase<T>` and `IUnitOfWork` that runs real specifications.

## Rules that throw

The bundled analyzer reports most of these at build time as warnings OSPEC001 to OSPEC007 ([rules](https://bandoyer.github.io/OpenSpecification/usage/analyzers.html)).


- `PostProcessingAction` runs only in `ListAsync`, `DbSet` `ToListAsync`/`ToEnumerableAsync` and `Evaluate`; every other execution method throws `NotSupportedException` for a specification that has one (OSPEC004; entity-level actions also throw on projected list methods and grouped `Evaluate`). `WithSpecification(spec)` and `SpecificationEvaluator.GetQuery` ignore it, so a query composed from them returns unprocessed rows even once materialized.
- A projection specification (`Specification<T, TResult>`) needs one selector (`Select`, `SelectMany`, `GroupBy(...).Select(...)`, or `GroupBy(key, result)`): omitting one throws `SelectorNotFoundException` (OSPEC001), and combining any two of `Select`, `SelectMany`, and `GroupBy` throws `ConcurrentSelectorsException` (OSPEC006).
- Calling active `Skip` twice or active `Take` twice on the same stage (or both before and after `Select`/`SelectMany`, or both before and after grouped `.Select(...)`), a second `GroupBy`, or a second active primary `OrderBy`/`OrderByDescending` on the same stage throws `Duplicate*Exception` (OSPEC005; use `ThenBy`/`ThenByDescending` for secondary keys).
- On a projection, entity `OrderBy` or entity `Skip`/`Take` (including `Skip(0)`) can't be combined with a projected `Distinct()`, post-projection `OrderBy`, or `GroupBy`, nor mixed across stages (entity `Skip` + projected `Take` or vice versa), nor group `OrderBy` with `Distinct()` or post-select `OrderBy` (OSPEC002); order or slice after the projection (on an entity specification, `OrderBy` with `Distinct()` is fine).
- Bulk entity operations (`DeleteRangeAsync(ISpecification<T>)`, `ExecuteDeleteAsync`, `ExecuteUpdateAsync`) accept entity specifications only and throw `NotSupportedException` for projection specifications (`ISpecification<T, TResult>`, OSPEC007).
- `CountAsync`/`AnyAsync` on a projection specification count/check projected results (distinct values, groups, flattened rows), as `PagedListAsync` reports `TotalItems`.
- `UpdateAsync` on a detached entity marks only the root `Modified`.
- Removed from Ardalis.Specification and 10.x: `GetBySpecAsync` (use `FirstOrDefaultAsync`), `SingleResultSpecification` (use `Specification<T>`), `OrderByResult` (use `Select(...).OrderBy(...)`), `EnableCache`/`WithCacheKey` (they never cached; cache in your own layer, e.g. `HybridCache`), `EFRepositoryFactory` (inject `IDbContextFactory<TContext>`).
