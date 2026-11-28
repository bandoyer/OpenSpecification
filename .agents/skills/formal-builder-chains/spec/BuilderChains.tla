---- MODULE BuilderChains ----
\* Formal model of OpenSpecification's builder chain-discarding state machine:
\*   - src/OpenSpecification/Builders/SpecificationBuilder.cs (immutable IsChainDiscarded)
\*   - src/OpenSpecification/Builders/IncludableSpecificationBuilder.cs (immutable IsChainDiscarded)
\*   - src/OpenSpecification/Builders/GroupedSpecificationBuilder.cs (OrderedGroupedSpecificationBuilder immutable IsChainDiscarded)
\*   - src/OpenSpecification/Builders/Builder_Include.cs (Include / ThenInclude)
\*   - src/OpenSpecification/Builders/Builder_Order.cs (OrderBy / OrderByDescending / ThenBy / ThenByDescending)
\*   - src/OpenSpecification/Builders/Builder_Cache.cs (EnableCache / WithCacheKey)
\*   - src/OpenSpecification/Builders/Builder_GroupBy.cs (GroupBy / Having / Skip / Take / grouped OrderBy / ThenBy)
\*   - src/OpenSpecification/Specification.cs (Query factory; unused [Obsolete] static IsChainDiscarded)
\*
\* Sync commit: c07df5412dc1c521a47ace12c19778432bbdd0fb
\*
\* Each caller handle (primary Include, branched Include, primary entity OrderBy,
\* branched entity OrderBy, primary grouped OrderBy, and branched/sibling grouped
\* OrderBy) has a ground-truth chain status ("none", "active", "discarded") and an
\* immutable per-builder IsChainDiscarded boolean stored on that builder instance
\* (not in [ThreadStatic]). Entering the grouped stage via GroupBy is a separate
\* single-call transition (hasGroupBy) before any grouped OrderBy/ThenBy call.
\*
\* Two independent handles on one specification behave identically to handles on
\* separate Specification<T> instances, because no discard state is shared statically.

EXTENDS Naturals

VARIABLES
    incState,          \* Ground truth of primary Include handle: "none" | "active" | "discarded"
    incFlag,           \* Primary IncludableSpecificationBuilder.IsChainDiscarded
    incBranchState,    \* Ground truth of branched Include handle (var b = inc.ThenInclude(...))
    incBranchFlag,     \* Branched IncludableSpecificationBuilder.IsChainDiscarded
    ordState,          \* Ground truth of primary entity OrderBy handle: "none" | "active" | "discarded"
    ordFlag,           \* Primary SpecificationBuilder.IsChainDiscarded
    ordBranchState,    \* Ground truth of branched entity OrderBy handle (var b = ord.ThenBy(...))
    ordBranchFlag,     \* Branched SpecificationBuilder.IsChainDiscarded
    hasGroupBy,        \* TRUE once GroupBy has created the GroupedSpecificationBuilder stage
    grpOrdState,       \* Ground truth of primary grouped OrderBy handle: "none" | "active" | "discarded"
    grpOrdFlag,        \* Primary OrderedGroupedSpecificationBuilder.IsChainDiscarded
    grpOrdBranchState, \* Ground truth of branched/sibling grouped OrderBy handle
    grpOrdBranchFlag,  \* Branched/sibling OrderedGroupedSpecificationBuilder.IsChainDiscarded
    orphanEmitted,     \* TRUE if ThenInclude/ThenBy (entity or grouped) was emitted when its own chain was discarded
    activeDropped      \* TRUE if ThenInclude(true)/ThenBy(true) (entity or grouped) was skipped while its own chain was active

vars == <<incState, incFlag, incBranchState, incBranchFlag,
          ordState, ordFlag, ordBranchState, ordBranchFlag,
          hasGroupBy, grpOrdState, grpOrdFlag, grpOrdBranchState, grpOrdBranchFlag,
          orphanEmitted, activeDropped>>

Init ==
    /\ incState = "none"
    /\ incFlag = FALSE
    /\ incBranchState = "none"
    /\ incBranchFlag = FALSE
    /\ ordState = "none"
    /\ ordFlag = FALSE
    /\ ordBranchState = "none"
    /\ ordBranchFlag = FALSE
    /\ hasGroupBy = FALSE
    /\ grpOrdState = "none"
    /\ grpOrdFlag = FALSE
    /\ grpOrdBranchState = "none"
    /\ grpOrdBranchFlag = FALSE
    /\ orphanEmitted = FALSE
    /\ activeDropped = FALSE

\* Query.Include(expr, condition: true) — Builder_Include.cs:102-109, 139-146
\* Allocates new IncludableSpecificationBuilder(spec, isChainDiscarded: false).
IncludeTrue ==
    /\ incState' = "active"
    /\ incFlag' = FALSE
    /\ UNCHANGED <<incBranchState, incBranchFlag, ordState, ordFlag,
                   ordBranchState, ordBranchFlag, hasGroupBy, grpOrdState, grpOrdFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* Query.Include(expr, condition: false) — Builder_Include.cs:102-109, 139-146
\* Allocates new IncludableSpecificationBuilder(spec, isChainDiscarded: true).
IncludeFalse ==
    /\ incState' = "discarded"
    /\ incFlag' = TRUE
    /\ UNCHANGED <<incBranchState, incBranchFlag, ordState, ordFlag,
                   ordBranchState, ordBranchFlag, hasGroupBy, grpOrdState, grpOrdFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* Fluent handoff: ord.Include(expr, condition: true) — Builder_Include.cs:102-109, 139-146
\* Always allocates a fresh IncludableSpecificationBuilder with !condition (ignores ordFlag).
IncludeTrueFromOrder ==
    /\ ordState \in {"active", "discarded"}
    /\ incState' = "active"
    /\ incFlag' = FALSE
    /\ UNCHANGED <<incBranchState, incBranchFlag, ordState, ordFlag,
                   ordBranchState, ordBranchFlag, hasGroupBy, grpOrdState, grpOrdFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* Fluent handoff: ord.Include(expr, condition: false) — Builder_Include.cs:102-109, 139-146
IncludeFalseFromOrder ==
    /\ ordState \in {"active", "discarded"}
    /\ incState' = "discarded"
    /\ incFlag' = TRUE
    /\ UNCHANGED <<incBranchState, incBranchFlag, ordState, ordFlag,
                   ordBranchState, ordBranchFlag, hasGroupBy, grpOrdState, grpOrdFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* inc = inc.ThenInclude(expr, condition: true) — Builder_Include.cs:182-190, 224-232, 268-276, 310-318
ThenIncludeTrue ==
    /\ incState \in {"active", "discarded"}
    /\ LET isDiscarded == incFlag
           emitted == ~isDiscarded IN
       /\ incFlag' = isDiscarded
       /\ orphanEmitted' = (orphanEmitted \/ (incState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (incState = "active" /\ ~emitted))
    /\ UNCHANGED <<incState, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdState, grpOrdFlag, grpOrdBranchState, grpOrdBranchFlag>>

\* inc = inc.ThenInclude(expr, condition: false) — Builder_Include.cs:182-190, 224-232, 268-276, 310-318
ThenIncludeFalse ==
    /\ incState \in {"active", "discarded"}
    /\ incState' = "discarded"
    /\ incFlag' = TRUE
    /\ UNCHANGED <<incBranchState, incBranchFlag, ordState, ordFlag,
                   ordBranchState, ordBranchFlag, hasGroupBy, grpOrdState, grpOrdFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* Branch from saved handle: incBranch = inc.ThenInclude(expr, condition: true)
\* Allocates a new IncludableSpecificationBuilder; inc's immutable IsChainDiscarded is unchanged.
BranchThenIncludeTrue ==
    /\ incState \in {"active", "discarded"}
    /\ LET isDiscarded == incFlag
           emitted == ~isDiscarded IN
       /\ incBranchState' = incState
       /\ incBranchFlag' = isDiscarded
       /\ orphanEmitted' = (orphanEmitted \/ (incState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (incState = "active" /\ ~emitted))
    /\ UNCHANGED <<incState, incFlag, ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdState, grpOrdFlag, grpOrdBranchState, grpOrdBranchFlag>>

\* Branch from saved handle: incBranch = inc.ThenInclude(expr, condition: false)
\* Allocates a new discarded IncludableSpecificationBuilder; inc remains unchanged.
BranchThenIncludeFalse ==
    /\ incState \in {"active", "discarded"}
    /\ incBranchState' = "discarded"
    /\ incBranchFlag' = TRUE
    /\ UNCHANGED <<incState, incFlag, ordState, ordFlag,
                   ordBranchState, ordBranchFlag, hasGroupBy, grpOrdState, grpOrdFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* incBranch = incBranch.ThenInclude(expr, condition: true)
ContinueIncBranchTrue ==
    /\ incBranchState \in {"active", "discarded"}
    /\ LET isDiscarded == incBranchFlag
           emitted == ~isDiscarded IN
       /\ incBranchFlag' = isDiscarded
       /\ orphanEmitted' = (orphanEmitted \/ (incBranchState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (incBranchState = "active" /\ ~emitted))
    /\ UNCHANGED <<incState, incFlag, incBranchState,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdState, grpOrdFlag, grpOrdBranchState, grpOrdBranchFlag>>

\* incBranch = incBranch.ThenInclude(expr, condition: false)
ContinueIncBranchFalse ==
    /\ incBranchState \in {"active", "discarded"}
    /\ incBranchState' = "discarded"
    /\ incBranchFlag' = TRUE
    /\ UNCHANGED <<incState, incFlag, ordState, ordFlag,
                   ordBranchState, ordBranchFlag, hasGroupBy, grpOrdState, grpOrdFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* Query.OrderBy / OrderByDescending(expr, condition: true) — Builder_Order.cs:227-234, 245-252
OrderByTrue ==
    /\ ordState' = "active"
    /\ ordFlag' = FALSE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordBranchState, ordBranchFlag, hasGroupBy, grpOrdState, grpOrdFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* Query.OrderBy / OrderByDescending(expr, condition: false) — Builder_Order.cs:236, 254
OrderByFalse ==
    /\ ordState' = "discarded"
    /\ ordFlag' = TRUE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordBranchState, ordBranchFlag, hasGroupBy, grpOrdState, grpOrdFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* Fluent handoff: inc.OrderBy(expr, condition: true) — Builder_Order.cs:227-234, 245-252
\* Reuses existing builder only when IsChainDiscarded == false; otherwise allocates a fresh active builder.
OrderByTrueFromInclude ==
    /\ incState \in {"active", "discarded"}
    /\ ordState' = "active"
    /\ ordFlag' = IF ~incFlag THEN incFlag ELSE FALSE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordBranchState, ordBranchFlag, hasGroupBy, grpOrdState, grpOrdFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* Fluent handoff: inc.OrderBy(expr, condition: false) — Builder_Order.cs:236, 254
\* Allocates a fresh discarded SpecificationBuilder; inc's flag is unchanged.
OrderByFalseFromInclude ==
    /\ incState \in {"active", "discarded"}
    /\ ordState' = "discarded"
    /\ ordFlag' = TRUE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordBranchState, ordBranchFlag, hasGroupBy, grpOrdState, grpOrdFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* ord = ord.ThenBy / ThenByDescending(expr, condition: true) — Builder_Order.cs:263-271, 280-288
ThenByTrue ==
    /\ ordState \in {"active", "discarded"}
    /\ LET isDiscarded == ordFlag
           emitted == ~isDiscarded IN
       /\ ordFlag' = ordFlag
       /\ orphanEmitted' = (orphanEmitted \/ (ordState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (ordState = "active" /\ ~emitted))
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdState, grpOrdFlag, grpOrdBranchState, grpOrdBranchFlag>>

\* ord = ord.ThenBy / ThenByDescending(expr, condition: false) — Builder_Order.cs:263-271, 280-288
ThenByFalse ==
    /\ ordState \in {"active", "discarded"}
    /\ ordState' = "discarded"
    /\ ordFlag' = IF ordFlag THEN ordFlag ELSE TRUE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordBranchState, ordBranchFlag, hasGroupBy, grpOrdState, grpOrdFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* Branch from saved handle: ordBranch = ord.ThenBy(expr, condition: true)
\* Returns ord unchanged (immutable flag); ord remains untouched.
BranchThenByTrue ==
    /\ ordState \in {"active", "discarded"}
    /\ LET isDiscarded == ordFlag
           emitted == ~isDiscarded IN
       /\ ordBranchState' = ordState
       /\ ordBranchFlag' = ordFlag
       /\ orphanEmitted' = (orphanEmitted \/ (ordState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (ordState = "active" /\ ~emitted))
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, hasGroupBy, grpOrdState, grpOrdFlag,
                   grpOrdBranchState, grpOrdBranchFlag>>

\* Branch from saved handle: ordBranch = ord.ThenBy(expr, condition: false)
\* Allocates a new discarded SpecificationBuilder when ord is active; ord remains untouched.
BranchThenByFalse ==
    /\ ordState \in {"active", "discarded"}
    /\ ordBranchState' = "discarded"
    /\ ordBranchFlag' = IF ordFlag THEN ordFlag ELSE TRUE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, hasGroupBy, grpOrdState, grpOrdFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* ordBranch = ordBranch.ThenBy(expr, condition: true)
ContinueOrdBranchTrue ==
    /\ ordBranchState \in {"active", "discarded"}
    /\ LET isDiscarded == ordBranchFlag
           emitted == ~isDiscarded IN
       /\ ordBranchFlag' = ordBranchFlag
       /\ orphanEmitted' = (orphanEmitted \/ (ordBranchState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (ordBranchState = "active" /\ ~emitted))
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState,
                   hasGroupBy, grpOrdState, grpOrdFlag, grpOrdBranchState, grpOrdBranchFlag>>

\* ordBranch = ordBranch.ThenBy(expr, condition: false)
ContinueOrdBranchFalse ==
    /\ ordBranchState \in {"active", "discarded"}
    /\ ordBranchState' = "discarded"
    /\ ordBranchFlag' = IF ordBranchFlag THEN ordBranchFlag ELSE TRUE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, hasGroupBy, grpOrdState, grpOrdFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* Query.GroupBy(key) — Builder_GroupBy.cs:16-31
\* Enters the grouped stage by returning a fresh GroupedSpecificationBuilder (no IsChainDiscarded).
\* Unguarded in full mode so independent handles also represent calling GroupBy on another
\* Specification<T, TResult> while grouped handles are saved (matching unguarded OrderByTrue).
GroupBy ==
    /\ hasGroupBy' = TRUE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   grpOrdState, grpOrdFlag, grpOrdBranchState, grpOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Fluent handoff: inc.GroupBy(key) — Builder_GroupBy.cs:16-31
\* Ignores incFlag and leaves inc and any saved grouped handles untouched.
GroupByFromInclude ==
    /\ incState \in {"active", "discarded"}
    /\ hasGroupBy' = TRUE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   grpOrdState, grpOrdFlag, grpOrdBranchState, grpOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* Fluent handoff: ord.GroupBy(key) — Builder_GroupBy.cs:16-31
\* Ignores ordFlag and leaves ord and any saved grouped handles untouched.
GroupByFromOrder ==
    /\ ordState \in {"active", "discarded"}
    /\ hasGroupBy' = TRUE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   grpOrdState, grpOrdFlag, grpOrdBranchState, grpOrdBranchFlag,
                   orphanEmitted, activeDropped>>

\* grp.OrderBy / OrderByDescending(expr, condition: true) — Builder_GroupBy.cs:89-144, 322-339
\* AddGroupOrderStart always allocates a fresh OrderedGroupedSpecificationBuilder(spec, plan, isChainDiscarded: false).
GroupOrderByTrue ==
    /\ hasGroupBy
    /\ grpOrdState' = "active"
    /\ grpOrdFlag' = FALSE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* grp.OrderBy / OrderByDescending(expr, condition: false) — Builder_GroupBy.cs:89-144, 322-339
\* Allocates a fresh OrderedGroupedSpecificationBuilder(spec, plan, isChainDiscarded: true).
GroupOrderByFalse ==
    /\ hasGroupBy
    /\ grpOrdState' = "discarded"
    /\ grpOrdFlag' = TRUE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* grpOrd = grpOrd.ThenBy / ThenByDescending(expr, condition: true) — Builder_GroupBy.cs:157-212, 341-361
GroupThenByTrue ==
    /\ grpOrdState \in {"active", "discarded"}
    /\ LET isDiscarded == grpOrdFlag
           emitted == ~isDiscarded IN
       /\ grpOrdFlag' = grpOrdFlag
       /\ orphanEmitted' = (orphanEmitted \/ (grpOrdState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (grpOrdState = "active" /\ ~emitted))
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdState, grpOrdBranchState, grpOrdBranchFlag>>

\* grpOrd = grpOrd.ThenBy / ThenByDescending(expr, condition: false) — Builder_GroupBy.cs:341-361
GroupThenByFalse ==
    /\ grpOrdState \in {"active", "discarded"}
    /\ grpOrdState' = "discarded"
    /\ grpOrdFlag' = IF grpOrdFlag THEN grpOrdFlag ELSE TRUE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* Branch from saved grouped handle: grpOrdBranch = grpOrd.ThenBy(expr, condition: true)
\* Returns grpOrd unchanged (immutable flag); grpOrd remains untouched.
BranchGroupThenByTrue ==
    /\ grpOrdState \in {"active", "discarded"}
    /\ LET isDiscarded == grpOrdFlag
           emitted == ~isDiscarded IN
       /\ grpOrdBranchState' = grpOrdState
       /\ grpOrdBranchFlag' = grpOrdFlag
       /\ orphanEmitted' = (orphanEmitted \/ (grpOrdState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (grpOrdState = "active" /\ ~emitted))
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdState, grpOrdFlag>>

\* Branch from saved grouped handle: grpOrdBranch = grpOrd.ThenBy(expr, condition: false)
\* Allocates a fresh discarded OrderedGroupedSpecificationBuilder when grpOrd is active; grpOrd remains untouched.
BranchGroupThenByFalse ==
    /\ grpOrdState \in {"active", "discarded"}
    /\ grpOrdBranchState' = "discarded"
    /\ grpOrdBranchFlag' = IF grpOrdFlag THEN grpOrdFlag ELSE TRUE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdState, grpOrdFlag, orphanEmitted, activeDropped>>

\* Sibling grouped chain: grpOrdBranch = grp.OrderBy(expr, true) or grpOrd.OrderBy(expr, true)
\* Builder_GroupBy.cs:89-144, 322-339 always allocates a fresh OrderedGroupedSpecificationBuilder;
\* saved grpOrd remains untouched.
SiblingGroupOrderByTrue ==
    /\ hasGroupBy
    /\ grpOrdState \in {"active", "discarded"}
    /\ grpOrdBranchState' = "active"
    /\ grpOrdBranchFlag' = FALSE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdState, grpOrdFlag, orphanEmitted, activeDropped>>

\* Sibling grouped chain: grpOrdBranch = grp.OrderBy(expr, false) or grpOrd.OrderBy(expr, false)
SiblingGroupOrderByFalse ==
    /\ hasGroupBy
    /\ grpOrdState \in {"active", "discarded"}
    /\ grpOrdBranchState' = "discarded"
    /\ grpOrdBranchFlag' = TRUE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdState, grpOrdFlag, orphanEmitted, activeDropped>>

\* grpOrdBranch = grpOrdBranch.ThenBy / ThenByDescending(expr, condition: true)
ContinueGrpOrdBranchTrue ==
    /\ grpOrdBranchState \in {"active", "discarded"}
    /\ LET isDiscarded == grpOrdBranchFlag
           emitted == ~isDiscarded IN
       /\ grpOrdBranchFlag' = grpOrdBranchFlag
       /\ orphanEmitted' = (orphanEmitted \/ (grpOrdBranchState = "discarded" /\ emitted))
       /\ activeDropped' = (activeDropped \/ (grpOrdBranchState = "active" /\ ~emitted))
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdState, grpOrdFlag, grpOrdBranchState>>

\* grpOrdBranch = grpOrdBranch.ThenBy / ThenByDescending(expr, condition: false)
ContinueGrpOrdBranchFalse ==
    /\ grpOrdBranchState \in {"active", "discarded"}
    /\ grpOrdBranchState' = "discarded"
    /\ grpOrdBranchFlag' = IF grpOrdBranchFlag THEN grpOrdBranchFlag ELSE TRUE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdState, grpOrdFlag, orphanEmitted, activeDropped>>

\* Stage transition: var g = grpOrd.Having(pred, condition) (or Skip/Take on IGroupedSpecificationBuilder)
\* Builder_GroupBy.cs:59-76, 242-298 returns a fresh GroupedSpecificationBuilder (stripping
\* OrderedGroupedSpecificationBuilder) so ThenBy cannot be called on g; retires primary fluent handle
\* while staying in the grouped stage (hasGroupBy) and leaving any saved grpOrdBranch untouched.
GroupHavingFromOrdered ==
    /\ grpOrdState \in {"active", "discarded"}
    /\ grpOrdState' = "none"
    /\ grpOrdFlag' = FALSE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

\* Stage transition on branched/sibling handle: var g = grpOrdBranch.Having(pred, condition) (or Skip/Take)
\* Strips OrderedGroupedSpecificationBuilder on grpOrdBranch while leaving saved grpOrd untouched.
GroupHavingFromBranch ==
    /\ grpOrdBranchState \in {"active", "discarded"}
    /\ grpOrdBranchState' = "none"
    /\ grpOrdBranchFlag' = FALSE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdState, grpOrdFlag, orphanEmitted, activeDropped>>

\* Calling grpOrd.Having(pred, true | false) or grpOrdBranch.Having(pred, true | false) (or Skip/Take)
\* while keeping the saved ordered handle: allocates a new GroupedSpecificationBuilder without mutating
\* any saved handle's immutable IsChainDiscarded.
GroupHavingKeepOrdered ==
    /\ ~(grpOrdState = "none" /\ grpOrdBranchState = "none")
    /\ UNCHANGED vars

\* EnableCache / WithCacheKey(..., condition: true | false) — Builder_Cache.cs:76-87, 152-163
\* and grouped post-Select EnableCache / WithCacheKey — Builder_GroupBy.cs:528-608.
\* Returns builder without reading or writing any IsChainDiscarded flag.
EnableCacheTrue ==
    UNCHANGED vars

EnableCacheFalse ==
    UNCHANGED vars

\* Async continuation resumes on another thread.
\* Per-builder IsChainDiscarded lives on each heap builder instance (entity and grouped),
\* not [ThreadStatic], so thread hops leave every handle's flag unchanged.
SwitchThread ==
    UNCHANGED vars

\* Full model: any legal sequence of public builder calls (saved handles, fluent handoffs,
\* single-call GroupBy stage entry, handle branching, sibling grouped chains, Having/Skip/Take
\* stage transitions, EnableCache/WithCacheKey, and async thread hops).
Next ==
    \/ IncludeTrue
    \/ IncludeFalse
    \/ IncludeTrueFromOrder
    \/ IncludeFalseFromOrder
    \/ ThenIncludeTrue
    \/ ThenIncludeFalse
    \/ BranchThenIncludeTrue
    \/ BranchThenIncludeFalse
    \/ ContinueIncBranchTrue
    \/ ContinueIncBranchFalse
    \/ OrderByTrue
    \/ OrderByFalse
    \/ OrderByTrueFromInclude
    \/ OrderByFalseFromInclude
    \/ ThenByTrue
    \/ ThenByFalse
    \/ BranchThenByTrue
    \/ BranchThenByFalse
    \/ ContinueOrdBranchTrue
    \/ ContinueOrdBranchFalse
    \/ GroupBy
    \/ GroupByFromInclude
    \/ GroupByFromOrder
    \/ GroupOrderByTrue
    \/ GroupOrderByFalse
    \/ GroupThenByTrue
    \/ GroupThenByFalse
    \/ BranchGroupThenByTrue
    \/ BranchGroupThenByFalse
    \/ SiblingGroupOrderByTrue
    \/ SiblingGroupOrderByFalse
    \/ ContinueGrpOrdBranchTrue
    \/ ContinueGrpOrdBranchFalse
    \/ GroupHavingFromOrdered
    \/ GroupHavingFromBranch
    \/ GroupHavingKeepOrdered
    \/ EnableCacheTrue
    \/ EnableCacheFalse
    \/ SwitchThread

Spec == Init /\ [][Next]_vars

\* Linear-only subset: strictly one fluent chain at a time on one specification and one thread,
\* starting a new entity chain retires the previous entity handle, and once GroupBy enters the
\* grouped stage (hasGroupBy = TRUE), the chain stays in the grouped stage (GroupByPlan persists).
LinearIncludeTrue ==
    /\ ~hasGroupBy
    /\ incState' = "active"
    /\ incFlag' = FALSE
    /\ ordState' = "none"
    /\ ordFlag' = FALSE
    /\ grpOrdState' = "none"
    /\ grpOrdFlag' = FALSE
    /\ UNCHANGED <<hasGroupBy, incBranchState, incBranchFlag, ordBranchState, ordBranchFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

LinearIncludeFalse ==
    /\ ~hasGroupBy
    /\ incState' = "discarded"
    /\ incFlag' = TRUE
    /\ ordState' = "none"
    /\ ordFlag' = FALSE
    /\ grpOrdState' = "none"
    /\ grpOrdFlag' = FALSE
    /\ UNCHANGED <<hasGroupBy, incBranchState, incBranchFlag, ordBranchState, ordBranchFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

LinearOrderByTrue ==
    /\ ~hasGroupBy
    /\ incState' = "none"
    /\ incFlag' = FALSE
    /\ ordState' = "active"
    /\ ordFlag' = FALSE
    /\ grpOrdState' = "none"
    /\ grpOrdFlag' = FALSE
    /\ UNCHANGED <<hasGroupBy, incBranchState, incBranchFlag, ordBranchState, ordBranchFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

LinearOrderByFalse ==
    /\ ~hasGroupBy
    /\ incState' = "none"
    /\ incFlag' = FALSE
    /\ ordState' = "discarded"
    /\ ordFlag' = TRUE
    /\ grpOrdState' = "none"
    /\ grpOrdFlag' = FALSE
    /\ UNCHANGED <<hasGroupBy, incBranchState, incBranchFlag, ordBranchState, ordBranchFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

LinearGroupBy ==
    /\ ~hasGroupBy
    /\ incState' = "none"
    /\ incFlag' = FALSE
    /\ ordState' = "none"
    /\ ordFlag' = FALSE
    /\ hasGroupBy' = TRUE
    /\ grpOrdState' = "none"
    /\ grpOrdFlag' = FALSE
    /\ UNCHANGED <<incBranchState, incBranchFlag, ordBranchState, ordBranchFlag,
                   grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

LinearGroupOrderByTrue ==
    /\ hasGroupBy
    /\ grpOrdState' = "active"
    /\ grpOrdFlag' = FALSE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

LinearGroupOrderByFalse ==
    /\ hasGroupBy
    /\ grpOrdState' = "discarded"
    /\ grpOrdFlag' = TRUE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

LinearGroupHaving ==
    /\ hasGroupBy
    /\ grpOrdState \in {"active", "discarded"}
    /\ grpOrdState' = "none"
    /\ grpOrdFlag' = FALSE
    /\ UNCHANGED <<incState, incFlag, incBranchState, incBranchFlag,
                   ordState, ordFlag, ordBranchState, ordBranchFlag,
                   hasGroupBy, grpOrdBranchState, grpOrdBranchFlag, orphanEmitted, activeDropped>>

NextLinear ==
    \/ LinearIncludeTrue
    \/ LinearIncludeFalse
    \/ ThenIncludeTrue
    \/ ThenIncludeFalse
    \/ LinearOrderByTrue
    \/ LinearOrderByFalse
    \/ ThenByTrue
    \/ ThenByFalse
    \/ LinearGroupBy
    \/ LinearGroupOrderByTrue
    \/ LinearGroupOrderByFalse
    \/ GroupThenByTrue
    \/ GroupThenByFalse
    \/ LinearGroupHaving

SpecLinear == Init /\ [][NextLinear]_vars

\* Promise 1: Never emit a ThenInclude or ThenBy (entity or grouped) when its own chain was discarded.
NoOrphanContinuation == ~orphanEmitted

\* Promise 2: Never silently drop a ThenInclude(true) or ThenBy(true) (entity or grouped) while its own chain is active.
NoSilentDrop == ~activeDropped

TypeOK ==
    /\ incState \in {"none", "active", "discarded"}
    /\ incFlag \in BOOLEAN
    /\ incBranchState \in {"none", "active", "discarded"}
    /\ incBranchFlag \in BOOLEAN
    /\ ordState \in {"none", "active", "discarded"}
    /\ ordFlag \in BOOLEAN
    /\ ordBranchState \in {"none", "active", "discarded"}
    /\ ordBranchFlag \in BOOLEAN
    /\ hasGroupBy \in BOOLEAN
    /\ grpOrdState \in {"none", "active", "discarded"}
    /\ grpOrdFlag \in BOOLEAN
    /\ grpOrdBranchState \in {"none", "active", "discarded"}
    /\ grpOrdBranchFlag \in BOOLEAN
    /\ orphanEmitted \in BOOLEAN
    /\ activeDropped \in BOOLEAN

====
