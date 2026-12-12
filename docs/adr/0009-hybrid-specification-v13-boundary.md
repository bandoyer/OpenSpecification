# Retire Hybrid Specifications after a migration warning

## Decision

Each specification has one source of query state.

- **Built-In Specifications** use the builder. This includes inline specifications, named subclasses and subclasses of other named specifications.
- **Custom Specifications** implement `ISpecification<T>` or `ISpecification<T, TResult>` directly. Their interface properties supply the query state.

A **Hybrid Specification** changes the implementation of an inherited specification interface property or adds a projection interface outside the built-in base hierarchy. This is a legacy pattern. We are bringing retirement forward in this fork. The original plan to preserve hybrids throughout v12.x and wait for v13 no longer applies.

## Why

A subclass can set `Query.Where(p => p.Id == 1)` and supply an interface filter for `p.Id == 2`. Reading builder storage alone would silently change which rows a query selects or deletes. Honoring both sources requires probing getters, caching which implementation owns each property and maintaining separate paths for evaluation, copying and description.

## Transition

1. Introduce [OSPEC008](../usage/analyzers.md#ospec008) before removing runtime support. The warning identifies the class that changes a property mapping or adds a projection contract. Merely repeating an interface, hiding a property without changing its interface mapping, or inheriting an existing Hybrid Specification adds no warning. The warning identifies migration work even when the affected class has no call sites in this compilation.
2. Built-in evaluation, validation, copying and description now read the builder's collections and `Items` directly. This removes the property probes, sentinels and member ownership cache. Direct Custom Specifications still supply their collections through their interfaces. This change can affect the rows selected for a bulk operation.
3. The next step is to simplify the remaining scalar and projection paths in composition, copying, description and projection detection. Keep guards for Custom Specifications passed through an entity interface, including bulk operations and post-processing. A projection for a different entity must not change the operation on the queried entity.

OSPEC008 can only inspect declarations compiled with the analyzer. Existing binaries and suppressed warnings need manual review. Verify the actual predicates, ordering, paging and projections during migration. Keep grouping and `WithProjectionOf` on the built-in path because they require builder state.
