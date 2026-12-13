---
layout: default
title: How to Define Your Own Evaluators
parent: Extensions
nav_order: 2
---

# How to Define Your Own Evaluators

The evaluation of specifications is handled by the `SpecificationEvaluator`, which delegates the work to multiple `IEvaluator` instances, each responsible for a specific feature or operator (e.g., Where, Search, Include, etc.). This design promotes composability and makes the evaluation pipeline easy to extend with custom behavior.

1. Create a Custom Partial Evaluator

Define your partial evaluator by implementing `IEvaluator` (for `IQueryable<T>` / EF Core) and/or `IInMemoryEvaluator` (for in-memory evaluation). Each partial evaluator declares which `SpecificationEvaluationStage` values it participates in via `AppliesTo(SpecificationEvaluationStage stage)`:

- `SpecificationEvaluationStage.Full` runs the complete entity query and supplies the input to every non-grouped projection. Validation rejects conflicting entity ordering or paging. For projection specifications, `Distinct` runs after `Select` or `SelectMany`.
- `SpecificationEvaluationStage.CriteriaOnly` applies criteria, query-shaping flags and entity `Distinct` for counts, existence checks, paged totals and pre-`GroupBy` inputs. It skips includes, ordering and paging.

Most evaluators are stateless, so you might want to expose them as singleton instances to reduce allocations.

```csharp
public class MyPartialEvaluator : IEvaluator
{
    private MyPartialEvaluator() { }
    public static MyPartialEvaluator Instance { get; } = new MyPartialEvaluator();

    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full
            or SpecificationEvaluationStage.CriteriaOnly;

    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        // Write your desired implementation
        return query;
    }
}
```

> **Migrating from v11/v12**
>
> `SpecificationEvaluationStage` now has two values, `Full = 0` and `CriteriaOnly = 1`. The former `ProjectionInput` value (`2`) throws `ArgumentOutOfRangeException` in `GetQuery<T>` and repository `ApplySpecification`. Built-in evaluators return `false` from `AppliesTo` for invalid values.
>
> - If your evaluator accepted both `Full` and `ProjectionInput`, use `stage == SpecificationEvaluationStage.Full`.
> - If it accepted only one of those stages, review its scope. `Full` now covers entity queries and every non-grouped projection, including projected `Distinct` and result ordering. To limit behavior to specific projections, put it in the projected `GetQuery<T, TResult>` or `Evaluate<T, TResult>` overload, where the result specification is available.
> - Remove `ProjectionInput` branches from overrides. In memory, `Evaluate<T, TResult>` now calls the virtual `Evaluate<T>` for every non-grouped projection. Check that any filtering or post-processing in your override runs only once.
> - For explicit stage calls, prefer the projected overload when executing a projection. For an entity query, neither stage exactly replaces `ProjectionInput`. `Full` can add entity distinct, ordering and paging. `CriteriaOnly` skips includes and can apply entity distinct.

> **Migrating from v10**: v11 replaced `IEvaluator.IsCriteriaEvaluator` with `AppliesTo(SpecificationEvaluationStage stage)` on both `IEvaluator` and `IInMemoryEvaluator`, and replaced `bool evaluateCriteriaOnly = false` on `ISpecificationEvaluator.GetQuery<T>`, `SpecificationEvaluator.GetQuery<T>`, `RepositoryBase<T>.ApplySpecification`, and `ContextFactoryRepositoryBase<TEntity, TContext>.ApplySpecification` with `SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full`.
> - A v10 criteria evaluator (`IsCriteriaEvaluator => true`) maps to `stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly` (explicitly matching the two valid stages so undefined enum values return `false`).
> - A v10 non-criteria evaluator (`IsCriteriaEvaluator => false`) maps to `stage == SpecificationEvaluationStage.Full` (like `IncludeEvaluator`, `OrderEvaluator`, and `PaginationEvaluator`).
> - On `RepositoryBase<T>` and `ContextFactoryRepositoryBase<TEntity, TContext>`, `ApplySpecification<TResult>` delegates directly to `ISpecificationEvaluator.GetQuery<T, TResult>` rather than invoking the entity `ApplySpecification(..., SpecificationEvaluationStage)` overload; repositories that apply cross-cutting filters (such as tenant scoping) across projected results should override both `ApplySpecification` overloads or override `SpecificationEvaluator.GetQuery<T>`.

2. Create a Custom Specification Evaluator

Inherit from the `SpecificationEvaluator` class and add your custom evaluator to the evaluator list. By community request, the `Evaluators` property is exposed as a `List`, allowing you to insert or remove evaluators as needed. As previously stated, it might be wise to expose it as a singleton instance.

```csharp

public class MySpecificationEvaluator : SpecificationEvaluator
{
    public static MySpecificationEvaluator Instance { get; } = new MySpecificationEvaluator();

    private MySpecificationEvaluator() : base()
    {
        Evaluators.Add(MyPartialEvaluator.Instance);
    }
}
```

3. Register the Evaluator in Your Repository

The base `Repository<>` implementation includes a constructor overload that accepts a custom `ISpecificationEvaluator`. Pass your custom evaluator as follows.

```csharp
public class Repository<T> : RepositoryBase<T>, IRepository<T> where T : class
{
    public Repository(AppDbContext dbContext)
      : base(dbContext, MySpecificationEvaluator.Instance)
    {
    }
}
```

## References

- [Enabled by PR 328](https://github.com/ardalis/Specification/pull/328)