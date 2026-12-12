using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Target = OpenSpecification.Analyzers.ExecutionTargetFlags;

namespace OpenSpecification.Analyzers;

// OSPEC003, OSPEC004 and OSPEC007 check how a specification is used at a call site.
internal sealed class ExecutionDiagnostics(SpecificationModel model)
{
    private enum Kind { None, Paged, ScalarOrStream, List, Evaluate, Bulk }

    private readonly KnownSymbols _symbols = model.Symbols;
    private readonly ConditionalWeakTable<IOperation, BodyLocalState> _bodyLocals = new();

    // Reject unrelated method names before looking up symbols. A matching name on
    // its own is insufficient, e.g. an ordinary EF query also has a CountAsync.
    private static (Kind Kind, Target Targets) Classify(string method) => method switch
    {
        "PagedListAsync" => (Kind.Paged, Target.ReadRepository),
        "ToPagedListAsync" => (Kind.Paged, Target.DbSetExtensions),
        "EvaluatePaged" => (Kind.Paged, Target.Specification | Target.InMemorySpecificationEvaluator),
        "Evaluate" => (Kind.Evaluate, Target.Specification | Target.InMemorySpecificationEvaluator),
        "FirstOrDefaultAsync" or "SingleOrDefaultAsync" or "CountAsync" or "AnyAsync" or "AsAsyncEnumerable"
            => (Kind.ScalarOrStream, Target.ReadRepository | Target.DbSetExtensions),
        "ListAsync" => (Kind.List, Target.ReadRepository),
        "ToListAsync" or "ToEnumerableAsync" => (Kind.List, Target.DbSetExtensions),
        "DeleteRangeAsync" => (Kind.Bulk, Target.Repository),
        "ExecuteDeleteAsync" or "ExecuteUpdateAsync" => (Kind.Bulk, Target.Repository | Target.DbSetExtensions),
        _ => default,
    };

    public void Analyze(IInvocationOperation call, in OperationAnalysisContext context)
    {
        var (kind, targets) = Classify(call.TargetMethod.Name);
        if (kind == Kind.None) return;

        // Only DbSetExtensions executes specifications through static methods.
        if (call.TargetMethod.IsStatic) targets &= Target.DbSetExtensions;
        var actual = _symbols.GetExecutionTargetFlags(call.TargetMethod.ContainingType);
        var match = targets & actual;
        if (match == Target.None) return;

        // spec.Evaluate(...) puts the specification on the receiver. All other
        // forms use the bound parameter, including extension and named arguments.
        if ((match & Target.Specification) != 0 && call.Instance is { } instance)
        {
            Check(call, kind, instance, (actual & Target.Projection) != 0, null, in context);
            return;
        }

        foreach (var argument in call.Arguments)
        {
            if (argument.Parameter?.Type is INamedTypeSymbol parameter && _symbols.IsSpecificationInterface(parameter))
            {
                Check(call, kind, argument.Value, _symbols.IsProjectionInterface(parameter), parameter.TypeArguments[0], in context);
            }
        }
    }

    private void Check(IInvocationOperation call, Kind kind, IOperation value, bool projected,
        ITypeSymbol? entityType, in OperationAnalysisContext context)
    {
        if (!projected && kind is Kind.List or Kind.Evaluate) return;

        var resolved = Resolve(value);
        if (kind == Kind.Bulk && !projected && entityType is not null)
        {
            var projection = ProjectionOf(value, entityType);
            if (projection is null && !ReferenceEquals(value, resolved))
                projection = ProjectionOf(resolved, entityType);

            if (projection is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.BulkProjectionNotSupported,
                    BuilderCalls.NameLocation(call.Syntax), ProjectionName(projection), call.TargetMethod.Name));
            }
        }

        var spec = BuilderCalls.Strip(resolved);
        var pair = Composition(spec);
        var source = Inspect(pair is null ? spec : Resolve(pair.Value.Source));
        var result = pair is null ? default : Inspect(Resolve(pair.Value.Projection));
        var traps = pair is null ? source.Traps : CombinedTraps(source.Traps, result.Traps);

        var paging = kind == Kind.Paged ? traps & (projected ? Traps.Paging : Traps.EntityPaging) : Traps.None;
        var rejectsAction = kind switch
        {
            Kind.List => (traps & Traps.EntityPostProcessing) != 0,
            Kind.Evaluate => (traps & Traps.Grouped) != 0 && (traps & Traps.EntityPostProcessing) != 0,
            _ => (traps & Traps.AnyPostProcessing) != 0,
        };

        if (paging == Traps.None && !rejectsAction) return;

        var name = pair is { } operands
            ? CompositionName(operands, source.Declaration, result.Declaration)
            : BuilderCalls.SpecificationName(source.Declaration!);
        var location = BuilderCalls.NameLocation(call.Syntax);
        if (paging != Traps.None)
        {
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.PagedWithSkipTake, location, name,
                Describe(paging), call.TargetMethod.Name));
        }

        if (rejectsAction)
        {
            var entityOnly = kind is Kind.List or Kind.Evaluate;
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.PostProcessingNotSupported, location, name,
                entityOnly ? "an entity-level PostProcessingAction" : "a PostProcessingAction",
                call.TargetMethod.Name,
                entityOnly
                    ? "Remove the entity-level PostProcessingAction or move it to a projection-level PostProcessingAction."
                    : "Remove the PostProcessingAction, or use ListAsync, ToListAsync, ToEnumerableAsync or Evaluate."));
        }
    }

    // Inspect conversions for the projection interface of this entity, preferring
    // the original expression so an upcast still names the concrete specification.
    private IOperation? ProjectionOf(IOperation value, ITypeSymbol entityType)
    {
        IOperation? projection = null;
        while (true)
        {
            if (_symbols.ImplementsProjectionFor(value.Type, entityType)) projection = value;
            if (value is not IConversionOperation conversion) return projection;
            value = conversion.Operand;
        }
    }

    // WithProjectionOf copies only entity clauses from the source and result clauses from the projection.
    private static Traps CombinedTraps(Traps source, Traps projection)
    {
        var combined = (source & (Traps.EntityPaging | Traps.EntityPostProcessing))
            | (projection & (Traps.ProjectionPaging | Traps.ProjectionPostProcessing | Traps.Grouped));
        if ((combined & (Traps.EntityPostProcessing | Traps.ProjectionPostProcessing)) != 0)
            combined |= Traps.AnyPostProcessing;
        return combined;
    }

    // A remaining local contributes only facts shared by all constructors of its
    // concrete type. Do not follow another initializer or expand a nested composition.
    private (Traps Traps, ISymbol? Declaration) Inspect(IOperation value)
    {
        return BuilderCalls.Strip(value) switch
        {
            IObjectCreationOperation { Constructor: { } ctor, Type: { } type } =>
                (model.ConstructorFacts(ctor)?.ExecutionTraps ?? Traps.None, type),
            IInvocationOperation call when _symbols.IsSpecificationFor(call.TargetMethod) =>
                BuilderCalls.LambdaOf(call) is { } lambda ? (model.InlineFacts(lambda).ExecutionTraps, call.TargetMethod) : default,
            IInvocationOperation call when _symbols.IsWithProjectionOf(call.TargetMethod) => default,
            { Type: INamedTypeSymbol { TypeKind: TypeKind.Class } type } => (model.TypeTraps(type), type),
            _ => default,
        };
    }

    private (IOperation Source, IOperation Projection)? Composition(IOperation spec)
    {
        if (spec is not IInvocationOperation call || !_symbols.IsWithProjectionOf(call.TargetMethod)
            || call.Arguments.Length != 2) return null;

        var first = call.Arguments[0];
        var second = call.Arguments[1];
        return (first.Parameter?.Ordinal, second.Parameter?.Ordinal) switch
        {
            (0, 1) => (first.Value, second.Value),
            (1, 0) => (second.Value, first.Value),
            _ => null,
        };
    }

    // Bulk operations report the type supplied at the call. Other diagnostics prefer
    // the declaration where we found the clauses, even for a local initializer.
    private string ProjectionName(IOperation spec)
        => Composition(spec) is { } pair ? CompositionName(pair, null, null) : OperandName(spec);

    private string CompositionName((IOperation Source, IOperation Projection) pair, ISymbol? source, ISymbol? projection)
    {
        var left = source is null ? OperandName(BuilderCalls.Strip(pair.Source)) : BuilderCalls.SpecificationName(source);
        var right = projection is null ? OperandName(BuilderCalls.Strip(pair.Projection)) : BuilderCalls.SpecificationName(projection);
        return $"{left}.WithProjectionOf({right})";
    }

    private string OperandName(IOperation value)
    {
        if (value is IInvocationOperation call && _symbols.IsSpecificationFor(call.TargetMethod))
            return BuilderCalls.SpecificationName(call.TargetMethod);

        return value.Type is INamedTypeSymbol { TypeArguments.Length: > 0 } named
            ? named.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
            : value.Type?.Name ?? "Specification";
    }

    private IOperation Resolve(IOperation value)
    {
        if (BuilderCalls.Strip(value) is not ILocalReferenceOperation { Local.IsRef: false } local) return value;

        IOperation root = local;
        while (root.Parent is { } parent) root = parent;
        return _bodyLocals.GetValue(root, static body => new BodyLocalState(body))
            .TryGetSingleAssignmentInitializer(local.Local) ?? value;
    }

    private static string Describe(Traps traps)
    {
        var parts = new List<string>();
        if ((traps & Traps.Skip) != 0) parts.Add("Skip");
        if ((traps & Traps.Take) != 0) parts.Add("Take");
        if ((traps & Traps.ProjectedSkip) != 0) parts.Add("a post-projection Skip");
        if ((traps & Traps.ProjectedTake) != 0) parts.Add("a post-projection Take");
        if ((traps & Traps.GroupSkip) != 0) parts.Add("a group Skip");
        if ((traps & Traps.GroupTake) != 0) parts.Add("a group Take");
        return string.Join(" and ", parts);
    }

    // Inspect a method body once, on demand. A null entry means we cannot rely on the
    // initializer, even if the declaration appears later in the operation walk.
    private sealed class BodyLocalState
    {
        private readonly Dictionary<ILocalSymbol, IOperation?> _initializers = new(SymbolEqualityComparer.Default);

        public BodyLocalState(IOperation root)
        {
            foreach (var operation in root.DescendantsAndSelf())
            {
                if (operation is IVariableDeclaratorOperation { Symbol.IsRef: false } declarator
                    && !_initializers.ContainsKey(declarator.Symbol))
                {
                    _initializers[declarator.Symbol] = declarator.Initializer?.Value
                        ?? (declarator.Parent as IVariableDeclarationOperation)?.Initializer?.Value;
                }
                else if (operation is ILocalReferenceOperation reference && !IsOrdinaryRead(reference))
                {
                    _initializers[reference.Local] = null;
                }
            }
        }

        public IOperation? TryGetSingleAssignmentInitializer(ILocalSymbol local)
            => _initializers.TryGetValue(local, out var initializer) ? initializer : null;

        private static bool IsOrdinaryRead(ILocalReferenceOperation reference)
        {
            IOperation current = reference;
            while (current.Parent is IConversionOperation conversion)
            {
                current = conversion;
            }

            return current.Parent switch
            {
                IArgumentOperation { Parameter.RefKind: RefKind.None } => true,
                IBinaryOperation or IIsPatternOperation or IIsTypeOperation => true,
                ISimpleAssignmentOperation { IsRef: false } assignment => ReferenceEquals(assignment.Value, current),
                IReturnOperation { Syntax: ReturnStatementSyntax { Expression: not RefExpressionSyntax } } => true,
                IInvocationOperation call => ReferenceEquals(call.Instance, current),
                IMemberReferenceOperation member => ReferenceEquals(member.Instance, current),
                IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol.IsRef: false } } => true,
                _ => false,
            };
        }
    }
}
