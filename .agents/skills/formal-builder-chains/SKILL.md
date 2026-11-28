---
name: formal-builder-chains
description: Formally checks OpenSpecification's per-builder chain-discarding state machine (IsChainDiscarded) with TLA+ for entity and grouped builders. Use when editing SpecificationBuilder.cs, IncludableSpecificationBuilder.cs, GroupedSpecificationBuilder.cs, Builder_Include.cs, Builder_Order.cs, Builder_GroupBy.cs, Builder_Cache.cs, Specification.cs's Query/IsChainDiscarded, or evaluators/plans consuming IncludeExpressions, OrderExpressions, or GroupingStagePlan._orderSteps.
---

# Formal verification: specification builder chains (`IsChainDiscarded`)

Verifies the immutable per-builder chain-discarding state machine across entity `Include`/`ThenInclude`, entity `OrderBy`/`ThenBy`, grouped `OrderBy`/`ThenBy`, `Having`/`Skip`/`Take` stage transitions, `EnableCache`/`WithCacheKey`, fluent handoffs (including `GroupBy`), handle branching, sibling grouped chains, and async thread hops.

## Properties verified

1. **`NoOrphanContinuation`:** A `ThenInclude`, entity `ThenBy`/`ThenByDescending`, or grouped `ThenBy`/`ThenByDescending` is never added to a specification after its own chain's root (`Include` or `OrderBy`) or an earlier step was discarded (`condition: false`).
   - *Harm when broken:* Downstream evaluators receive an orphan continuation—`OrderEvaluator.Evaluate` throws `ArgumentNullException` (with two `ThenBy`s) or silently ignores a lone `ThenBy`, `GroupingStagePlan.Apply` silently ignores an orphan grouped `ThenBy` (or attaches it to a sibling primary chain), EF Core `IncludeEvaluator` fails on invalid `IIncludableQueryable` conversion, and EF6 `IncludeEvaluator` throws `ArgumentException`.
2. **`NoSilentDrop`:** Calling `ThenInclude(..., true)` on an active `Include` chain or `ThenBy(..., true)` on an active entity or grouped `OrderBy` chain always emits that continuation—never silently drops it because of another chain, handle branching, sibling grouped chains, fluent handoff, `Having`/`Skip`/`Take` stage transitions, `EnableCache(..., false)`, or a thread switch.
   - *Harm when broken:* Queries silently omit requested `ThenInclude` navigations or entity/grouped `ThenBy` secondary sorting with no error.

## Coverage record

**Sync commit:** `c07df5412dc1c521a47ace12c19778432bbdd0fb`

Move the sync commit forward only after confirming that `spec/BuilderChains.tla` still describes every file below at the new commit (run `/maintain-formal-verification-skill` after changes that skipped this skill).

| File | Covered members |
|---|---|
| `src/OpenSpecification/Builders/SpecificationBuilder.cs` | Immutable `internal bool IsChainDiscarded` and `SpecificationBuilder<T>` / `SpecificationBuilder<T, TResult>` constructors |
| `src/OpenSpecification/Builders/IncludableSpecificationBuilder.cs` | `IncludableSpecificationBuilder<T, TProperty>` and `IncludableSpecificationBuilder<T, TResult, TProperty>` constructors forwarding `isChainDiscarded` |
| `src/OpenSpecification/Builders/GroupedSpecificationBuilder.cs` | `GroupedSpecificationBuilder<T, TKey, TResult>`, `IOrderedGroupedSpecificationBuilder<T, TKey, TResult>`, and `OrderedGroupedSpecificationBuilder<T, TKey, TResult>`'s immutable `internal bool IsChainDiscarded` |
| `src/OpenSpecification/Builders/Builder_Include.cs` | `Include(..., bool condition)` and `ThenInclude(..., bool condition)` overloads |
| `src/OpenSpecification/Builders/Builder_Order.cs` | `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending`, `AddOrderStart`, and `AddOrderContinuation` |
| `src/OpenSpecification/Builders/Builder_GroupBy.cs` | `GroupBy`, `Having`, `Skip`, `Take`, grouped `OrderBy`/`OrderByDescending`/`ThenBy`/`ThenByDescending`, `AddGroupOrderStart`, `AddGroupOrderContinuation`, and post-`Select` `EnableCache`/`WithCacheKey` (no-op on `IsChainDiscarded`) |
| `src/OpenSpecification/Builders/Builder_Cache.cs` | `EnableCache(..., bool condition)` and `WithCacheKey(..., bool condition)` (no-op on `IsChainDiscarded`) |
| `src/OpenSpecification/Specification.cs` | `Query` builder factory and unused `[Obsolete] [ThreadStatic] IsChainDiscarded` compatibility field |
| `src/OpenSpecification/Evaluators/OrderEvaluator.cs` | Consumer of `OrderExpressions` sequence invariant |
| `src/OpenSpecification/Internals/GroupByPlan.cs` | `GroupingStagePlan<T, TKey, TResult>.Apply` consumer of `_orderSteps` sequence invariant |
| `src/OpenSpecification.EntityFrameworkCore/Evaluators/IncludeEvaluator.cs` | Consumer of `IncludeExpressions` sequence invariant |
| `src/OpenSpecification.EntityFramework6/Evaluators/IncludeEvaluator.cs` | Consumer of `IncludeExpressions` sequence invariant |

Before running, check whether covered code moved or changed since the sync commit:

```bash
git diff c07df5412dc1c521a47ace12c19778432bbdd0fb..HEAD -- \
  src/OpenSpecification/Specification.cs \
  src/OpenSpecification/Builders/SpecificationBuilder.cs \
  src/OpenSpecification/Builders/IncludableSpecificationBuilder.cs \
  src/OpenSpecification/Builders/GroupedSpecificationBuilder.cs \
  src/OpenSpecification/Builders/Builder_Include.cs \
  src/OpenSpecification/Builders/Builder_Order.cs \
  src/OpenSpecification/Builders/Builder_GroupBy.cs \
  src/OpenSpecification/Builders/Builder_Cache.cs \
  src/OpenSpecification/Evaluators/OrderEvaluator.cs \
  src/OpenSpecification/Internals/GroupByPlan.cs \
  src/OpenSpecification.EntityFrameworkCore/Evaluators/IncludeEvaluator.cs \
  src/OpenSpecification.EntityFramework6/Evaluators/IncludeEvaluator.cs
```

## Run the check

Run through skillflow's `bin/sandbox` inside a skillflow run.

- **Full model (entity and grouped chains, saved handles, fluent handoffs, handle branching, sibling grouped chains, `Having`/`Skip`/`Take` stage transitions, `EnableCache`, and `await` thread hops):**
  ```bash
  .agents/skills/formal-builder-chains/scripts/check full
  ```
- **Linear-only subset (single inline fluent entity or grouped chain on one thread):**
  ```bash
  .agents/skills/formal-builder-chains/scripts/check linear
  ```
- **Shared regression suite (full & linear TLC, `/statechart` renders, CLI invalid-mode check, single-call `GroupBy` entry, persistent grouping stage, and 12 sensitivity mutations — also run by `tests/check.sh`):**
  ```bash
  .agents/skills/formal-builder-chains/scripts/check regressions [--out DIR]
  ```

**Always read every TLA+ result with the `/statechart` skill**, pointing it at `spec/BuilderChains.tla`, `spec/BuilderChains.cfg` (or `spec/LinearChains.cfg`), and `spec/BuilderChains.view.mjs`. `/statechart` prints each broken invariant's shortest path in plain words and draws the statechart when the model fits its state budget.

## Current status at sync commit `c07df54`

- **`full` (`BuilderChains.cfg`): PASSES** (490 distinct states, 15,134 transitions; `TypeOK`, `NoOrphanContinuation`, `NoSilentDrop`, and `NoDeadlock` all hold).
- **`linear` (`LinearChains.cfg`): PASSES** (8 distinct states, 45 transitions; `TypeOK`, `NoOrphanContinuation`, `NoSilentDrop`, and `NoDeadlock` all hold).

Keep all four invariants intact when updating the model; fix any violation in the C# code or by correcting a modeling mismatch against the C# code.

## Judging failures and updating the model

1. **Real bug vs. modeling error:** Replay every step of a counterexample in real C# against `Specification<T>` or `Specification<T, TResult>` (one C# call per TLA+ action). If the C# code exhibits the failure, it is a real bug; if a TLA+ step cannot happen in C#, fix `spec/BuilderChains.tla` so every action matches the real C# code one-to-one.
2. **Intended design change:** Update `spec/BuilderChains.tla` directly from the new C# code, rerun both `full` and `linear` (and read results with `/statechart`), confirm a scratch break makes TLC fail, revert the scratch break, and update `spec/BuilderChains.view.mjs`, the Coverage record, and the sync commit here.

## Scope and limits

- **Verified:** All reachable sequences of entity `Include`/`ThenInclude`, entity `OrderBy`/`OrderByDescending`/`ThenBy`/`ThenByDescending`, single-call `GroupBy` stage entry (from `Query`, `Include`, or `OrderBy`), grouped `OrderBy`/`OrderByDescending`/`ThenBy`/`ThenByDescending`, fluent handoffs across chains (`Include` ↔ `OrderBy`, entity `Include`/`OrderBy` → `GroupBy`), `Having`/`Skip`/`Take` stage transitions back to `GroupedSpecificationBuilder`, branching from saved handles, sibling grouped chains, `EnableCache`/`WithCacheKey`, and async thread hops (exact finite-state model: 490 distinct states, 15,134 transitions, within `/statechart`'s 500-state budget, no step-depth bound needed). Independent handles on one specification also represent separate `Specification<T>` / `Specification<T, TResult>` instances because no discard state is stored statically.
- **Not covered:** `Include(string)` overloads (they do not touch `IsChainDiscarded`), `DuplicateOrderChainException` (entity or grouped) for two active primary `OrderBy` calls, `DuplicateGroupByException` thrown on a second `GroupBy` call on one specification (in `full`, `GroupBy*` stays unguarded so independent handles also cover separate specification instances; in `linear`, entity-start and `GroupBy` actions guard on `~hasGroupBy`), `GroupByHelper.Validate` checks (entity `OrderBy`/`Skip`/`Take` before `GroupBy`, or `Distinct` with grouped `OrderBy`), `Specification<T>.Clone()`, expression-tree validation, and EF Core/EF6 SQL translation (covered by `verify-specification`).
