export const title = "Specification Builder Chain State (entity and grouped per-builder IsChainDiscarded)";

const handles = (v) => [
  [v.incState, v.incFlag],
  [v.incBranchState, v.incBranchFlag],
  [v.ordState, v.ordFlag],
  [v.ordBranchState, v.ordBranchFlag],
  [v.grpOrdState, v.grpOrdFlag],
  [v.grpOrdBranchState, v.grpOrdBranchFlag],
];

export const state = (v) => {
  if (v.orphanEmitted && v.activeDropped) return "Both rules broken";
  if (v.orphanEmitted) return "Orphan continuation emitted";
  if (v.activeDropped) return "Active continuation dropped";

  const list = handles(v);
  const exposed = list.some(([s, f]) => s === "discarded" && !f);
  const clobbered = list.some(([s, f]) => s === "active" && f);
  if (exposed && clobbered) return "Handles out of sync (exposed & clobbered)";
  if (exposed) return "Discarded handle exposed (flag clear)";
  if (clobbered) return "Active handle clobbered (flag discarded)";

  const hasActive = list.some(([s]) => s === "active");
  const hasDiscarded = list.some(([s]) => s === "discarded");
  if (!hasActive && !hasDiscarded) {
    return v.hasGroupBy ? "Grouped (unordered)" : "Start";
  }
  if (hasActive && hasDiscarded) return "Active and discarded handles";
  if (hasActive) return "Active handle(s)";
  return "Discarded handle(s)";
};

export const step = (action, from, to) => {
  if (from.orphanEmitted && from.activeDropped) return null;
  if ((from.orphanEmitted || from.activeDropped) && !(to.orphanEmitted && to.activeDropped)) return null;
  switch (action) {
    case "GroupBy":
    case "GroupByFromInclude":
    case "GroupByFromOrder":
    case "LinearGroupBy":
      return "GroupBy (enter grouped stage)";
    case "IncludeTrue":
    case "OrderByTrue":
    case "GroupOrderByTrue":
    case "SiblingGroupOrderByTrue":
    case "LinearIncludeTrue":
    case "LinearOrderByTrue":
    case "LinearGroupOrderByTrue":
      return "start chain (true)";
    case "IncludeFalse":
    case "OrderByFalse":
    case "GroupOrderByFalse":
    case "SiblingGroupOrderByFalse":
    case "LinearIncludeFalse":
    case "LinearOrderByFalse":
    case "LinearGroupOrderByFalse":
      return "start chain (false)";
    case "IncludeTrueFromOrder":
    case "OrderByTrueFromInclude":
      return "handoff to new chain (true)";
    case "IncludeFalseFromOrder":
    case "OrderByFalseFromInclude":
      return "handoff to new chain (false)";
    case "ThenIncludeTrue":
    case "ThenByTrue":
    case "GroupThenByTrue":
    case "ContinueIncBranchTrue":
    case "ContinueOrdBranchTrue":
    case "ContinueGrpOrdBranchTrue":
      return to.orphanEmitted && !from.orphanEmitted
        ? "continue chain (true) [orphan!]"
        : to.activeDropped && !from.activeDropped
          ? "continue chain (true) [dropped!]"
          : "continue chain (true)";
    case "BranchThenIncludeTrue":
    case "BranchThenByTrue":
    case "BranchGroupThenByTrue":
      return to.orphanEmitted && !from.orphanEmitted
        ? "branch handle (true) [orphan!]"
        : to.activeDropped && !from.activeDropped
          ? "branch handle (true) [dropped!]"
          : "branch handle (true)";
    case "ThenIncludeFalse":
    case "ThenByFalse":
    case "GroupThenByFalse":
    case "ContinueIncBranchFalse":
    case "ContinueOrdBranchFalse":
    case "ContinueGrpOrdBranchFalse":
      return "continue chain (false)";
    case "BranchThenIncludeFalse":
    case "BranchThenByFalse":
    case "BranchGroupThenByFalse":
      return "branch handle (false)";
    case "GroupHavingFromOrdered":
    case "GroupHavingFromBranch":
    case "GroupHavingKeepOrdered":
    case "LinearGroupHaving":
      return "Having (strip ordered stage)";
    case "EnableCacheTrue":
      return "EnableCache(true)";
    case "EnableCacheFalse":
      return "EnableCache(false)";
    case "SwitchThread":
      return "await switches thread";
    default:
      return action;
  }
};

export const group = (v) => {
  if (v.orphanEmitted || v.activeDropped) return "broken";
  const list = handles(v);
  if (list.some(([s, f]) => (s === "discarded" && !f) || (s === "active" && f))) return "broken";
  if (list.every(([s]) => s === "none")) return v.hasGroupBy ? "building" : "start";
  return "building";
};

export const colors = {
  start: "blue",
  building: "teal",
  broken: "pink",
};
