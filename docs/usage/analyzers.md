---
layout: default
title: Build warnings (OSPEC analyzers)
parent: Usage
nav_order: 9
---

# Build warnings (OSPEC analyzers)

Some specifications compile but throw the first time a query evaluates them. The `OpenSpecification` package carries a Roslyn analyzer, `OpenSpecification.Analyzers`, that reports these as build warnings, so `dotnet build` and your IDE show them before anything runs. A project gets it with the package, directly or through `OpenSpecification.EntityFrameworkCore`; there is nothing else to install. It needs the C# compiler from the .NET 9.0.300 SDK, Visual Studio 2022 17.14 or later, which every .NET 10 and 11 SDK includes.

The analyzer looks for unconditional builder calls in your specification constructors and `Specification.For(...)` lambdas. It skips calls under a branch, loop, or `try`, calls after an early return or `goto`, and overloads with a `bool condition` argument, even a constant one. In `Query.Where(..., flag).Take(10)`, the condition guards only `Where`. The `Take` always runs. A validation guard that throws also leaves later calls unconditional for every successfully constructed instance.

OSPEC001 through OSPEC007 identify runtime failures. [OSPEC008](#ospec008) identifies hybrid specifications that need migration.

## How far the analyzer looks

- Constructor chains follow the initializer chosen by the compiler. If an implicit `base()` has no binding, the analyzer follows it only when exactly one accessible constructor accepts zero arguments.
- At a query call, OSPEC003 and OSPEC004 recognize direct construction, inline specifications, and a local initialized once in the same method. Null checks and type checks preserve that initializer.
- For `source.WithProjectionOf(projection)`, each input can itself be a local. The analyzer uses entity clauses from the source and projection or group clauses from the projection. It stops at a nested composition and keeps any known clauses from the other input.
- The analyzer stops at a second local. Reassignment or passing a local by reference can also prevent it from using the initializer. If only the concrete type is known, OSPEC003 and OSPEC004 use clauses shared by every constructor in the current compilation. For example, a `foreach` variable of type `FirstTen` still triggers OSPEC003 on a paged query if every `FirstTen` constructor calls `Take(10)`. OSPEC007 can recognize a projection from the type alone, including across assemblies.

Execution checks apply to instance methods on OpenSpecification repositories, evaluators and specifications, and to EF Core `DbSetExtensions`. Unrelated services and static helpers on repository or evaluator subclasses stay quiet. Runtime checks still apply when the analyzer cannot determine what will run.

| Rule | Warns when | Runtime effect |
|---|---|---|
| [OSPEC001](#ospec001) | A projection specification never calls `Select`, `SelectMany`, `GroupBy(...).Select(...)` or `GroupBy(key, result)` | `SelectorNotFoundException` |
| [OSPEC002](#ospec002) | Entity or group ordering/paging conflicts with `Distinct()`, post-projection ordering/paging, or `GroupBy` | `NotSupportedException` |
| [OSPEC003](#ospec003) | A specification with a known positive `Skip` or a `Take` is passed to a paged query | `ArgumentException` |
| [OSPEC004](#ospec004) | A specification with `PostProcessingAction` is passed to a path that doesn't apply it | `NotSupportedException` |
| [OSPEC005](#ospec005) | `Skip`, `Take`, `GroupBy` or a primary `OrderBy` is called twice | `Duplicate*Exception` |
| [OSPEC006](#ospec006) | One specification combines `Select`, `SelectMany`, or `GroupBy` | `ConcurrentSelectorsException` |
| [OSPEC007](#ospec007) | A projection specification is passed to a bulk entity operation | `NotSupportedException` |
| [OSPEC008](#ospec008) | A subclass reimplements a specification property or adds a projection interface | Built-in queries use builder state |

All eight are warnings in the `Usage` category.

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

Add a selector such as `Query.Select(p => p.Name)`. For grouping, chain `.Select(g => g.Key)` or use `Query.GroupBy(p => p.Category, g => g.Key)`.

The rule checks inline specifications and concrete classes derived directly from `Specification<T, TResult>`. It can flag a single constructor that omits a selector even when another supplies one. Calling `Describe()`, `TryGetItem(...)` or a private helper that only filters or formats text does not supply a selector. If another helper, a delegate, a factory on the same class, or code receiving `this` or `Query` might supply a selector, the rule stays quiet. It also respects custom implementations of `Selector` and `SelectorMany`.

## OSPEC002

**Conflicting ordering, paging or `GroupBy` clauses.** A projection specification that combines clauses the evaluator rejects with `NotSupportedException`:

- non-grouped entity `OrderBy`/`OrderByDescending` with `Distinct()` or post-projection `Select(...).OrderBy(...)`;
- non-grouped entity `Skip` or `Take` (including `Skip(0)`) with `Distinct()` or post-projection `Select(...).OrderBy(...)`/`OrderByDescending(...)`;
- mixed cross-stage entity `Skip` with post-projection `Take`, or entity `Take` with post-projection `Skip` (same-kind cross-stage `Skip`+`Skip` and `Take`+`Take` are reported by [OSPEC005](#ospec005));
- entity `OrderBy`/`OrderByDescending` before `GroupBy`;
- entity `Skip` or `Take` (including `Skip(0)`) before `GroupBy`;
- group `OrderBy`/`OrderByDescending` (`GroupBy(...).OrderBy(...)`) with `Distinct()`;
- group `OrderBy`/`OrderByDescending` with post-select `OrderBy`/`OrderByDescending` (`GroupBy(...).Select(...).OrderBy(...)`).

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

Fix: order or slice after the projection (`Query.Select(p => p.Name).Distinct().OrderBy(name => name).Skip(1).Take(10)`), move paging/ordering onto the grouped builder (`Query.GroupBy(...).Skip(...).Take(...)` or `Query.GroupBy(...).Select(...).Distinct().OrderBy(...)`), or remove the conflicting clause.

## OSPEC003

**Fixed paging conflicts with an external page.** `PagedListAsync`, `ToPagedListAsync` and `EvaluatePaged` take the page from the `IPagingFilter`. A positive offset or any valid limit, including `Take(0)`, conflicts with that page.

```csharp
public class FirstTen : Specification<Product>
{
    public FirstTen() => Query.Take(10);
}

var page = await repository.PagedListAsync(new FirstTen(), filter); // OSPEC003
```

Remove fixed paging and set the page through the `IPagingFilter`. For projection calls this includes group and result paging. Entity calls only check entity paging.

`Skip(0)` is legal here. The analyzer warns about `Skip` only for a known positive constant. If a constructor calls `Query.Skip(offset)`, the analyzer stays quiet even for `new OffsetSpec(5)`. It does not substitute constructor arguments. A positive value still fails at runtime. Negative constants fail when building the specification, before the paged query runs. Duplicate and conflicting clauses still count `Skip(0)` and parameterized offsets.

## OSPEC004

**`PostProcessingAction` on an execution path that doesn't support it.** Only `ListAsync`, `ToListAsync`, `ToEnumerableAsync` and `Evaluate` apply a `PostProcessingAction`. `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `CountAsync`, `AnyAsync`, `AsAsyncEnumerable`, `PagedListAsync`, `ToPagedListAsync`, `EvaluatePaged`, `ExecuteDeleteAsync`, `ExecuteUpdateAsync` and `DeleteRangeAsync(ISpecification<T>)` throw `NotSupportedException` for a specification that defines one. The projection overloads of `ListAsync`, `ToListAsync` and `ToEnumerableAsync`, and grouped `Evaluate` (`spec.Evaluate(...)` and `IInMemorySpecificationEvaluator.Evaluate(...)`), throw for an entity-level `PostProcessingAction`, though they apply a projection-level one.

```csharp
public class Reversed : Specification<Product>
{
    public Reversed() => Query.PostProcessingAction(products => products.Reverse());
}

var count = await repository.CountAsync(new Reversed()); // OSPEC004
```

Express filtering in `Where`, move an entity-level action to the projection when appropriate, or use a supported list or evaluation method. For `WithProjectionOf`, the source supplies the entity action and the projection supplies the result action and grouping.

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

Fix: use `ThenBy` or `ThenByDescending` for secondary ordering, `Query.OrderBy(p => p.Name).ThenBy(p => p.Price)`, and remove a duplicate `Skip`, `Take` or `GroupBy`. A constructor counts the calls of the constructor it runs first through `this(...)`, `base(...)`, C# 12 primary-constructor `base(...)`, or the base class's parameterless one; calls in two separate constructors aren't duplicates.

## OSPEC006

**Multiple selectors in one specification.** A projection specification takes one selector: `Select`, `SelectMany`, or `GroupBy`. Combining any two (including across `this(...)`, `base(...)`, implicit `base()`, or C# 12 primary-constructor `base(...)` chains) throws `ConcurrentSelectorsException`.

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

## OSPEC007

**Projection specification passed to a bulk operation.** `DeleteRangeAsync(ISpecification<T>)`, `ExecuteDeleteAsync`, and `ExecuteUpdateAsync` operate on entities and throw `NotSupportedException` when passed a projection specification (`ISpecification<T, TResult>`).

```csharp
public class ProductNames : Specification<Product, string>
{
    public ProductNames() => Query.Select(p => p.Name);
}

await repository.ExecuteDeleteAsync(new ProductNames()); // OSPEC007
```

Pass an entity specification. The rule checks the projection interface for the entity being modified. This includes custom implementations, typed parameters, casts and constrained generic parameters. If a local is declared as `ISpecification<T>`, the rule can recognize a projection in its initializer. A projection for another entity type and the `DeleteRangeAsync(IEnumerable<T>)` overload stay quiet.

## OSPEC008

**Migrate a hybrid specification.** A subclass can define the same query in two places. In this example the builder selects product 1, but the interface supplies a filter for product 2.

```csharp
public class ById : Specification<Product>, ISpecification<Product> // OSPEC008
{
    public ById() => Query.Where(p => p.Id == 1);
    IEnumerable<WhereExpressionInfo<Product>> ISpecification<Product>.WhereExpressions
        => [new(p => p.Id == 2)];
}
```

**Migrate before upgrading.** Earlier versions selected product 2 through the interface. The built-in evaluators now select product 1 through the builder. This also changes which rows an update or delete targets. To preserve the old result, move the intended filter into the builder.

```csharp
public class ById : Specification<Product>
{
    public ById() => Query.Where(p => p.Id == 2);
}
```

Built-in evaluation, validation, copying, `WithProjectionOf` and `Describe()` use builder state for every clause and `Items`. This includes paging, tracking, query filters, `Distinct`, grouping, selectors and post-processing. A filter supplied only through the interface can disappear entirely. Check which rows a query returns or changes. Suppressing OSPEC008 does not restore earlier behavior.

For a projection, derive from `Specification<T, TResult>` and configure `Query.Select(...)`, `Query.SelectMany(...)` or `Query.GroupBy(...)`. Projected execution rejects a projection interface added to `Specification<T>` for the same entity. Passing a projection as `ISpecification<T>` still prevents bulk updates and deletes.

To supply your own property getters, implement `ISpecification<T>` or `ISpecification<T, TResult>` directly. Grouping and `WithProjectionOf` require the built-in types. Make each [custom clause collection](create-specifications.md#custom-specifications) repeatable. Use separate classes for different result types of the same entity, including on direct implementations. Combining both result types in one class can cause compiler error CS8705. A projection of a different entity has no effect on this query.

The analyzer reports one warning on the class that changes an inherited specification property mapping or adds a projection interface outside its base hierarchy. Both explicit implementations and public properties that replace an interface implementation count. Hiding a property with `new` alone, repeating an unchanged interface, and inheriting an existing mapping stay quiet.

Rebuild the project that declares the class with the analyzer enabled. The diagnostic cannot inspect declarations in a precompiled dependency. Check every mapped property before migrating, even when the warning names only one.

## Turning a rule off or up

Suppress one occurrence with `#pragma warning disable OSPEC001` and `#pragma warning restore OSPEC001` around it, or with `[SuppressMessage("Usage", "OSPEC001")]`. Set a rule's severity for a whole project in `.editorconfig`:

```ini
[*.cs]
dotnet_diagnostic.OSPEC003.severity = none   # off
dotnet_diagnostic.OSPEC004.severity = error  # fail the build
dotnet_diagnostic.OSPEC007.severity = error  # fail the build
```

`<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` makes all eight errors, and `<NoWarn>$(NoWarn);OSPEC005</NoWarn>` turns one off.
