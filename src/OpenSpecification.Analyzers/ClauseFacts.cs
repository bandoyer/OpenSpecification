using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace OpenSpecification.Analyzers;

[Flags]
internal enum Traps
{
    None = 0,
    Skip = 1,
    Take = 2,
    ProjectedSkip = 4,
    ProjectedTake = 8,
    GroupSkip = 16,
    GroupTake = 32,
    AnyPostProcessing = 64,
    EntityPostProcessing = 128,
    ProjectionPostProcessing = 256,
    Grouped = 512,
    EntityPaging = Skip | Take,
    ProjectionPaging = ProjectedSkip | ProjectedTake | GroupSkip | GroupTake,
    Paging = EntityPaging | ProjectionPaging,
}

// Facts about unconditional calls, in execution order. Each constructor extends the facts of
// its initializer without mutating them. Only calls in the current body can receive warnings.
internal sealed class ClauseFacts
{
    private enum Clause
    {
        GroupBy, Distinct, EntityOrder, ProjectedOrder, GroupOrder, GroupedResultOrder,
        EntityPaging, EntitySkip, EntityTake, ProjectedSkip, ProjectedTake, GroupSkip, GroupTake,
        Count
    }

    private struct Occurrence
    {
        public BuilderCall? First;
        public BuilderCall? Here;
    }

    private readonly Occurrence[] _calls = new Occurrence[(int)Clause.Count];
    private readonly List<BuilderCall>? _duplicates;
    private readonly BuilderCall? _selector;
    private readonly BuilderCall? _conflictingSelector;

    public Traps ExecutionTraps { get; }

    public ClauseFacts(IReadOnlyList<BuilderCall> calls, ClauseFacts? prior = null)
    {
        if (prior is not null)
        {
            _selector = prior._selector;
            ExecutionTraps = prior.ExecutionTraps;
            for (var i = 0; i < _calls.Length; i++)
            {
                _calls[i].First = prior._calls[i].First;
            }
        }

        foreach (var call in calls)
        {
            if (call is { Stage: Stage.Entity, Name: "Select" or "SelectMany" or "GroupBy" })
            {
                _selector ??= call;
                if (call.Name != _selector.Name) _conflictingSelector ??= call;
            }

            var duplicate = false;
            switch (call)
            {
                case { Name: "GroupBy", Stage: Stage.Entity }:
                    duplicate = Record(Clause.GroupBy, call);
                    ExecutionTraps |= Traps.Grouped;
                    break;
                case { Name: "Distinct" }:
                    Record(Clause.Distinct, call);
                    break;
                case { IsPrimaryOrder: true }:
                    duplicate = Record(call.Stage switch
                    {
                        Stage.Grouped => Clause.GroupOrder,
                        Stage.GroupedResult => Clause.GroupedResultOrder,
                        Stage.Projected => Clause.ProjectedOrder,
                        _ => Clause.EntityOrder,
                    }, call);
                    break;
                case { Name: "Skip" or "Take" }:
                    var (clause, shared, trap) = Paging(call);
                    if (call.Stage == Stage.Entity) Record(Clause.EntityPaging, call);
                    duplicate = Record(clause, call) || (shared is { } other && First(other) is not null);
                    // Skip(0) and unknown offsets count for clause conflicts, but do not prove
                    // that an external page will fail. Negative constants fail at construction.
                    if (call.Name == "Skip" ? call.ConstantCount is > 0 : call.ConstantCount is null or >= 0)
                    {
                        ExecutionTraps |= trap;
                    }
                    break;
                case { Name: "PostProcessingAction" }:
                    ExecutionTraps |= Traps.AnyPostProcessing |
                        (call.IsEntityPostProcessing ? Traps.EntityPostProcessing : Traps.ProjectionPostProcessing);
                    break;
            }

            if (duplicate) (_duplicates ??= []).Add(call);
        }
    }

    private bool Record(Clause clause, BuilderCall call)
    {
        ref var occurrence = ref _calls[(int)clause];
        var repeated = occurrence.First is not null;
        occurrence.First ??= call;
        occurrence.Here ??= call;
        return repeated;
    }

    // Entity and projected paging share duplicate checks, but OSPEC002 distinguishes
    // their stages. Grouped paging has its own bounds, including after grouped Select.
    private static (Clause Clause, Clause? SharedWith, Traps Trap) Paging(BuilderCall call) => call switch
    {
        { Stage: Stage.Entity, Name: "Skip" } => (Clause.EntitySkip, Clause.ProjectedSkip, Traps.Skip),
        { Stage: Stage.Entity } => (Clause.EntityTake, Clause.ProjectedTake, Traps.Take),
        { Stage: Stage.Projected, Name: "Skip" } => (Clause.ProjectedSkip, Clause.EntitySkip, Traps.ProjectedSkip),
        { Stage: Stage.Projected } => (Clause.ProjectedTake, Clause.EntityTake, Traps.ProjectedTake),
        { Name: "Skip" } => (Clause.GroupSkip, null, Traps.GroupSkip),
        _ => (Clause.GroupTake, null, Traps.GroupTake),
    };

    private BuilderCall? First(Clause clause) => _calls[(int)clause].First;
    private BuilderCall? Here(Clause clause) => _calls[(int)clause].Here;
    private BuilderCall? LocalOrInherited(Clause clause) => Here(clause) ?? First(clause);

    // Prefer the first clause's location in this body. If it came from a chained
    // constructor, point to the second. Never repeat a conflict inherited in full.
    private Location? Conflict(Clause first, Clause second)
        => First(first) is not null && First(second) is not null
            ? (Here(first) ?? Here(second))?.Location
            : null;

    public void Report(ISymbol declaration, bool isProjection, Action<Diagnostic> report)
    {
        if (_duplicates is not null)
        {
            foreach (var call in _duplicates)
            {
                var (shown, exception) = DuplicateDescription(call);
                var hint = call.IsPrimaryOrder
                    ? "Use ThenBy or ThenByDescending for secondary ordering."
                    : "Remove the duplicate call.";
                report(Diagnostic.Create(Descriptors.DuplicateCall, call.Location, BuilderCalls.SpecificationName(declaration), shown, exception, hint));
            }
        }

        if (!isProjection) return;

        if (_conflictingSelector is { } conflict)
        {
            report(Diagnostic.Create(Descriptors.ConcurrentSelectors, conflict.Location, BuilderCalls.SpecificationName(declaration), _selector!.Name, conflict.Name));
        }

        ReportStageConflicts(declaration, report);
    }

    private static (string Shown, string Exception) DuplicateDescription(BuilderCall call) => call switch
    {
        { Name: "Skip" or "Take" } => (call.Stage is Stage.Grouped or Stage.GroupedResult ? "the group " + call.Name : call.Name,
            "Duplicate" + call.Name + "Exception"),
        { Name: "GroupBy" } => ("GroupBy", "DuplicateGroupByException"),
        { Stage: Stage.Projected } => ("Select(...)." + call.Name, "DuplicateOrderChainException"),
        { Stage: Stage.Grouped } => ("GroupBy(...)." + call.Name, "DuplicateOrderChainException"),
        { Stage: Stage.GroupedResult } => ("GroupBy(...).Select(...)." + call.Name, "DuplicateOrderChainException"),
        _ => (call.Name, "DuplicateOrderChainException"),
    };

    private void ReportStageConflicts(ISymbol declaration, Action<Diagnostic> report)
    {
        void Warn(Location location, string problem, string fix)
            => report(Diagnostic.Create(Descriptors.EntityOrderWithProjectionOrder, location, BuilderCalls.SpecificationName(declaration), problem, fix));

        var order = LocalOrInherited(Clause.EntityOrder)?.Name;
        var page = LocalOrInherited(Clause.EntityPaging)?.Name;

        if (First(Clause.GroupBy) is not null)
        {
            if (Conflict(Clause.EntityOrder, Clause.GroupBy) is { } orderLocation)
                Warn(orderLocation, $"orders entities with {order} before GroupBy",
                    $"Order groups with Query.GroupBy(...).OrderBy(...) or results after Select, and remove the entity {order}.");

            if (Conflict(Clause.EntityPaging, Clause.GroupBy) is { } pageLocation)
                Warn(pageLocation, $"applies entity {page} before GroupBy",
                    $"Apply Skip or Take on the grouped builder after GroupBy(...), and remove the entity {page}.");

            var groupOrder = LocalOrInherited(Clause.GroupOrder)?.Name;
            if (Conflict(Clause.GroupOrder, Clause.Distinct) is { } distinct)
                Warn(distinct, $"orders groups with GroupBy(...).{groupOrder}(...) and also calls Distinct()",
                    $"Order after Select(...).Distinct() with .OrderBy(...), or remove the group {groupOrder}.");
            else if (Conflict(Clause.GroupOrder, Clause.GroupedResultOrder) is { } result)
            {
                var resultOrder = LocalOrInherited(Clause.GroupedResultOrder)?.Name;
                Warn(result, $"combines group {groupOrder} with post-select {resultOrder}",
                    $"Keep either group {groupOrder} or post-select {resultOrder}.");
            }
            return;
        }

        if (Conflict(Clause.EntityOrder, Clause.Distinct) is { } orderDistinct)
            Warn(orderDistinct, $"orders entities with {order} and also calls Distinct()",
                $"Order after the projection with Query.Select(...).OrderBy(...), or remove the entity {order}.");
        else if (Conflict(Clause.EntityOrder, Clause.ProjectedOrder) is { } projectedOrder)
            Warn(projectedOrder, $"orders entities with {order} and also orders the projected results with Select(...).OrderBy(...)",
                $"Order after the projection with Query.Select(...).OrderBy(...), or remove the entity {order}.");

        const string pagingFix = "Use either entity Skip/Take before Select/SelectMany or post-projection Skip/Take after it, not both.";
        if (Conflict(Clause.EntityPaging, Clause.Distinct) is { } pageDistinct)
            Warn(pageDistinct, $"applies entity {page} before Distinct()",
                "Move Skip and Take after Select(...).Distinct() or SelectMany(...).Distinct().");
        else if (Conflict(Clause.EntityPaging, Clause.ProjectedOrder) is { } pageOrder)
            Warn(pageOrder, $"applies entity {page} before post-projection {LocalOrInherited(Clause.ProjectedOrder)?.Name}",
                "Move Skip and Take after Select(...).OrderBy(...) or SelectMany(...).OrderBy(...).");
        else if (Conflict(Clause.EntitySkip, Clause.ProjectedTake) is { } skipTake)
            Warn(skipTake, "combines entity Skip with post-projection Take", pagingFix);
        else if (Conflict(Clause.EntityTake, Clause.ProjectedSkip) is { } takeSkip)
            Warn(takeSkip, "combines entity Take with post-projection Skip", pagingFix);
    }
}
