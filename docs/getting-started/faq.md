---
layout: default
title: Frequently Asked Questions (FAQ)
parent: Getting Started
nav_order: 2
---

## The new version of .NET is out. Please support the new Target Framework.

The library sets only the minimum required TFM (Target Framework). If you're on a newer .NET version you still can consume the library with no issues. We do release new versions regularly, but not necessarily will follow the same cadence as .NET releases.

## Which versions of EF Core can I use?

The `OpenSpecification.EntityFrameworkCore` package depends on `Microsoft.EntityFrameworkCore` and `Microsoft.EntityFrameworkCore.Relational` and sets the minimum required version for each target framework (`>= 10.0.1` on `net10.0` for EF Core 10 and `>= 11.0.0` on `net11.0` for EF Core 11). You can freely install a newer EF Core package explicitly. We do monitor the EF changes closely and will update our minimum required version as necessary.

As a consumer, you will always install a EF provider package (e.g. `Microsoft.EntityFrameworkCore.SqlServer`). By doing so, the dependency graph is updated automatically and you'll be consuming the specified newer version, regardless of our defined minimum version. 

![Image](https://github.com/user-attachments/assets/9e84cf9f-f99f-458b-a1ca-c856b4d0d8f2)

## How can I use the `Select` operator in Specification? The `Query` does not contain a `Select` method.

To use projections you must inherit from `Specification<T, TResult>` where `TResult` is the type you want to project into. This offers strongly typed experience in the builder and during the evaluation. Please refer to [the projection specification guidance](../usage/create-specifications.md#projection-specification) for more details.

## What happened to `SingleResultSpecification<T>` and `EnableCache`?

Both were removed in v11.0. `SingleOrDefaultAsync` now accepts any `ISpecification<T>` or `ISpecification<T, TResult>` directly, so derive from `Specification<T>` or `Specification<T, TResult>` instead of `SingleResultSpecification<T>`. `EnableCache`/`WithCacheKey` only formatted a key string without performing any caching; manage cache keys and storage explicitly in your repository or application layer (for example with `HybridCache` or `IMemoryCache`), or store custom metadata in `Specification<T>.Items`.

## How do I use composite specifications?

**Composite specifications** (combining multiple specifications using logical operators like AND, OR, NOT, etc.) are not supported by design in this library. This may be revisited in the future, but for now, it's an intentional limitation.

### Why are composite specifications not supported?

- **Complexity and Ambiguity:** Specifications often include more than just filtering (Where). They may also contain includes, ordering, paging, projections, post-processing and other features. Merging multiple specifications can easily lead to ambiguous or conflicting behavior.
- **Not Just Where Clauses:** While most composite use cases aim to combine Where clauses, specifications typically encapsulate much more. Combining two specifications with different includes, ordering, projections, or pagination settings can result in unexpected or invalid behavior.
- **Readability and Maintainability:** Keeping each specification explicit and self-contained improves clarity. It's easier to understand and maintain a single, focused specification than to decipher logic composed from multiple sources.
- **Compatibility:** Some specifications may not be compatible for combination, especially if they use different ordering, paging, projections or post-processing logic.
- **See discussions:** For deeper insights and ongoing discussion, refer to these issues: [#52](https://github.com/ardalis/Specification/issues/52), [#122](https://github.com/ardalis/Specification/issues/122), [#139](https://github.com/ardalis/Specification/issues/139), [#169](https://github.com/ardalis/Specification/issues/169), [#254](https://github.com/ardalis/Specification/issues/254), [#274](https://github.com/ardalis/Specification/issues/274), [#335](https://github.com/ardalis/Specification/issues/335), [#379](https://github.com/ardalis/Specification/issues/379).

### What should I do instead?

- **Use `Query.ApplyCriteria(otherSpec)` for filter reuse:** When you already have a specification whose `Where` and `Search` clauses you want to reuse without inheriting its ordering, paging, includes, flags, or projection, call `Query.ApplyCriteria(otherSpec)` inside another specification's constructor or `Specification.For` lambda. See [Reusing Another Specification's Criteria](../usage/create-specifications.md#reusing-another-specifications-criteria).
- **Use Extension Methods:** For broader reusable query logic (combining filters, includes, ordering, or custom state), define extension methods on `ISpecificationBuilder<T>` and call them in your specifications. See the [Extensions documentation](../extensions/extensions-for-specifications.md).

**Summary:**
For filter reuse, use `Query.ApplyCriteria(otherSpec)`. For broader reusable query logic, prefer extension methods over arbitrary boolean composition. This keeps your specifications simple, explicit, and maintainable.

### Can I implement the composition by myself?

Yes. The internal infrastructure is designed to be extensible. You are free to implement your own specification composition logic via custom extensions. Examples are available in the linked GitHub issues above. However, keep in mind:
- These implementations are often opinionated and specific to your project’s needs.
- That’s why general boolean composition is not included as a built-in feature—it’s too context-dependent.

### Built-in composition: `ApplyCriteria` and `WithProjectionOf`

While general boolean composition isn't supported, OpenSpecification provides two focused, built-in composition features:

- **`Query.ApplyCriteria(otherSpec)`** copies another specification's `Where` and `Search` criteria into the specification you are building, leaving behind its ordering, paging, includes, flags, projection, `PostProcessingAction`, and `Items`. See [Reusing Another Specification's Criteria](../usage/create-specifications.md#reusing-another-specifications-criteria).
- **`source.WithProjectionOf(projectionSpec)`** reuses filtering, ordering, includes, and query flags from `source` while taking the projection (`Select`, `SelectMany`, or `GroupBy`), `IsDistinct` (replacing `source`'s `Distinct()`, even when `false`), post-projection ordering/paging, and projection-level `PostProcessingAction` from `projectionSpec`, returning a new combined specification while leaving both inputs unchanged. See the [WithProjectionOf feature](../features/withprojectionof.md) documentation.

## How to use OrderBy with string column name?

We have provided example implementations in the following [thread](https://github.com/ardalis/Specification/issues/53#issuecomment-776700662).

However, we strongly discourage these generic solutions. At first glance, it seems very appealing, but in practice, it's not. Let us list a few possible drawbacks:

- The property names in your API models and entities may not match. These models may evolve independently and in case of name mismatches you may end up with runtime exceptions.
- Ordering is an expensive operation (especially multi-level ordering), and you should have indexes for those columns in the database.
- The possibility for server-side ordering by all columns is not a feasible feature in practice. You'll have to define indexes for all columns. That's not a great DB design.
- Trying to implement this generically will involve a lot of reflection, which will additionally slow the execution.

A much more practical solution would be:
- Define the columns that support ordering, a few of them. This can be implemented as a dropdown in UI perhaps?
- The grid may additionally support ordering for all columns, but only client-side (the data that is already fetched).
- Create the mapping manually for the defined columns.

Here is a sample solution. Create an extension to the builder, so you can reuse the same logic in all your customer specifications.

```csharp
public static class CustomerSpecificationExtensions
{
  public static IOrderedSpecificationBuilder<Customer> ApplyOrdering(
    this ISpecificationBuilder<Customer> builder, 
    string sortBy, 
    string orderBy)
  {
    var isAscending = !orderBy?.Equals("desc", StringComparison.OrdinalIgnoreCase) ?? false;

    return sortBy switch
    {
      "FirstName" => isAscending ? builder.OrderBy(x => x.FirstName) : builder.OrderByDescending(x => x.FirstName),
      "LastName" => isAscending ? builder.OrderBy(x => x.Surname) : builder.OrderByDescending(x => x.Surname),
      _ => builder.OrderBy(x => x.Id)
    };
  }
}

public class CustomerSpec : Specification<Customer>
{
  public CustomerSpec(string sortBy, string orderBy)
  {
    Query.ApplyOrdering(sortBy, orderBy);
  }
}
```
