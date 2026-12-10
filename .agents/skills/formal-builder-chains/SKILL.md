---
name: formal-builder-chains
description: Formally checks OpenSpecification's per-builder chain-discarding state machines (IsChainDiscarded) with TLA+ for entity, grouped, and v11 staged post-projection ordering builders. Use when editing SpecificationBuilder.cs, IncludableSpecificationBuilder.cs, ProjectedSpecificationBuilder.cs, GroupedSpecificationBuilder.cs, Builder_Include.cs, Builder_Order.cs, Builder_Select.cs, Builder_OrderResult.cs, Builder_GroupBy.cs, Builder_Distinct.cs, Builder_Paging.cs, Builder_PostProcessing.cs, Specification.cs's Query/_resultOrderSteps, or evaluators/plans consuming IncludeExpressions, OrderExpressions, GroupingStagePlan._orderSteps, or ResultOrderSteps.
---

# Formal verification: specification builder chains (`IsChainDiscarded`)

Verifies the immutable per-builder chain-discarding state machines across two TLA+ modules (each within `/statechart`'s 500-state budget):

- **`spec/BuilderChains.tla`:** entity `Include`/`ThenInclude`, entity `OrderBy`/`ThenBy`, pre-select grouped `OrderBy`/`ThenBy`, `Having`/`Skip`/`Take` stage transitions, fluent handoffs (including `GroupBy`), handle branching, sibling grouped chains, and async thread hops.
- **`spec/ResultOrderChains.tla`:** staged `Select`/`SelectMany` entry (`IProjectedSpecificationBuilder`), post-projection `OrderedProjectedSpecificationBuilder.IsChainDiscarded` (`OrderBy`/`ThenBy`), `StripOrderedProjectedBuilder` stripping (`Distinct`/`Skip`/`Take`/`PostProcessingAction`), isolation from entity `SpecificationBuilder.IsChainDiscarded`, 1-arg `GroupBy(key) -> Select` and 2-arg `GroupBy(key, resultSelector)` stage entry, post-select `OrderedGroupedResultSpecificationBuilder.IsChainDiscarded` (`OrderBy`/`ThenBy`), `StripOrderedResultBuilder` stripping (`Distinct`/`Skip`/`Take`/`PostProcessingAction`), branching, sibling chains, and async thread hops.

## Properties verified

1. **`NoOrphanContinuation`:** A `ThenInclude`, entity `ThenBy`/`ThenByDescending`, pre-select grouped `ThenBy`/`ThenByDescending`, post-projection `ThenBy`/`ThenByDescending`, or post-select grouped `ThenBy`/`ThenByDescending` is never added to a specification after its own chain's root (`Include` or `OrderBy`) or an earlier step was discarded (`condition: false`).
   - *Harm when broken:* Downstream evaluators receive an orphan continuation—`OrderEvaluator`, `GroupingStagePlan.Apply`, and `ResultOrderHelper.Apply` throw `ArgumentException` (`LeadingThenBy`) when no primary step precedes it (or attach it to a sibling primary chain), and EF Core `IncludeEvaluator` fails on invalid `IIncludableQueryable` conversion.
2. **`NoSilentDrop`:** Calling `ThenInclude(..., true)` or `ThenBy(..., true)` (entity, pre-select grouped, post-projection, or post-select grouped) on an active chain always emits that continuation—never silently drops it because of another chain, stage handoff (`Select`/`SelectMany`/`GroupBy`), handle branching, sibling chains, `Having`/`Skip`/`Take`/`Distinct`/`PostProcessingAction` stripping, or a thread switch.
   - *Harm when broken:* Queries silently omit requested `ThenInclude` navigations or secondary `ThenBy` sorting with no error.

## Coverage record

**Sync commit:** `b2e9a549d5a91a331f26a89059af315973b30245`

#136 (b2e9a54) changed covered files without changing chain discarding: `Specification.cs` gained `Describe()` and type-named Skip/Take errors, `Builder_GroupBy.cs` passes the specification to the group `SetSkip`/`SetTake` for type-named errors, `GroupByPlan.cs` and `ResultOrderPlan.cs` pass the specification into `Apply` so their existing `DuplicateOrderChainException` throws name it, and `OrderEvaluator.cs` throws `ArgumentException` for a leading `ThenBy` instead of passing null to `ThenBy`. How steps are added and discarded, and the order they are applied in, are unchanged, and `check regressions` passed at 4d8569f.

#182 changed covered files without changing chain discarding: `Specification.cs` separated post-projection `ResultSkip`/`ResultTake` (`SetResultSkip`/`SetResultTake`) from entity `Skip`/`Take`, added negative-count `ArgumentOutOfRangeException` checks on `SetSkip`/`SetTake`/`SetResultSkip`/`SetResultTake` and `GroupingStagePlan.SetSkip`/`SetTake` (when `condition: true`), updated `Describe()` to emit entity `Skip`/`Take` before `Select`/`SelectMany` and `ResultSkip`/`ResultTake` after `ResultOrderBy`, and updated `ResultOrderHelper` to read `ResultOrderExpressions` once via `GetSteps` and reject entity `Skip`/`Take` combined with `Distinct`, post-projection `OrderBy`, or post-projection `Skip`/`Take`. `Builder_Paging.cs` and `Builder_GroupBy.cs` still strip ordered projected/grouped builders via `StripOrderedProjectedBuilder`/`StripOrderedResultBuilder` (including when `condition: false`), so all per-builder `IsChainDiscarded` transitions and step-order invariants are unchanged, and `check regressions` (all 60 checks) passed.

#171 changed covered files (`Specification.cs`, `OrderEvaluator.cs`, `ResultOrderPlan.cs`, `GroupByPlan.cs`, `IncludeEvaluator.cs`) without changing chain discarding: consolidated `TryGetOwn*` (`IsExactBuiltInType || ReferenceEquals`) checks on `Specification<T>` / `Specification<T, TResult>` so evaluators, validators, `ResultOrderHelper.HasEntityOrdering`, and `Describe()` honor explicit `ISpecification<T>` / `ISpecification<T, TResult>` re-implementations while preserving `OneOrMany` builder storage, and consolidated `GroupByHelper.ValidateAndGetResultOrderSteps` so `ResultOrderExpressions` is read once per evaluation. How builder steps are added, discarded, and ordered is unchanged, and `check regressions` (all 60 checks) passed.

#172 changed covered consumer files (`OrderEvaluator.cs`, `ResultOrderPlan.cs`, `GroupByPlan.cs`, `Specification.cs`) without changing builder chain discarding: `OrderEvaluator` (single-step own-storage fast path), `ResultOrderHelper.Apply` (single-step and multi-step, `IQueryable` and `IEnumerable`), and `GroupingStagePlan.Apply` (single-step and multi-step, `IQueryable` and `IEnumerable`) now throw `SpecificationErrors.LeadingThenBy` (`ArgumentException`, `ParamName == "specification"`) when a `ThenBy`/`ThenByDescending` step has no preceding primary `OrderBy`/`OrderByDescending`, `ResultOrderHelper.HasOrdering` and `GroupingStagePlan.HasOrdering` check non-empty step presence instead of `HasPrimary` so `ThenBy`-only custom/re-implemented sequences are not masked, and unused `Specification<T, TResult>.HasResultOrdering` was removed. How builder steps are added, discarded, and ordered is unchanged, and `check regressions` (all 60 checks) passed.

#184 changed covered files (`Specification.cs`, `Builder_Include.cs`, `Builder_Order.cs`, `Builder_Distinct.cs`, `Builder_Paging.cs`, `Builder_PostProcessing.cs`, `IncludeEvaluator.cs`) without changing builder chain discarding: `IncludeEvaluator.Instance` changed from a mutable static field to a read-only `{ get; }` property, `Specification<T>` gained `HasItems`/`TryGetItem` and non-allocating `Describe()` `Items` inspection plus `DescribeCustom` for `ISpecification<T>.Describe()`, and entity builder extension methods gained unconditional `ArgumentNullException.ThrowIfNull(builder)` guards (plus `ArgumentException.ThrowIfNullOrWhiteSpace` on `Include(string)` when `condition` is `true`). How builder steps are added, discarded, and ordered is unchanged, and `check regressions` (all 60 checks) passed.

#218 changed covered files (`Specification.cs`, `Builder_PostProcessing.cs`, `Builder_GroupBy.cs`, `OrderEvaluator.cs`, `GroupByPlan.cs`, `ResultOrderPlan.cs`, `IncludeEvaluator.cs`) without changing builder chain discarding: `Builder_PostProcessing.cs` and `Builder_GroupBy.cs`'s `PostProcessingAction` overloads added unconditional `ArgumentNullException.ThrowIfNull(filter)` before setting `PostProcessingAction` and calling `StripOrderedProjectedBuilder`/`StripOrderedResultBuilder`, `Specification.cs` updated `DescribeProjection` (removing the early `return` after `GroupByPlan.Describe` and reporting explicit `ISpecification<T, TResult>.IsGrouped => true`), `CopyState`/`CopyResultPagingFrom` (honoring explicit `ISpecification` re-implementations on subclasses), and `TryGetItem` (`found is not null`), `GroupByPlan.cs` added `ResultOrderHelper.HasResultPaging` rejection in `ValidateBeforeResultOrder` and replaced bare `new SelectorNotFoundException()` throws with `SpecificationErrors.SelectorNotFound(specification)`, and `OrderEvaluator.cs`, `ResultOrderPlan.cs`, and `IncludeEvaluator.cs` added null-collection fallback guards. How builder steps are added, discarded, and ordered is unchanged, and `check regressions` (all 60 checks) passed.

Move the sync commit forward only after confirming that `spec/BuilderChains.tla` and `spec/ResultOrderChains.tla` still describe every file below at the new commit (run `/maintain-formal-verification-skill` after changes that skipped this skill).

| File | Covered members |
|---|---|
| `src/OpenSpecification/Builders/SpecificationBuilder.cs` | Immutable `internal bool IsChainDiscarded` and `SpecificationBuilder<T>` / `SpecificationBuilder<T, TResult>` constructors |
| `src/OpenSpecification/Builders/IncludableSpecificationBuilder.cs` | `IncludableSpecificationBuilder<T, TProperty>` and `IncludableSpecificationBuilder<T, TResult, TProperty>` constructors forwarding `isChainDiscarded` |
| `src/OpenSpecification/Builders/ProjectedSpecificationBuilder.cs` | `ProjectedSpecificationBuilder<T, TResult>` and `OrderedProjectedSpecificationBuilder<T, TResult>.IsChainDiscarded` |
| `src/OpenSpecification/Builders/GroupedSpecificationBuilder.cs` | `GroupedSpecificationBuilder<T, TKey, TResult>`, `OrderedGroupedSpecificationBuilder<T, TKey, TResult>.IsChainDiscarded`, `GroupedResultSpecificationBuilder<T, TResult>`, and `OrderedGroupedResultSpecificationBuilder<T, TResult>.IsChainDiscarded` |
| `src/OpenSpecification/Builders/Builder_Include.cs` | `Include(..., bool condition)` and `ThenInclude(..., bool condition)` overloads |
| `src/OpenSpecification/Builders/Builder_Order.cs` | Entity `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending`, `AddOrderStart`, and `AddOrderContinuation` |
| `src/OpenSpecification/Builders/Builder_Select.cs` | `Select`, `SelectMany` stage entry returning `IProjectedSpecificationBuilder<T, TResult>`, and `StripOrderedProjectedBuilder` |
| `src/OpenSpecification/Builders/Builder_OrderResult.cs` | Post-projection `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending`, `AddProjectedOrderStart`, and `AddProjectedOrderContinuation` |
| `src/OpenSpecification/Builders/Builder_Distinct.cs`, `Builder_Paging.cs`, `Builder_PostProcessing.cs` | `StripOrderedProjectedBuilder` on `IProjectedSpecificationBuilder<T, TResult>` `Distinct`/`Skip`/`Take`/`PostProcessingAction` without mutating saved handles |
| `src/OpenSpecification/Builders/Builder_GroupBy.cs` | 1-arg `GroupBy`, 2-arg `GroupBy` shorthand, `Having`, pre-select `OrderBy`/`ThenBy`/`Skip`/`Take`, `Select`, post-select `OrderBy`/`OrderByDescending`/`ThenBy`/`ThenByDescending`, `AddGroupedResultOrderStart`/`AddGroupedResultOrderContinuation`, and `StripOrderedResultBuilder` on `Distinct`/`Skip`/`Take`/`PostProcessingAction` |
| `src/OpenSpecification/Specification.cs` | `Query` builder factory, and `_resultOrderSteps` (`OneOrMany<OrderExpressionInfo<TResult>>`) / `AddResultOrderStep`, which appends one step per emitted post-projection or post-select `OrderBy`/`ThenBy` |
| `src/OpenSpecification/Evaluators/OrderEvaluator.cs` | Consumer of `OrderExpressions` sequence invariant |
| `src/OpenSpecification/Internals/GroupByPlan.cs` | `GroupingStagePlan<T, TKey, TResult>.Apply` consumer of `_orderSteps` and `_resultOrderSteps` sequence invariants |
| `src/OpenSpecification/Internals/ResultOrderPlan.cs` | `ResultOrderHelper.GetSteps` / `Apply` consumer of `_resultOrderSteps` sequence invariant (`GetSteps` returns the builder's own steps unless `ResultOrderExpressions` is re-implemented) |
| `src/OpenSpecification.EntityFrameworkCore/Evaluators/IncludeEvaluator.cs` | Consumer of `IncludeExpressions` sequence invariant |

Before running, check whether covered code moved or changed since the sync commit:

```bash
git diff b2e9a549d5a91a331f26a89059af315973b30245..HEAD -- \
  src/OpenSpecification/Specification.cs \
  src/OpenSpecification/Builders/SpecificationBuilder.cs \
  src/OpenSpecification/Builders/IncludableSpecificationBuilder.cs \
  src/OpenSpecification/Builders/ProjectedSpecificationBuilder.cs \
  src/OpenSpecification/Builders/GroupedSpecificationBuilder.cs \
  src/OpenSpecification/Builders/Builder_Include.cs \
  src/OpenSpecification/Builders/Builder_Order.cs \
  src/OpenSpecification/Builders/Builder_Select.cs \
  src/OpenSpecification/Builders/Builder_OrderResult.cs \
  src/OpenSpecification/Builders/Builder_Distinct.cs \
  src/OpenSpecification/Builders/Builder_Paging.cs \
  src/OpenSpecification/Builders/Builder_PostProcessing.cs \
  src/OpenSpecification/Builders/Builder_GroupBy.cs \
  src/OpenSpecification/Evaluators/OrderEvaluator.cs \
  src/OpenSpecification/Internals/GroupByPlan.cs \
  src/OpenSpecification/Internals/ResultOrderPlan.cs \
  src/OpenSpecification.EntityFrameworkCore/Evaluators/IncludeEvaluator.cs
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

## Current status at sync commit `b2e9a54`

- **`BuilderChains.tla` `full` (`BuilderChains.cfg`): PASSES** (490 distinct states, 14,154 transitions; `TypeOK`, `NoOrphanContinuation`, `NoSilentDrop`, and `NoDeadlock` all hold).
- **`BuilderChains.tla` `linear` (`LinearChains.cfg`): PASSES** (8 distinct states, 45 transitions; `TypeOK`, `NoOrphanContinuation`, `NoSilentDrop`, and `NoDeadlock` all hold).
- **`ResultOrderChains.tla` `full` (`ResultOrderChains.cfg`): PASSES** (330 distinct states, 8,528 transitions; `TypeOK`, `NoOrphanContinuation`, `NoSilentDrop`, and `NoDeadlock` all hold).
- **`ResultOrderChains.tla` `linear` (`LinearResultOrderChains.cfg`): PASSES** (10 distinct states, 44 transitions; `TypeOK`, `NoOrphanContinuation`, `NoSilentDrop`, and `NoDeadlock` all hold).

Keep all four invariants intact when updating either model; fix any violation in the C# code or by correcting a modeling mismatch against the C# code.

## Judging failures and updating the model

1. **Real bug vs. modeling error:** Replay every step of a counterexample in real C# against `Specification<T>` or `Specification<T, TResult>` (one C# call per TLA+ action). If the C# code exhibits the failure, it is a real bug; if a TLA+ step cannot happen in C#, fix the TLA+ spec so every action matches the real C# code one-to-one.
2. **Intended design change:** Update `spec/BuilderChains.tla` or `spec/ResultOrderChains.tla` directly from the new C# code, rerun `full`, `linear`, and `regressions` (and read results with `/statechart`), confirm sensitivity mutations make TLC fail, and update the matching `.view.mjs`, `scripts/regressions.py`, Coverage record, and sync commit here.

## Scope and limits

- **Verified:** All reachable sequences across entity `Include`/`ThenInclude`, entity `OrderBy`/`ThenBy`, 1-arg `GroupBy` stage entry, pre-select grouped `OrderBy`/`ThenBy`, `Having`/`Skip`/`Take` stage transitions (`BuilderChains.tla`: 490 distinct states, 14,154 transitions), staged `Select`/`SelectMany` entry and post-projection `OrderBy`/`ThenBy` with `StripOrderedProjectedBuilder` stripping (`Distinct`/`Skip`/`Take`/`PostProcessingAction`), entity ↔ projected flag independence, 1-arg `GroupBy -> Select` and 2-arg `GroupBy(key, resultSelector)` stage entry, post-select grouped `OrderBy`/`ThenBy` and `StripOrderedResultBuilder` stripping on `Distinct`/`Skip`/`Take`/`PostProcessingAction` (`ResultOrderChains.tla`: 330 distinct states, 8,528 transitions), branching, sibling chains, and async thread hops—both exact finite-state models within `/statechart`'s 500-state budget, with no step-depth bound needed. Independent handles on one specification also represent separate `Specification<T>` / `Specification<T, TResult>` instances because no discard state is stored statically.
- **Not covered:** hand-written `ISpecification<T, TResult>.ResultOrderExpressions`, and explicit re-implementations of it on `Specification<T, TResult>` subclasses, which bypass the builders, so neither property applies to them (`ResultOrderHelper.Apply` throws `ArgumentException` (`LeadingThenBy`) on a leading `ThenBy`/`ThenByDescending` and `DuplicateOrderChainException` on a second primary step); `Specification<T, TResult>.ResultOrderExpressions`'s cached sequence, which `AddResultOrderStep` and `SetResultOrderSteps` reset (the models abstract storage, so a missing reset, which leaves an interface reader one step short after a read between `OrderBy` and `ThenBy`, is outside them); the `IsGrouped` guard in `GroupByHelper.GetPlan`; `Include(string)` overloads (they do not touch `IsChainDiscarded`), `DuplicateOrderChainException` (entity, grouped, or post-projection) for two active primary `OrderBy` calls, `DuplicateGroupByException` thrown on a second `GroupBy` call on one specification, `GroupByHelper.Validate` and `ResultOrderHelper.ValidateNonGroupedProjection` checks (combining entity/group ordering with `Distinct` or post-projection ordering, or entity `Skip`/`Take` before `GroupBy`), `Specification<T>.Clone()`, expression-tree validation, and EF Core SQL translation (covered by `verify-specification`).
