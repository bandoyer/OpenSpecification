---
layout: default
title: How to get a page of results
parent: Usage
nav_order: 7
---

# How to get a page of results

A web API that lists rows usually returns one page of them with the page's details: the total count, the number of pages, and whether a page comes before or after. `OpenSpecification.EntityFrameworkCore`'s repository bases have `PagedListAsync`, its `DbSet` extensions have `ToPagedListAsync`, and in-memory evaluation has `EvaluatePaged` on `Specification<T>`, `Specification<T, TResult>`, and `InMemorySpecificationEvaluator`. Each counts the rows that match the specification's criteria, then returns the page the filter asks for.

The paging types are in the `OpenSpecification.Paging` namespace, in the core package:

- `IPagingFilter` and `PagingFilter`: the page and page size the caller asks for, both optional.
- `PaginationSettings`: the page size to use when the filter gives none, and the largest page size allowed. `PaginationSettings.Default` is 10 and 100.
- `Pagination`: the page's details, `Page`, `PageSize`, `TotalItems`, `TotalPages`, `HasPrevious` and `HasNext`.
- `PagedResult<T>`: the page's `Items` and its `Pagination`.

They're in a namespace of their own so they don't clash with paging classes of your own named `Pagination` or `PaginationSettings`. A file that calls `PagedListAsync` and reads its result through `var` needs no using directive for them.

## Through a repository

Give the specification its criteria and an order. Paging without an `OrderBy` returns rows in whatever order the database picks, which can change from one page to the next.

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

`IReadRepositoryBase<T>` declares both `PagedListAsync` overloads, so a repository you inject through it, or through an interface of your own that extends it as [How to use the Built In Abstract Repository](./use-built-in-abstract-repository.md) shows, has them:

```csharp
public interface IReadRepository<T> : IReadRepositoryBase<T> where T : class;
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

## In memory

For an `IEnumerable<T>` collection, call `EvaluatePaged` on a `Specification<T>` / `Specification<T, TResult>` or on `InMemorySpecificationEvaluator.Default` (with an optional `PaginationSettings` overload):

```csharp
var spec = new HeroesByNameSpec("flight");
var page = spec.EvaluatePaged(heroes, filter);
var small = spec.EvaluatePaged(heroes, filter, new PaginationSettings(5, 20));

// Through the interfaces, which declare EvaluatePaged too:
ISpecification<Hero> asInterface = spec;
var fromInterface = asInterface.EvaluatePaged(heroes, filter);
IInMemorySpecificationEvaluator evaluator = InMemorySpecificationEvaluator.Default;
var fromEvaluator = evaluator.EvaluatePaged(heroes, spec, filter);
```

`EvaluatePaged` follows the same paging rules as EF Core: it refuses specifications with `Skip > 0` or `Take >= 0` (including post-projection `ResultSkip`/`ResultTake` and group-level `Skip`/`Take` on projection overloads) with `ArgumentException`, rejects specifications with entity-level or projection-level `PostProcessingAction` with `NotSupportedException` before enumerating the source, clamps out-of-range pages and sizes via `Pagination.Create`, and supports `Where`, `Search`, entity and post-projection `OrderBy`, `Distinct()`, `Select`, `SelectMany`, and `GroupBy`. It enumerates the input sequence once per call (and projects only the returned page's items for plain `Select`). A `Specification<T>` subclass whose overridden `Evaluator` is your own `IInMemorySpecificationEvaluator` pages through that evaluator's `EvaluatePaged`.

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

`PagedListAsync`, `ToPagedListAsync`, and `EvaluatePaged` have an overload for `ISpecification<T, TResult>`, which returns a `PagedResult<TResult>` whose `Pagination.TotalItems` matches the rows the pages hold:

- **Entity `Distinct()` (`ISpecification<T>`)**: counts and pages the deduplicated entities. Supported in memory and on EF Core.
- **`Select`**: counts one result per matching entity. Supported in memory and on EF Core (supports either entity `OrderBy` or post-projection `.Select(...).OrderBy(...)`).
- **`SelectMany`**: counts and pages flattened results (chain `.OrderBy(...)` after `SelectMany` for deterministic order).
- **`Distinct()` projections (`Select` or `SelectMany` with `Distinct()`)**: counts and pages the deduplicated projected values. Supported in memory and on EF Core (chain `.OrderBy(...)` after `.Distinct()` for deterministic order).
- **`GroupBy()`**: counts the surviving groups (after `Where`, `Search`, and `Having`), or the distinct projected group results when post-group `Distinct()` is enabled. Supported in memory and on EF Core for ordered, unordered, and post-group `Distinct()` grouped specifications (add group `OrderBy` or post-select `OrderBy` for deterministic order).

| Specification shape | `TotalItems` counts | In-Memory | EF Core |
|---|---|---|---|
| Entity (`Where`/`Search`, optional `Distinct()`) | Matching (or distinct) entities | Supported | Supported |
| `Select` | Matching entities | Supported | Supported |
| `SelectMany` | Flattened rows | Supported | Supported |
| `Select` / `SelectMany` + `Distinct()` | Distinct projected values | Supported | Supported* |
| `GroupBy()` | Surviving groups | Supported | Supported |
| `GroupBy()` + post-group `Distinct()` | Distinct projected group values | Supported | Supported* |

\* **EF Core positional-record notes**: EF Core 10 throws `InvalidOperationException` on `.Distinct().CountAsync()` for parameterized-constructor projections such as positional records. On `net10.0` (EF Core 10), `CountAsync<TResult>`, `PagedListAsync`, and `ToPagedListAsync` automatically work around this via a targeted `GroupBy(x => x).CountAsync()` fallback for `Select`, `SelectMany`, and `GroupBy` + `Distinct()` ([issue #94](https://github.com/bandoyer/OpenSpecification/issues/94)); on `net11.0`, EF Core 11 handles `.Distinct().CountAsync()` natively without the fallback. When using post-projection `OrderBy`, calling `WithSpecification(spec).CountAsync()` directly on EF Core 10, or projecting positional records that embed a navigation entity or live inside a conditional expression on EF Core 10, use scalars, anonymous types, or member-initialized records/DTOs (`new SummaryDto { ... }`) instead.

See [Distinct](../features/distinct.md) and [GroupBy](../features/groupby.md) for full details and provider caveats.

## What a paged query leaves out

- The count evaluates the criteria only, such as `Where`, `Search`, and entity-level `Distinct()`, as `CountAsync` does (and `GroupBy`/`Having`/projection `Distinct` where applicable on `ISpecification<T, TResult>`). The page query applies the rest of the specification too, such as `Include`, `OrderBy`, and `AsNoTracking`.
- Specifications with an entity-level or projection-level `PostProcessingAction` throw `NotSupportedException` up front (0 SQL / 0 enumeration), since post-processing cannot be applied consistently across count and page queries. See [PostProcessingAction](../features/postprocessingaction.md).
- A specification with its own `Skip` (`> 0`) or `Take` (`>= 0`) — including post-projection `ResultSkip`/`ResultTake` or group-level `Skip`/`Take` on projection overloads — throws `ArgumentException`, since the filter sets the page (entity overloads check entity `Skip`/`Take` only; `Skip(0)` is accepted).
- The count and the page are two queries. A row added or removed between them shows in the page but not in the count.
