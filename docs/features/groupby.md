---
layout: default
title: GroupBy
nav_order: 10
has_children: false
parent: Base Features
grand_parent: Features
---

# GroupBy

The `GroupBy` feature lets a projection specification (`Specification<T, TResult>`) group matching entities, filter groups with `Having`, sort groups with `OrderBy`/`ThenBy`, slice groups with `Skip`/`Take`, and project each group into `TResult`. It works across the in-memory evaluator and `OpenSpecification.EntityFrameworkCore`.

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

For simple grouped projections that do not need `Having` or group-stage `OrderBy`/`ThenBy`, use the 2-argument `GroupBy(keySelector, resultSelector)` overload. It jumps straight to the grouped result stage (`IGroupedResultSpecificationBuilder<T, TResult>`), so you can still chain `.Distinct(...)`, post-select `.OrderBy(...)`/`.OrderByDescending(...)`/`.ThenBy(...)`/`.ThenByDescending(...)`, `.Skip(...)`, `.Take(...)`, or `.PostProcessingAction(...)`:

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

If you need `Having` or ordering by an aggregate not projected onto `TResult`, use the staged 1-argument `Query.GroupBy(keySelector)...Select(g => ...)` form instead.

Evaluate it through any standard `ISpecification<T, TResult>` surface:

```csharp
var spec = new CustomersByCitySpec(activeOnly: true);

List<CityCustomerCountDto> repoResults = await repository.ListAsync(spec);
List<CityCustomerCountDto> dbSetResults = await dbContext.Customers.ToListAsync(spec);
IEnumerable<CityCustomerCountDto> inMemoryResults = spec.Evaluate(customers);
```

### Composite Keys

Group by multiple columns using an anonymous type or a record/DTO:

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
   - `OrderBy(r => ..., [bool condition])` / `OrderByDescending(r => ..., [bool condition])` — returns `IOrderedGroupedResultSpecificationBuilder<T, TResult>`, enabling `ThenBy` / `ThenByDescending` (with conditional overloads and per-builder chain discarding) on projected `TResult` values after `Select` and `Distinct()`. Calling `Distinct`, `Skip`, `Take`, or `PostProcessingAction` strips back to `IGroupedResultSpecificationBuilder<T, TResult>`, so `ThenBy` cannot chain after them without a new `OrderBy`.
   - `Skip(int skip, [bool condition])` / `Take(int take, [bool condition])` — slices grouped results (shares the same group `Skip`/`Take` slot as stage 2; cannot be set twice across stages).
   - `PostProcessingAction(results => ...)` — in-memory post-processing on list-returning methods.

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

### Post-Group `Distinct`, `Skip`, `Take`, and `PostProcessingAction`

After `.Select(g => ...)`, you can configure post-group `Distinct()`, group `Skip`/`Take`, and `PostProcessingAction` on `IGroupedResultSpecificationBuilder<T, TResult>`:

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
             .PostProcessingAction(counts => counts.OrderByDescending(c => c));
    }
}
```

Calling `Query.Distinct()` before `.GroupBy(...)` sets the same `IsDistinct` flag as calling `.Distinct()` after grouped `.Select(...)`. In both cases, `Distinct()` deduplicates projected `TResult` values after `.Select(...)`, post-select ordering sorts them after `Distinct()`, and group `Skip`/`Take` slices them last.

## Evaluation Order

Across EF Core and In-Memory, a grouped specification evaluates in this order:

1. Entity criteria (`Where`, `Search`)
2. `GroupBy(keySelector)`
3. `Having` predicates (ANDed in order)
4. Group `OrderBy` / `OrderByDescending` / `ThenBy` / `ThenByDescending`
5. Group `Select(resultSelector)`
6. Post-group `Distinct()` (when enabled)
7. Post-select `OrderBy` / `OrderByDescending` / `ThenBy` / `ThenByDescending`
8. Group `Skip` / `Take` (`Skip(0)` is omitted on `IQueryable`; `Take(0)` returns empty)
9. `PostProcessingAction` (projection-level only, on list-returning methods: `ListAsync`, `ToListAsync`, `ToEnumerableAsync`, and `InMemorySpecificationEvaluator.Evaluate`; unsupported execution paths and entity-level `PostProcessingAction` fail fast with `NotSupportedException`)

Grouped evaluation runs only evaluators whose `AppliesTo(SpecificationEvaluationStage)` includes `SpecificationEvaluationStage.CriteriaOnly` (such as `Where`, `Search`, `IgnoreQueryFilters`, and `TagWith`; see [How to Define Your Own Evaluators](../extensions/extend-define-evaluators.md)). Pre-group `Include` is not applied. `IsSatisfiedBy(entity)` validates entity-level `Where` and `Search` criteria only and ignores `GroupBy`, `Having`, and `Distinct`.

## `CountAsync`, `AnyAsync`, and Paging

Since v11, `CountAsync(spec)` and `AnyAsync(spec)` on the repositories (including `IReadRepositoryBase<T>`) and `DbSet` count the surviving groups of a grouped `Specification<T, TResult>` (after `Where`, `Search`, and `Having`), or its distinct group results when post-group `Distinct()` is enabled: the same number `PagedListAsync` / `ToPagedListAsync` report as `Pagination.TotalItems`. They ignore group `Skip`/`Take`. Cast the specification to `ISpecification<T>` to count the matching entities before `GroupBy` instead (entity criteria only, as 10.x did). `WithSpecification(spec).CountAsync()` also counts surviving groups when the spec sets no group `Skip`/`Take`:

```csharp
// Counts surviving groups
var groupCount = await customerRepository.CountAsync(new CustomersByCitySpec(activeOnly: true));

// Checks whether at least one group survives Having
var anyGroup = await dbContext.Orders
    .WithSpecification(new TopCitiesByRevenueSpec(minOrders: 5, orderByRevenue: false, skip: 0, take: 0))
    .AnyAsync();

// Pages ordered grouped results
var page = await orderRepository.PagedListAsync(
    new TopCitiesByRevenueSpec(minOrders: 5, orderByRevenue: true, skip: 0, take: 0),
    new PagingFilter { Page = 1, PageSize = 20 });
```

See [How to get a page of results](../usage/use-paged-results.md#projections-distinct-and-groupby) for full grouped paging rules.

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
| Calling `GroupBy` more than once on the same specification ([OSPEC005](../usage/analyzers.md#ospec005)) | `DuplicateGroupByException` | Builder time |
| Calling active group `Skip` or `Take` more than once (including once before `.Select` and once after; [OSPEC005](../usage/analyzers.md#ospec005)) | `DuplicateSkipException` / `DuplicateTakeException` | Builder time |
| Passing a negative group `Skip` or `Take` value when active | `ArgumentOutOfRangeException` | Builder time |
| Calling 1-argument `GroupBy(keySelector)` without calling `.Select(g => ...)` (2-argument `GroupBy(keySelector, resultSelector)` supplies the selector directly; [OSPEC001](../usage/analyzers.md#ospec001)) | `SelectorNotFoundException` | Evaluation time |
| Combining `GroupBy` with entity `Query.Select(...)` or `Query.SelectMany(...)` ([OSPEC006](../usage/analyzers.md#ospec006)) | `ConcurrentSelectorsException` | Evaluation time |
| Defining two active group `OrderBy` / `OrderByDescending` chains ([OSPEC005](../usage/analyzers.md#ospec005)) | `DuplicateOrderChainException` | Evaluation time |
| Starting group or post-select ordering with `ThenBy` / `ThenByDescending` without a leading `OrderBy` / `OrderByDescending` | `ArgumentException` | Evaluation time (0 SQL) |
| Combining entity `OrderBy`, `Skip`, or `Take` before `GroupBy` ([OSPEC002](../usage/analyzers.md#ospec002)) | `NotSupportedException` | Evaluation time (0 SQL) |
| Combining active group `OrderBy` / `OrderByDescending` with post-group `Distinct()` (or pre-`GroupBy` `Query.Distinct()`) or active post-select `OrderBy` ([OSPEC002](../usage/analyzers.md#ospec002)) | `NotSupportedException` | Evaluation time (0 SQL) |
| Defining two active primary post-select `OrderBy` / `OrderByDescending` chains ([OSPEC005](../usage/analyzers.md#ospec005)) | `DuplicateOrderChainException` | Evaluation time (0 SQL) |
| Evaluating a grouped spec that carries an entity-level `PostProcessingAction` (for example via `WithProjectionOf`; see [PostProcessingAction](./postprocessingaction.md#unsupported-paths-fail-fast-with-notsupportedexception)) | `NotSupportedException` | Evaluation time (0 SQL) |
| Calling `PagedListAsync` / `ToPagedListAsync` / `EvaluatePaged` on a grouped spec with group `Skip > 0` or `Take >= 0` (`Skip(0)` is accepted; see [How to get a page of results](../usage/use-paged-results.md#projections-distinct-and-groupby) and [OSPEC003](../usage/analyzers.md#ospec003)) | `ArgumentException` | Before query (0 SQL) |

The specification-level exceptions above name the offending specification type and say how to fix it, for example `Specification 'CityTotalsSpec' calls GroupBy() more than once. Call GroupBy() only once in the same specification, ...`; negative `Skip` or `Take` throws standard `ArgumentOutOfRangeException` naming the parameter and value.

## Provider Caveats

- **EF Core 10 positional-record `Distinct().CountAsync()` / `Distinct().OrderBy(...)` caveats**: when post-group `Distinct()` is enabled and the grouped `.Select(...)` projects a positional record (a record with a parameterized primary constructor), EF Core 10 throws `InvalidOperationException` on `.Distinct().CountAsync()`. On `net10.0` (EF Core 10), `OpenSpecification.EntityFrameworkCore`'s `CountAsync<TResult>`, `PagedListAsync`, and `ToPagedListAsync` work around this automatically via a targeted `GroupBy(x => x).CountAsync()` fallback; on `net11.0`, EF Core 11 handles `.Distinct().CountAsync()` natively without the fallback. Calling `WithSpecification(spec).CountAsync()` directly on EF Core 10 or adding post-select `OrderBy` on a positional record (including in EF Core 11) still fails EF Core translation — use scalars, anonymous types, or member-initialized records/DTOs (`new SummaryDto { ... }`) for those cases. Non-`Distinct` grouped paging counts surviving groups directly and is unaffected. See [Distinct — Provider Caveats](./distinct.md#provider-caveats) and [issue #94](https://github.com/bandoyer/OpenSpecification/issues/94).
- **In-Memory vs SQL Server equality**: `InMemorySpecificationEvaluator` groups with `EqualityComparer<TKey>.Default` and deduplicates post-group `Distinct()` with `EqualityComparer<TResult>.Default` (ordinal case-sensitive string equality; reference equality for plain classes without `Equals`/`GetHashCode`). SQL Server groups and deduplicates by column values using the column or database collation. Use scalars, anonymous types, records, or DTOs that override `Equals`/`GetHashCode` for composite keys and distinct results so In-Memory matches SQL.

---

**See also:**
- [Distinct](./distinct.md)
- [Select](./select.md)
- [OrderBy](./orderby.md)
- [WithProjectionOf](./withprojectionof.md)
- [How to get a page of results](../usage/use-paged-results.md)
