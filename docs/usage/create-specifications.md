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
    .Select(x => new CustomerDto(x.Id, x.Name))
    .OrderBy(x => x.Name));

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

Both return ordinary `Specification<T>` and `Specification<T, TResult>` instances, so they work wherever a named specification does: `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, the `DbSet` extensions, `InMemoryRepository<T>`, and `Evaluate` / `EvaluatePaged`. The lambda runs once, before `For` returns, and anything it throws, such as `DuplicateSkipException` for a second `Skip`, reaches the caller.

Prefer a named class for a query that several places share, that takes parameters worth naming, or that its own tests cover: its name says what it selects, and it can override `Evaluator` or `Validator`.

From here, additional operators can be used to further refine the Specification. These operators follow LINQ syntax and are described in more detail in the [Features](../features/index.md) section.
