---- MODULE ResultOrderChains ----
\* Companion formal model of OpenSpecification's post-projection ordering chain-discarding
\* state machines (extending BuilderChains.tla without exceeding /statechart's 500-state budget):
\*   - src/OpenSpecification/Builders/SpecificationBuilder.cs (entity IsChainDiscarded)
\*   - src/OpenSpecification/Builders/Builder_Order.cs (entity OrderBy / ThenBy)
\*   - src/OpenSpecification/Builders/Builder_OrderResult.cs (OrderedResultSpecificationBuilder.IsResultChainDiscarded)
\*   - src/OpenSpecification/Builders/GroupedSpecificationBuilder.cs (GroupedResultSpecificationBuilder & OrderedGroupedResultSpecificationBuilder.IsChainDiscarded)
\*   - src/OpenSpecification/Builders/Builder_GroupBy.cs (1-arg GroupBy -> Select, 2-arg GroupBy, post-select OrderBy / ThenBy, StripOrderedResultBuilder)
\*   - src/OpenSpecification/Builders/Builder_Where.cs, Builder_Distinct.cs, Builder_Paging.cs,
\*     Builder_PostProcessing.cs, Builder_Cache.cs (fluent stripping of IOrderedResultSpecificationBuilder)
\*   - src/OpenSpecification/Specification.cs (Query factory, _resultOrderSteps)
\*   - src/OpenSpecification/Internals/ResultOrderPlan.cs (consumer of _resultOrderSteps)
\*   - src/OpenSpecification/Internals/GroupByPlan.cs (consumer of _resultOrderSteps in grouped Apply)
\*
\* Sync commit: dbd07429354aa18081b295e0bb2249f04d7e0d87
\*
\* Models:
\* 1. Independence between entity SpecificationBuilder.IsChainDiscarded (entState/entFlag) and
\*    OrderedResultSpecificationBuilder.IsResultChainDiscarded (resOrd/resOrdBranch), including
\*    bidirectional fluent handoffs and fluent stripping.
\* 2. Two ways to enter IGroupedResultSpecificationBuilder: 1-arg GroupBy(key) -> Select(r),
\*    and 2-arg GroupBy(key, r) shorthand.
\* 3. Post-select OrderedGroupedResultSpecificationBuilder.IsChainDiscarded (grpResOrd/grpResOrdBranch),
\*    including branching, sibling chains, and StripOrderedResultBuilder on Distinct, Skip, Take,
\*    PostProcessingAction, EnableCache, and WithCacheKey.
\* 4. Async thread hops leaving every immutable per-builder discard flag unchanged.

EXTENDS Naturals

VARIABLES
    entState,           \* Ground truth of entity OrderBy/Include handle: "none" | "active" | "discarded"
    entFlag,            \* Entity SpecificationBuilder.IsChainDiscarded
    resOrdState,        \* Ground truth of primary OrderByResult handle: "none" | "active" | "discarded"
    resOrdFlag,         \* Primary OrderedResultSpecificationBuilder.IsResultChainDiscarded
    resOrdBranchState,  \* Ground truth of branched/sibling OrderByResult handle
    resOrdBranchFlag,   \* Branched/sibling OrderedResultSpecificationBuilder.IsResultChainDiscarded
    grpStage,           \* Grouped builder stage: "none" | "grouped" | "selected"
    grpResOrdState,     \* Ground truth of primary post-select grouped OrderBy handle
    grpResOrdFlag,      \* Primary OrderedGroupedResultSpecificationBuilder.IsChainDiscarded
    grpResOrdBranchState, \* Ground truth of branched/sibling post-select grouped OrderBy handle
    grpResOrdBranchFlag,  \* Branched/sibling OrderedGroupedResultSpecificationBuilder.IsChainDiscarded
    orphanEmitted,      \* TRUE if ThenBy / ThenByResult / grouped post-select ThenBy emitted on discarded chain
    activeDropped       \* TRUE if ThenBy(true) / ThenByResult(true) / grouped post-select ThenBy(true) dropped on active chain

vars == <<entState, entFlag,
          resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
          grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
          orphanEmitted, activeDropped>>

Init ==
    /\ entState = "none"
    /\ entFlag = FALSE
    /\ resOrdState = "none"
    /\ resOrdFlag = FALSE
    /\ resOrdBranchState = "none"
    /\ resOrdBranchFlag = FALSE
    /\ grpStage = "none"
    /\ grpResOrdState = "none"
    /\ grpResOrdFlag = FALSE
    /\ grpResOrdBranchState = "none"
    /\ grpResOrdBranchFlag = FALSE
    /\ orphanEmitted = FALSE
    /\ activeDropped = FALSE

\* ---- Entity builder (IsChainDiscarded) ----

\* Query.OrderBy / OrderByDescending(expr, condition: true) — Builder_Order.cs:227-234
EntityOrderByTrue ==
    /\ entState' = "active"
    /\ entFlag' = FALSE
    /\ UNCHANGED <<resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Query.OrderBy / OrderByDescending(expr, condition: false) — Builder_Order.cs:236
EntityOrderByFalse ==
    /\ entState' = "discarded"
    /\ entFlag' = TRUE
    /\ UNCHANGED <<resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Fluent handoff: resOrd.OrderBy(expr, condition: true) — Builder_Order.cs:227-234
\* OrderedResultSpecificationBuilder passes isChainDiscarded: false to base SpecificationBuilder,
\* so OrderBy(true) starts an active entity chain regardless of resOrdFlag and leaves resOrd untouched.
EntityOrderByTrueFromResult ==
    /\ resOrdState \in {"active", "discarded"}
    /\ entState' = "active"
    /\ entFlag' = FALSE
    /\ UNCHANGED <<resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Fluent handoff: resOrd.OrderBy(expr, condition: false) — Builder_Order.cs:236
\* Allocates a fresh discarded SpecificationBuilder; resOrd's IsResultChainDiscarded is unchanged.
EntityOrderByFalseFromResult ==
    /\ resOrdState \in {"active", "discarded"}
    /\ entState' = "discarded"
    /\ entFlag' = TRUE
    /\ UNCHANGED <<resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* ent = ent.ThenBy / ThenByDescending(expr, condition: true) — Builder_Order.cs:263-271
EntityThenByTrue ==
    /\ entState \in {"active", "discarded"}
    /\ LET isDiscarded == entFlag
           emitted == ~isDiscarded IN
       /\ entFlag' = entFlag
       /\ orphanEmitted' = (orphanEmitted \/ (entState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (entState = "active" /\ ~emitted))
    /\ UNCHANGED <<entState, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag>>

\* ent = ent.ThenBy / ThenByDescending(expr, condition: false) — Builder_Order.cs:263-271
EntityThenByFalse ==
    /\ entState \in {"active", "discarded"}
    /\ entState' = "discarded"
    /\ entFlag' = IF entFlag THEN entFlag ELSE TRUE
    /\ UNCHANGED <<resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* ---- Non-grouped post-projection OrderByResult / ThenByResult (IsResultChainDiscarded) ----

\* Query.OrderByResult / OrderByResultDescending(expr, condition: true) — Builder_OrderResult.cs:163-168
\* Always allocates new OrderedResultSpecificationBuilder(spec, isResultChainDiscarded: false).
OrderByResultTrue ==
    /\ resOrdState' = "active"
    /\ resOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Query.OrderByResult / OrderByResultDescending(expr, condition: false) — Builder_OrderResult.cs:170
\* Always allocates new OrderedResultSpecificationBuilder(spec, isResultChainDiscarded: true).
OrderByResultFalse ==
    /\ resOrdState' = "discarded"
    /\ resOrdFlag' = TRUE
    /\ UNCHANGED <<entState, entFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Fluent handoff: ent.OrderByResult(expr, condition: true) — Builder_OrderResult.cs:163-168
\* Allocates a fresh active OrderedResultSpecificationBuilder, ignoring entFlag and leaving ent untouched.
OrderByResultTrueFromEntity ==
    /\ entState \in {"active", "discarded"}
    /\ resOrdState' = "active"
    /\ resOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Fluent handoff: ent.OrderByResult(expr, condition: false) — Builder_OrderResult.cs:170
OrderByResultFalseFromEntity ==
    /\ entState \in {"active", "discarded"}
    /\ resOrdState' = "discarded"
    /\ resOrdFlag' = TRUE
    /\ UNCHANGED <<entState, entFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* resOrd = resOrd.ThenByResult / ThenByResultDescending(expr, condition: true) — Builder_OrderResult.cs:181-191
ThenByResultTrue ==
    /\ resOrdState \in {"active", "discarded"}
    /\ LET isDiscarded == resOrdFlag
           emitted == ~isDiscarded IN
       /\ resOrdFlag' = resOrdFlag
       /\ orphanEmitted' = (orphanEmitted \/ (resOrdState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (resOrdState = "active" /\ ~emitted))
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag>>

\* resOrd = resOrd.ThenByResult / ThenByResultDescending(expr, condition: false) — Builder_OrderResult.cs:181-191
ThenByResultFalse ==
    /\ resOrdState \in {"active", "discarded"}
    /\ resOrdState' = "discarded"
    /\ resOrdFlag' = IF resOrdFlag THEN resOrdFlag ELSE TRUE
    /\ UNCHANGED <<entState, entFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Branch from saved handle: resOrdBranch = resOrd.ThenByResult(expr, condition: true)
\* Returns resOrd unchanged; resOrd's immutable IsResultChainDiscarded is untouched.
BranchThenByResultTrue ==
    /\ resOrdState \in {"active", "discarded"}
    /\ LET isDiscarded == resOrdFlag
           emitted == ~isDiscarded IN
       /\ resOrdBranchState' = resOrdState
       /\ resOrdBranchFlag' = resOrdFlag
       /\ orphanEmitted' = (orphanEmitted \/ (resOrdState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (resOrdState = "active" /\ ~emitted))
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag>>

\* Branch from saved handle: resOrdBranch = resOrd.ThenByResult(expr, condition: false)
\* Allocates a fresh discarded OrderedResultSpecificationBuilder when resOrd is active; resOrd is untouched.
BranchThenByResultFalse ==
    /\ resOrdState \in {"active", "discarded"}
    /\ resOrdBranchState' = "discarded"
    /\ resOrdBranchFlag' = IF resOrdFlag THEN resOrdFlag ELSE TRUE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Sibling result-order chain: resOrdBranch = Query.OrderByResult(..., true) or resOrd.OrderByResult(..., true)
\* Always allocates a fresh OrderedResultSpecificationBuilder; saved resOrd is untouched.
SiblingOrderByResultTrue ==
    /\ resOrdState \in {"active", "discarded"}
    /\ resOrdBranchState' = "active"
    /\ resOrdBranchFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Sibling result-order chain: resOrdBranch = Query.OrderByResult(..., false) or resOrd.OrderByResult(..., false)
SiblingOrderByResultFalse ==
    /\ resOrdState \in {"active", "discarded"}
    /\ resOrdBranchState' = "discarded"
    /\ resOrdBranchFlag' = TRUE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* resOrdBranch = resOrdBranch.ThenByResult / ThenByResultDescending(expr, condition: true)
ContinueResOrdBranchTrue ==
    /\ resOrdBranchState \in {"active", "discarded"}
    /\ LET isDiscarded == resOrdBranchFlag
           emitted == ~isDiscarded IN
       /\ resOrdBranchFlag' = resOrdBranchFlag
       /\ orphanEmitted' = (orphanEmitted \/ (resOrdBranchState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (resOrdBranchState = "active" /\ ~emitted))
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag>>

\* resOrdBranch = resOrdBranch.ThenByResult / ThenByResultDescending(expr, condition: false)
ContinueResOrdBranchFalse ==
    /\ resOrdBranchState \in {"active", "discarded"}
    /\ resOrdBranchState' = "discarded"
    /\ resOrdBranchFlag' = IF resOrdBranchFlag THEN resOrdBranchFlag ELSE TRUE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Fluent stripping on primary handle: var b = resOrd.Where / Distinct / Skip / Take /
\* PostProcessingAction / EnableCache / WithCacheKey(...) — returns ISpecificationBuilder /
\* ICacheSpecificationBuilder (no longer IOrderedResultSpecificationBuilder), retiring primary
\* fluent handle while leaving saved resOrdBranch and entity handles untouched.
StripResultOrderPrimary ==
    /\ resOrdState \in {"active", "discarded"}
    /\ resOrdState' = "none"
    /\ resOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Fluent stripping on branched/sibling handle while leaving saved resOrd untouched.
StripResultOrderBranch ==
    /\ resOrdBranchState \in {"active", "discarded"}
    /\ resOrdBranchState' = "none"
    /\ resOrdBranchFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Calling Where/Distinct/Skip/Take/PostProcessingAction/EnableCache/WithCacheKey on a saved
\* IOrderedResultSpecificationBuilder without overwriting it leaves its immutable IsResultChainDiscarded untouched.
StripResultOrderKeepSaved ==
    /\ ~(resOrdState = "none" /\ resOrdBranchState = "none")
    /\ UNCHANGED vars

\* ---- Grouped stage entry & post-select grouped result ordering (OrderedGroupedResultSpecificationBuilder) ----

\* 1-arg Query.GroupBy(key) — Builder_GroupBy.cs:16-31
\* Enters "grouped" stage (IGroupedSpecificationBuilder). Monotonic in full mode so calling GroupBy
\* on another spec leaves already-selected handles intact while still letting clobber mutations fire.
GroupBy1Arg ==
    /\ grpStage' = IF grpStage = "none" THEN "grouped" ELSE grpStage
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Fluent handoff: ent.GroupBy(key) — Builder_GroupBy.cs:16-31
GroupBy1ArgFromEntity ==
    /\ entState \in {"active", "discarded"}
    /\ grpStage' = IF grpStage = "none" THEN "grouped" ELSE grpStage
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Fluent handoff: resOrd.GroupBy(key) — Builder_GroupBy.cs:16-31
GroupBy1ArgFromResult ==
    /\ resOrdState \in {"active", "discarded"}
    /\ grpStage' = IF grpStage = "none" THEN "grouped" ELSE grpStage
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* grp.Select(selector) — Builder_GroupBy.cs:344-354
\* Transitions IGroupedSpecificationBuilder ("grouped") -> IGroupedResultSpecificationBuilder ("selected").
\* Enabled only when 1-arg GroupBy has supplied a pre-select grouped handle (never after 2-arg GroupBy alone).
GroupSelect ==
    /\ grpStage = "grouped"
    /\ grpStage' = "selected"
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* 2-arg shorthand Query.GroupBy(key, resultSelector) — Builder_GroupBy.cs:45-65
\* Enters IGroupedResultSpecificationBuilder ("selected") directly in a single call.
GroupBy2Arg ==
    /\ grpStage' = "selected"
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Fluent handoff: ent.GroupBy(key, resultSelector) — Builder_GroupBy.cs:45-65
GroupBy2ArgFromEntity ==
    /\ entState \in {"active", "discarded"}
    /\ grpStage' = "selected"
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Fluent handoff: resOrd.GroupBy(key, resultSelector) — Builder_GroupBy.cs:45-65
GroupBy2ArgFromResult ==
    /\ resOrdState \in {"active", "discarded"}
    /\ grpStage' = "selected"
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* grpRes.OrderBy / OrderByDescending(expr, condition: true) — Builder_GroupBy.cs:470-522, 588-604
\* Allocates new OrderedGroupedResultSpecificationBuilder(spec, isChainDiscarded: false).
GroupedResultOrderByTrue ==
    /\ grpStage = "selected"
    /\ grpResOrdState' = "active"
    /\ grpResOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdBranchState, grpResOrdBranchFlag, orphanEmitted, activeDropped>>

\* grpRes.OrderBy / OrderByDescending(expr, condition: false) — Builder_GroupBy.cs:470-522, 588-604
\* Allocates new OrderedGroupedResultSpecificationBuilder(spec, isChainDiscarded: true).
GroupedResultOrderByFalse ==
    /\ grpStage = "selected"
    /\ grpResOrdState' = "discarded"
    /\ grpResOrdFlag' = TRUE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdBranchState, grpResOrdBranchFlag, orphanEmitted, activeDropped>>

\* grpResOrd = grpResOrd.ThenBy / ThenByDescending(expr, condition: true) — Builder_GroupBy.cs:534-586, 606-625
GroupedResultThenByTrue ==
    /\ grpResOrdState \in {"active", "discarded"}
    /\ LET isDiscarded == grpResOrdFlag
           emitted == ~isDiscarded IN
       /\ grpResOrdFlag' = grpResOrdFlag
       /\ orphanEmitted' = (orphanEmitted \/ (grpResOrdState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (grpResOrdState = "active" /\ ~emitted))
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdBranchState, grpResOrdBranchFlag>>

\* grpResOrd = grpResOrd.ThenBy / ThenByDescending(expr, condition: false) — Builder_GroupBy.cs:606-625
GroupedResultThenByFalse ==
    /\ grpResOrdState \in {"active", "discarded"}
    /\ grpResOrdState' = "discarded"
    /\ grpResOrdFlag' = IF grpResOrdFlag THEN grpResOrdFlag ELSE TRUE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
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
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag>>

\* Branch from saved handle: grpResOrdBranch = grpResOrd.ThenBy(expr, condition: false)
BranchGroupedResultThenByFalse ==
    /\ grpResOrdState \in {"active", "discarded"}
    /\ grpResOrdBranchState' = "discarded"
    /\ grpResOrdBranchFlag' = IF grpResOrdFlag THEN grpResOrdFlag ELSE TRUE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, orphanEmitted, activeDropped>>

\* Sibling post-select grouped chain: grpResOrdBranch = grpRes.OrderBy(..., true) or grpResOrd.OrderBy(..., true)
SiblingGroupedResultOrderByTrue ==
    /\ grpStage = "selected"
    /\ grpResOrdState \in {"active", "discarded"}
    /\ grpResOrdBranchState' = "active"
    /\ grpResOrdBranchFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, orphanEmitted, activeDropped>>

\* Sibling post-select grouped chain: grpResOrdBranch = grpRes.OrderBy(..., false) or grpResOrd.OrderBy(..., false)
SiblingGroupedResultOrderByFalse ==
    /\ grpStage = "selected"
    /\ grpResOrdState \in {"active", "discarded"}
    /\ grpResOrdBranchState' = "discarded"
    /\ grpResOrdBranchFlag' = TRUE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, orphanEmitted, activeDropped>>

\* grpResOrdBranch = grpResOrdBranch.ThenBy / ThenByDescending(expr, condition: true)
ContinueGrpResOrdBranchTrue ==
    /\ grpResOrdBranchState \in {"active", "discarded"}
    /\ LET isDiscarded == grpResOrdBranchFlag
           emitted == ~isDiscarded IN
       /\ grpResOrdBranchFlag' = grpResOrdBranchFlag
       /\ orphanEmitted' = (orphanEmitted \/ (grpResOrdBranchState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (grpResOrdBranchState = "active" /\ ~emitted))
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState>>

\* grpResOrdBranch = grpResOrdBranch.ThenBy / ThenByDescending(expr, condition: false)
ContinueGrpResOrdBranchFalse ==
    /\ grpResOrdBranchState \in {"active", "discarded"}
    /\ grpResOrdBranchState' = "discarded"
    /\ grpResOrdBranchFlag' = IF grpResOrdBranchFlag THEN grpResOrdBranchFlag ELSE TRUE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, orphanEmitted, activeDropped>>

\* Builder stripping on primary handle: var r = grpResOrd.Distinct / Skip / Take /
\* PostProcessingAction / EnableCache / WithCacheKey(...) — Builder_GroupBy.cs:457, 627-631, 667, 704, 722, 770, 814.
\* StripOrderedResultBuilder allocates a fresh GroupedResultSpecificationBuilder, retiring the primary
\* ordered handle while staying in grpStage = "selected" and leaving saved grpResOrdBranch untouched.
StripGroupedResultPrimary ==
    /\ grpResOrdState \in {"active", "discarded"}
    /\ grpResOrdState' = "none"
    /\ grpResOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdBranchState, grpResOrdBranchFlag, orphanEmitted, activeDropped>>

\* Builder stripping on branched/sibling handle while leaving saved grpResOrd untouched.
StripGroupedResultBranch ==
    /\ grpResOrdBranchState \in {"active", "discarded"}
    /\ grpResOrdBranchState' = "none"
    /\ grpResOrdBranchFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, orphanEmitted, activeDropped>>

\* Calling Distinct/Skip/Take/PostProcessingAction/EnableCache/WithCacheKey on a saved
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
    \/ EntityOrderByTrueFromResult
    \/ EntityOrderByFalseFromResult
    \/ EntityThenByTrue
    \/ EntityThenByFalse
    \/ OrderByResultTrue
    \/ OrderByResultFalse
    \/ OrderByResultTrueFromEntity
    \/ OrderByResultFalseFromEntity
    \/ ThenByResultTrue
    \/ ThenByResultFalse
    \/ BranchThenByResultTrue
    \/ BranchThenByResultFalse
    \/ SiblingOrderByResultTrue
    \/ SiblingOrderByResultFalse
    \/ ContinueResOrdBranchTrue
    \/ ContinueResOrdBranchFalse
    \/ StripResultOrderPrimary
    \/ StripResultOrderBranch
    \/ StripResultOrderKeepSaved
    \/ GroupBy1Arg
    \/ GroupBy1ArgFromEntity
    \/ GroupBy1ArgFromResult
    \/ GroupSelect
    \/ GroupBy2Arg
    \/ GroupBy2ArgFromEntity
    \/ GroupBy2ArgFromResult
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
    /\ grpStage = "none"
    /\ entState' = "active"
    /\ entFlag' = FALSE
    /\ resOrdState' = "none"
    /\ resOrdFlag' = FALSE
    /\ UNCHANGED <<resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearEntityOrderByFalse ==
    /\ grpStage = "none"
    /\ entState' = "discarded"
    /\ entFlag' = TRUE
    /\ resOrdState' = "none"
    /\ resOrdFlag' = FALSE
    /\ UNCHANGED <<resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearOrderByResultTrue ==
    /\ grpStage = "none"
    /\ entState' = "none"
    /\ entFlag' = FALSE
    /\ resOrdState' = "active"
    /\ resOrdFlag' = FALSE
    /\ UNCHANGED <<resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearOrderByResultFalse ==
    /\ grpStage = "none"
    /\ entState' = "none"
    /\ entFlag' = FALSE
    /\ resOrdState' = "discarded"
    /\ resOrdFlag' = TRUE
    /\ UNCHANGED <<resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearStripResultOrder ==
    /\ grpStage = "none"
    /\ resOrdState \in {"active", "discarded"}
    /\ resOrdState' = "none"
    /\ resOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearGroupBy1Arg ==
    /\ grpStage = "none"
    /\ entState' = "none"
    /\ entFlag' = FALSE
    /\ resOrdState' = "none"
    /\ resOrdFlag' = FALSE
    /\ grpStage' = "grouped"
    /\ UNCHANGED <<resOrdBranchState, resOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearGroupSelect ==
    /\ grpStage = "grouped"
    /\ grpStage' = "selected"
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearGroupBy2Arg ==
    /\ grpStage = "none"
    /\ entState' = "none"
    /\ entFlag' = FALSE
    /\ resOrdState' = "none"
    /\ resOrdFlag' = FALSE
    /\ grpStage' = "selected"
    /\ UNCHANGED <<resOrdBranchState, resOrdBranchFlag,
                   grpResOrdState, grpResOrdFlag, grpResOrdBranchState, grpResOrdBranchFlag,
                   orphanEmitted, activeDropped>>

LinearGroupedResultOrderByTrue ==
    /\ grpStage = "selected"
    /\ grpResOrdState' = "active"
    /\ grpResOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdBranchState, grpResOrdBranchFlag, orphanEmitted, activeDropped>>

LinearGroupedResultOrderByFalse ==
    /\ grpStage = "selected"
    /\ grpResOrdState' = "discarded"
    /\ grpResOrdFlag' = TRUE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdBranchState, grpResOrdBranchFlag, orphanEmitted, activeDropped>>

LinearStripGroupedResult ==
    /\ grpStage = "selected"
    /\ grpResOrdState \in {"active", "discarded"}
    /\ grpResOrdState' = "none"
    /\ grpResOrdFlag' = FALSE
    /\ UNCHANGED <<entState, entFlag, resOrdState, resOrdFlag, resOrdBranchState, resOrdBranchFlag,
                   grpStage, grpResOrdBranchState, grpResOrdBranchFlag, orphanEmitted, activeDropped>>

NextLinear ==
    \/ LinearEntityOrderByTrue
    \/ LinearEntityOrderByFalse
    \/ EntityThenByTrue
    \/ EntityThenByFalse
    \/ LinearOrderByResultTrue
    \/ LinearOrderByResultFalse
    \/ ThenByResultTrue
    \/ ThenByResultFalse
    \/ LinearStripResultOrder
    \/ LinearGroupBy1Arg
    \/ LinearGroupSelect
    \/ LinearGroupBy2Arg
    \/ LinearGroupedResultOrderByTrue
    \/ LinearGroupedResultOrderByFalse
    \/ GroupedResultThenByTrue
    \/ GroupedResultThenByFalse
    \/ LinearStripGroupedResult

SpecLinear == Init /\ [][NextLinear]_vars

\* Promise 1: Never emit ThenBy / ThenByResult / post-select grouped ThenBy when its own chain was discarded.
NoOrphanContinuation == ~orphanEmitted

\* Promise 2: Never silently drop an active ThenBy(true) / ThenByResult(true) / post-select grouped ThenBy(true).
NoSilentDrop == ~activeDropped

TypeOK ==
    /\ entState \in {"none", "active", "discarded"}
    /\ entFlag \in BOOLEAN
    /\ resOrdState \in {"none", "active", "discarded"}
    /\ resOrdFlag \in BOOLEAN
    /\ resOrdBranchState \in {"none", "active", "discarded"}
    /\ resOrdBranchFlag \in BOOLEAN
    /\ grpStage \in {"none", "grouped", "selected"}
    /\ grpResOrdState \in {"none", "active", "discarded"}
    /\ grpResOrdFlag \in BOOLEAN
    /\ grpResOrdBranchState \in {"none", "active", "discarded"}
    /\ grpResOrdBranchFlag \in BOOLEAN
    /\ orphanEmitted \in BOOLEAN
    /\ activeDropped \in BOOLEAN

====
