# Keep Test Repository as a lightweight test double for unique entity instances

The **Test Repository** (`InMemoryRepository<T>`) is a lightweight double for running real **Specifications** in application tests against unique entity instances, matching EF Core's identity-map model. Storing duplicate identical object references (`[a, b, a]`) in the same repository and running multi-mutation default-key (`Id == 0`) key-recycling sequences inside one deferred commit batch are explicit non-goals. In v12.x, we will simplify `InMemoryRepository<T>` by removing row-slot identity machinery (`RowEntry`, `EvaluateMatchingRows`, `MatchedEntityList`) while staying non-breaking on public APIs; v13 may enforce unique entity instances up front.

## Considered Options

- **Maintain relational row-slot identity and a parallel specification evaluator over wrapped rows inside `InMemoryRepository<T>`**: pushed a 409-line test helper past 1,180 lines to defend semantics for duplicate object references that EF Core itself cannot track.
- **Keep a simple test double scoped to unique entity instances (chosen)**: preserves EF Core parity for realistic handler tests (cancellation, async `Task` contracts, null-key lookup, idempotent deletes, accurate `SaveChangesAsync` counts) without embedding a miniature storage engine inside `OpenSpecification.Testing`.

## Consequences

- Simplifying `InMemoryRepository<T>` in v12.x will delete the row-slot machinery and prune the synthetic tests that lock in duplicate-reference disjoint paging and multi-mutation `Id == 0` key recycling.
- Callers needing full relational change-tracker behavior or exotic identity edge cases should test against EF Core directly.
