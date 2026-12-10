# Assume contract-abiding .NET and LINQ callers

**Evaluators**, **Repositories**, and **Description** assume callers obey standard .NET and LINQ contracts: collection views on one object agree (`IReadOnlyList<T>` matches `IEnumerable<T>`), ordering key selectors are pure and deterministic, **Clause** counts fit in `int`, and one **Specification** instance does not expose contradictory projection views across multiple `ISpecification<T, TResult>` interfaces. OpenSpecification does not add defensive state machines, extra allocations, or reflection solely to protect against hostile or contract-violating caller types.

## Considered Options

- **Defend against every compilable hostile type**: adds branching, snapshotting, and reflection overhead on hot paths for inputs that never occur in real application code.
- **Assume standard .NET and LINQ caller contracts (chosen)**: keeps evaluators and repositories readable, allocation-free, and focused on real developer mistakes.

## Consequences

- When a review probe relies on a contract-violating caller (such as a lying `IReadOnlyList<T>` indexer, a stateful `OrderBy` selector, a stream yielding more than `int.MaxValue` clauses, or contradictory multi-projection views on one object), record it as a known limit instead of adding defensive library machinery.
- Legitimate developer mistakes on contract-abiding inputs (null arguments, `AsNoTracking` with `DeleteRangeAsync`, canceled tokens, mixed tracked-and-detached update batches) remain supported bugs to fix.
