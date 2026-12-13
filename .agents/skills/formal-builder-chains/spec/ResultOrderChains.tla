---- MODULE ResultOrderChains ----
\* Companion formal model of OpenSpecification's v11 post-projection ordering chain-discarding
\* state machines (extending BuilderChains.tla without exceeding /statechart's 500-state budget):
\*   - src/OpenSpecification/Builders/SpecificationBuilder.cs (entity IsChainDiscarded)
\*   - src/OpenSpecification/Builders/Builder_Order.cs (entity OrderBy / ThenBy)
\*   - src/OpenSpecification/Builders/ProjectedSpecificationBuilder.cs (ProjectedSpecificationBuilder & OrderedProjectedSpecificationBuilder.IsChainDiscarded)
\*   - src/OpenSpecification/Builders/Builder_Select.cs (Select / SelectMany stage entry & StripOrderedProjectedBuilder)
\*   - src/OpenSpecification/Builders/Builder_OrderResult.cs (post-projection OrderBy / ThenBy on IProjectedSpecificationBuilder / IOrderedProjectedSpecificationBuilder)
\*   - src/OpenSpecification/Builders/Builder_Distinct.cs, Builder_Paging.cs, Builder_PostProcessing.cs
\*     (StripOrderedProjectedBuilder on IProjectedSpecificationBuilder)
\*   - src/OpenSpecification/Builders/GroupedSpecificationBuilder.cs (GroupedResultSpecificationBuilder & OrderedGroupedResultSpecificationBuilder.IsChainDiscarded)
\*   - src/OpenSpecification/Builders/Builder_GroupBy.cs (1-arg GroupBy -> Select, 2-arg GroupBy, post-select OrderBy / ThenBy, StripOrderedResultBuilder)
\*   - src/OpenSpecification/Specification.cs (Query factory, _resultOrderSteps / AddResultOrderStep:
\*     one OrderExpressionInfo<TResult> appended per emitted OrderBy / ThenBy)
\*   - src/OpenSpecification/Internals/ResultOrderPlan.cs (ResultOrderHelper.GetSteps reads the builder's
\*     _resultOrderSteps. Custom Specifications bypass the builders and are outside this model.)
\*   - src/OpenSpecification/Internals/OrderChain.cs (applies steps in the recorded order)
\*   - src/OpenSpecification/Internals/GroupByPlan.cs (consumer of _resultOrderSteps in grouped Apply)
\*
\* Sync commit: 75334aafe389ca650339c36763ddd2dee1d9f45d
\*
\* Models:
\* 1. Staged projection entry via Select / SelectMany (projStage: "none" -> "projected"), including
\*    fluent handoff from entity OrderBy/Include (ent.Select / ent.SelectMany), isolating entity
\*    SpecificationBuilder.IsChainDiscarded from OrderedProjectedSpecificationBuilder.IsChainDiscarded.
\* 2. Post-projection OrderedProjectedSpecificationBuilder.IsChainDiscarded (projOrd/projOrdBranch),
\*    including branching, sibling chains, and StripOrderedProjectedBuilder on Distinct, Skip, Take,
\*    and PostProcessingAction.
\* 3. Two ways to enter IGroupedResultSpecificationBuilder: 1-arg GroupBy(key) -> Select(r),
\*    and 2-arg GroupBy(key, r) shorthand.
\* 4. Post-select OrderedGroupedResultSpecificationBuilder.IsChainDiscarded (grpResOrd/grpResOrdBranch),
\*    including branching, sibling chains, and StripOrderedResultBuilder on Distinct, Skip, Take,
\*    and PostProcessingAction.
\* 5. Async thread hops leaving every immutable per-builder discard flag unchanged.

EXTENDS Naturals

VARIABLES
    entState,              \* Ground truth of entity OrderBy/Include handle: "none" | "active" | "discarded"
    entFlag,               \* Entity SpecificationBuilder.IsChainDiscarded
    projStage,             \* Projected builder stage: "none" | "projected"
    projOrdState,          \* Ground truth of primary post-projection OrderBy handle: "none" | "active" | "discarded"
    projOrdFlag,           \* Primary OrderedProjectedSpecificationBuilder.IsChainDiscarded
    projOrdBranchState,    \* Ground truth of branched/sibling post-projection OrderBy handle
    projOrdBranchFlag,     \* Branched/sibling OrderedProjectedSpecificationBuilder.IsChainDiscarded
    grpStage,              \* Grouped builder stage: "none" | "grouped" | "selected"
    grpResOrdState,        \* Ground truth of primary post-select grouped OrderBy handle
    grpResOrdFlag,         \* Primary OrderedGroupedResultSpecificationBuilder.IsChainDiscarded
    grpResOrdBranchState,  \* Ground truth of branched/sibling post-select grouped OrderBy handle
    grpResOrdBranchFlag,   \* Branched/sibling OrderedGroupedResultSpecificationBuilder.IsChainDiscarded
    orphanEmitted,         \* TRUE if entity / projected / grouped post-select ThenBy emitted on discarded chain
    activeDropped          \* TRUE if entity / projected / grouped post-select ThenBy(true) dropped on active chain

vars == <<entState, entFlag,
          projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
          grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
          orphanEmitted, activeDropped>>

Init ==
    /\ entState = "none"
    /\ entFlag = FALSE
    /\ projStage = "none"
    /\ projOrdState = "none"
    /\ projOrdFlag = FALSE
    /\ projOrdBranchState = "none"
    /\ projOrdBranchFlag = FALSE
    /\ grpStage = "none"
    /\ grpResOrdState = "none"
    /\ grpResOrdFlag = FALSE
    /\ grpResOrdBranchState = "none"
    /\ grpResOrdBranchFlag = FALSE
    /\ orphanEmitted = FALSE
    /\ activeDropped = FALSE

\* ---- Entity builder (IsChainDiscarded) ----

\* Query.OrderBy / OrderByDescending(expr, condition: true) — Builder_Order.cs:243-250
EntityOrderByTrue ==
    /\ entState' = "active"
    /\ entFlag' = FALSE
    /\ UNCHANGED <<projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Query.OrderBy / OrderByDescending(expr, condition: false) — Builder_Order.cs:252
EntityOrderByFalse ==
    /\ entState' = "discarded"
    /\ entFlag' = TRUE
    /\ UNCHANGED <<projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* ent = ent.ThenBy / ThenByDescending(expr, condition: true) — Builder_Order.cs:279-287
EntityThenByTrue ==
    /\ entState \in {"active", "discarded"}
    /\ LET isDiscarded == entFlag
           emitted == ~isDiscarded IN
       /\ entFlag' = entFlag
       /\ orphanEmitted' = (orphanEmitted \/ (entState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (entState = "active" /\ ~emitted))
    /\ UNCHANGED <<entState, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag>>

\* ent = ent.ThenBy / ThenByDescending(expr, condition: false) — Builder_Order.cs:279-287
EntityThenByFalse ==
    /\ entState \in {"active", "discarded"}
    /\ entState' = "discarded"
    /\ entFlag' = IF entFlag THEN entFlag ELSE TRUE
    /\ UNCHANGED <<projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* ---- Staged Select / SelectMany entry & post-projection ordering (OrderedProjectedSpecificationBuilder) ----

\* Query.Select(selector) / Query.SelectMany(selector) — Builder_Select.cs:14-43
\* Enters "projected" stage (IProjectedSpecificationBuilder). Monotonic in full mode so calling Select
\* on another handle/spec leaves already-projected handles intact while letting clobber mutations fire.
SelectOrSelectMany ==
    /\ projStage' = "projected"
    /\ UNCHANGED <<entState, entFlag, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Fluent handoff: ent.Select(selector) / ent.SelectMany(selector) — Builder_Select.cs:14-43
\* Allocates a fresh ProjectedSpecificationBuilder, ignoring entFlag and leaving ent untouched.
SelectFromEntity ==
    /\ entState \in {"active", "discarded"}
    /\ projStage' = "projected"
    /\ UNCHANGED <<entState, entFlag, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* proj.OrderBy / OrderByDescending(expr, condition: true) — Builder_OrderResult.cs:133-149
\* Always allocates new OrderedProjectedSpecificationBuilder(spec, isChainDiscarded: false).
ProjectedOrderByTrue ==
    /\ projStage = "projected"
    /\ projOrdState' = "active"
    /\ projOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* proj.OrderBy / OrderByDescending(expr, condition: false) — Builder_OrderResult.cs:133-149
\* Always allocates new OrderedProjectedSpecificationBuilder(spec, isChainDiscarded: true).
ProjectedOrderByFalse ==
    /\ projStage = "projected"
    /\ projOrdState' = "discarded"
    /\ projOrdFlag' = TRUE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* projOrd = projOrd.ThenBy / ThenByDescending(expr, condition: true) — Builder_OrderResult.cs:151-170
ProjectedThenByTrue ==
    /\ projOrdState \in {"active", "discarded"}
    /\ LET isDiscarded == projOrdFlag
           emitted == ~isDiscarded IN
       /\ projOrdFlag' = projOrdFlag
       /\ orphanEmitted' = (orphanEmitted \/ (projOrdState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (projOrdState = "active" /\ ~emitted))
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag>>

\* projOrd = projOrd.ThenBy / ThenByDescending(expr, condition: false) — Builder_OrderResult.cs:151-170
ProjectedThenByFalse ==
    /\ projOrdState \in {"active", "discarded"}
    /\ projOrdState' = "discarded"
    /\ projOrdFlag' = IF projOrdFlag THEN projOrdFlag ELSE TRUE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Branch from saved handle: projOrdBranch = projOrd.ThenBy(expr, condition: true)
\* Returns projOrd unchanged; projOrd's immutable IsChainDiscarded is untouched.
BranchProjectedThenByTrue ==
    /\ projOrdState \in {"active", "discarded"}
    /\ LET isDiscarded == projOrdFlag
           emitted == ~isDiscarded IN
       /\ projOrdBranchState' = projOrdState
       /\ projOrdBranchFlag' = projOrdFlag
       /\ orphanEmitted' = (orphanEmitted \/ (projOrdState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (projOrdState = "active" /\ ~emitted))
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag>>

\* Branch from saved handle: projOrdBranch = projOrd.ThenBy(expr, condition: false)
\* Allocates a fresh discarded OrderedProjectedSpecificationBuilder when projOrd is active; projOrd is untouched.
BranchProjectedThenByFalse ==
    /\ projOrdState \in {"active", "discarded"}
    /\ projOrdBranchState' = "discarded"
    /\ projOrdBranchFlag' = IF projOrdFlag THEN projOrdFlag ELSE TRUE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Sibling projected order chain: projOrdBranch = proj.OrderBy(..., true) or projOrd.OrderBy(..., true)
\* Always allocates a fresh OrderedProjectedSpecificationBuilder; saved projOrd is untouched.
SiblingProjectedOrderByTrue ==
    /\ projStage = "projected"
    /\ projOrdState \in {"active", "discarded"}
    /\ projOrdBranchState' = "active"
    /\ projOrdBranchFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Sibling projected order chain: projOrdBranch = proj.OrderBy(..., false) or projOrd.OrderBy(..., false)
SiblingProjectedOrderByFalse ==
    /\ projStage = "projected"
    /\ projOrdState \in {"active", "discarded"}
    /\ projOrdBranchState' = "discarded"
    /\ projOrdBranchFlag' = TRUE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* projOrdBranch = projOrdBranch.ThenBy / ThenByDescending(expr, condition: true)
ContinueProjOrdBranchTrue ==
    /\ projOrdBranchState \in {"active", "discarded"}
    /\ LET isDiscarded == projOrdBranchFlag
           emitted == ~isDiscarded IN
       /\ projOrdBranchFlag' = projOrdBranchFlag
       /\ orphanEmitted' = (orphanEmitted \/ (projOrdBranchState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (projOrdBranchState = "active" /\ ~emitted))
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag>>

\* projOrdBranch = projOrdBranch.ThenBy / ThenByDescending(expr, condition: false)
ContinueProjOrdBranchFalse ==
    /\ projOrdBranchState \in {"active", "discarded"}
    /\ projOrdBranchState' = "discarded"
    /\ projOrdBranchFlag' = IF projOrdBranchFlag THEN projOrdBranchFlag ELSE TRUE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Builder stripping on primary handle: var p = projOrd.Distinct / Skip / Take /
\* PostProcessingAction(...) — Builder_Select.cs:StripOrderedProjectedBuilder.
\* Allocates a fresh ProjectedSpecificationBuilder, retiring the primary ordered handle while
\* staying in projStage = "projected" and leaving saved projOrdBranch and entity handles untouched.
StripProjectedOrderPrimary ==
    /\ projOrdState \in {"active", "discarded"}
    /\ projOrdState' = "none"
    /\ projOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Builder stripping on branched/sibling handle while leaving saved projOrd untouched.
StripProjectedOrderBranch ==
    /\ projOrdBranchState \in {"active", "discarded"}
    /\ projOrdBranchState' = "none"
    /\ projOrdBranchFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Calling Distinct/Skip/Take/PostProcessingAction on a saved
\* IOrderedProjectedSpecificationBuilder without overwriting it leaves its immutable IsChainDiscarded untouched.
StripProjectedOrderKeepSaved ==
    /\ ~(projOrdState = "none" /\ projOrdBranchState = "none")
    /\ UNCHANGED vars

\* ---- Grouped stage entry & post-select grouped result ordering (OrderedGroupedResultSpecificationBuilder) ----

\* 1-arg Query.GroupBy(key) — Builder_GroupBy.cs:16-31
\* Enters "grouped" stage (IGroupedSpecificationBuilder). Monotonic in full mode so calling GroupBy
\* on another spec leaves already-selected handles intact while still letting clobber mutations fire.
GroupBy1Arg ==
    /\ grpStage' = IF grpStage = "none" THEN "grouped" ELSE grpStage
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Fluent handoff: ent.GroupBy(key) — Builder_GroupBy.cs:16-31
GroupBy1ArgFromEntity ==
    /\ entState \in {"active", "discarded"}
    /\ grpStage' = IF grpStage = "none" THEN "grouped" ELSE grpStage
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* grp.Select(selector) — Builder_GroupBy.cs:344-354
\* Transitions IGroupedSpecificationBuilder ("grouped") -> IGroupedResultSpecificationBuilder ("selected").
\* Enabled only when 1-arg GroupBy has supplied a pre-select grouped handle (never after 2-arg GroupBy alone).
GroupSelect ==
    /\ grpStage = "grouped"
    /\ grpStage' = "selected"
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* 2-arg shorthand Query.GroupBy(key, resultSelector) — Builder_GroupBy.cs:45-65
\* Enters IGroupedResultSpecificationBuilder ("selected") directly in a single call.
GroupBy2Arg ==
    /\ grpStage' = "selected"
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Fluent handoff: ent.GroupBy(key, resultSelector) — Builder_GroupBy.cs:45-65
GroupBy2ArgFromEntity ==
    /\ entState \in {"active", "discarded"}
    /\ grpStage' = "selected"
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* grpRes.OrderBy / OrderByDescending(expr, condition: true) — Builder_GroupBy.cs:470-522, 588-604
\* Allocates new OrderedGroupedResultSpecificationBuilder(spec, isChainDiscarded: false).
GroupedResultOrderByTrue ==
    /\ grpStage = "selected"
    /\ grpResOrdState' = "active"
    /\ grpResOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdBranchState, grpResOrdBranchFlag, orphanEmitted, activeDropped>>

\* grpRes.OrderBy / OrderByDescending(expr, condition: false) — Builder_GroupBy.cs:470-522, 588-604
\* Allocates new OrderedGroupedResultSpecificationBuilder(spec, isChainDiscarded: true).
GroupedResultOrderByFalse ==
    /\ grpStage = "selected"
    /\ grpResOrdState' = "discarded"
    /\ grpResOrdFlag' = TRUE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdBranchState, grpResOrdBranchFlag, orphanEmitted, activeDropped>>

\* grpResOrd = grpResOrd.ThenBy / ThenByDescending(expr, condition: true) — Builder_GroupBy.cs:534-586, 606-625
GroupedResultThenByTrue ==
    /\ grpResOrdState \in {"active", "discarded"}
    /\ LET isDiscarded == grpResOrdFlag
           emitted == ~isDiscarded IN
       /\ grpResOrdFlag' = grpResOrdFlag
       /\ orphanEmitted' = (orphanEmitted \/ (grpResOrdState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (grpResOrdState = "active" /\ ~emitted))
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdBranchState, grpResOrdBranchFlag>>

\* grpResOrd = grpResOrd.ThenBy / ThenByDescending(expr, condition: false) — Builder_GroupBy.cs:606-625
GroupedResultThenByFalse ==
    /\ grpResOrdState \in {"active", "discarded"}
    /\ grpResOrdState' = "discarded"
    /\ grpResOrdFlag' = IF grpResOrdFlag THEN grpResOrdFlag ELSE TRUE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdBranchState, grpResOrdBranchFlag, orphanEmitted, activeDropped>>

\* Branch from saved handle: grpResOrdBranch = grpResOrd.ThenBy(expr, condition: true)
BranchGroupedResultThenByTrue ==
    /\ grpResOrdState \in {"active", "discarded"}
    /\ LET isDiscarded == grpResOrdFlag
           emitted == ~isDiscarded IN
       /\ grpResOrdBranchState' = grpResOrdState
       /\ grpResOrdBranchFlag' = grpResOrdFlag
       /\ orphanEmitted' = (orphanEmitted \/ (grpResOrdState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (grpResOrdState = "active" /\ ~emitted))
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag>>

\* Branch from saved handle: grpResOrdBranch = grpResOrd.ThenBy(expr, condition: false)
BranchGroupedResultThenByFalse ==
    /\ grpResOrdState \in {"active", "discarded"}
    /\ grpResOrdBranchState' = "discarded"
    /\ grpResOrdBranchFlag' = IF grpResOrdFlag THEN grpResOrdFlag ELSE TRUE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, orphanEmitted, activeDropped>>

\* Sibling post-select grouped chain: grpResOrdBranch = grpRes.OrderBy(..., true) or grpResOrd.OrderBy(..., true)
SiblingGroupedResultOrderByTrue ==
    /\ grpStage = "selected"
    /\ grpResOrdState \in {"active", "discarded"}
    /\ grpResOrdBranchState' = "active"
    /\ grpResOrdBranchFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, orphanEmitted, activeDropped>>

\* Sibling post-select grouped chain: grpResOrdBranch = grpRes.OrderBy(..., false) or grpResOrd.OrderBy(..., false)
SiblingGroupedResultOrderByFalse ==
    /\ grpStage = "selected"
    /\ grpResOrdState \in {"active", "discarded"}
    /\ grpResOrdBranchState' = "discarded"
    /\ grpResOrdBranchFlag' = TRUE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, orphanEmitted, activeDropped>>

\* grpResOrdBranch = grpResOrdBranch.ThenBy / ThenByDescending(expr, condition: true)
ContinueGrpResOrdBranchTrue ==
    /\ grpResOrdBranchState \in {"active", "discarded"}
    /\ LET isDiscarded == grpResOrdBranchFlag
           emitted == ~isDiscarded IN
       /\ grpResOrdBranchFlag' = grpResOrdBranchFlag
       /\ orphanEmitted' = (orphanEmitted \/ (grpResOrdBranchState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (grpResOrdBranchState = "active" /\ ~emitted))
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState>>

\* grpResOrdBranch = grpResOrdBranch.ThenBy / ThenByDescending(expr, condition: false)
ContinueGrpResOrdBranchFalse ==
    /\ grpResOrdBranchState \in {"active", "discarded"}
    /\ grpResOrdBranchState' = "discarded"
    /\ grpResOrdBranchFlag' = IF grpResOrdBranchFlag THEN grpResOrdBranchFlag ELSE TRUE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, orphanEmitted, activeDropped>>

\* Builder stripping on primary handle: var r = grpResOrd.Distinct / Skip / Take /
\* PostProcessingAction(...) — Builder_GroupBy.cs:457, 627-631, 667, 704, 722.
\* StripOrderedResultBuilder allocates a fresh GroupedResultSpecificationBuilder, retiring the primary
\* ordered handle while staying in grpStage = "selected" and leaving saved grpResOrdBranch untouched.
StripGroupedResultPrimary ==
    /\ grpResOrdState \in {"active", "discarded"}
    /\ grpResOrdState' = "none"
    /\ grpResOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdBranchState, grpResOrdBranchFlag, orphanEmitted, activeDropped>>

\* Builder stripping on branched/sibling handle while leaving saved grpResOrd untouched.
StripGroupedResultBranch ==
    /\ grpResOrdBranchState \in {"active", "discarded"}
    /\ grpResOrdBranchState' = "none"
    /\ grpResOrdBranchFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, orphanEmitted, activeDropped>>

\* Calling Distinct/Skip/Take/PostProcessingAction on a saved
\* IOrderedGroupedResultSpecificationBuilder while keeping the saved handle allocates a new
\* GroupedResultSpecificationBuilder without mutating any saved handle's immutable IsChainDiscarded.
StripGroupedResultKeepSaved ==
    /\ ~(grpResOrdState = "none" /\ grpResOrdBranchState = "none")
    /\ UNCHANGED vars

\* Async continuation resumes on another thread; all discard flags live on heap builder instances.
SwitchThread ==
    UNCHANGED vars

Next ==
    \/ EntityOrderByTrue
    \/ EntityOrderByFalse
    \/ EntityThenByTrue
    \/ EntityThenByFalse
    \/ SelectOrSelectMany
    \/ SelectFromEntity
    \/ ProjectedOrderByTrue
    \/ ProjectedOrderByFalse
    \/ ProjectedThenByTrue
    \/ ProjectedThenByFalse
    \/ BranchProjectedThenByTrue
    \/ BranchProjectedThenByFalse
    \/ SiblingProjectedOrderByTrue
    \/ SiblingProjectedOrderByFalse
    \/ ContinueProjOrdBranchTrue
    \/ ContinueProjOrdBranchFalse
    \/ StripProjectedOrderPrimary
    \/ StripProjectedOrderBranch
    \/ StripProjectedOrderKeepSaved
    \/ GroupBy1Arg
    \/ GroupBy1ArgFromEntity
    \/ GroupSelect
    \/ GroupBy2Arg
    \/ GroupBy2ArgFromEntity
    \/ GroupedResultOrderByTrue
    \/ GroupedResultOrderByFalse
    \/ GroupedResultThenByTrue
    \/ GroupedResultThenByFalse
    \/ BranchGroupedResultThenByTrue
    \/ BranchGroupedResultThenByFalse
    \/ SiblingGroupedResultOrderByTrue
    \/ SiblingGroupedResultOrderByFalse
    \/ ContinueGrpResOrdBranchTrue
    \/ ContinueGrpResOrdBranchFalse
    \/ StripGroupedResultPrimary
    \/ StripGroupedResultBranch
    \/ StripGroupedResultKeepSaved
    \/ SwitchThread

Spec == Init /\ [][Next]_vars

\* ---- Linear-only subset: strictly one fluent chain at a time on one specification and one thread ----

LinearEntityOrderByTrue ==
    /\ projStage = "none"
    /\ grpStage = "none"
    /\ entState' = "active"
    /\ entFlag' = FALSE
    /\ UNCHANGED <<projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearEntityOrderByFalse ==
    /\ projStage = "none"
    /\ grpStage = "none"
    /\ entState' = "discarded"
    /\ entFlag' = TRUE
    /\ UNCHANGED <<projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearSelect ==
    /\ projStage = "none"
    /\ grpStage = "none"
    /\ entState' = "none"
    /\ entFlag' = FALSE
    /\ projStage' = "projected"
    /\ UNCHANGED <<projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearProjectedOrderByTrue ==
    /\ projStage = "projected"
    /\ projOrdState' = "active"
    /\ projOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearProjectedOrderByFalse ==
    /\ projStage = "projected"
    /\ projOrdState' = "discarded"
    /\ projOrdFlag' = TRUE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearStripProjectedOrder ==
    /\ projStage = "projected"
    /\ projOrdState \in {"active", "discarded"}
    /\ projOrdState' = "none"
    /\ projOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearGroupBy1Arg ==
    /\ projStage = "none"
    /\ grpStage = "none"
    /\ entState' = "none"
    /\ entFlag' = FALSE
    /\ grpStage' = "grouped"
    /\ UNCHANGED <<projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearGroupSelect ==
    /\ grpStage = "grouped"
    /\ grpStage' = "selected"
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearGroupBy2Arg ==
    /\ projStage = "none"
    /\ grpStage = "none"
    /\ entState' = "none"
    /\ entFlag' = FALSE
    /\ grpStage' = "selected"
    /\ UNCHANGED <<projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearGroupedResultOrderByTrue ==
    /\ grpStage = "selected"
    /\ grpResOrdState' = "active"
    /\ grpResOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdBranchState, grpResOrdBranchFlag, orphanEmitted, activeDropped>>

LinearGroupedResultOrderByFalse ==
    /\ grpStage = "selected"
    /\ grpResOrdState' = "discarded"
    /\ grpResOrdFlag' = TRUE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdBranchState, grpResOrdBranchFlag, orphanEmitted, activeDropped>>

LinearStripGroupedResult ==
    /\ grpStage = "selected"
    /\ grpResOrdState \in {"active", "discarded"}
    /\ grpResOrdState' = "none"
    /\ grpResOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, projStage, projOrdState, projOrdFlag, projOrdBranchState, projOrdBranchFlag,
                   grpStage, grpResOrdBranchState, grpResOrdBranchFlag, orphanEmitted, activeDropped>>

NextLinear ==
    \/ LinearEntityOrderByTrue
    \/ LinearEntityOrderByFalse
    \/ EntityThenByTrue
    \/ EntityThenByFalse
    \/ LinearSelect
    \/ LinearProjectedOrderByTrue
    \/ LinearProjectedOrderByFalse
    \/ ProjectedThenByTrue
    \/ ProjectedThenByFalse
    \/ LinearStripProjectedOrder
    \/ LinearGroupBy1Arg
    \/ LinearGroupSelect
    \/ LinearGroupBy2Arg
    \/ LinearGroupedResultOrderByTrue
    \/ LinearGroupedResultOrderByFalse
    \/ GroupedResultThenByTrue
    \/ GroupedResultThenByFalse
    \/ LinearStripGroupedResult

SpecLinear == Init /\ [][NextLinear]_vars

\* Promise 1: Never emit entity / projected / post-select grouped ThenBy when its own chain was discarded.
NoOrphanContinuation == ~orphanEmitted

\* Promise 2: Never silently drop an active entity / projected / post-select grouped ThenBy(true).
NoSilentDrop == ~activeDropped

TypeOK ==
    /\ entState \in {"none", "active", "discarded"}
    /\ entFlag \in BOOLEAN
    /\ projStage \in {"none", "projected"}
    /\ projOrdState \in {"none", "active", "discarded"}
    /\ projOrdFlag \in BOOLEAN
    /\ projOrdBranchState \in {"none", "active", "discarded"}
    /\ projOrdBranchFlag \in BOOLEAN
    /\ grpStage \in {"none", "grouped", "selected"}
    /\ grpResOrdState \in {"none", "active", "discarded"}
    /\ grpResOrdFlag \in BOOLEAN
    /\ grpResOrdBranchState \in {"none", "active", "discarded"}
    /\ grpResOrdBranchFlag \in BOOLEAN
    /\ orphanEmitted \in BOOLEAN
    /\ activeDropped \in BOOLEAN

====
