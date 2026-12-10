---
layout: default
title: Include
nav_order: 1
has_children: false
parent: ORM-Specific Features
grand_parent: Features
---

# Include

The `Include` feature is used to indicate to the ORM that a related navigation property should be returned along with the base record being queried. It is used to expand the amount of related data being returned with an entity, providing [eager loading of related data](https://learn.microsoft.com/en-us/ef/core/querying/related-data/eager).

Compatible with the following providers:
- [EF Core](https://learn.microsoft.com/en-us/ef/core/querying/related-data/eager)

**Note**: *Lazy-loading* is not recommended in web-based .NET applications.

Below is a specification that loads a Company entity along with its collection of Stores.

```csharp
public class CompanySpec : Specification<Company>
{
    public CompanySpec(int id)
    {
        Query.Where(company => company.Id == id)
             .Include(x => x.Stores);
    }
}
```

# ThenInclude

The `ThenInclude` feature is used to indicate to the ORM that a related property of a previously `Include`d property should be returned with a query result.

Compatible with the following providers:
- [EF Core](https://learn.microsoft.com/en-us/ef/core/querying/related-data/eager)

Below is a specification that loads a Company entity along with its collection of Stores, *then* each Store's collection of Products.

```csharp
public class CompanySpec : Specification<Company>
{
    public CompanySpec(int id)
    {
        Query.Where(company => company.Id == id)
             .Include(x => x.Stores)
             .ThenInclude(x => x.Products);
    }
}
```

String-based navigation paths (`Query.Include("Stores.Products")`) are also supported alongside typed `Include`/`ThenInclude` chains.

Typed `Include` and `ThenInclude` clauses are stored as strongly typed `IncludeExpressionInfo<T>` steps so `OpenSpecification.EntityFrameworkCore`'s `IncludeEvaluator` invokes EF Core's `Include` and `ThenInclude` directly without `MakeGenericMethod` reflection or runtime `Expression.Compile()`. Custom `ISpecification<T>` implementations can construct steps via `IncludeExpressionInfo<T>.Include(...)`, `IncludeExpressionInfo<T>.ThenInclude(...)`, and `IncludeExpressionInfo<T>.ThenIncludeAfterEnumerable(...)`.
