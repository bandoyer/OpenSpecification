# Scope Analyzer Rules to idiomatic specifications rather than whole-program soundness

**Analyzer Rules** (`OSPEC001` through `OSPEC007`) provide fast, best-effort compile-time guidance for idiomatic **Built-In Specifications**: unconditional **Builder** calls in constructors, **Inline Specifications**, direct `this` instance or private helpers, simple static factories on the specification's own type, and `WithProjectionOf` compositions. They intentionally do not perform whole-program points-to analysis, track extension method groups stored in delegate fields, defend against consumer code shadowing `OpenSpecification.EntityFrameworkCore` type names, or trace arbitrary alias chains and exponential composition graphs.

## Considered Options

- **Pursue sound whole-program dataflow analysis in Roslyn**: requires the analyzer to follow arbitrary consumer code and duplicate parts of C# overload resolution.
- **Cap Analyzer Rules at idiomatic patterns and rely on runtime guards for exotic code (chosen)**: keeps compiler overhead low and analyzer code maintainable while catching the mistakes developers actually write.

## Consequences

- OSPEC008 is a declaration-level migration warning for [Hybrid Specifications](0009-hybrid-specification-v13-boundary.md). It compares interface implementations on a subclass and its base without tracing query execution.
- Use the constructor Roslyn binds. When an implicit base call has no binding, follow it only if one accessible constructor accepts zero arguments.
- Inspect one local initializer and one `WithProjectionOf` call. Keep known facts from either operand without expanding nested compositions. When the constructor is unknown, use only facts shared by all constructors.
- A parameterized `Skip` may be zero. OSPEC003 reports `Skip` only for a known positive offset. Conflict and duplicate checks still count the clause itself.
- Runtime guards (`SelectorNotFoundException`, `PostProcessingGuard`, `BulkSpecificationGuard`, `EnsurePageable`, stage-conflict checks) remain the authoritative safety net for dynamic or exotic specification wiring.
- Analyzer false positives or false negatives that require contrived indirection (such as binding an extension method group to a delegate field and calling it through `this.`) belong in documented known limits rather than new analyzer passes.
