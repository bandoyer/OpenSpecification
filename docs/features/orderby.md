---
layout: default
title: OrderBy
nav_order: 3
has_children: false
parent: Base Features
grand_parent: Features
---

# OrderBy

The `OrderBy` feature in specifications functions just like LINQ’s `OrderBy` method. It accepts an `Expression<Func<TSource, TKey>>` and is used to define the primary sort order for the query results.

```csharp
public class CustomerSpec : Specification<Customer>
{
    public CustomerSpec()
    {
        Query.OrderBy(x => x.Name);
    }
}
```

To sort in descending order, use `OrderByDescending`.

```csharp
Query.OrderByDescending(x => x.Name);
```

For multi-level sorting, use `ThenBy` and `ThenByDescending`.

```csharp
Query.OrderByDescending(x => x.Name)
     .ThenByDescending(x => x.Id)
     .ThenBy(x => x.DateCreated);
```

### Conditional Overloads

All ordering methods support an overload that accepts a `bool condition`. If the condition evaluates to false, the ordering expression is ignored. This is useful for building dynamic or optional sorting logic.

```csharp
public class CustomerSpec : Specification<Customer>
{
    // Instead of having this
    public CustomerSpec(bool shouldOrder)
    {
        if (shouldOrder)
        {
            Query.OrderBy(x => x.Name);
        }
    }

    // Users can do this
    public CustomerSpec(bool shouldOrder)
    {
        Query.OrderBy(x => x.Name, shouldOrder);
    }
}
```

Because ordering supports method chaining, conditional evaluation affects the entire chain. If a parent ordering method is not applied (due to a false condition), any chained `ThenBy` or `ThenByDescending` calls are automatically discarded.

```csharp
public class CustomerSpec : Specification<Customer>
{
    public CustomerSpec()
    {
        Query.OrderBy(x => x.Id, false)
             .ThenBy(x => x.Name); // since the parent is not added, this also will be discarded
    }
}

public class CustomerSpec : Specification<Customer>
{
    public CustomerSpec()
    {
        Query.OrderBy(x => x.Id) // it will be added
             .ThenBy(x => x.Name, false) // it won't be added
             .ThenByDescending(x => x.Email); // since the parent is not added, this also will be discarded
    }
}
```

## Post-Projection Ordering

Entity `OrderBy` and `ThenBy` operate on the entity type `T` before `Select` or `SelectMany`. EF Core drops `OrderBy` placed before `Distinct()`.

On a projection specification (`Specification<T, TResult>`), chain `.OrderBy(...)`, `.OrderByDescending(...)`, `.ThenBy(...)`, and `.ThenByDescending(...)` directly after `.Select(...)` or `.SelectMany(...)` (on `IProjectedSpecificationBuilder<T, TResult>` / `IOrderedProjectedSpecificationBuilder<T, TResult>`) to sort the projected `TResult` values after `Select`/`SelectMany` and `Distinct()`, and before `Skip`/`Take`:

```csharp
public class DistinctCustomerCitiesSpec : Specification<Customer, string>
{
    public DistinctCustomerCitiesSpec()
    {
        Query.Where(x => x.IsActive)
             .Select(x => x.City)
             .Distinct()
             .OrderBy(city => city);
    }
}

public class OrderedOrderTagsSpec : Specification<Order, TagDto>
{
    public OrderedOrderTagsSpec(bool sortByPriority)
    {
        Query.SelectMany(o => o.Tags.Select(t => new TagDto { Label = t.Label, Priority = t.Priority }))
             .Distinct()
             .OrderByDescending(t => t.Priority, sortByPriority)
             .ThenBy(t => t.Label); // discarded if sortByPriority is false
    }
}
```

Post-projection `OrderBy` takes a strongly typed `Expression<Func<TResult, TOrderKey>>` (supporting scalar `TResult` expressions like `city => city` and value-type keys like `int` or `decimal` without boxing) and works on both `Select` and `SelectMany` projections, with or without `Distinct()`. Calling `.Distinct()`, `.Skip()`, `.Take()`, or `.PostProcessingAction()` strips `IOrderedProjectedSpecificationBuilder<T, TResult>` back to `IProjectedSpecificationBuilder<T, TResult>` so `ThenBy`/`ThenByDescending` cannot follow them without starting a new `OrderBy`.

For grouped projections, call `.OrderBy(...)`, `.OrderByDescending(...)`, `.ThenBy(...)`, and `.ThenByDescending(...)` directly on `IGroupedResultSpecificationBuilder<T, TResult>` after `.GroupBy(...).Select(...)` or 2-argument `.GroupBy(keySelector, resultSelector)`. See [GroupBy](./groupby.md#staged-builder-pipeline).

### Evaluation Order and Fail-Fast Rules

- When post-projection ordering is active on `Select`/`SelectMany`, evaluation runs: entity criteria (`Where`, `Search`) and `Include` → `Select`/`SelectMany` → optional `Distinct()` → post-projection `OrderBy`/`ThenBy` → post-projection `Skip`/`Take` (`ResultSkip`/`ResultTake`) → `PostProcessingAction` (on list-returning methods).
- Combining active entity `OrderBy` or entity `Skip`/`Take` before `Select`/`SelectMany` with active post-projection `OrderBy` throws `NotSupportedException` without sending SQL (inactive `OrderBy(..., false)` does not conflict). See [OSPEC002](../usage/analyzers.md#ospec002), [Skip](./skip.md#projections-and-groupby), and [Take](./take.md#projections-and-groupby).
- Combining two active primary order chains on the same stage throws `DuplicateOrderChainException` when evaluated (see [OSPEC005](../usage/analyzers.md#ospec005)).
- A hand-written `ISpecification<T>` or `ISpecification<T, TResult>` whose entity `OrderExpressions`, post-projection `ResultOrderExpressions`, or group ordering steps start with `ThenBy`/`ThenByDescending` throws `ArgumentException` (`ParamName` `specification`) when evaluated, without sending SQL: an order chain needs a leading `OrderBy`/`OrderByDescending`.
- Each of these exceptions names the offending specification type and says how to fix it.
- **EF Core positional-record caveat**: EF Core (10–11) fails to translate post-projection `OrderBy` on positional-record projections (both with and without `Distinct()`). For `PagedListAsync` / `ToPagedListAsync` without post-projection `OrderBy`, `OpenSpecification.EntityFrameworkCore` works around EF Core 10's `.Distinct().CountAsync()` bug automatically (fixed upstream in EF Core 11). When using post-projection `OrderBy` or calling `WithSpecification(spec).CountAsync()` directly on EF Core 10, project to scalars, anonymous types, or member-initialized records/DTOs (`new TagDto { ... }`) instead ([issue #94](https://github.com/bandoyer/OpenSpecification/issues/94)).
