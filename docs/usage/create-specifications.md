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

From here, additional operators can be used to further refine the Specification. These operators follow LINQ syntax and are described in more detail in the [Features](../features/index.md) section.
