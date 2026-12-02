---
layout: default
title: GroupBy
nav_order: 10
has_children: false
parent: Base Features
grand_parent: Features
---

# GroupBy

The `GroupBy` feature lets a projection specification (`Specification<T, TResult>`) group matching entities, filter groups with `Having`, sort groups with `OrderBy`/`ThenBy`, slice groups with `Skip`/`Take`, and project each group into `TResult`. It works across the in-memory evaluator, `OpenSpecification.EntityFrameworkCore`, and `OpenSpecification.EntityFramework6`.

Because the grouping key type `TKey` is encapsulated inside the specification, a grouped specification implements `ISpecification<T, TResult>` directly and works with every existing repository method, `DbSet` extension, and `WithSpecification` call — no extra repository overloads are needed.

## Basic Grouped Projection

Inherit from `Specification<T, TResult>` and chain `GroupBy(...)` into `.Select(g => ...)`:

```csharp
public class CityCustomerCountDto
{
    public string City { get; set; } = string.Empty;
    public int CustomerCount { get; set; }
}

public class CustomersByCitySpec : Specification<Customer, CityCustomerCountDto>
{
    public CustomersByCitySpec(bool activeOnly)
    {
        Query.Where(x => x.IsActive, activeOnly)
             .GroupBy(x => x.City)
             .Select(g => new CityCustomerCountDto
             {
                 City = g.Key,
                 CustomerCount = g.Count()
             });
    }
}
```

### Two-Argument Shorthand (`GroupBy(keySelector, resultSelector)`)

For simple grouped projections that do not need `Having` or group-stage `OrderBy`/`ThenBy`, use the 2-argument `GroupBy(keySelector, resultSelector)` overload. It jumps straight to the grouped result stage (`IGroupedResultSpecificationBuilder<T, TResult>`), so you can still chain `.Distinct(...)`, post-select `.OrderBy(...)`/`.OrderByDescending(...)`/`.ThenBy(...)`/`.ThenByDescending(...)`, `.Skip(...)`, `.Take(...)`, `.PostProcessingAction(...)`, `.EnableCache(...)`, or `.WithCacheKey(...)`:

```csharp
public class CustomersByCityShorthandSpec : Specification<Customer, CityCustomerCountDto>
{
    public CustomersByCityShorthandSpec(bool activeOnly)
    {
        Query.Where(x => x.IsActive, activeOnly)
             .GroupBy(
                 x => x.City,
                 g => new CityCustomerCountDto
                 {
                     City = g.Key,
                     CustomerCount = g.Count()
                 })
             .OrderByDescending(dto => dto.CustomerCount)
             .ThenBy(dto => dto.City);
    }
}
```

If you need `Having` or ordering by an aggregate not projected onto `TResult`, use the staged 1-argument `Query.GroupBy(keySelector)...Select(g => ...)` form instead. On **EF6**, `Skip(n > 0)` and `PagedListAsync`/`ToPagedListAsync` require an `OrderBy` (either group-stage `OrderBy` on the 1-argument form or post-select `OrderBy` on `IGroupedResultSpecificationBuilder<T, TResult>`). Unordered 2-argument `GroupBy` succeeds on `.Skip(0)` (omitted from SQL), `.Take(...)`, and `.Distinct()`, while `.Skip(n > 0)` throws `NotSupportedException` during query translation (0 SQL).

Evaluate it through any standard `ISpecification<T, TResult>` surface:

```csharp
var spec = new CustomersByCitySpec(activeOnly: true);

List<CityCustomerCountDto> repoResults = await repository.ListAsync(spec);
List<CityCustomerCountDto> dbSetResults = await dbContext.Customers.ToListAsync(spec);
IEnumerable<CityCustomerCountDto> inMemoryResults = spec.Evaluate(customers);
```

### Composite Keys

Group by multiple columns using an anonymous type (or a record/DTO with a parameterless constructor and member initializers when targeting EF6):

```csharp
public class CityTierSummaryDto
{
    public string City { get; set; } = string.Empty;
    public string Tier { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal TotalSpend { get; set; }
}

public class CustomersByCityAndTierSpec : Specification<Customer, CityTierSummaryDto>
{
    public CustomersByCityAndTierSpec()
    {
        Query.GroupBy(x => new { x.City, x.Tier })
             .Select(g => new CityTierSummaryDto
             {
                 City = g.Key.City,
                 Tier = g.Key.Tier,
                 Count = g.Count(),
                 TotalSpend = g.Sum(x => x.TotalSpend)
             });
    }
}
```

## Staged Builder Pipeline

`Query.GroupBy(keySelector)` transitions the builder through three strongly typed stages so invalid cross-stage calls are prevented at compile time:

1. **Entity criteria stage (`ISpecificationBuilder<T, TResult>`)**: `Where`, `Search`, and optional `Distinct()` (for post-group deduplication). Calling 1-argument `GroupBy(keySelector)` transitions to stage 2; calling 2-argument `GroupBy(keySelector, resultSelector)` transitions directly to stage 3 (`IGroupedResultSpecificationBuilder<T, TResult>`). Neither `GroupBy` overload has a `bool condition` parameter.
2. **Grouped stage (`IGroupedSpecificationBuilder<T, TKey, TResult>`)**:
   - `Having(g => ..., [bool condition])` — filters groups (`HAVING` in SQL). Multiple `Having` calls are combined with `AND`.
   - `OrderBy(g => ..., [bool condition])` / `OrderByDescending(g => ..., [bool condition])` — returns `IOrderedGroupedSpecificationBuilder<T, TKey, TResult>`, enabling `ThenBy` / `ThenByDescending` (with conditional overloads and per-builder chain discarding).
   - `Skip(int skip, [bool condition])` / `Take(int take, [bool condition])` — slices the grouped results. Calling `Having`, `Skip`, or `Take` after `OrderBy`/`ThenBy` returns `IGroupedSpecificationBuilder`, so `ThenBy` cannot follow `Having`, `Skip`, or `Take`.
   - `Select(g => ...)` — projects each `IGrouping<TKey, T>` into `TResult` and transitions to stage 3.
3. **Grouped result stage (`IGroupedResultSpecificationBuilder<T, TResult>`)**:
   - `Distinct([bool condition])` — deduplicates projected `TResult` rows.
   - `OrderBy(r => ..., [bool condition])` / `OrderByDescending(r => ..., [bool condition])` — returns `IOrderedGroupedResultSpecificationBuilder<T, TResult>`, enabling `ThenBy` / `ThenByDescending` (with conditional overloads and per-builder chain discarding) on projected `TResult` values after `Select` and `Distinct()`. Calling `Distinct`, `Skip`, `Take`, `PostProcessingAction`, `EnableCache`, or `WithCacheKey` strips back to `IGroupedResultSpecificationBuilder<T, TResult>`, so `ThenBy` cannot chain after them without a new `OrderBy`.
   - `Skip(int skip, [bool condition])` / `Take(int take, [bool condition])` — slices grouped results (shares the same group `Skip`/`Take` slot as stage 2; cannot be set twice across stages).
   - `PostProcessingAction(results => ...)` — in-memory post-processing on list-returning methods.
   - `EnableCache(specificationName, [bool condition], args)` / `WithCacheKey(cacheKey, [bool condition])`.

### `Having`, Group `OrderBy` / `ThenBy`, and Group `Skip` / `Take`

```csharp
public class TopCitiesByRevenueSpec : Specification<Order, CityRevenueDto>
{
    public TopCitiesByRevenueSpec(int minOrders, bool orderByRevenue, int skip, int take)
    {
        Query.Where(o => !o.IsCancelled)
             .GroupBy(o => o.City)
             .Having(g => g.Count() >= minOrders, minOrders > 0)
             .Having(g => g.Sum(o => o.Amount) > 0m)
             .OrderByDescending(g => g.Sum(o => o.Amount), orderByRevenue)
             .ThenBy(g => g.Key) // automatically discarded when orderByRevenue is false
             .Skip(skip, skip > 0)
             .Take(take, take > 0)
             .Select(g => new CityRevenueDto
             {
                 City = g.Key,
                 OrderCount = g.Count(),
                 Revenue = g.Sum(o => o.Amount)
             });
    }
}
```

Just like entity [OrderBy](./orderby.md#conditional-overloads), conditional group ordering discards the rest of its `ThenBy` / `ThenByDescending` chain when `OrderBy` / `OrderByDescending` (or an intermediate `ThenBy`) has `condition: false`.

### Post-Group `Distinct`, `Skip`, `Take`, `PostProcessingAction`, and Caching

After `.Select(g => ...)`, you can configure post-group `Distinct()`, group `Skip`/`Take`, `PostProcessingAction`, and caching on `IGroupedResultSpecificationBuilder<T, TResult>`:

```csharp
public class DistinctOrderCountsSpec : Specification<Order, int>
{
    public DistinctOrderCountsSpec(int take)
    {
        Query.Where(o => !o.IsCancelled)
             .GroupBy(o => o.CustomerId)
             .Select(g => g.Count())
             .Distinct()
             .Take(take)
             .PostProcessingAction(counts => counts.OrderByDescending(c => c))
             .EnableCache(nameof(DistinctOrderCountsSpec), take);
    }
}
```

Calling `Query.Distinct()` before `.GroupBy(...)` sets the same `IsDistinct` flag as calling `.Distinct()` after grouped `.Select(...)`. Likewise, `Query.OrderByResult(...)` before `.GroupBy(...)` writes to the same post-projection ordering chain as `.OrderBy(...)` on `IGroupedResultSpecificationBuilder<T, TResult>`. In both cases, `Distinct()` deduplicates projected `TResult` values after `.Select(...)`, post-projection ordering sorts them after `Distinct()`, and group `Skip`/`Take` slices them last.

## Evaluation Order

Across EF Core, EF6, and In-Memory, a grouped specification evaluates in this order:

1. Entity criteria (`Where`, `Search`)
2. `GroupBy(keySelector)`
3. `Having` predicates (ANDed in order)
4. Group `OrderBy` / `OrderByDescending` / `ThenBy` / `ThenByDescending`
5. Group `Select(resultSelector)`
6. Post-group `Distinct()` (when enabled)
7. Post-select `OrderBy` / `OrderByDescending` / `ThenBy` / `ThenByDescending` (or shared `OrderByResult`)
8. Group `Skip` / `Take` (`Skip(0)` is omitted on `IQueryable`; `Take(0)` returns empty)
9. `PostProcessingAction` (only on list-returning methods: `ListAsync`, `ToListAsync`, `ToEnumerableAsync`, and `InMemorySpecificationEvaluator.Evaluate`)

Pre-group `Include` and other non-criteria evaluators are not applied when evaluating a grouped specification. `IsSatisfiedBy(entity)` validates entity-level `Where` and `Search` criteria only and ignores `GroupBy`, `Having`, and `Distinct`.

## `CountAsync`, `AnyAsync`, and Paging

In `OpenSpecification` 10.x, `CountAsync` and `AnyAsync` on repositories and `DbSet` only accept `ISpecification<T>`. Passing a grouped `Specification<T, TResult>` upcasts it to `ISpecification<T>`, which evaluates **entity criteria only** — it counts matching entities before `GroupBy` and `Having`, not surviving groups.

To count surviving groups or page grouped results:

- Use `PagedListAsync` / `ToPagedListAsync`: `Pagination.TotalItems` counts the surviving groups (after `Where`, `Search`, and `Having`), or distinct projected group results on EF Core when post-group `Distinct()` is enabled.
- Or compose with `WithSpecification` (on a grouped spec without group `Skip`/`Take`):

```csharp
// Counts surviving groups (make sure the spec does not set group Skip or Take)
var groupCount = await dbContext.Customers
    .WithSpecification(new CustomersByCitySpec(activeOnly: true))
    .CountAsync();

// Checks whether at least one group survives Having
var anyGroup = await dbContext.Orders
    .WithSpecification(new TopCitiesByRevenueSpec(minOrders: 5, orderByRevenue: false, skip: 0, take: 0))
    .AnyAsync();

// Pages ordered grouped results (works on both EF Core and EF6)
var page = await orderRepository.PagedListAsync(
    new TopCitiesByRevenueSpec(minOrders: 5, orderByRevenue: true, skip: 0, take: 0),
    new PagingFilter { Page = 1, PageSize = 20 });
```

See [How to get a page of results](../usage/use-paged-results.md#projections-distinct-and-groupby) for full EF Core vs EF6 grouped paging rules.

## Composition with `WithProjectionOf`

`source.WithProjectionOf(groupedSpec)` combines `source`'s entity criteria (`Where`, `Search`, etc.) with a cloned copy of `groupedSpec`'s `GroupBy` plan (`KeySelector`, `Having`, group `OrderBy`/`ThenBy`, group `Skip`/`Take`, and grouped `Select`), plus `groupedSpec`'s `PostProcessingAction` and `IsDistinct`:

```csharp
var activeFilter = new ActiveOrdersSpec();
var citySummary = new OrdersByCitySummarySpec();

var combined = activeFilter.WithProjectionOf(citySummary);
var results = await repository.ListAsync(combined);
```

Both input specifications remain unchanged and isolated from later mutations. Ensure `source` does not define entity `OrderBy`, `Skip`, or `Take`, as pre-group entity ordering and slicing throw `NotSupportedException`. See [WithProjectionOf](./withprojectionof.md).

## Fail-Fast Rules and Exceptions

| Condition | Exception | When |
|---|---|---|
| Calling `GroupBy` more than once on the same specification | `DuplicateGroupByException` | Builder time |
| Calling active group `Skip` or `Take` more than once (including once before `.Select` and once after) | `DuplicateSkipException` / `DuplicateTakeException` | Builder time |
| Calling `GroupBy` without calling `.Select(g => ...)` | `SelectorNotFoundException` | Evaluation time |
| Combining `GroupBy` with entity `Query.Select(...)` or `Query.SelectMany(...)` | `ConcurrentSelectorsException` | Evaluation time |
| Defining two active group `OrderBy` / `OrderByDescending` chains | `DuplicateOrderChainException` | Evaluation time |
| Combining entity `OrderBy` before `GroupBy` | `NotSupportedException` | Evaluation time (0 SQL) |
| Combining entity `Skip` or `Take` before `GroupBy` | `NotSupportedException` | Evaluation time (0 SQL) |
| Combining active group `OrderBy` / `OrderByDescending` with post-group `Distinct()` (or pre-`GroupBy` `Query.Distinct()`) | `NotSupportedException` | Evaluation time (0 SQL) |
| Combining active group `OrderBy` / `OrderByDescending` with active post-select `OrderBy` (or `OrderByResult`) | `NotSupportedException` | Evaluation time (0 SQL) |
| Defining two active primary post-select `OrderBy` / `OrderByDescending` (or `OrderByResult`) chains | `DuplicateOrderChainException` | Evaluation time (0 SQL) |
| Calling `PagedListAsync` / `ToPagedListAsync` on a grouped spec with group `Skip > 0` or `Take >= 0` | `ArgumentException` | Before query (0 SQL) |
| EF6 `PagedListAsync` / `ToPagedListAsync` on an unordered grouped spec (neither group `OrderBy` nor post-select `OrderBy` active) | `NotSupportedException` | Before query on every page (0 SQL) |
| EF6 `PagedListAsync` / `ToPagedListAsync` on an unordered grouped spec with post-group `Distinct()` (no active post-select `OrderBy`) | `NotSupportedException` | Before query on every page (0 SQL) |

## Provider Caveats (10.x)

- **EF Core 8–10 positional-record `Distinct().CountAsync()` / `Distinct().OrderBy(...)` caveats**: when post-group `Distinct()` is enabled and the grouped `.Select(...)` projects a positional record (a record with a parameterized primary constructor), EF Core 8, 9, and 10 (through 10.0.15) throw `InvalidOperationException` on `.Distinct().CountAsync()`. `OpenSpecification.EntityFrameworkCore`'s `PagedListAsync` / `ToPagedListAsync` works around this automatically via a targeted `GroupBy(x => x).CountAsync()` fallback (and EF Core 11.0.0 fixes `.Distinct().CountAsync()` upstream). Calling `WithSpecification(spec).CountAsync()` directly or adding post-select `OrderBy` on a positional record (including in EF Core 11.0.0) still fails EF Core translation — use scalars, anonymous types, or member-initialized records/DTOs (`new SummaryDto { ... }`) for those cases. Non-`Distinct` grouped paging counts surviving groups directly and is unaffected. See [issue #94](https://github.com/bandoyer/OpenSpecification/issues/94).
- **EF6 parameterless constructors and member initializers**: EF6 LINQ-to-Entities requires composite keys and projected DTOs to use anonymous types (`x => new { x.City, x.Tier }`) or classes/records with a parameterless constructor and member initializers (`new CityRevenueDto { City = g.Key, Revenue = g.Sum(x => x.Amount) }`). Parameterized constructors (including positional records) fail in EF6 translation.
- **EF6 `Sum` over all-null nullable columns**: when all values of a nullable numeric column (such as `decimal?` or `int?`) in a group are `NULL`, EF6 returns `null` from `g.Sum(x => x.NullableAmount)`, whereas EF Core 10 and LINQ-to-Objects (In-Memory) return `0`. Coalesce explicitly (`g.Sum(x => x.NullableAmount) ?? 0m`) if you need identical behavior across all three providers.
- **EF6 paging guards**: EF6 supports paging grouped specifications on page 1 and page 2+ when ordered (via group-stage `OrderBy` for non-`Distinct` specs, or via post-select `OrderBy` for 1-arg, 2-arg, and post-group `Distinct()` specs), and fails fast with `NotSupportedException` on every page (including page 1, 0 SQL) when unordered.
- **EF6 `Skip(n > 0)` on unordered grouped specifications**: EF6 LINQ-to-Entities requires `OrderBy` before any `Skip(n)` with `n > 0`. Unordered grouped specifications — including 2-argument `GroupBy(keySelector, resultSelector)` without post-select `OrderBy` and 1-argument `GroupBy(keySelector).Select(...)` without group or post-select `OrderBy` — succeed on `Skip(0)` (omitted from SQL) and `Take(...)`, but throw `NotSupportedException` during translation (0 SQL) on `Skip(n > 0)`. Add group-stage `OrderBy` or post-select `OrderBy` when skipping groups on EF6.
- **In-Memory vs SQL Server equality**: `InMemorySpecificationEvaluator` groups with `EqualityComparer<TKey>.Default` and deduplicates post-group `Distinct()` with `EqualityComparer<TResult>.Default` (ordinal case-sensitive string equality; reference equality for plain classes without `Equals`/`GetHashCode`). SQL Server groups and deduplicates by column values using the column or database collation. Use scalars, anonymous types, records, or DTOs that override `Equals`/`GetHashCode` for composite keys and distinct results so In-Memory matches SQL.

---

**See also:**
- [Distinct](./distinct.md)
- [Select](./select.md)
- [OrderBy](./orderby.md)
- [WithProjectionOf](./withprojectionof.md)
- [How to get a page of results](../usage/use-paged-results.md)
