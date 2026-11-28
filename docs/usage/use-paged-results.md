---
layout: default
title: How to get a page of results
parent: Usage
nav_order: 7
---

# How to get a page of results

A web API that lists rows usually returns one page of them with the page's details: the total count, the number of pages, and whether a page comes before or after. Both providers' repository bases have `PagedListAsync`, and their `DbSet` extensions have `ToPagedListAsync`, which do this in one call. Each counts the rows that match the specification's criteria, then reads the page the filter asks for.

The paging types are in the `OpenSpecification.Paging` namespace, in the core package:

- `IPagingFilter` and `PagingFilter`: the page and page size the caller asks for, both optional.
- `PaginationSettings`: the page size to use when the filter gives none, and the largest page size allowed. `PaginationSettings.Default` is 10 and 100.
- `Pagination`: the page's details, `Page`, `PageSize`, `TotalItems`, `TotalPages`, `HasPrevious` and `HasNext`.
- `PagedResult<T>`: the page's `Items` and its `Pagination`.

They're in a namespace of their own so they don't clash with paging classes of your own named `Pagination` or `PaginationSettings`. A file that calls `PagedListAsync` and reads its result through `var` needs no using directive for them.

## Through a repository

Give the specification its criteria and an order. Paging without an `OrderBy` returns rows in whatever order the database picks, which can change from one page to the next. On EF6, a page past the first fails without an order, since EF6 refuses `Skip` on rows that aren't sorted.

```csharp
public class HeroesByNameSpec : Specification<Hero>
{
    public HeroesByNameSpec(string? superPower)
    {
        Query.Where(h => h.SuperPower == superPower, superPower is not null)
             .OrderBy(h => h.Name);
    }
}
```

Then call `PagedListAsync` with a filter.

```csharp
var page = await repository.PagedListAsync(new HeroesByNameSpec("flight"), new PagingFilter { Page = 2, PageSize = 20 });

// page.Items holds heroes 21 to 40.
// page.Pagination holds Page 2, PageSize 20, TotalItems, TotalPages, HasPrevious and HasNext.
```

`IReadRepositoryBase<T>` doesn't declare `PagedListAsync`, so a repository you inject through an interface of your own, as [How to use the Built In Abstract Repository](./use-built-in-abstract-repository.md) shows, doesn't get it from there. Declare it on your interface, and the provider's base class implements it:

```csharp
public interface IReadRepository<T> : IReadRepositoryBase<T> where T : class
{
    Task<PagedResult<T>> PagedListAsync(ISpecification<T> specification, IPagingFilter filter, CancellationToken cancellationToken = default);
}
```

To give a repository its own page sizes, override `PaginationSettings`:

```csharp
public class EfRepository<T>(AppDbContext dbContext) : RepositoryBase<T>(dbContext), IReadRepository<T> where T : class
{
    protected override PaginationSettings PaginationSettings { get; } = new(defaultPageSize: 25, pageSizeLimit: 200);
}
```

## Through a DbSet

`ToPagedListAsync` takes the same filter, and optionally the settings:

```csharp
var page = await dbContext.Heroes.ToPagedListAsync(new HeroesByNameSpec("flight"), filter);
var small = await dbContext.Heroes.ToPagedListAsync(new HeroesByNameSpec("flight"), filter, new PaginationSettings(5, 20));
```

## A filter from a web request

Implement `IPagingFilter` on the class or record your endpoint binds its query string to:

```csharp
public record HeroFilter(int? Page, int? PageSize, string? SuperPower) : IPagingFilter;

app.MapGet("/heroes", async ([AsParameters] HeroFilter filter, IReadRepository<Hero> repository) =>
    await repository.PagedListAsync(new HeroesByNameSpec(filter.SuperPower), filter));
```

System.Text.Json writes the result as `{"items":[...],"pagination":{"page":2,"pageSize":20,"totalItems":57,"totalPages":3,"hasPrevious":true,"hasNext":true}}`, and reads it back into a `PagedResult<T>`. The types carry no serializer attributes.

## Out-of-range filters

A page or page size out of range is clamped, not refused:

- A missing, zero or negative page is page 1, and a page past the last is the last page.
- A missing, zero or negative page size is the settings' default, and a page size past the limit is the limit.
- A query that matches nothing returns one empty page: page 1 of 1, with `TotalItems` 0.

`Pagination.Create(totalItems, filter, settings)` applies the same rules, for a query you count and page yourself.

## Projections, `Distinct`, and `GroupBy`

Both `PagedListAsync` and `ToPagedListAsync` have an overload for `ISpecification<T, TResult>`, which returns a `PagedResult<TResult>` whose `Pagination.TotalItems` matches the rows the pages hold:

- **Entity `Distinct()` (`ISpecification<T>`)**: counts and pages the deduplicated entities. Supported on both EF Core and EF6 (add `OrderBy` for EF6).
- **`Select`**: counts one result per matching entity. Supported on both EF Core and EF6.
- **`SelectMany`**: EF Core counts and pages the flattened results. EF6 throws `NotSupportedException` before any query, on every page, because EF6 requires `OrderBy` before `Skip` and a specification cannot order flattened rows.
- **`Distinct()` projections (`Select` or `SelectMany` with `Distinct()`)**: EF Core counts and pages the deduplicated projected values. EF6 throws `NotSupportedException` before any query, on every page, because EF6 cannot `Skip` distinct projected rows without ordering them.
- **`GroupBy()`**: counts the surviving groups (after `Where`, `Search`, and `Having`), or the distinct projected group results on EF Core when post-group `Distinct()` is enabled.
  - **EF Core**: supports paging ordered, unordered, and post-group `Distinct()` grouped specifications.
  - **EF6**: supports paging **ordered, non-`Distinct`** grouped specifications on page 1 and page 2+. Unordered grouped specifications (including `OrderBy(..., false)`) and grouped specifications with post-group `Distinct()` throw `NotSupportedException` before any query, on every page (including page 1), rather than serving page 1 and failing on page 2.

| Specification shape | `TotalItems` counts | EF Core | EF6 |
|---|---|---|---|
| Entity (`Where`/`Search`, optional `Distinct()`) | Matching (or distinct) entities | Supported | Supported (requires `OrderBy` past page 1) |
| `Select` | Matching entities | Supported | Supported |
| `SelectMany` | Flattened rows | Supported | `NotSupportedException` (fail fast) |
| `Select` / `SelectMany` + `Distinct()` | Distinct projected values | Supported* | `NotSupportedException` (fail fast) |
| Ordered `GroupBy()` | Surviving groups | Supported | Supported |
| Unordered `GroupBy()` | Surviving groups | Supported | `NotSupportedException` (fail fast) |
| `GroupBy()` + post-group `Distinct()` | Distinct projected group values | Supported* | `NotSupportedException` (fail fast) |

\* **EF Core 10.0.14 positional-record caveat**: EF Core 10.0.14 throws `InvalidOperationException` on `.Select(new PositionalRecord(...)).Distinct().CountAsync()` ([issue #94](https://github.com/bandoyer/OpenSpecification/issues/94)). When paging a `Distinct()` projection or post-group `Distinct()` specification on EF Core 10, project to scalars, anonymous types, or member-initialized records/DTOs (`new SummaryDto { ... }`) instead of positional records.

See [Distinct](../features/distinct.md) and [GroupBy](../features/groupby.md) for full details and provider caveats.

## What a paged query leaves out

- The count evaluates the criteria only, such as `Where`, `Search`, and entity-level `Distinct()`, as `CountAsync` does (and `GroupBy`/`Having`/projection `Distinct` where applicable on `ISpecification<T, TResult>`). The page query applies the rest of the specification too, such as `Include`, `OrderBy`, and `AsNoTracking`.
- `PostProcessingAction` is ignored, so the page agrees with the count. See [PostProcessingAction](../features/postprocessingaction.md).
- A specification with its own `Skip` (`> 0`) or `Take` (`>= 0`) — including group-level `Skip` or `Take` on a `GroupBy` specification — throws `ArgumentException`, since the filter sets the page.
- The count and the page are two queries. A row added or removed between them shows in the page but not in the count.
