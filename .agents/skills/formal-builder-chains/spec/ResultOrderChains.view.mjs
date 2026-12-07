export const title = "Post-Projection Ordering Chain State (staged Select/SelectMany and grouped post-select OrderBy)";

const handles = (v) => [
  [v.entState, v.entFlag],
  [v.projOrdState, v.projOrdFlag],
  [v.projOrdBranchState, v.projOrdBranchFlag],
  [v.grpResOrdState, v.grpResOrdFlag],
  [v.grpResOrdBranchState, v.grpResOrdBranchFlag],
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
    if (v.projStage === "projected" && v.grpStage === "selected") return "Projected & grouped result (unordered)";
    if (v.projStage === "projected" && v.grpStage === "grouped") return "Projected & grouped (before Select)";
    if (v.projStage === "projected") return "Projected (unordered)";
    if (v.grpStage === "selected") return "Grouped result (unordered)";
    if (v.grpStage === "grouped") return "Grouped (before Select)";
    return "Start";
  }
  if (hasActive && hasDiscarded) return "Active and discarded handles";
  if (hasActive) return "Active handle(s)";
  return "Discarded handle(s)";
};

export const step = (action, from, to) => {
  if (from.orphanEmitted && from.activeDropped) return null;
  if ((from.orphanEmitted || from.activeDropped) && !(to.orphanEmitted && to.activeDropped)) return null;
  switch (action) {
    case "SelectOrSelectMany":
    case "SelectFromEntity":
    case "LinearSelect":
      return "Select / SelectMany (enter projected stage)";
    case "GroupBy1Arg":
    case "GroupBy1ArgFromEntity":
    case "LinearGroupBy1Arg":
      return "GroupBy(key) (enter grouped stage)";
    case "GroupSelect":
    case "LinearGroupSelect":
      return "Select (enter grouped result stage)";
    case "GroupBy2Arg":
    case "GroupBy2ArgFromEntity":
    case "LinearGroupBy2Arg":
      return "GroupBy(key, result) (enter grouped result stage)";
    case "EntityOrderByTrue":
    case "ProjectedOrderByTrue":
    case "SiblingProjectedOrderByTrue":
    case "GroupedResultOrderByTrue":
    case "SiblingGroupedResultOrderByTrue":
    case "LinearEntityOrderByTrue":
    case "LinearProjectedOrderByTrue":
    case "LinearGroupedResultOrderByTrue":
      return "start chain (true)";
    case "EntityOrderByFalse":
    case "ProjectedOrderByFalse":
    case "SiblingProjectedOrderByFalse":
    case "GroupedResultOrderByFalse":
    case "SiblingGroupedResultOrderByFalse":
    case "LinearEntityOrderByFalse":
    case "LinearProjectedOrderByFalse":
    case "LinearGroupedResultOrderByFalse":
      return "start chain (false)";
    case "EntityThenByTrue":
    case "ProjectedThenByTrue":
    case "ContinueProjOrdBranchTrue":
    case "GroupedResultThenByTrue":
    case "ContinueGrpResOrdBranchTrue":
      return to.orphanEmitted && !from.orphanEmitted
        ? "continue chain (true) [orphan!]"
        : to.activeDropped && !from.activeDropped
          ? "continue chain (true) [dropped!]"
          : "continue chain (true)";
    case "BranchProjectedThenByTrue":
    case "BranchGroupedResultThenByTrue":
      return to.orphanEmitted && !from.orphanEmitted
        ? "branch handle (true) [orphan!]"
        : to.activeDropped && !from.activeDropped
          ? "branch handle (true) [dropped!]"
          : "branch handle (true)";
    case "EntityThenByFalse":
    case "ProjectedThenByFalse":
    case "ContinueProjOrdBranchFalse":
    case "GroupedResultThenByFalse":
    case "ContinueGrpResOrdBranchFalse":
      return "continue chain (false)";
    case "BranchProjectedThenByFalse":
    case "BranchGroupedResultThenByFalse":
      return "branch handle (false)";
    case "StripProjectedOrderPrimary":
    case "StripProjectedOrderBranch":
    case "StripProjectedOrderKeepSaved":
    case "LinearStripProjectedOrder":
      return "strip projected ordered handle";
    case "StripGroupedResultPrimary":
    case "StripGroupedResultBranch":
    case "StripGroupedResultKeepSaved":
    case "LinearStripGroupedResult":
      return "strip grouped result ordered handle";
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
  if (list.every(([s]) => s === "none")) return v.projStage === "none" && v.grpStage === "none" ? "start" : "building";
  return "building";
};

export const colors = {
  start: "blue",
  building: "teal",
  broken: "pink",
};
