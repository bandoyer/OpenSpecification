---
layout: default
title: Distinct
nav_order: 9
has_children: false
parent: Base Features
grand_parent: Features
---

# Distinct

The `Distinct` feature deduplicates query results, mirroring LINQ's `Distinct()` operator. It works across the in-memory evaluator, `OpenSpecification.EntityFrameworkCore`, and `OpenSpecification.EntityFramework6`, for both entity specifications (`Specification<T>`) and projection specifications (`Specification<T, TResult>`).

## Entity `Distinct()`

On an entity specification (`Specification<T>`), `Query.Distinct()` removes duplicate entities after filtering (`Where`, `Search`) and before `OrderBy`, `Skip`, and `Take`:

```csharp
public class DistinctActiveCustomersSpec : Specification<Customer>
{
    public DistinctActiveCustomersSpec()
    {
        Query.Where(x => x.IsActive)
             .Distinct()
             .OrderBy(x => x.Name);
    }
}
```

Because `Distinct()` runs before `OrderBy`, `Skip`, and `Take`, ordering and paging operate deterministically on the deduplicated entity set across EF Core, EF6, and In-Memory instead of SQL dropping `ORDER BY` before `DISTINCT`.

## Projection `Distinct()`

On a projection specification (`Specification<T, TResult>`), `Query.Distinct()` deduplicates the projected `TResult` values after `Select` or `SelectMany`, and before post-projection `OrderByResult`/`ThenByResult` and `Skip`/`Take`.

In `OpenSpecification` 10.x, `Select` and `SelectMany` return `void` to preserve binary compatibility, so call `Query.Distinct()` (and optional `OrderByResult`/`ThenByResult`) before `Query.Select(...)` or `Query.SelectMany(...)` (or as separate statements on `Query`):

```csharp
public class DistinctCustomerCitiesSpec : Specification<Customer, string>
{
    public DistinctCustomerCitiesSpec(bool activeOnly)
    {
        Query.Where(x => x.IsActive, activeOnly)
             .Distinct()
             .OrderByResult(city => city)
             .Select(x => x.City);
    }
}
```

It also works with `SelectMany` to deduplicate and deterministically order flattened results:

```csharp
public class DistinctOrderTagsSpec : Specification<Order, string>
{
    public DistinctOrderTagsSpec()
    {
        Query.Distinct()
             .OrderByResult(tag => tag)
             .Take(20)
             .SelectMany(o => o.Tags.Select(t => t.Name));
    }
}
```

Because projection `Distinct()` runs after `Select` / `SelectMany` and before `OrderByResult` and `Skip` / `Take`, `Take(20)` above returns the first 20 unique tag names in deterministic order rather than deduplicating an already-sliced window.

For post-group `Distinct()` and post-select ordering after `GroupBy(...).Select(...)`, see [GroupBy](./groupby.md#post-group-distinct-skip-take-postprocessingaction-and-caching).

## Conditional Overloads

`Distinct(bool condition)` is available on `ISpecificationBuilder<T>`, `ISpecificationBuilder<T, TResult>`, and grouped result builders. When `condition` is `false`, deduplication is not enabled:

```csharp
public class CustomerCitiesSpec : Specification<Customer, string>
{
    public CustomerCitiesSpec(bool uniqueOnly)
    {
        Query.Distinct(uniqueOnly)
             .Select(x => x.City);
    }
}
```

## Evaluation Order

- **Entity specification (`Specification<T>`)**: `Where` / `Search` → `Distinct()` → `Include` → `OrderBy` / `ThenBy` → `Skip` / `Take` → `PostProcessingAction` (on list-returning methods).
- **Projection specification (`Specification<T, TResult>`)**: entity criteria (`Where`, `Search`) and `Include` → `Select` / `SelectMany` → `Distinct()` → `OrderByResult` / `ThenByResult` → `Skip` / `Take` → `PostProcessingAction` (on list-returning methods).

`PostProcessingAction` runs after projection `Distinct()` and `Skip` / `Take` on list-returning methods (`ListAsync`, `ToListAsync`, `ToEnumerableAsync`, and `InMemorySpecificationEvaluator.Evaluate`), and is ignored by `CountAsync`, `AnyAsync`, `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `AsAsyncEnumerable`, `PagedListAsync`, and `ToPagedListAsync`. See [PostProcessingAction](./postprocessingaction.md).

`IsSatisfiedBy(entity)` evaluates single-entity `Where` and `Search` criteria only and ignores `Distinct()`.

## `CountAsync`, `AnyAsync`, and Paging

- **Entity specifications (`ISpecification<T>`)**: `CountAsync(spec)` and `AnyAsync(spec)` respect entity-level `Distinct()`, because `DistinctEvaluator` is a criteria evaluator for entity specifications. Both EF Core and EF6 support `PagedListAsync` and `ToPagedListAsync` on entity `Distinct()` specifications (with `OrderBy` for EF6).
- **Projection specifications (`Specification<T, TResult>`)**: in 10.x, `CountAsync` and `AnyAsync` on repositories and `DbSet` only accept `ISpecification<T>`. Passing a `Specification<T, TResult>` upcasts it to `ISpecification<T>`, which evaluates **entity criteria only** — it counts matching entities before projection, not distinct projected values.
  - To count distinct projected values, use `WithSpecification(spec).CountAsync()` (on a specification without `Skip` or `Take`), or use `PagedListAsync` / `ToPagedListAsync` on EF Core (where `Pagination.TotalItems` counts the distinct projected results):

```csharp
// Counts distinct cities (make sure the spec does not set Skip or Take)
var distinctCityCount = await dbContext.Customers
    .WithSpecification(new DistinctCustomerCitiesSpec(activeOnly: true))
    .CountAsync();

// EF Core: counts and pages distinct projected values in one call
var page = await repository.PagedListAsync(
    new DistinctCustomerCitiesSpec(activeOnly: true),
    new PagingFilter { Page = 1, PageSize = 20 });
```

See [How to get a page of results](../usage/use-paged-results.md#projections-distinct-and-groupby) for full paging details and EF6 restrictions.

## Composition with `WithProjectionOf`

`source.WithProjectionOf(projectionSpec)` copies `IsDistinct` from `projectionSpec` (replacing `source`'s `IsDistinct`) and leaves both input specifications unchanged. `Clone()` also preserves `IsDistinct`.

Be careful not to combine an ordered `source` specification with a `Distinct()` projection specification — evaluating the combined specification throws `NotSupportedException` (see below). See [WithProjectionOf](./withprojectionof.md).

## Fail-Fast Rules

To avoid silent SQL ordering drops or cross-provider divergence, invalid combinations throw immediately before sending SQL:

| Combination | Exception | Why |
|---|---|---|
| Entity `OrderBy` / `OrderByDescending` + projection `Distinct()` (`Select` or `SelectMany`) | `NotSupportedException` | SQL cannot reliably preserve pre-projection entity ordering across `SELECT DISTINCT` of projected columns. Use post-projection `OrderByResult` / `ThenByResult` instead, or an inactive `OrderBy(..., false)`. |
| `PagedListAsync` / `ToPagedListAsync` on a spec that also sets `Skip > 0` or `Take >= 0` | `ArgumentException` | The paging filter controls `Skip` and `Take`. |
| EF6 `PagedListAsync` / `ToPagedListAsync` on an unordered `Distinct` projection (`Select` or `SelectMany`, including `OrderByResult(..., false)`) | `NotSupportedException` | EF6 requires ordering before `Skip`. Add active `OrderByResult` / `OrderByResultDescending` to page distinct projections in EF6; unordered distinct projections fail fast on every page, including page 1. |

## Provider Caveats (10.x)

- **EF Core 8–10 positional-record `Distinct().CountAsync()` / `Distinct().OrderBy(...)` caveats**: EF Core 8, 9, and 10 (through 10.0.15) throw `InvalidOperationException` when translating `.Distinct().CountAsync()` over a parameterized-constructor projection such as a positional record (`new CityRecord(x.City, x.Country)`). `OpenSpecification.EntityFrameworkCore`'s `PagedListAsync` / `ToPagedListAsync` automatically works around this on EF Core 8–10 by falling back to `GroupBy(x => x).CountAsync()` when `.Distinct().CountAsync()` throws `InvalidOperationException` on a parameterized-constructor projection (covering `Select`, `SelectMany`, and `GroupBy` + `Distinct()`, while leaving unaffected projections on `.Distinct().CountAsync()`). Calling `WithSpecification(spec).CountAsync()` directly, paging a positional record that embeds a navigation entity or lives inside a conditional expression on EF Core 8–10, or applying `OrderByResult` to a positional record (including in EF Core 11.0.0) still fails EF Core translation — project into scalars, anonymous types, or member-initialized records/DTOs (`new CityDto { City = x.City, Country = x.Country }`) for those cases. EF Core 11.0.0 fixes `.Distinct().CountAsync()` upstream. See [issue #94](https://github.com/bandoyer/OpenSpecification/issues/94).
- **EF6 parameterless constructors**: EF6 LINQ-to-Entities requires projected DTOs to have a parameterless constructor and use object/member initializers (`new CityDto { City = x.City }`), or use anonymous types or scalars. Parameterized constructors fail in EF6 query translation.
- **EF6 paging of distinct projections**: EF6 supports `Skip(n > 0)` and `PagedListAsync`/`ToPagedListAsync` on `Distinct()` projections when active `OrderByResult`/`OrderByResultDescending` is configured, and fails fast with `NotSupportedException` on every page when unordered.
- **In-Memory vs SQL Server equality**: `InMemorySpecificationEvaluator` uses `EqualityComparer<T>.Default`, which compares strings with ordinal case-sensitive equality and compares plain classes by reference equality unless they override `Equals` and `GetHashCode`. SQL Server deduplicates by column values using the column or database collation (commonly case-insensitive). Project to scalars, records (value equality), anonymous types, or DTOs that override `Equals`/`GetHashCode` so in-memory evaluation matches SQL semantics.
- **10.x `Select` / `SelectMany` return type**: `Select` and `SelectMany` return `void` in 10.x, so call `Query.Distinct()` before `Query.Select(...)` / `Query.SelectMany(...)`.

---

**See also:**
- [Select](./select.md)
- [GroupBy](./groupby.md)
- [WithProjectionOf](./withprojectionof.md)
- [How to get a page of results](../usage/use-paged-results.md)
