# Keep Hybrid Specification support in v12.x for compatibility and drop it in v13

In v12.x, OpenSpecification preserves non-breaking compatibility for **Hybrid Specifications** (subclasses of `Specification<T>` or `Specification<T, TResult>` that explicitly re-implement `ISpecification` properties or attach an unrelated `ISpecification<T, TResult>` interface) using the existing `[ThreadStatic]` sentinel-probe cache and `ProjectionTypeCache`. Starting in v13, custom property implementations belong exclusively on **Custom Specifications** implementing `ISpecification<T>` or `ISpecification<T, TResult>` directly; **Built-In Specifications** will read their own storage directly so the sentinel-probe machinery, duplicated `TryGetOwn*` dispatchers, and hybrid reflection paths can be deleted.

## Considered Options

- **Keep Hybrid Specification support permanently**: requires roughly 500 lines of `[ThreadStatic]` probe state, tri-state bitmask caching, 16 `TryGetOwn*` / `TryGetOwn*Slow` methods, and `Type.GetInterfaces()` reflection across `Specification.cs` and `PostProcessingGuard.cs` for a pattern almost no consumer uses.
- **Drop Hybrid Specification support inside v12.x**: breaks v12.0.0 compatibility contracts already tested and released.
- **Preserve in v12.x and retire in v13 (chosen)**: honors v12.x compatibility without adding further investment to Hybrid Specification edge cases, and sets up a clean deletion in v13.

## Consequences

- Do not expand Hybrid Specification edge-case support in v12.x beyond keeping existing released behavior intact.
- In v13, retiring Hybrid Specifications removes `SpecificationProbeState`, `ProbeSentinel<T>`, `SpecificationMemberCache`, and the hybrid branches in `ProjectionTypeCache<T>`, `Describe()`, and `CopyState()`.
