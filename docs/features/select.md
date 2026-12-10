---
layout: default
title: Select
nav_order: 6
has_children: false
parent: Base Features
grand_parent: Features
---

# Select and SelectMany

The `Select` and `SelectMany` features behave the same as their LINQ counterparts. They are used to project, transform, or flatten query results.

## How to Use Select

The `Select` method is used to project elements into a new form. In the context of specifications, it's commonly used to map entities to DTOs, or select specific properties.

To use `Select`, your specification should inherit from `Specification<T, TResult>`, where `T` is the entity type and `TResult` is the projection type. This enables strongly typed experience in the builder and during the evaluation.

```csharp
public class CustomerSpec : Specification<Customer, CustomerDto>
{
    public CustomerSpec(int age)
    {
        Query.Where(x => x.Age > age)
             .Select(x => new CustomerDto(x.Id, x.Name));
    }
}
```

You can also project to a single property.

```csharp
public class CustomerSpec : Specification<Customer, string?>
{
    public CustomerSpec()
    {
        Query.Select(x => x.Name);
    }
}
```

## How to use SelectMany

The `SelectMany` method is used to flatten nested collections. It projects each element to an `IEnumerable` and flattens the results into a single sequence. In the following example, it will return a flat list of all `Address` objects across all `Customer` entities.

```csharp
public class CustomerSpec : Specification<Customer, Address>
{
    public CustomerSpec()
    {
        Query.SelectMany(c => c.Addresses);
    }
}
```

## Why Use Select and SelectMany?
- Reduces data transfer by returning only needed fields
- Supports projection to DTOs
- Enables efficient queries. The projection is applied at the query level, so only the selected fields are retrieved from the data source.
- `SelectMany` is ideal for flattening nested collections like child entities

## Staged Post-Projection Chaining (`Distinct`, `OrderBy`, `Skip`, `Take`, `PostProcessingAction`)

Calling `.Select(...)` or `.SelectMany(...)` transitions the builder into the post-projection stage (`IProjectedSpecificationBuilder<T, TResult>`), so post-projection operations chain in natural LINQ order directly on `TResult`:

```csharp
public class DistinctCustomerCitiesSpec : Specification<Customer, string>
{
    public DistinctCustomerCitiesSpec(int skip, int take)
    {
        Query.Where(x => x.IsActive)
             .Select(x => x.City)
             .Distinct()
             .OrderBy(city => city)
             .Skip(skip)
             .Take(take);
    }
}
```

- **Natural LINQ order**: Chain `.Distinct([bool condition])`, post-projection `.OrderBy(...)` / `.OrderByDescending(...)` / `.ThenBy(...)` / `.ThenByDescending(...)` (directly on `TResult`), `.Skip(int skip, [bool condition])`, `.Take(int take, [bool condition])`, and `.PostProcessingAction(...)` after `.Select(...)` or `.SelectMany(...)`. Post-projection `.Skip(...)` and `.Take(...)` set `ResultSkip`/`ResultTake` and **always** run after projection (`Select`/`SelectMany` → optional `Distinct()` → post-projection `OrderBy`/`ThenBy` → `ResultSkip`/`ResultTake` → `PostProcessingAction` on list-returning methods), even when neither `Distinct()` nor post-projection `OrderBy` is set — so `SelectMany(...).Take(n)` caps the flattened rows. Place `Skip`/`Take` *before* `Select`/`SelectMany` to slice entities before projection instead; combining pre- and post-projection `Skip`/`Take` or passing negative active `Skip`/`Take` values throws. See [Skip](./skip.md#projections-and-groupby) and [Take](./take.md#projections-and-groupby).
- **Compile-time stage isolation**: Pre-projection methods (`Where`, `Search`, `Include`, `Select`, `SelectMany`, `GroupBy`, entity `OrderBy`, query flags) cannot be chained after `.Select(...)` or `.SelectMany(...)`. Calling `Select` or `SelectMany` with a `null` builder or selector throws `ArgumentNullException`. Combining active entity `OrderBy` before `Select`/`SelectMany` with a `Distinct()` projection or with post-projection `OrderBy` throws `NotSupportedException`. A projection specification defines one selector kind — `Select`, `SelectMany`, or a grouped projection (1-argument `GroupBy(...).Select(...)` or 2-argument `GroupBy(key, result)`): defining none throws `SelectorNotFoundException`, combining two different selector kinds throws `ConcurrentSelectorsException`, and calling `GroupBy` twice throws `DuplicateGroupByException`; each message names the specification type and the fix. See [OrderBy — Post-Projection Ordering](./orderby.md#post-projection-ordering) and [Distinct](./distinct.md#projection-distinct).
- **Grouped projections**: To group entities and project aggregates (`Count`, `Sum`, `Min`, `Max`, etc.), use `Query.GroupBy(keySelector)...Select(g => ...)` instead of entity `Query.Select(...)`. Mixing `GroupBy` with entity `Select` or `SelectMany` on the same specification throws `ConcurrentSelectorsException`. See [GroupBy](./groupby.md).
- **Provider DTO notes**: On `net10.0` (EF Core 10), `CountAsync<TResult>`, `PagedListAsync`, and `ToPagedListAsync` automatically work around EF Core 10's positional-record `.Distinct().CountAsync()` bug via a targeted `GroupBy(x => x).CountAsync()` fallback, while on `net11.0` EF Core 11 handles `.Distinct().CountAsync()` natively without the fallback; `WithSpecification(spec).CountAsync()` on EF Core 10 and post-projection `OrderBy` on positional records remain EF Core translation caveats ([issue #94](https://github.com/bandoyer/OpenSpecification/issues/94)). See [Distinct — Provider Caveats](./distinct.md#provider-caveats).

---

**See also:**
- [OrderBy](./orderby.md)
- [Skip](./skip.md)
- [Take](./take.md)
- [Distinct](./distinct.md)
- [GroupBy](./groupby.md)
- [WithProjectionOf](./withprojectionof.md)
- [How to get a page of results](../usage/use-paged-results.md#projections-distinct-and-groupby)