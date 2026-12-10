---
layout: default
title: Distinct
nav_order: 9
has_children: false
parent: Base Features
grand_parent: Features
---

# Distinct

The `Distinct` feature deduplicates query results, mirroring LINQ's `Distinct()` operator. It works across the in-memory evaluator and `OpenSpecification.EntityFrameworkCore`, for both entity specifications (`Specification<T>`) and projection specifications (`Specification<T, TResult>`).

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

Because `Distinct()` runs before `OrderBy`, `Skip`, and `Take`, ordering and paging operate deterministically on the deduplicated entity set across EF Core and In-Memory instead of SQL dropping `ORDER BY` before `DISTINCT`.

## Projection `Distinct()`

On a projection specification (`Specification<T, TResult>`), chain `.Distinct()` directly after `.Select(...)` or `.SelectMany(...)` (on `IProjectedSpecificationBuilder<T, TResult>`) to deduplicate the projected `TResult` values before post-projection `.OrderBy(...)`/`.ThenBy(...)` and `.Skip(...)`/`.Take(...)`:

```csharp
public class DistinctCustomerCitiesSpec : Specification<Customer, string>
{
    public DistinctCustomerCitiesSpec(bool activeOnly)
    {
        Query.Where(x => x.IsActive, activeOnly)
             .Select(x => x.City)
             .Distinct()
             .OrderBy(city => city);
    }
}
```

It also works with `SelectMany` to deduplicate and deterministically order flattened results:

```csharp
public class DistinctOrderTagsSpec : Specification<Order, string>
{
    public DistinctOrderTagsSpec()
    {
        Query.SelectMany(o => o.Tags.Select(t => t.Name))
             .Distinct()
             .OrderBy(tag => tag)
             .Take(20);
    }
}
```

Because projection `Distinct()` runs after `Select` / `SelectMany` and before post-projection `OrderBy` and `Skip` / `Take`, `Take(20)` above returns the first 20 unique tag names in deterministic order rather than deduplicating an already-sliced window. Calling `Query.Distinct()` before `.Select(...)` / `.SelectMany(...)` also sets the same `IsDistinct` flag, though chaining `.Select(...).Distinct()` in natural LINQ order is recommended.

For post-group `Distinct()` and post-select ordering after `GroupBy(...).Select(...)`, see [GroupBy](./groupby.md#post-group-distinct-skip-take-and-postprocessingaction).

## Conditional Overloads

`Distinct(bool condition)` is available on `ISpecificationBuilder<T>`, `ISpecificationBuilder<T, TResult>`, `IProjectedSpecificationBuilder<T, TResult>`, and `IGroupedResultSpecificationBuilder<T, TResult>`. When `condition` is `false`, deduplication is not enabled:

```csharp
public class CustomerCitiesSpec : Specification<Customer, string>
{
    public CustomerCitiesSpec(bool uniqueOnly)
    {
        Query.Select(x => x.City)
             .Distinct(uniqueOnly);
    }
}
```

## Evaluation Order

- **Entity specification (`Specification<T>`)**: `Where` / `Search` → `Distinct()` → `Include` → `OrderBy` / `ThenBy` → `Skip` / `Take` → `PostProcessingAction` (on list-returning methods).
- **Projection specification (`Specification<T, TResult>`)**: entity criteria (`Where`, `Search`) and `Include` → `Select` / `SelectMany` → `Distinct()` → post-projection `OrderBy` / `ThenBy` → `Skip` / `Take` → `PostProcessingAction` (on list-returning methods).

`PostProcessingAction` runs after projection `Distinct()` and `Skip` / `Take` on list-returning methods (`ListAsync`, `ToListAsync`, `ToEnumerableAsync`, and `InMemorySpecificationEvaluator.Evaluate`), and fails fast with `NotSupportedException` on `CountAsync`, `AnyAsync`, `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `AsAsyncEnumerable`, `PagedListAsync`, `ToPagedListAsync`, `EvaluatePaged`, and bulk methods. See [PostProcessingAction](./postprocessingaction.md).

`IsSatisfiedBy(entity)` evaluates single-entity `Where` and `Search` criteria only and ignores `Distinct()`.

## `CountAsync`, `AnyAsync`, and Paging

- **Entity specifications (`ISpecification<T>`)**: `CountAsync(spec)` and `AnyAsync(spec)` respect entity-level `Distinct()`, because `DistinctEvaluator.AppliesTo(SpecificationEvaluationStage)` returns `true` for `SpecificationEvaluationStage.Full` and `SpecificationEvaluationStage.CriteriaOnly` (deferring projection `Distinct()` until after projection). `PagedListAsync` and `ToPagedListAsync` support entity `Distinct()` specifications.
- **Projection specifications (`ISpecification<T, TResult>`)**: since v11, `CountAsync(spec)` and `AnyAsync(spec)` on the repositories (including `IReadRepositoryBase<T>`) and `DbSet` count the distinct projected values, the same number `PagedListAsync` / `ToPagedListAsync` report as `Pagination.TotalItems`, and ignore `Skip` and `Take`. Cast the specification to `ISpecification<T>` to count the matching entities instead (entity criteria only, as 10.x did):

```csharp
// Counts distinct cities
var distinctCityCount = await repository.CountAsync(new DistinctCustomerCitiesSpec(activeOnly: true));

// Counts the matching customers
var customerCount = await repository.CountAsync((ISpecification<Customer>)new DistinctCustomerCitiesSpec(activeOnly: true));

// EF Core: counts and pages distinct projected values in one call
var page = await repository.PagedListAsync(
    new DistinctCustomerCitiesSpec(activeOnly: true),
    new PagingFilter { Page = 1, PageSize = 20 });
```

See [How to get a page of results](../usage/use-paged-results.md#projections-distinct-and-groupby) for full paging details.

## Composition with `WithProjectionOf`

`source.WithProjectionOf(projectionSpec)` copies `IsDistinct` from `projectionSpec`, replacing `source`'s `IsDistinct`, and leaves both input specifications unchanged. `Clone()` also preserves `IsDistinct`.

The two flags mean different things, so the combined specification can't keep both. On an entity specification (`Specification<T>`), `Distinct()` removes duplicate entities before anything is projected; on a projection specification, it removes duplicate projected values after `Select` or `SelectMany`. The combined specification is a projection, so its `IsDistinct` has only the second meaning. Keeping `source`'s flag would turn "distinct customers" into "distinct names": two customers both named `Bob`, projected with `Select(c => c.Name)`, would come back as one `Bob`. So call `Distinct()` on the projection specification when you want distinct projected values, and leave it off when you want one row per entity.

Be careful not to combine an ordered `source` specification with a `Distinct()` projection specification — evaluating the combined specification throws `NotSupportedException` (see below). See [WithProjectionOf](./withprojectionof.md).

## Fail-Fast Rules

To avoid silent SQL ordering drops or cross-provider divergence, invalid combinations throw immediately before sending SQL:

| Combination | Exception | Why |
|---|---|---|
| Entity `OrderBy` / `OrderByDescending` + projection `Distinct()` (`Select` or `SelectMany`) | `NotSupportedException` | SQL cannot reliably preserve pre-projection entity ordering across `SELECT DISTINCT` of projected columns. Use post-projection `.Select(...).Distinct().OrderBy(...)` instead, or an inactive `OrderBy(..., false)`. See [OSPEC002](../usage/analyzers.md#ospec002). |
| Entity `Skip` / `Take` before `Select` / `SelectMany` + projection `Distinct()` | `NotSupportedException` | Move `Skip` / `Take` after `.Select(...).Distinct()` or `.SelectMany(...).Distinct()`. See [Skip](./skip.md#projections-and-groupby) and [Take](./take.md#projections-and-groupby). |
| `PagedListAsync` / `ToPagedListAsync` / `EvaluatePaged` on a spec that sets `Skip > 0` or `Take >= 0` (including post-projection `ResultSkip > 0` or `ResultTake >= 0` on projection paged calls; `Skip(0)` is accepted) | `ArgumentException` | The paging filter controls `Skip` and `Take`. See [How to get a page of results](../usage/use-paged-results.md) and [OSPEC003](../usage/analyzers.md#ospec003). |

## Provider Caveats

- **EF Core 10 positional-record `Distinct().CountAsync()` / `Distinct().OrderBy(...)` caveats**: EF Core 10 throws `InvalidOperationException` when translating `.Distinct().CountAsync()` over a parameterized-constructor projection such as a positional record (`new CityRecord(x.City, x.Country)`). On `net10.0` (EF Core 10), `OpenSpecification.EntityFrameworkCore`'s `CountAsync<TResult>`, `PagedListAsync`, and `ToPagedListAsync` automatically work around this by falling back to `GroupBy(x => x).CountAsync()` when `.Distinct().CountAsync()` throws `InvalidOperationException` on a parameterized-constructor projection (covering `Select`, `SelectMany`, and `GroupBy` + `Distinct()`, while leaving unaffected projections on `.Distinct().CountAsync()`). On `net11.0`, EF Core 11 fixes `.Distinct().CountAsync()` upstream (including positional records embedding navigation entities or inside conditional expressions) and `OpenSpecification.EntityFrameworkCore` executes `.Distinct().CountAsync()` natively without the fallback. Calling `WithSpecification(spec).CountAsync()` directly on EF Core 10 or applying post-projection `OrderBy` to a positional record (including in EF Core 11) still fails EF Core translation — project into scalars, anonymous types, or member-initialized records/DTOs (`new CityDto { City = x.City, Country = x.Country }`) for those cases. See [issue #94](https://github.com/bandoyer/OpenSpecification/issues/94).
- **In-Memory vs SQL Server equality**: `InMemorySpecificationEvaluator` uses `EqualityComparer<T>.Default`, which compares strings with ordinal case-sensitive equality and compares plain classes by reference equality unless they override `Equals` and `GetHashCode`. SQL Server deduplicates by column values using the column or database collation (commonly case-insensitive). Project to scalars, records (value equality), anonymous types, or DTOs that override `Equals`/`GetHashCode` so in-memory evaluation matches SQL semantics.

---

**See also:**
- [Select](./select.md)
- [GroupBy](./groupby.md)
- [WithProjectionOf](./withprojectionof.md)
- [How to get a page of results](../usage/use-paged-results.md)
