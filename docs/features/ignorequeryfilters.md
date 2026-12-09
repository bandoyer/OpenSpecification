---
layout: default
title: IgnoreQueryFilters
nav_order: 4
has_children: false
parent: ORM-Specific Features
grand_parent: Features
---

# IgnoreQueryFilters

The `IgnoreQueryFilters` feature indicates to `EF Core` that it should ignore global query filters for a query. It passes along this call to [EF Core's global query filter disabling API](https://learn.microsoft.com/ef/core/querying/filters#disabling-filters).

Compatible with the following providers:
- [EF Core](https://learn.microsoft.com/ef/core/querying/filters#disabling-filters) (`net10.0` / EF Core 10 and `net11.0` / EF Core 11): supports both parameterless `IgnoreQueryFilters()` and named `IgnoreQueryFilters(params string[] filterKeys)`.
- In-Memory - not supported (excluded from in-memory evaluation).

## Ignoring all query filters

The following example disables all global query filters configured on `Customer`:

```csharp
public class CustomerSpec : Specification<Customer>
{
    public CustomerSpec(string name)
    {
        Query.Where(x => x.Name == name)
             .IgnoreQueryFilters();
    }
}
```

## Ignoring named query filters (EF Core 10+)

EF Core 10 supports multiple named query filters on an entity via `HasQueryFilter(string filterKey, ...)`. Pass one or more filter keys to `Query.IgnoreQueryFilters(...)` to disable only those filters while keeping other global query filters active:

```csharp
public class IncludeDeletedCustomersSpec : Specification<Customer>
{
    public IncludeDeletedCustomersSpec(string name, bool includeDeleted)
    {
        Query.Where(x => x.Name == name)
             .IgnoreQueryFilters(includeDeleted, "SoftDelete");
    }
}
```

You can also pass multiple keys in one call or chain calls:

```csharp
Query.IgnoreQueryFilters("SoftDelete", "Archived");

// Equivalent chained form:
Query.IgnoreQueryFilters("SoftDelete")
     .IgnoreQueryFilters("Archived");
```

### Behavior notes

- **Accumulation and deduplication:** Multiple named `IgnoreQueryFilters(...)` calls accumulate filter keys in insertion order, deduplicating exact ordinal matches. Calling named `IgnoreQueryFilters(...)` leaves `Specification<T>.IgnoreQueryFilters` as `false` and populates `IgnoredQueryFilters`, which `ISpecification<T>` declares, so a hand-written `ISpecification<T>` can return its own filter keys too.
- **Precedence:** If parameterless `IgnoreQueryFilters()` is also called (before or after named calls), `IgnoreQueryFilters` is `true` and disables **all** query filters on the query.
- **Validation and empty inputs:** When `condition` is `true`, passing `null` for `filterKeys` throws `ArgumentNullException`, and any `null` or whitespace key throws `ArgumentException` atomically without modifying the specification. Passing an empty array (`Array.Empty<string>()` / `[]`) or `condition: false` is a no-op that leaves all filters active.
- **Unnamed and unknown filters:** Passing named filter keys does not disable unnamed `HasQueryFilter(...)` filters, and unknown or differently cased keys leave active filters in place without throwing (matching EF Core 10).
- **Evaluation stages:** `IgnoreQueryFiltersEvaluator.AppliesTo(SpecificationEvaluationStage)` returns `true` for `Full`, `CriteriaOnly`, and `ProjectionInput` (see [How to Define Your Own Evaluators](../extensions/extend-define-evaluators.md)), so global and named query filters apply consistently across `ListAsync`, `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `CountAsync`, `AnyAsync`, `AsAsyncEnumerable`, `PagedListAsync`/`ToPagedListAsync`, `WithSpecification`, projections, `GroupBy`, and `WithProjectionOf` / `Clone`.
- **Target frameworks:** Supported across all v12 target frameworks (`net10.0` and `net11.0`).
