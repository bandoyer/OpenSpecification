# Keep the Test Repository focused on unique entity instances

The **Test Repository** (`InMemoryRepository<T>`) runs real **Specifications** in application tests. Each saved entity has its own object instance. Distinct instances may have the same values or default key. A keyless entity can be matched by reference.

## Why

Given a seed of `[a, b, a]`, an **Evaluator** that returns `a` cannot say which occurrence it selected. Preserving that distinction required the repository to track positions and repeat the evaluator's filtering, ordering and paging logic. A change to the evaluator sequence could then change which entity a delete affected.

We chose to enforce unique instances now. Deferring the change would keep a second query implementation for a scenario outside the purpose of the Test Repository.

## Consequences

- The constructor rejects repeated references in the seed. Saving an addition of an already stored instance fails the batch. Repeating an add of the same new instance within a batch still counts once.
- The configured **Evaluator** selects the entities for both forms of specification delete. The repository owns write staging, immediate bulk deletion and atomic publication of the saved collection.
- A staged write to a saved instance cannot switch to a different entity with the same key if an immediate bulk delete removes its target.
- Tests that depend on database-generated keys, constraints or change tracking across complex key reuse should use EF Core directly.
