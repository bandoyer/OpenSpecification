---
layout: default
title: Base Features
nav_order: 1
has_children: true
parent: Features
---

# Base Features

The features described below are supported by all provider packages, including the in-memory evaluator.

All features are implemented as extension methods to `ISpecificationBuilder`, and they closely mimic LINQ syntax. These methods follow the same naming conventions and exhibit behavior consistent with their LINQ counterparts. For further clarification or deeper understanding of similar constructs, refer to the [LINQ documentation](https://learn.microsoft.com/en-us/dotnet/api/system.linq.enumerable).

- [Where](./where.md) — filter entities with predicate expressions.
- [Search](./search.md) — SQL `LIKE` / pattern-matching criteria.
- [OrderBy](./orderby.md) — sort results with `OrderBy`, `OrderByDescending`, `ThenBy`, and `ThenByDescending`.
- [Skip](./skip.md) and [Take](./take.md) — offset and limit query results.
- [Select](./select.md) — project (`Select`) or flatten (`SelectMany`) results into `TResult`.
- [Caching](./caching.md) — attach a cache key via `EnableCache` or `WithCacheKey`.
- [PostProcessingAction](./postprocessingaction.md) — apply an in-memory transform to list results.
- [Distinct](./distinct.md) — deduplicate entity or projection results.
- [GroupBy](./groupby.md) — group entities and project aggregates with `Having`, group `OrderBy`/`ThenBy`, group `Skip`/`Take`, and post-group `Distinct`.

### Conditional Overloads

Almost all builder extension methods offer an overload that accepts a `bool condition` parameter (`Select`, `SelectMany`, `GroupBy`, and `PostProcessingAction` do not; group-stage `Having`, `OrderBy`/`ThenBy`, `Skip`, `Take`, post-group `Distinct`, and caching all do). When the provided condition is false, the expression or value is not added to the specification state. This is especially useful in dynamic scenarios where a condition may or may not apply, functionally similar to `WhereIf` style extensions often found in LINQ helper libraries.

```csharp
public class CustomerSpec : Specification<Customer>
{
    // Instead of having this
    public CustomerSpec(CustomerFilter filter)
    {
        if (!string.IsNullOrEmpty(filter.Name))
            Query.Where(x => x.Name == filter.Name);

        if (!string.IsNullOrEmpty(filter.Email))
            Query.Where(x => x.Email == filter.Email);

        if (!string.IsNullOrEmpty(filter.Address))
            Query.Search(x => x.Address, "%" + filter.Address + "%");
    }

    // Users can do this
    public CustomerSpec(CustomerFilter filter)
    {
        Query
            .Where(x => x.Name == filter.Name, !string.IsNullOrEmpty(filter.Name))
            .Where(x => x.Email == filter.Email, !string.IsNullOrEmpty(filter.Email))
            .Search(x => x.Address, "%" + filter.Address + "%", !string.IsNullOrEmpty(filter.Address));
    }
}
```