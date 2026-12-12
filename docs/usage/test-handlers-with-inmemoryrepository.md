---
layout: default
title: How to test handlers without mocking the repository
parent: Usage
nav_order: 8
---

# How to test handlers without mocking the repository

A handler that takes `IReadRepositoryBase<T>` or `IRepositoryBase<T>` is often tested with a Moq or NSubstitute mock of the repository. A mock never runs the specification the handler passes it, so a wrong `Where`, `OrderBy`, `Distinct`, `GroupBy` or `Select` still passes the test.

`InMemoryRepository<T>`, in the core `OpenSpecification` package's `OpenSpecification.Testing` namespace, is an `IRepositoryBase<T>` and an `IUnitOfWork` that holds its entities in a list and runs the real specifications against them with `InMemorySpecificationEvaluator`. Hand it to the handler in place of the mock:

```csharp
using OpenSpecification.Testing;

var orders = new InMemoryRepository<Order>(seed);
var handler = new MarkCustomerPaidHandler(orders, orders);
```

## An example

The handler marks a customer's unpaid orders as paid, and commits through `IUnitOfWork`:

```csharp
using OpenSpecification;

public class Order
{
    public int Id { get; set; }
    public required string Customer { get; set; }
    public decimal Total { get; set; }
    public bool IsPaid { get; set; }
}

public class UnpaidOrdersSpec : Specification<Order>
{
    public UnpaidOrdersSpec(string? customer = null)
    {
        Query.Where(order => !order.IsPaid);
        if (customer is not null) Query.Where(order => order.Customer == customer);
    }
}

public class MarkCustomerPaidHandler(IRepositoryBase<Order> orders, IUnitOfWork unitOfWork)
{
    public async Task<int> HandleAsync(string customer, CancellationToken cancellationToken = default)
    {
        var unpaid = await orders.ListAsync(new UnpaidOrdersSpec(customer), cancellationToken);
        foreach (var order in unpaid) order.IsPaid = true;

        await orders.UpdateRangeAsync(unpaid, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return unpaid.Count;
    }
}
```

The test seeds the repository, runs the handler, and reads the result back through a specification. With `AutoSaveChanges = false`, writes wait for `SaveChangesAsync` as they do on an EF Core repository over a shared `DbContext`. This handler changes orders the repository already holds, though, and the repository stores those instances, so its changes show even without a save (see [How it differs from a database](#how-it-differs-from-a-database)). A test catches a missing save when the handler adds, deletes, or updates with a new instance:

```csharp
using OpenSpecification.Testing;
using Xunit;

public class MarkCustomerPaidHandlerTests
{
    [Fact]
    public async Task MarksOnlyThatCustomersUnpaidOrders()
    {
        var orders = new InMemoryRepository<Order>(
        [
            new Order { Id = 1, Customer = "ada", Total = 120m },
            new Order { Id = 2, Customer = "ada", Total = 80m, IsPaid = true },
            new Order { Id = 3, Customer = "bob", Total = 45m },
        ]) { AutoSaveChanges = false };

        var marked = await new MarkCustomerPaidHandler(orders, orders).HandleAsync("ada");

        Assert.Equal(1, marked);
        Assert.Equal(1, await orders.CountAsync(new UnpaidOrdersSpec()));
        Assert.True((await orders.GetByIdAsync(1))!.IsPaid);
    }
}
```

The same lines run without a test framework, in a console app's `Program.cs`:

```csharp
using OpenSpecification.Testing;

var orders = new InMemoryRepository<Order>(
[
    new Order { Id = 1, Customer = "ada", Total = 120m },
    new Order { Id = 2, Customer = "ada", Total = 80m, IsPaid = true },
    new Order { Id = 3, Customer = "bob", Total = 45m },
]) { AutoSaveChanges = false };

var marked = await new MarkCustomerPaidHandler(orders, orders).HandleAsync("ada");

Console.WriteLine($"marked {marked}");
Console.WriteLine($"unpaid {await orders.CountAsync(new UnpaidOrdersSpec())}");
Console.WriteLine($"order 1 paid {(await orders.GetByIdAsync(1))!.IsPaid}");
```

It prints:

```text
marked 1
unpaid 1
order 1 paid True
```

## What it does

- **Queries** run through `InMemorySpecificationEvaluator`: `Where`, `Search`, `OrderBy`, `Skip`, `Take`, `Distinct`, `Select`, `SelectMany`, `GroupBy` with `Having`, and ordering after `Select`. `CountAsync`, `AnyAsync` and `PagedListAsync`'s total read the criteria only, as EF Core's repository does, so they ignore `Skip`, `Take` and ordering. `SingleOrDefaultAsync` throws `InvalidOperationException` when more than one entity matches.
- **`PostProcessingAction`** runs only in `ListAsync`. Every other query, `DeleteRangeAsync(specification)` and `ExecuteDeleteAsync` throw `NotSupportedException` for a specification that has one, as EF Core's repository does.
- **Paging.** `PagedListAsync` refuses a specification with `Skip` or `Take`, and uses the `PaginationSettings` property for its default page size and limit: `new InMemoryRepository<Order>(seed) { PaginationSettings = new PaginationSettings(10, 50) }`.
- **Writes** save at once. `AddAsync` and `AddRangeAsync` return what they added; `UpdateAsync`, `UpdateRangeAsync`, `DeleteAsync` and `DeleteRangeAsync` return the number of entities written. With `AutoSaveChanges = false` those counts are 0, queries don't see the writes, and `SaveChangesAsync` saves them in order and returns their count; if one fails, none is saved. `ExecuteDeleteAsync` deletes at once either way.
- **Keys.** `GetByIdAsync` compares ids with each entity's `Id` property, or its `<TypeName>Id` property, such as `OrderId`. For any other key, pass a selector: `new InMemoryRepository<Tag>(seed, keySelector: tag => tag.Code)`. `UpdateAsync` and `DeleteAsync` find the stored entity by instance, then by key, and throw `InvalidOperationException` for an entity the repository doesn't hold.
- **A custom evaluator** goes in the constructor: `new InMemoryRepository<Order>(seed, evaluator: myEvaluator)`, where `myEvaluator` derives from `InMemorySpecificationEvaluator`.

## Entity identity

Give each saved entity its own object instance. For example, two new orders can both have `Id = 0`. Use two separate `Order` objects even if their values are identical. A seed such as `[order, order]` throws `ArgumentException`.

Adding an instance the repository already holds throws `InvalidOperationException` when the write is saved. Use `UpdateAsync` to update it. Repeating an add for the same new instance within one batch counts as one addition. Overlapping deletes of the same instance in a batch count as one deletion.

## How it differs from a database

- It stores the instances you give it, without copying them, so a change to a stored instance shows in the next query even before `UpdateAsync` or `SaveChangesAsync`.
- It doesn't generate keys: set them on the entities you add.
- `Include`, `AsNoTracking`, `IgnoreQueryFilters`, `TagWith` and the other EF Core features do nothing: navigations hold what you put in them, and there are no query filters.
- `Where` and ordering compare strings as .NET does: `==` is ordinal and case-sensitive, and `OrderBy` uses the current culture's comparer, where SQL Server uses its collation, which by default ignores case. `Search` ignores case in both.
- It isn't thread-safe. Use one repository per test.

Test what the database itself decides, such as collation, generated keys, constraints and query filters, with an integration test against a real database.
