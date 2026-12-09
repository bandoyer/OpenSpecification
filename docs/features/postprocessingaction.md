---
layout: default
title: PostProcessingAction
nav_order: 8
has_children: false
parent: Base Features
grand_parent: Features
---

# PostProcessingAction

The `PostProcessingAction` allows you to define a delegate of type `Func<IEnumerable<T>, IEnumerable<T>>` that is applied after data is retrieved from an external source (e.g., a database). This enables in-memory transformations or filtering that cannot be handled by the underlying query provider.

The delegate itself is stored as part of the specification state, but it is executed within the repository or data access layer after the initial query completes.

```csharp
public class CompanySpec : Specification<Company>
{
    public CompanySpec(int countryId)
    {
        Query.Where(x => x.CountryId == countryId)
             .Include(x => x.Stores);

        Query.PostProcessingAction(companies =>
        {
            // Your custom in-memory operation on the result set.
            return companies;
        });
    }
}
```

Repository usage.

```csharp
public virtual async Task<List<T>> ListAsync(
    ISpecification<T> spec, 
    CancellationToken cancellationToken = default)
{
    var result = await SpecificationEvaluator.Default
        .GetQuery(_dbContext.Set<T>(), spec)
        .ToListAsync(cancellationToken);

    return spec.PostProcessingAction is null 
        ? result 
        : spec.PostProcessingAction(result).ToList();
}
```

## Methods that apply it

Only the methods that materialize a list or sequence apply `PostProcessingAction`. Each one passes the rows the query returns to the delegate:

- `ListAsync` on `RepositoryBase<T>`, `ContextFactoryRepositoryBase<TEntity, TContext>`, and `InMemoryRepository<T>` (entity-level `PostProcessingAction` for `ISpecification<T>`, projection-level `PostProcessingAction` for `ISpecification<T, TResult>`).
- `ToListAsync` and `ToEnumerableAsync` on a `DbSet<T>`, from `DbSetExtensions`.
- `InMemorySpecificationEvaluator.Evaluate`, which `Specification<T>.Evaluate` and `Specification<T, TResult>.Evaluate` call.

## Unsupported paths fail fast with `NotSupportedException`

Starting in v11, passing a specification that defines an entity-level or projection-level `PostProcessingAction` to an execution path that cannot honor it throws `NotSupportedException` up front (0 SQL executed, 0 factory `DbContext` instances created, 0 in-memory source enumerations), naming the offending specification type and advising callers to remove `PostProcessingAction` or switch to `ListAsync`, `ToListAsync`, `ToEnumerableAsync`, or `Evaluate`:

- `FirstOrDefaultAsync` (entity and projection)
- `SingleOrDefaultAsync` (entity and projection)
- `CountAsync` and `AnyAsync` (entity and projection, including projection specifications upcast to `ISpecification<T>`)
- `AsAsyncEnumerable` (entity and projection, checked eagerly when called before enumeration begins)
- `PagedListAsync` on the repositories, `ToPagedListAsync` on a `DbSet<T>`, and `EvaluatePaged` on `Specification<T>`, `Specification<T, TResult>`, and `InMemorySpecificationEvaluator` (see [How to get a page of results](../usage/use-paged-results.md))
- `DeleteRangeAsync(ISpecification<T>)` and `ExecuteDeleteAsync(ISpecification<T>)` on `RepositoryBase<T>`, `ContextFactoryRepositoryBase<TEntity, TContext>`, and `InMemoryRepository<T>`, plus EF Core's `ExecuteDeleteAsync` and `ExecuteUpdateAsync` on `DbSetExtensions` and `ExecuteUpdateAsync` on `RepositoryBase<T>` and `ContextFactoryRepositoryBase<TEntity, TContext>`
- Entity-level `((ISpecification<T>)spec).PostProcessingAction` on a projection specification (`ISpecification<T, TResult>`, for example copied via `WithProjectionOf`) passed to `ListAsync<TResult>` (on `RepositoryBase<T>`, `ContextFactoryRepositoryBase<TEntity, TContext>`, and `InMemoryRepository<T>`), `ToListAsync<TSource, TResult>`, `ToEnumerableAsync<TSource, TResult>`, or in-memory `GroupBy` `Evaluate<T, TResult>` — because entities are not materialized before SQL projection or grouping. Move the transform to a projection-level `PostProcessingAction` or express the filter in `Where`.

`SpecificationEvaluator.GetQuery`, `DbSetExtensions.WithSpecification`, and `Specification<T>.IsSatisfiedBy` do not throw when `PostProcessingAction` is set.

A filter that must affect counts, existence checks, paging totals, or bulk writes belongs in `Where` so the database applies it.
