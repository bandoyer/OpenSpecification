---
layout: default
title: Take
nav_order: 5
has_children: false
parent: Base Features
grand_parent: Features
---

# Take

The `Take` feature mirrors LINQ's `Take` method for **row slicing**: it accepts a non-negative `int take` and caps the number of rows returned from the start of the query result. Pair `Take` with [OrderBy](./orderby.md) when you need deterministic top-N results.

```csharp
using OpenSpecification;

public class TopCustomersSpec : Specification<Customer>
{
    public TopCustomersSpec(int count)
    {
        Query.Where(c => c.IsActive)
             .OrderBy(c => c.Name)
             .ThenBy(c => c.Id)
             .Take(count);
    }
}
```

You can combine `Take` with [Skip](./skip.md) to read a fixed slice of rows (for example, a leaderboard slice after the top 3 entries):

```csharp
using OpenSpecification;

public class CustomersWindowSpec : Specification<Customer>
{
    public CustomersWindowSpec(int offset, int limit)
    {
        Query.Where(c => c.IsActive)
             .OrderBy(c => c.Name)
             .ThenBy(c => c.Id)
             .Skip(offset)
             .Take(limit);
    }
}
```

## Use Paged Results for Pagination

`Take` and [Skip](./skip.md) are for row slicing only. For pagination (returning a page of items along with `TotalItems`, `TotalPages`, `HasPrevious`, and `HasNext`), leave `Skip` and `Take` unset on the specification and pass an `IPagingFilter` / `PagingFilter` (`Page` and `PageSize`) to `PagedListAsync`, `ToPagedListAsync`, or `EvaluatePaged`.

```csharp
using OpenSpecification;

public class ActiveCustomersSpec : Specification<Customer>
{
    public ActiveCustomersSpec()
    {
        Query.Where(c => c.IsActive)
             .OrderBy(c => c.Name)
             .ThenBy(c => c.Id);
    }
}
```

```csharp
using OpenSpecification.Paging;

var page = await repository.PagedListAsync(
    new ActiveCustomersSpec(),
    new PagingFilter { Page = 2, PageSize = 20 },
    cancellationToken);
```

Passing a specification that sets entity `Take` (`>= 0`, including `Take(0)`) or `Skip` (`> 0`) — or, on projection paged overloads (`ISpecification<T, TResult>`), post-projection `ResultTake`/`ResultSkip` or group-level `Take`/`Skip` — to `PagedListAsync`, `ToPagedListAsync`, or `EvaluatePaged` throws `ArgumentException` before executing any query (entity paged overloads check entity `Skip`/`Take` only). The bundled analyzer reports [OSPEC003](../usage/analyzers.md#ospec003) at build time for unconditional `Skip`/`Take` calls it can statically detect. See [How to get a page of results](../usage/use-paged-results.md).

## Conditional Overloads

`Take` provides an overload that accepts a `bool condition`. When `condition` is `false`, nothing is added to the specification state and negative values are not validated.

```csharp
using OpenSpecification;

public class CappedCustomersSpec : Specification<Customer>
{
    public CappedCustomersSpec(int? maxResults)
    {
        Query.Where(c => c.IsActive)
             .OrderBy(c => c.Name)
             .ThenBy(c => c.Id)
             .Take(maxResults ?? 0, maxResults is >= 0);
    }
}
```

## Projections and `GroupBy`

- **Post-projection slicing (`Select` / `SelectMany`)**: Calling `.Take(...)` after `.Select(...)` or `.SelectMany(...)` sets `ResultTake` and **always** runs after `Select`/`SelectMany`, `Distinct()`, and post-projection `OrderBy`/`ThenBy` — even when neither `Distinct()` nor post-projection `OrderBy` is set. For example, `SelectMany(c => c.Orders).Take(5)` returns at most 5 flattened orders rather than all orders of the first 5 customers.

```csharp
using OpenSpecification;

public class TopFlattenedOrdersSpec : Specification<Customer, Order>
{
    public TopFlattenedOrdersSpec(int count)
    {
        Query.Where(c => c.IsActive)
             .SelectMany(c => c.Orders)
             .Take(count);
    }
}
```

- **Pre-projection slicing**: Calling `Take` *before* `.Select(...)` or `.SelectMany(...)` caps matching entities before projection. It cannot be combined with post-projection `Skip`/`Take`, `Distinct()`, post-projection `OrderBy`, or `GroupBy`.
- **Grouped projections**: For `GroupBy` specifications, call `.Take(...)` on the grouped builder (`Query.GroupBy(...).Take(...)`) or grouped result builder (`Query.GroupBy(...).Select(...).Take(...)`) to cap groups after `Having`, `Select`, `Distinct()`, and post-select `OrderBy`. See [GroupBy](./groupby.md).

## Validation and Fail-Fast Rules

- **Negative values**: Passing a negative `take` (when active / `condition` is `true`) throws `ArgumentOutOfRangeException` immediately across entity, projected, and grouped builders.
- **`Take(0)` vs `Skip(0)`**: `Take(0)` is valid and returns an empty result, so paged queries (`PagedListAsync`, `ToPagedListAsync`, `EvaluatePaged`) reject it with `ArgumentException` (and analyzer [OSPEC003](../usage/analyzers.md#ospec003) warns on unconditional calls). By contrast, `Skip(0)` is valid, omitted on `IQueryable` for cleaner SQL, and accepted by paged queries because no offset is applied.
- **Duplicate `Take`**: Calling active `Take` more than once on the same specification — including once before and once after `Select`/`SelectMany`, or once before and once after grouped `Select` — throws `DuplicateTakeException` (analyzer [OSPEC005](../usage/analyzers.md#ospec005)).
- **Stage conflicts**: Combining pre-projection entity `Take` with post-projection `Skip`, `Distinct()`, or post-projection `OrderBy`, or placing entity `Take` before `GroupBy`, throws `NotSupportedException` (analyzer [OSPEC002](../usage/analyzers.md#ospec002) warns for entity `Take` before `GroupBy`).
- **Ordering chains**: On projected and grouped builders, calling `Take` ends an `OrderBy`/`ThenBy` chain so `ThenBy` cannot follow `Take`.
- **Count and existence**: `CountAsync` and `AnyAsync` ignore `Take` (including post-projection `ResultTake` and group-level `Take`).

---

**See also:**
- [Skip](./skip.md)
- [OrderBy](./orderby.md)
- [Select](./select.md)
- [GroupBy](./groupby.md)
- [How to get a page of results](../usage/use-paged-results.md)
- [Build warnings (OSPEC analyzers)](../usage/analyzers.md)
