---
layout: default
title: Skip
nav_order: 4
has_children: false
parent: Base Features
grand_parent: Features
---

# Skip

The `Skip` feature mirrors LINQ's `Skip` method for **row slicing**: it accepts a non-negative `int skip` and omits that many rows from the start of the query result. Pair `Skip` with [OrderBy](./orderby.md) when you need a deterministic row order.

```csharp
using OpenSpecification;

public class CustomersAfterOffsetSpec : Specification<Customer>
{
    public CustomersAfterOffsetSpec(int skip)
    {
        Query.Where(c => c.IsActive)
             .OrderBy(c => c.Name)
             .ThenBy(c => c.Id)
             .Skip(skip);
    }
}
```

You can combine `Skip` with [Take](./take.md) to read a fixed slice of rows (for example, a leaderboard slice after the top 3 entries):

```csharp
using OpenSpecification;

public class CustomersSliceSpec : Specification<Customer>
{
    public CustomersSliceSpec(int offset, int limit)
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

`Skip` and [Take](./take.md) are for row slicing only. For pagination (returning a page of items along with `TotalItems`, `TotalPages`, `HasPrevious`, and `HasNext`), leave `Skip` and `Take` unset on the specification and pass an `IPagingFilter` / `PagingFilter` (`Page` and `PageSize`) to `PagedListAsync`, `ToPagedListAsync`, or `EvaluatePaged`.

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

Passing a specification that sets entity `Skip` (`> 0`) or `Take` (`>= 0`) — or, on projection paged overloads (`ISpecification<T, TResult>`), post-projection `ResultSkip`/`ResultTake` or group-level `Skip`/`Take` — to `PagedListAsync`, `ToPagedListAsync`, or `EvaluatePaged` throws `ArgumentException` before executing any query (entity paged overloads check entity `Skip`/`Take` only). The bundled analyzer reports [OSPEC003](../usage/analyzers.md#ospec003) at build time for unconditional `Skip`/`Take` calls it can statically detect. See [How to get a page of results](../usage/use-paged-results.md).

## Conditional Overloads

`Skip` provides an overload that accepts a `bool condition`. When `condition` is `false`, nothing is added to the specification state and negative values are not validated.

```csharp
using OpenSpecification;

public class OptionalOffsetCustomersSpec : Specification<Customer>
{
    public OptionalOffsetCustomersSpec(int? offset, int? limit)
    {
        Query.Where(c => c.IsActive)
             .OrderBy(c => c.Name)
             .ThenBy(c => c.Id)
             .Skip(offset ?? 0, offset is > 0)
             .Take(limit ?? 0, limit is > 0);
    }
}
```

## Projections and `GroupBy`

- **Post-projection slicing (`Select` / `SelectMany`)**: Calling `.Skip(...)` after `.Select(...)` or `.SelectMany(...)` sets `ResultSkip` and **always** runs after `Select`/`SelectMany`, `Distinct()`, and post-projection `OrderBy`/`ThenBy` — even when neither `Distinct()` nor post-projection `OrderBy` is set. For example, `SelectMany(c => c.Orders).Skip(5)` skips the first 5 flattened orders rather than 5 customers.

```csharp
using OpenSpecification;

public class FlattenedOrdersAfterOffsetSpec : Specification<Customer, Order>
{
    public FlattenedOrdersAfterOffsetSpec(int skip)
    {
        Query.Where(c => c.IsActive)
             .SelectMany(c => c.Orders)
             .OrderBy(o => o.PlacedAt)
             .ThenBy(o => o.Id)
             .Skip(skip);
    }
}
```

- **Pre-projection slicing**: Calling `Skip` *before* `.Select(...)` or `.SelectMany(...)` slices matching entities before projection. It cannot be combined with post-projection `Skip`/`Take`, `Distinct()`, post-projection `OrderBy`, or `GroupBy`.
- **Grouped projections**: For `GroupBy` specifications, call `.Skip(...)` on the grouped builder (`Query.GroupBy(...).Skip(...)`) or grouped result builder (`Query.GroupBy(...).Select(...).Skip(...)`) to slice groups after `Having`, `Select`, `Distinct()`, and post-select `OrderBy`. See [GroupBy](./groupby.md).

## Validation and Fail-Fast Rules

- **Negative values**: Passing a negative `skip` (when active / `condition` is `true`) throws `ArgumentOutOfRangeException` immediately across entity, projected, and grouped builders.
- **`Skip(0)` vs `Take(0)`**: `Skip(0)` is valid, omitted on `IQueryable` for cleaner SQL, and accepted by paged queries (`PagedListAsync`, `ToPagedListAsync`, `EvaluatePaged`) because no offset is applied. By contrast, `Take(0)` is valid and returns an empty result, so paged queries reject it with `ArgumentException` (and analyzer [OSPEC003](../usage/analyzers.md#ospec003) warns on unconditional calls).
- **Duplicate `Skip`**: Calling active `Skip` more than once on the same specification — including once before and once after `Select`/`SelectMany`, or once before and once after grouped `Select` — throws `DuplicateSkipException` (analyzer [OSPEC005](../usage/analyzers.md#ospec005)).
- **Stage conflicts**: Combining pre-projection entity `Skip` with post-projection `Take`, `Distinct()`, or post-projection `OrderBy`, or placing entity `Skip` (including `Skip(0)`) before `GroupBy`, throws `NotSupportedException` (analyzer [OSPEC002](../usage/analyzers.md#ospec002) warns for entity `Skip` before `GroupBy`).
- **Ordering chains**: On projected and grouped builders, calling `Skip` ends an `OrderBy`/`ThenBy` chain so `ThenBy` cannot follow `Skip`.
- **Count and existence**: `CountAsync` and `AnyAsync` ignore `Skip` (including post-projection `ResultSkip` and group-level `Skip`).

---

**See also:**
- [Take](./take.md)
- [OrderBy](./orderby.md)
- [Select](./select.md)
- [GroupBy](./groupby.md)
- [How to get a page of results](../usage/use-paged-results.md)
- [Build warnings (OSPEC analyzers)](../usage/analyzers.md)
