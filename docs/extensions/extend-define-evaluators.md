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

- `SpecificationEvaluationStage.Full`: full entity evaluation (criteria, includes, distinct, ordering, pagination, and query-shaping flags).
- `SpecificationEvaluationStage.CriteriaOnly`: criteria and query-shaping flags only (`CountAsync`, `AnyAsync`, paged total counts, and pre-`GroupBy` inputs).
- `SpecificationEvaluationStage.ProjectionInput`: pre-projection entity input before `Select`/`SelectMany` when `Distinct`, post-projection ordering, and pagination are deferred until after projection (includes and query-shaping flags still run; entity `Distinct`, `OrderBy`, and `Skip`/`Take` do not).

Most evaluators are stateless, so you might want to expose them as singleton instances to reduce allocations.

```csharp
public class MyPartialEvaluator : IEvaluator
{
    private MyPartialEvaluator() { }
    public static MyPartialEvaluator Instance { get; } = new MyPartialEvaluator();

    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full
            or SpecificationEvaluationStage.CriteriaOnly
            or SpecificationEvaluationStage.ProjectionInput;

    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        // Write your desired implementation
        return query;
    }
}
```

> **Migrating from v10**: v11 replaces `IEvaluator.IsCriteriaEvaluator` with `AppliesTo(SpecificationEvaluationStage stage)` on both `IEvaluator` and `IInMemoryEvaluator`, and replaces `bool evaluateCriteriaOnly = false` on `ISpecificationEvaluator.GetQuery<T>`, `SpecificationEvaluator.GetQuery<T>`, `RepositoryBase<T>.ApplySpecification`, and `ContextFactoryRepositoryBaseOfT<TEntity, TContext>.ApplySpecification` with `SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full`.
> - A v10 criteria evaluator (`IsCriteriaEvaluator => true`) typically maps to `stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput` (or `Full or CriteriaOnly` if it must be deferred after projection, like `DistinctEvaluator`).
> - A v10 non-criteria evaluator (`IsCriteriaEvaluator => false`) maps to `stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.ProjectionInput` (like `IncludeEvaluator`) if it should run before `Distinct` or post-projection `OrderBy` projections, or `stage == SpecificationEvaluationStage.Full` (like `OrderEvaluator` and `PaginationEvaluator`) if it should run only during full entity evaluation.
> - On `RepositoryBase<T>` and `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, `ApplySpecification<TResult>` delegates directly to `ISpecificationEvaluator.GetQuery<T, TResult>` rather than invoking the entity `ApplySpecification(..., SpecificationEvaluationStage)` overload; repositories that apply cross-cutting filters (such as tenant scoping) across projected results should override both `ApplySpecification` overloads or override `SpecificationEvaluator.GetQuery<T>`.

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