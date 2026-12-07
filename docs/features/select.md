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

## Combining with `Distinct`, `OrderByResult`, and `GroupBy`

- **`Distinct()` and post-projection ordering (`OrderByResult` / `ThenByResult`)**: Call `Query.Distinct()` and `Query.OrderByResult(...)` / `ThenByResult(...)` before `Query.Select(...)` or `Query.SelectMany(...)`. Evaluation runs `Select`/`SelectMany` → optional `Distinct()` → `OrderByResult`/`ThenByResult` → `Skip`/`Take`. Combining active entity `OrderBy` with a `Distinct()` projection or with active `OrderByResult` throws `NotSupportedException`. See [OrderBy — Post-Projection Ordering](./orderby.md#post-projection-ordering-orderbyresult--thenbyresult) and [Distinct](./distinct.md#projection-distinct).
- **Grouped projections**: To group entities and project aggregates (`Count`, `Sum`, `Min`, `Max`, etc.), use `Query.GroupBy(keySelector)...Select(g => ...)` instead of entity `Query.Select(...)`. Mixing `GroupBy` with entity `Select` or `SelectMany` on the same specification throws `ConcurrentSelectorsException`. See [GroupBy](./groupby.md).
- **Provider DTO notes**: On EF Core 10, `PagedListAsync`/`ToPagedListAsync` automatically works around EF Core's positional-record `.Distinct().CountAsync()` bug (fixed upstream in EF Core 11), while `WithSpecification(spec).CountAsync()` on EF Core 10 and `OrderByResult` on positional records remain EF Core translation caveats ([issue #94](https://github.com/bandoyer/OpenSpecification/issues/94)). See [Distinct — Provider Caveats](./distinct.md#provider-caveats).

---

**See also:**
- [Distinct](./distinct.md)
- [GroupBy](./groupby.md)
- [WithProjectionOf](./withprojectionof.md)
- [How to get a page of results](../usage/use-paged-results.md#projections-distinct-and-groupby)