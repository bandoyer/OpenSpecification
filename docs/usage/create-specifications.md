---
layout: default
title: How to Create Specifications
parent: Usage
nav_order: 1
---

# How to Create Specifications

Create your specification by inheriting from `Specification<T>`, and use the `Query` builder in the constructor to define your conditions.

```csharp
public class CustomerSpec : Specification<Customer>
{
    public CustomerSpec(int age)
    {
        Query.Where(x => x.Age > age)
             .Include(x => x.Addresses)
             .OrderBy(x => x.FirstName);
    }
}
```

## Projection Specification

The specification can be used to project the result into a different type. Inherit from `Specification<T, TResult>` base class, where `TResult` is the type you want to project into. This offers strongly typed experience in the builder and during the evaluation.

```csharp
public class CustomerSpec : Specification<Customer, CustomerDto>
{
    public CustomerSpec(int age)
    {
        Query.Where(x => x.Age > age)
             .OrderBy(x => x.FirstName)
             .Select(x => new CustomerDto(x.Id, x.Name));
    }
}
```

## Inline Specifications

A query used in one place, such as a single handler's, doesn't need its own class. `Specification.For<T>` creates a `Specification<T>` and passes its `Query` builder to the lambda you give it; `Specification.For<T, TResult>` does the same for a projection.

```csharp
var adults = Specification.For<Customer>(q => q
    .Where(x => x.Age >= 18)
    .OrderBy(x => x.Name));

var adultNames = Specification.For<Customer, CustomerDto>(q => q
    .Where(x => x.Age >= 18)
    .OrderBy(x => x.Name)
    .Select(x => new CustomerDto(x.Id, x.Name)));

var customers = await repository.ListAsync(adults, cancellationToken);
var names = await repository.ListAsync(adultNames, cancellationToken);
```

An inline specification evaluates in memory as a named one does. With `public record Customer(int Id, string Name, int Age);`:

```csharp
Customer[] people = [new(1, "Cid", 45), new(2, "Bob", 17), new(3, "Ann", 30)];

var namesOfAdults = Specification.For<Customer, string>(q => q
    .Where(x => x.Age >= 18)
    .Select(x => x.Name)
    .OrderBy(x => x));

Console.WriteLine(string.Join(", ", namesOfAdults.Evaluate(people)));
// Ann, Cid
```

Both return ordinary `Specification<T>` and `Specification<T, TResult>` instances, so they work wherever a named specification does: `RepositoryBase<T>`, `ContextFactoryRepositoryBase<TEntity, TContext>`, the `DbSet` extensions, `InMemoryRepository<T>`, and `Evaluate` / `EvaluatePaged`. The lambda runs once, before `For` returns, and anything it throws, such as `DuplicateSkipException` for a second `Skip`, reaches the caller.

Prefer a named class for a query that several places share, that takes parameters worth naming, or that its own tests cover: its name says what it selects, and it can override `Evaluator` or `Validator`.

## Reusing Another Specification's Criteria

`Query.ApplyCriteria(otherSpec)` adds another specification's criteria, its `Where` and `Search` clauses, to the one you're building, so a filter written once can be reused without inheritance or copied `Where` calls. It works on entity and projection builders, and inside `Specification.For`.

```csharp
public class ActiveCustomersSpec : Specification<Customer>
{
    public ActiveCustomersSpec()
    {
        Query.Where(x => x.IsActive)
             .Where(x => x.Age >= 18);
    }
}

public class ActiveCustomersInCitySpec : Specification<Customer, CustomerDto>
{
    public ActiveCustomersInCitySpec(string city)
    {
        Query.ApplyCriteria(new ActiveCustomersSpec())
             .Where(x => x.City == city)
             .Select(x => new CustomerDto(x.Id, x.Name));
    }
}

var active = Specification.For<Customer>(q => q.ApplyCriteria(new ActiveCustomersSpec(), condition: onlyActive));
```

- Only criteria are added. The other specification's ordering, paging, includes, tracking and query-filter flags, tags, `Distinct`, selector, `PostProcessingAction` and `Items` stay behind, so you can reuse the filter of a specification that also sorts or pages.
- The added `Search` clauses keep their own OR-groups, but those groups get new numbers above `1` and above every group the specification has so far. They are ANDed with the specification's own `Search` clauses, including later ones in the default group. A later `Search` with an explicit group number can still join an added group.
- The other specification isn't changed, and passing `null` throws `ArgumentNullException`. If the specification already uses search group `int.MaxValue`, no number is left above it, so applying another specification's `Search` clauses throws `InvalidOperationException` and adds nothing.

## Describing a Specification

`Describe()` (available on `Specification<T>` and on any `ISpecification<T>` via the `ISpecification<T>.Describe()` extension) returns a one-line summary of the clauses a specification defines, for a log line, a test failure message, or the debugger, which shows it in place of the type name:

```csharp
new OrdersByCustomerSpec().Describe();
// OrdersByCustomerSpec: Where(2), Search(1), Include(1), ThenInclude(1), OrderBy(2), Skip(10), Take(20), AsNoTracking, TagWith(1)

Specification.For<Customer, string>(q => q.GroupBy(c => c.City).Having(g => g.Count() > 1).Select(g => g.Key)).Describe();
// Specification<Customer, String>: GroupBy(Having(1), Select)
```

Clauses appear in a fixed pipeline order, each only when set, with counts rather than expression text: `Where`, `Search`, `Include`, `ThenInclude`, `IncludeString`, `OrderBy`, then for entity specifications `Distinct`, `Skip`, `Take`, and for projection specifications entity `Skip`, `Take`, then `Select`, `SelectMany` or `GroupBy(Having, OrderBy, Select, Skip, Take)`, then `Distinct`, `ResultOrderBy` (ordering after `Select`), `ResultSkip`, `ResultTake` (paging after `Select`/`SelectMany`), then `PostProcessingAction(entity)`, `PostProcessingAction(result)`, the tracking and query-filter flags, `TagWith` and `Items`. A specification with no clauses reads `<TypeName>: (empty)`. `Describe()` never evaluates an expression, never allocates `Items` on `Specification<T>`, and never touches a database; `ToString()` still returns the type name.

When a specification is built wrongly, such as calling `Skip` twice or projecting without a `Select`, the exception names the specification type and says how to fix it.

## Custom specifications

If you implement `ISpecification<T>` or `ISpecification<T, TResult>` directly, every clause collection must be repeatable. For example, `Describe()` can read `ResultOrderExpressions` before a repository reads it again to order the results. An iterator that dequeues each clause would silently lose the ordering. Return an array, a list or a lazy iterator that yields equivalent clauses on every read.

You can change the specification between operations. Keep it stable during each operation. The source rows passed to in-memory evaluation can still come from a single-pass sequence.

From here, additional operators can be used to further refine the Specification. These operators follow LINQ syntax and are described in more detail in the [Features](../features/index.md) section.
