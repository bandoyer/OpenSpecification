---
layout: default
title: How to use Specifications with a DbContext
parent: Usage
nav_order: 2
---

# How to use Specifications with a DbContext

Specifications can be applied to any `DbSet<>` or `IQueryable<>` source using the `WithSpecification` extension method. This extension method is defined in the `OpenSpecification.EntityFrameworkCore` package.

Let's assume we have the following setup.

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

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; }
}

public class SampleDbContext : DbContext
{
    public DbSet<Customer> Customers { get; set; }

    public SampleDbContext(DbContextOptions<SampleDbContext> options)
        : base(options)
    {
    }
}
```

Apply the specification to a given `DbSet` as follows.

```csharp
var spec = new CustomerSpec(20);

var customer = await dbContext.Customers
    .WithSpecification(spec)
    .ToListAsync();
```

The `WithSpecification` extension methods returns the `IQueryable<>` source, and you may continue building the state. Having said that, you may chain multiple specifications as follows.

```csharp
var spec1 = new CustomerByAgeSpec(20);
var spec2 = new CustomerByLastNameSpec("Smith");

var customer = await dbContext.Customers
    .WithSpecification(spec1)
    .WithSpecification(spec2)
    .ToListAsync();
```

## Reading from a DbSet

The `OpenSpecification.EntityFrameworkCore` package adds methods to `DbSet<>` that apply a specification and run the query in one call. Each applies the specification as the repository method of the same name does.

```csharp
var spec = new CustomerSpec(20);

List<Customer> customers = await dbContext.Customers.ToListAsync(spec);
IEnumerable<Customer> sequence = await dbContext.Customers.ToEnumerableAsync(spec);
Customer? first = await dbContext.Customers.FirstOrDefaultAsync(spec);
int count = await dbContext.Customers.CountAsync(spec);
bool any = await dbContext.Customers.AnyAsync(spec);

await foreach (var customer in dbContext.Customers.AsAsyncEnumerable(spec))
{
    Console.WriteLine(customer.Name);
}
```

`SingleOrDefaultAsync` accepts any `ISpecification<T>` or `ISpecification<T, TResult>` and throws `InvalidOperationException` if more than one row matches.

```csharp
public class CustomerByIdSpec : Specification<Customer>
{
    public CustomerByIdSpec(int id)
    {
        Query.Where(x => x.Id == id);
    }
}

Customer? customer = await dbContext.Customers.SingleOrDefaultAsync(new CustomerByIdSpec(1));
```

| Method | Returns |
|---|---|
| `ToListAsync(spec)` | A `List<>` of the matches, after the specification's `PostProcessingAction`. |
| `ToEnumerableAsync(spec)` | The matches as an `IEnumerable<>`, after the specification's `PostProcessingAction`. |
| `FirstOrDefaultAsync(spec)` | The first match, or `null`. |
| `SingleOrDefaultAsync(spec)` | The only match, or `default` (`null` for reference types and nullable value types; project to a nullable type such as `int?` to distinguish no match from `0`). It throws when more than one row matches, and takes an `ISpecification<T>` or `ISpecification<T, TResult>`. |
| `CountAsync(spec)` | The number of matches. It evaluates the criteria only, so `Skip` and `Take` don't change the count. |
| `AnyAsync(spec)` | Whether any row matches. It evaluates the criteria only. |
| `AsAsyncEnumerable(spec)` | The matches as an `IAsyncEnumerable<>`. |

Each method except `AsAsyncEnumerable` takes a `CancellationToken` after the specification. To call one without a token, leave the argument out, or pass `CancellationToken.None`. With these methods in scope, `dbContext.Customers.FirstOrDefaultAsync(default)` passes `default` as the specification and throws `ArgumentNullException`, and so do `SingleOrDefaultAsync`, `CountAsync` and `AnyAsync`.

Given a specification with a `Select`, `ToListAsync`, `ToEnumerableAsync`, `FirstOrDefaultAsync`, `SingleOrDefaultAsync` and `AsAsyncEnumerable` return the projected type.

```csharp
public class CustomerNameSpec : Specification<Customer, string>
{
    public CustomerNameSpec(int age)
    {
        Query.Where(x => x.Age > age);
        Query.Select(x => x.Name);
    }
}

public class CustomerNameByIdSpec : Specification<Customer, string>
{
    public CustomerNameByIdSpec(int id)
    {
        Query.Where(x => x.Id == id);
        Query.Select(x => x.Name);
    }
}

var namesSpec = new CustomerNameSpec(20);

List<string> names = await dbContext.Customers.ToListAsync(namesSpec);
IEnumerable<string> nameSequence = await dbContext.Customers.ToEnumerableAsync(namesSpec);
string? firstName = await dbContext.Customers.FirstOrDefaultAsync(namesSpec);
string? name = await dbContext.Customers.SingleOrDefaultAsync(new CustomerNameByIdSpec(1));

await foreach (string customerName in dbContext.Customers.AsAsyncEnumerable(namesSpec))
{
    Console.WriteLine(customerName);
}
```

## Bulk operations on a DbSet

`OpenSpecification.EntityFrameworkCore` also adds `ExecuteDeleteAsync` and `ExecuteUpdateAsync` extensions to `DbSet<T>` that apply the full entity specification (`SpecificationEvaluationStage.Full`, honoring `Where`, `Search`, `OrderBy`, `Skip`, `Take`, `IgnoreQueryFilters`, and `TagWith`, and rejecting projection specifications `ISpecification<T, TResult>` or specifications with `PostProcessingAction` via `NotSupportedException`) and run set-based SQL directly without loading entities into the change tracker.

```csharp
var inactiveSpec = new InactiveCustomersSpec(cutoffUtc);

int deleted = await dbContext.Customers.ExecuteDeleteAsync(inactiveSpec, cancellationToken);

// Action<UpdateSettersBuilder<T>> across net10.0 (EF Core 10) and net11.0 (EF Core 11).
int updated = await dbContext.Customers.ExecuteUpdateAsync(
    inactiveSpec,
    setters => setters.SetProperty(c => c.Status, "Archived"),
    cancellationToken);
```

Calling `dbContext.Customers.ExecuteDeleteAsync()` or `dbContext.Customers.ExecuteDeleteAsync(cancellationToken)` continues binding to EF Core's built-in overloads. As with `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `CountAsync`, and `AnyAsync`, calling `dbContext.Customers.ExecuteDeleteAsync(default)` with `OpenSpecification.EntityFrameworkCore` in scope binds to the specification overload, produces `CS8625` with nullable enabled, and throws `ArgumentNullException` for `specification`; leave the argument out or pass `CancellationToken.None` instead. For a custom `ISpecificationEvaluator`, compose with `WithSpecification(spec, evaluator)` before calling EF Core's `ExecuteDeleteAsync` or `ExecuteUpdateAsync`.
