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
3. Evaluation, copying, composition and description now use builder state for scalar values and projections too. An extra projection interface on an entity builder cannot supply a selector. Projected execution rejects that combination.

A projection interface identifies itself to the entity interface through default interface members. This lets guards, `Distinct` and description retain the result type after an upcast without reflection or a type cache. Bulk operations still reject upcast projections, and a projection for another entity leaves the queried entity alone.

Each type can project a given entity to one result type. Two projections of the same entity would provide competing implementations of the entity contract. Split them into separate specifications. This also applies to direct Custom Specifications.

OSPEC008 can only inspect declarations compiled with the analyzer. Existing binaries and suppressed warnings need manual review. Verify the actual predicates, ordering, paging and projections during migration. Keep grouping and `WithProjectionOf` on the built-in path because they require builder state.
