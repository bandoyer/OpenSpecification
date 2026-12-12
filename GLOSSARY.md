# OpenSpecification

A .NET specification-pattern library that encapsulates reusable query logic and evaluates it against EF Core or in-memory collections.

## Language

### Specifications and clauses

**Specification**:
A reusable query definition that declares filtering, shaping, and execution hints for one entity type.
_Avoid_: Query object, spec class, filter object

**Entity Specification**:
A **Specification** whose output is the queried entity type itself.
_Avoid_: Unprojected spec, plain spec, base spec

**Projection Specification**:
A **Specification** that transforms queried entities into another result type through a **Selector** or a **Grouped Projection**.
_Avoid_: Projected spec, DTO spec, mapped spec

**Inline Specification**:
An anonymous, single-use **Specification** constructed at the call site rather than declared as a named type.
_Avoid_: Lambda spec, ad-hoc spec, factory spec

**Built-In Specification**:
A **Specification** created from the library's base specification types and configured through a **Builder**. The builder owns its query state, including in ordinary named subclasses.
_Avoid_: Standard spec, normal spec, concrete spec

**Custom Specification**:
A user-defined type that implements the specification contract directly without deriving from a **Built-In Specification**.
_Avoid_: Hand-written spec, raw spec, manual spec

**Hybrid Specification**:
A legacy **Built-In Specification** subclass that changes the implementation of an inherited specification interface property, explicitly or implicitly, or adds a projection interface outside its base hierarchy. Migrate to a **Built-In Specification** configured through the **Builder** or a **Custom Specification**.
_Avoid_: Mixed spec, overridden spec, re-implemented spec

**Builder**:
The fluent entry point on a **Built-In Specification** that records **Clauses** in **Pipeline Stage** order.
_Avoid_: Query builder, fluent API, configurator

**Clause**:
A single query requirement recorded on a **Specification**, such as a filter, search, include, ordering step, paging bound, or **Query Hint**.
_Avoid_: Rule, condition, step, expression entry

**Criteria**:
The filtering **Clauses** (predicates and pattern searches) of a **Specification**, excluding ordering, paging, includes, projections, and **Query Hints**.
_Avoid_: Predicates, filters, search rules

**Selector**:
The single transforming **Clause** (one-to-one mapping, flattening, or group output) that defines a **Projection Specification**'s result type.
_Avoid_: Mapper, projection lambda, transform

**Grouped Projection**:
A **Projection Specification** that partitions entities by key, optionally filters and orders groups, and maps each surviving group through a **Selector**.
_Avoid_: Group spec, aggregation query, grouped query

**Order Chain**:
One primary ordering **Clause** followed by zero or more secondary tie-breakers within a single **Pipeline Stage**.
_Avoid_: Sort list, order expressions, sort spec

**Post-Processing Action**:
An in-memory transform delegate attached to a **Specification** that runs after results are materialized and is never translated to SQL.
_Avoid_: Post-processor, result hook, client filter

**Query Hint**:
An ORM-specific directive on a **Specification** (tracking mode, split queries, query tags, ignored auto-includes, or ignored query filters) that shapes database execution without changing **Criteria**.
_Avoid_: Flag, EF option, query flag

### Evaluation and stages

**Pipeline Stage**:
One of the three ordered phases in which **Clauses** execute: the entity stage before projection, the group stage on groups, and the projected stage after a **Selector**.
_Avoid_: Query phase, builder stage, evaluation phase

**Evaluation Stage**:
The subset of a **Specification**'s **Clauses** an **Evaluator** applies for a given operation: full query, criteria-only (for counts, existence checks, and pre-group input), or projection input (before post-projection shaping).
_Avoid_: Evaluation mode, criteria-only flag, partial evaluation

**Evaluator**:
A component that applies a **Specification**'s **Clauses** to a database queryable or an in-memory sequence.
_Avoid_: Executor, translator, processor, runner

**Validator**:
A component that tests whether a single in-memory entity satisfies a **Specification**'s **Criteria**.
_Avoid_: Checker, matcher, predicate runner

**Description**:
The deterministic, side-effect-free one-line summary of a **Specification**'s active **Clauses** used for logs, test failures, and debugging.
_Avoid_: Summary string, debug string, spec dump

### Repositories, paging, and static checks

**Repository**:
A persistence boundary for one entity type that runs **Specifications** and stages or commits entity writes.
_Avoid_: Store, DAO, data service

**Unit of Work**:
The explicit commit boundary that flushes staged writes across one or more **Repositories** sharing a persistence session.
_Avoid_: Transaction scope, save handle, repository commit

**Scoped Repository**:
A **Repository** bound to a single ambient persistence session that acts as a **Unit of Work** and supports deferred commits.
_Avoid_: Stateful repository, DbContext repository

**Factory Repository**:
A **Repository** that creates and disposes a fresh persistence session per call, commits each write immediately, and never acts as a **Unit of Work**.
_Avoid_: Stateless repository, Blazor repository, per-call repository

**Bulk Operation**:
A set-based write driven by an **Entity Specification** that rejects **Projection Specifications** before executing.
_Avoid_: Batch write, mass update, set mutation

**Paging Filter**:
Caller-supplied page number and page size bounds passed to a paged execution; incompatible with fixed skip or take **Clauses** on the **Specification**.
_Avoid_: Page request, pagination params, page query

**Paged Result**:
One requested page of items paired with total-count and page-boundary metadata computed from the same **Specification**.
_Avoid_: Page response, paginated list, page slice

**Test Repository**:
The in-memory **Repository** double used in application tests to execute real **Specifications** without a database or mock setup.
_Avoid_: Fake database, in-memory store, mock repository

**Analyzer Rule**:
A compile-time diagnostic that warns about invalid **Specification** construction, incompatible execution calls or a pattern that requires migration.
_Avoid_: Lint check, compiler warning, Roslyn rule
