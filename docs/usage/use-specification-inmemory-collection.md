---
layout: default
title: How to use Specifications with In Memory Collections
parent: Usage
nav_order: 5
---

# How to use Specifications with In Memory Collections

You can use specifications on collections of objects in memory. This approach can be convenient when retrieving data doesn't require querying a remote or out of process data store like a database. If the process does require querying external persistence, refer to the practices for using a specification with a [Repository Pattern](./use-specification-repository-pattern.md) or [DbContext](./use-specification-dbcontext.md).

A specification can be applied to an in memory collection using the `Evaluate` method. This method takes a single parameter of type `IEnumerable<T>` representing the collection on which the specification will be applied to.

```csharp
public class CustomerByAgeSpec : Specification<Customer>
{
    public CustomerByAgeSpec(int age)
    {
        Query.Where(x => x.Age > age);
    }
}
```

```csharp
IEnumerable<Customer> customers = [];

var spec = new CustomerByAgeSpec(18);
IEnumerable<Customer> filteredCustomers = spec.Evaluate(customers);
```

## Paged evaluation

To return a single page with `Pagination` details in memory, call `EvaluatePaged` on the specification or on `InMemorySpecificationEvaluator.Default` (each with an optional `PaginationSettings` parameter):

```csharp
var filter = new PagingFilter { Page = 2, PageSize = 20 };
var page = spec.EvaluatePaged(customers, filter);
var custom = spec.EvaluatePaged(customers, filter, new PaginationSettings(5, 25));

// Or via the evaluator when holding an ISpecification<T> / ISpecification<T, TResult>:
var fromEvaluator = InMemorySpecificationEvaluator.Default.EvaluatePaged(customers, spec, filter);
```

`EvaluatePaged` follows the same rules as `PagedListAsync` and `ToPagedListAsync`: it rejects specifications with `Skip > 0` or `Take >= 0` (including post-projection `ResultSkip`/`ResultTake` and group-level `Skip`/`Take` on projection overloads) with `ArgumentException`, rejects specifications with `PostProcessingAction` with `NotSupportedException` before enumerating the source, and clamps out-of-range page and page size values so counts and pages match EF Core. See [How to get a page of results](./use-paged-results.md) for all supported shapes.

<strong>Note</strong>

The in-memory evaluation will ignore the ORM specific features in the specification. Please refer to the [Features](../features/index.md) section for the list of base and ORM specific functions.