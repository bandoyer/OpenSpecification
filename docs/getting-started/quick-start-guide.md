---
layout: default
title: Quick Start Guide
parent: Getting Started
nav_order: 1
---

# OpenSpecification Quick Start Guide

1. Choose a package for `net10.0` or `net11.0`.

   - For EF Core 10 or 11, install [OpenSpecification.EntityFrameworkCore](https://www.nuget.org/packages/OpenSpecification.EntityFrameworkCore/). It brings in the matching version of [OpenSpecification](https://www.nuget.org/packages/OpenSpecification/).
   - For in-memory use, install [OpenSpecification](https://www.nuget.org/packages/OpenSpecification/) alone.

   If you reference both packages directly, upgrade them together to the same version.

   > **Entity Framework 6 and older target frameworks:** `OpenSpecification.EntityFramework6`, `netstandard2.0`, `net8.0`, and `net9.0` are frozen on the `10.x` line (`10.3.0`). EF6 consumers should stay on [OpenSpecification.EntityFramework6](https://www.nuget.org/packages/OpenSpecification.EntityFramework6/) `10.x`.
   
2. Create a specification by inheriting from `Specification<T>`.

   ```csharp
    public class CustomerByLastNameSpec : Specification<Customer>
    {
        public CustomerByLastNameSpec(string lastName)
        {
            Query.Where(c => c.LastName == lastName);
        }
    }
   ```
   
3. Apply a specification to a `DbSet` or `IQueryable` source.

   ```csharp
    var spec = new CustomerByLastNameSpec("Smith");
    var customers = await _dbContext.Customers
        .WithSpecification(spec)
        .ToListAsync();
   ```

4. Alternatively, apply the specification using repositories. Learn how to create and use repositories in the following sections [How to use Specifications with the Repository Pattern](../usage/use-specification-repository-pattern.md) and [How to use the Built In Abstract Repository](../usage/use-built-in-abstract-repository.md)

   ```csharp
    var spec = new CustomerByLastNameSpec("Smith");
    var customers = await _customerRepo.ListAsync(spec);
   ```
   