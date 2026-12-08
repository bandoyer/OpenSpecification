---
layout: default
title: Build warnings (OSPEC analyzers)
parent: Usage
nav_order: 9
---

# Build warnings (OSPEC analyzers)

Some specifications compile but throw the first time a query evaluates them. The `OpenSpecification` package carries a Roslyn analyzer, `OpenSpecification.Analyzers`, that reports these as build warnings, so `dotnet build` and your IDE show them before anything runs. A project gets it with the package, directly or through `OpenSpecification.EntityFrameworkCore`; there is nothing else to install. It needs the C# compiler from the .NET 9.0.300 SDK, Visual Studio 2022 17.14 or later, which every .NET 10 and 11 SDK includes.

The analyzer reads only what always runs:

- the constructors of a class deriving from `Specification<T>` or `Specification<T, TResult>`, in your own project;
- the lambda passed to `Specification.For<T>(q => ...)` or `Specification.For<T, TResult>(q => ...)`.

A call with a `bool condition` argument, even a constant one, a call under an `if`, `switch`, loop or `try`, a call after a `return` or `throw`, a call in a helper method, and a `Query` handed to other code never make a rule fire, since the analyzer can't tell whether they run. A condition guards only its own call: in `Query.Where(..., flag).Take(10)`, the `Take` always runs and counts. A specification held as `ISpecification<T>`, or declared in another assembly, isn't checked where it's executed either.

| Rule | Warns when | Throws at run time |
|---|---|---|
| [OSPEC001](#ospec001) | A projection specification never calls `Select`, `SelectMany`, `GroupBy(...).Select(...)` or `GroupBy(key, result)` | `SelectorNotFoundException` |
| [OSPEC002](#ospec002) | Entity `OrderBy` is combined with `Distinct()` or post-projection ordering | `NotSupportedException` |
| [OSPEC003](#ospec003) | A specification that sets `Skip` or `Take` is passed to a paged query | `ArgumentException` |
| [OSPEC004](#ospec004) | A specification with `PostProcessingAction` is passed to a path that doesn't apply it | `NotSupportedException` |
| [OSPEC005](#ospec005) | `Skip`, `Take`, `GroupBy` or a primary `OrderBy` is called twice | `Duplicate*Exception` |
| [OSPEC006](#ospec006) | One specification calls both `Select` and `SelectMany` | `ConcurrentSelectorsException` |

All six are warnings in the `Usage` category.

## OSPEC001

**Projection specification has no selector.** A `Specification<T, TResult>` subclass, or a `Specification.For<T, TResult>` lambda, that never calls `Select`, `SelectMany`, a grouped `Select` after `GroupBy`, or the two-argument `GroupBy(key, result)` overload. Calling one-argument `Query.GroupBy(key)` alone does not define a projection. Every query that evaluates it throws `SelectorNotFoundException`.

```csharp
public class ProductNames : Specification<Product, string> // OSPEC001
{
    public ProductNames() => Query.Where(p => p.Price > 0);
}

public class Categories : Specification<Product, string> // OSPEC001
{
    public Categories() => Query.GroupBy(p => p.Category);
}
```

Fix: add the projection, `Query.Select(p => p.Name)`, or for a grouped specification chain `.Select(g => g.Key)` or use `Query.GroupBy(p => p.Category, g => g.Key)`. The rule stays silent for an abstract class, a class deriving from a base class of your own, and a class that hands `Query` (or a grouped builder) to other code.

## OSPEC002

**Entity `OrderBy` combined with `Distinct` or post-projection ordering.** A projection specification without `GroupBy` that orders entities with `OrderBy` or `OrderByDescending` and also calls `Distinct()` or `Select(...).OrderBy(...)`. Evaluating it throws `NotSupportedException`.

```csharp
public class CheapNames : Specification<Product, string>
{
    public CheapNames()
    {
        Query.OrderBy(p => p.Price); // OSPEC002
        Query.Select(p => p.Name).Distinct();
    }
}
```

Fix: order after the projection, `Query.Select(p => p.Name).Distinct().OrderBy(name => name)`, or remove the entity `OrderBy`.

## OSPEC003

**Paged query on a specification that sets `Skip` or `Take`.** `PagedListAsync`, `ToPagedListAsync` and `EvaluatePaged` take the page from the `IPagingFilter` and throw `ArgumentException` for a specification that sets `Skip` or `Take`, a group `Skip` or `Take` included.

```csharp
public class FirstTen : Specification<Product>
{
    public FirstTen() => Query.Take(10);
}

var page = await repository.PagedListAsync(new FirstTen(), filter); // OSPEC003
```

Fix: remove `Skip` and `Take` from the specification and set the page through the `IPagingFilter`. The rule checks a specification created in the call, a `Specification.For` call, or a variable of a specification class of your own whose every constructor sets `Skip` or `Take`, following `this(...)` and `base(...)`. `Skip(0)` and a negative `Take` don't count, since a paged query accepts them.

## OSPEC004

**`PostProcessingAction` on an execution path that doesn't support it.** Only `ListAsync`, `ToListAsync`, `ToEnumerableAsync` and `Evaluate` apply a `PostProcessingAction`. `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `CountAsync`, `AnyAsync`, `AsAsyncEnumerable`, `PagedListAsync`, `ToPagedListAsync`, `EvaluatePaged`, `ExecuteDeleteAsync`, `ExecuteUpdateAsync` and `DeleteRangeAsync(ISpecification<T>)` throw `NotSupportedException` for a specification that defines one. The projection overloads of `ListAsync`, `ToListAsync` and `ToEnumerableAsync` throw for an entity-level `PostProcessingAction`, though they apply a projection-level one.

```csharp
public class Reversed : Specification<Product>
{
    public Reversed() => Query.PostProcessingAction(products => products.Reverse());
}

var count = await repository.CountAsync(new Reversed()); // OSPEC004
```

Fix: remove the `PostProcessingAction` (express a filter in `Where`), or call `ListAsync`, `ToListAsync`, `ToEnumerableAsync` or `Evaluate`. The rule matches any method with these names that takes an `ISpecification<T>` or `ISpecification<T, TResult>`: `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, `InMemoryRepository<T>`, the `DbSet` extensions, and repositories of your own.

## OSPEC005

**Duplicate `Skip`, `Take`, `GroupBy` or primary `OrderBy`.** A specification takes one `Skip`, one `Take`, one `GroupBy`, and one primary `OrderBy` chain at each stage: on the entities, after `Select`, on the groups after `GroupBy`, and after a grouped `Select`. A second unconditional call throws `DuplicateSkipException`, `DuplicateTakeException`, `DuplicateGroupByException` or `DuplicateOrderChainException`.

```csharp
public class ByNameThenPrice : Specification<Product>
{
    public ByNameThenPrice()
    {
        Query.OrderBy(p => p.Name);
        Query.OrderBy(p => p.Price); // OSPEC005
    }
}
```

Fix: use `ThenBy` or `ThenByDescending` for secondary ordering, `Query.OrderBy(p => p.Name).ThenBy(p => p.Price)`, and remove a duplicate `Skip`, `Take` or `GroupBy`. A constructor counts the calls of the constructor it runs first through `this(...)` or `base(...)`, or the base class's parameterless one; calls in two separate constructors aren't duplicates.

## OSPEC006

**`Select` and `SelectMany` in one specification.** A projection specification takes one selector. With both, evaluating it throws `ConcurrentSelectorsException`.

```csharp
public class NamesAndTags : Specification<Product, string>
{
    public NamesAndTags()
    {
        Query.Select(p => p.Name);
        Query.SelectMany(p => p.Tags); // OSPEC006
    }
}
```

Fix: keep one selector. Choosing between them at run time, `if (tags) Query.SelectMany(...); else Query.Select(...);`, is fine.

## Turning a rule off or up

Suppress one occurrence with `#pragma warning disable OSPEC001` and `#pragma warning restore OSPEC001` around it, or with `[SuppressMessage("Usage", "OSPEC001")]`. Set a rule's severity for a whole project in `.editorconfig`:

```ini
[*.cs]
dotnet_diagnostic.OSPEC003.severity = none   # off
dotnet_diagnostic.OSPEC004.severity = error  # fail the build
```

`<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` makes all six errors, and `<NoWarn>$(NoWarn);OSPEC005</NoWarn>` turns one off.
