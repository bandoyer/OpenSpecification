---
name: formal-builder-chains
description: Formally checks OpenSpecification's per-builder chain-discarding state machines (IsChainDiscarded and IsResultChainDiscarded) with TLA+ for entity, grouped, and post-projection ordering builders. Use when editing SpecificationBuilder.cs, IncludableSpecificationBuilder.cs, GroupedSpecificationBuilder.cs, Builder_Include.cs, Builder_Order.cs, Builder_OrderResult.cs, Builder_GroupBy.cs, Builder_Cache.cs, Specification.cs's Query/IsChainDiscarded/_resultOrderSteps, or evaluators/plans consuming IncludeExpressions, OrderExpressions, GroupingStagePlan._orderSteps, or ResultOrderSteps.
---

# Formal verification: specification builder chains (`IsChainDiscarded` & `IsResultChainDiscarded`)

Verifies the immutable per-builder chain-discarding state machines across two TLA+ modules (each within `/statechart`'s 500-state budget):

- **`spec/BuilderChains.tla`:** entity `Include`/`ThenInclude`, entity `OrderBy`/`ThenBy`, pre-select grouped `OrderBy`/`ThenBy`, `Having`/`Skip`/`Take` stage transitions, `EnableCache`/`WithCacheKey`, fluent handoffs (including `GroupBy`), handle branching, sibling grouped chains, and async thread hops.
- **`spec/ResultOrderChains.tla`:** bidirectional isolation between entity `IsChainDiscarded` and `OrderedResultSpecificationBuilder.IsResultChainDiscarded` (`OrderByResult`/`ThenByResult`), fluent stripping of `IOrderedResultSpecificationBuilder`, 1-arg `GroupBy(key) -> Select` and 2-arg `GroupBy(key, resultSelector)` stage entry, post-select `OrderedGroupedResultSpecificationBuilder.IsChainDiscarded` (`OrderBy`/`ThenBy`), `StripOrderedResultBuilder` stripping (`Distinct`/`Skip`/`Take`/`PostProcessingAction`/`EnableCache`/`WithCacheKey`), branching, sibling chains, and async thread hops.

## Properties verified

1. **`NoOrphanContinuation`:** A `ThenInclude`, entity `ThenBy`/`ThenByDescending`, pre-select grouped `ThenBy`/`ThenByDescending`, `ThenByResult`/`ThenByResultDescending`, or post-select grouped `ThenBy`/`ThenByDescending` is never added to a specification after its own chain's root (`Include`, `OrderBy`, or `OrderByResult`) or an earlier step was discarded (`condition: false`).
   - *Harm when broken:* Downstream evaluators receive an orphan continuation—`OrderEvaluator.Evaluate` throws `ArgumentNullException` (with two `ThenBy`s) or silently ignores a lone `ThenBy`, `GroupingStagePlan.Apply` and `ResultOrderHelper.Apply` silently ignore an orphan `ThenBy`/`ThenByResult` (or attach it to a sibling primary chain), EF Core `IncludeEvaluator` fails on invalid `IIncludableQueryable` conversion, and EF6 `IncludeEvaluator` throws `ArgumentException`.
2. **`NoSilentDrop`:** Calling `ThenInclude(..., true)`, `ThenBy(..., true)` (entity, pre-select grouped, or post-select grouped), or `ThenByResult(..., true)` on an active chain always emits that continuation—never silently drops it because of another chain, entity ↔ result handoff, handle branching, sibling chains, `Having`/`Skip`/`Take`/`Distinct`/`PostProcessingAction`/`EnableCache`/`WithCacheKey` stripping, or a thread switch.
   - *Harm when broken:* Queries silently omit requested `ThenInclude` navigations or secondary `ThenBy`/`ThenByResult` sorting with no error.

## Coverage record

**Sync commit:** `dbd07429354aa18081b295e0bb2249f04d7e0d87`

Move the sync commit forward only after confirming that `spec/BuilderChains.tla` and `spec/ResultOrderChains.tla` still describe every file below at the new commit (run `/maintain-formal-verification-skill` after changes that skipped this skill).

| File | Covered members |
|---|---|
| `src/OpenSpecification/Builders/SpecificationBuilder.cs` | Immutable `internal bool IsChainDiscarded` and `SpecificationBuilder<T>` / `SpecificationBuilder<T, TResult>` constructors |
| `src/OpenSpecification/Builders/IncludableSpecificationBuilder.cs` | `IncludableSpecificationBuilder<T, TProperty>` and `IncludableSpecificationBuilder<T, TResult, TProperty>` constructors forwarding `isChainDiscarded` |
| `src/OpenSpecification/Builders/GroupedSpecificationBuilder.cs` | `GroupedSpecificationBuilder<T, TKey, TResult>`, `OrderedGroupedSpecificationBuilder<T, TKey, TResult>.IsChainDiscarded`, `GroupedResultSpecificationBuilder<T, TResult>`, and `OrderedGroupedResultSpecificationBuilder<T, TResult>.IsChainDiscarded` |
| `src/OpenSpecification/Builders/Builder_Include.cs` | `Include(..., bool condition)` and `ThenInclude(..., bool condition)` overloads |
| `src/OpenSpecification/Builders/Builder_Order.cs` | Entity `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending`, `AddOrderStart`, and `AddOrderContinuation` |
| `src/OpenSpecification/Builders/Builder_OrderResult.cs` | `OrderedResultSpecificationBuilder<T, TResult>` (`IsResultChainDiscarded`, base `isChainDiscarded: false`), `OrderByResult`, `OrderByResultDescending`, `ThenByResult`, `ThenByResultDescending`, `AddResultOrderStart`, and `AddResultOrderContinuation` |
| `src/OpenSpecification/Builders/Builder_GroupBy.cs` | 1-arg `GroupBy`, 2-arg `GroupBy` shorthand, `Having`, pre-select `OrderBy`/`ThenBy`/`Skip`/`Take`, `Select`, post-select `OrderBy`/`OrderByDescending`/`ThenBy`/`ThenByDescending`, `AddGroupedResultOrderStart`/`AddGroupedResultOrderContinuation`, and `StripOrderedResultBuilder` on `Distinct`/`Skip`/`Take`/`PostProcessingAction`/`EnableCache`/`WithCacheKey` |
| `src/OpenSpecification/Builders/Builder_Cache.cs` | `EnableCache(..., bool condition)` and `WithCacheKey(..., bool condition)` (no-op on `IsChainDiscarded`; fluent strip of `IOrderedResultSpecificationBuilder`) |
| `src/OpenSpecification/Builders/Builder_Where.cs`, `Builder_Distinct.cs`, `Builder_Paging.cs`, `Builder_PostProcessing.cs` | Fluent return of `ISpecificationBuilder<T, TResult>` stripping `IOrderedResultSpecificationBuilder` without mutating saved handles |
| `src/OpenSpecification/Specification.cs` | `Query` builder factory, `_resultOrderSteps` / `AddResultOrderStep`, and unused `[Obsolete] [ThreadStatic] IsChainDiscarded` compatibility field |
| `src/OpenSpecification/Evaluators/OrderEvaluator.cs` | Consumer of `OrderExpressions` sequence invariant |
| `src/OpenSpecification/Internals/GroupByPlan.cs` | `GroupingStagePlan<T, TKey, TResult>.Apply` consumer of `_orderSteps` and `_resultOrderSteps` sequence invariants |
| `src/OpenSpecification/Internals/ResultOrderPlan.cs` | `ResultOrderHelper.Apply` consumer of `_resultOrderSteps` sequence invariant |
| `src/OpenSpecification.EntityFrameworkCore/Evaluators/IncludeEvaluator.cs` | Consumer of `IncludeExpressions` sequence invariant |
| `src/OpenSpecification.EntityFramework6/Evaluators/IncludeEvaluator.cs` | Consumer of `IncludeExpressions` sequence invariant |

Before running, check whether covered code moved or changed since the sync commit:

```bash
git diff dbd07429354aa18081b295e0bb2249f04d7e0d87..HEAD -- \
  src/OpenSpecification/Specification.cs \
  src/OpenSpecification/Builders/SpecificationBuilder.cs \
  src/OpenSpecification/Builders/IncludableSpecificationBuilder.cs \
  src/OpenSpecification/Builders/GroupedSpecificationBuilder.cs \
  src/OpenSpecification/Builders/Builder_Include.cs \
  src/OpenSpecification/Builders/Builder_Order.cs \
  src/OpenSpecification/Builders/Builder_OrderResult.cs \
  src/OpenSpecification/Builders/Builder_GroupBy.cs \
  src/OpenSpecification/Builders/Builder_Cache.cs \
  src/OpenSpecification/Builders/Builder_Where.cs \
  src/OpenSpecification/Builders/Builder_Distinct.cs \
  src/OpenSpecification/Builders/Builder_Paging.cs \
  src/OpenSpecification/Builders/Builder_PostProcessing.cs \
  src/OpenSpecification/Evaluators/OrderEvaluator.cs \
  src/OpenSpecification/Internals/GroupByPlan.cs \
  src/OpenSpecification/Internals/ResultOrderPlan.cs \
  src/OpenSpecification.EntityFrameworkCore/Evaluators/IncludeEvaluator.cs \
  src/OpenSpecification.EntityFramework6/Evaluators/IncludeEvaluator.cs
```

## Run the check

Run through skillflow's `bin/sandbox` inside a skillflow run.

- **Full models (both `BuilderChains.tla` and `ResultOrderChains.tla`):**
  ```bash
  .agents/skills/formal-builder-chains/scripts/check full
  ```
- **Linear-only subsets (both `LinearChains.cfg` and `LinearResultOrderChains.cfg`):**
  ```bash
  .agents/skills/formal-builder-chains/scripts/check linear
  ```
- **Shared regression suite (full & linear TLC for both modules, 4 `/statechart` renders, CLI invalid-mode check, stage-entry & stage-persistence/monotonicity checks, and 31 sensitivity mutations — also run by `tests/check.sh`):**
  ```bash
  .agents/skills/formal-builder-chains/scripts/check regressions [--out DIR]
  ```

**Always read every TLA+ result with the `/statechart` skill**, pointing it at `spec/BuilderChains.tla` (`BuilderChains.cfg` or `LinearChains.cfg`, `BuilderChains.view.mjs`) and `spec/ResultOrderChains.tla` (`ResultOrderChains.cfg` or `LinearResultOrderChains.cfg`, `ResultOrderChains.view.mjs`). `/statechart` prints each broken invariant's shortest path in plain words and draws the statechart when the model fits its 500-state budget.

## Current status at sync commit `dbd0742`

- **`BuilderChains.tla` `full` (`BuilderChains.cfg`): PASSES** (490 distinct states, 15,134 transitions; `TypeOK`, `NoOrphanContinuation`, `NoSilentDrop`, and `NoDeadlock` all hold).
- **`BuilderChains.tla` `linear` (`LinearChains.cfg`): PASSES** (8 distinct states, 45 transitions; `TypeOK`, `NoOrphanContinuation`, `NoSilentDrop`, and `NoDeadlock` all hold).
- **`ResultOrderChains.tla` `full` (`ResultOrderChains.cfg`): PASSES** (297 distinct states, 8,652 transitions; `TypeOK`, `NoOrphanContinuation`, `NoSilentDrop`, and `NoDeadlock` all hold).
- **`ResultOrderChains.tla` `linear` (`LinearResultOrderChains.cfg`): PASSES** (9 distinct states, 53 transitions; `TypeOK`, `NoOrphanContinuation`, `NoSilentDrop`, and `NoDeadlock` all hold).

Keep all four invariants intact when updating either model; fix any violation in the C# code or by correcting a modeling mismatch against the C# code.

## Judging failures and updating the model

1. **Real bug vs. modeling error:** Replay every step of a counterexample in real C# against `Specification<T>` or `Specification<T, TResult>` (one C# call per TLA+ action). If the C# code exhibits the failure, it is a real bug; if a TLA+ step cannot happen in C#, fix the TLA+ spec so every action matches the real C# code one-to-one.
2. **Intended design change:** Update `spec/BuilderChains.tla` or `spec/ResultOrderChains.tla` directly from the new C# code, rerun `full`, `linear`, and `regressions` (and read results with `/statechart`), confirm sensitivity mutations make TLC fail, and update the matching `.view.mjs`, `scripts/regressions.py`, Coverage record, and sync commit here.

## Scope and limits

- **Verified:** All reachable sequences across entity `Include`/`ThenInclude`, entity `OrderBy`/`ThenBy`, 1-arg `GroupBy` stage entry, pre-select grouped `OrderBy`/`ThenBy`, `Having`/`Skip`/`Take` stage transitions (`BuilderChains.tla`: 490 distinct states, 15,134 transitions), entity ↔ `OrderByResult`/`ThenByResult` flag independence and fluent stripping, 1-arg `GroupBy -> Select` and 2-arg `GroupBy(key, resultSelector)` stage entry, post-select grouped `OrderBy`/`ThenBy` and `StripOrderedResultBuilder` stripping on `Distinct`/`Skip`/`Take`/`PostProcessingAction`/`EnableCache`/`WithCacheKey` (`ResultOrderChains.tla`: 297 distinct states, 8,652 transitions), branching, sibling chains, and async thread hops—both exact finite-state models within `/statechart`'s 500-state budget, with no step-depth bound needed. Independent handles on one specification also represent separate `Specification<T>` / `Specification<T, TResult>` instances because no discard state is stored statically.
- **Not covered:** `Include(string)` overloads (they do not touch `IsChainDiscarded`), `DuplicateOrderChainException` (entity, grouped, or result) for two active primary `OrderBy`/`OrderByResult` calls, `DuplicateGroupByException` thrown on a second `GroupBy` call on one specification, `GroupByHelper.Validate` and `ResultOrderHelper.ValidateNonGroupedProjection` checks (combining entity/group ordering with `Distinct` or post-projection ordering, or entity `Skip`/`Take` before `GroupBy`), `Specification<T>.Clone()`, expression-tree validation, and EF Core/EF6 SQL translation (covered by `verify-specification`).
