using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace OpenSpecification.Analyzers;

// Reports the specifications that compile but fail at their first query. It reads only what always runs: unconditional
// builder calls in a specification subclass's constructors or in a Specification.For lambda. A call with a bool
// condition, a call under an if or a loop, a helper method, or a builder handed to other code never makes a rule fire.
/// <summary>
/// Roslyn diagnostic analyzer that reports OpenSpecification misuse at build time (<c>OSPEC001</c> to <c>OSPEC007</c>).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SpecificationAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
    [
        Descriptors.MissingSelector,
        Descriptors.EntityOrderWithProjectionOrder,
        Descriptors.PagedWithSkipTake,
        Descriptors.PostProcessingNotSupported,
        Descriptors.DuplicateCall,
        Descriptors.ConcurrentSelectors,
        Descriptors.BulkProjectionNotSupported,
    ];

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (KnownSymbols.Create(start.Compilation) is not { } symbols)
            {
                return;
            }

            var analysis = new CompilationAnalysis(start.Compilation, symbols);
            start.RegisterSymbolAction(analysis.AnalyzeType, SymbolKind.NamedType);
            start.RegisterOperationAction(analysis.AnalyzeInvocation, OperationKind.Invocation);
        });
    }

    [Flags]
    private enum ExecutionKind
    {
        None = 0,
        Paged = 1,
        RejectsPostProcessing = 2,
        ProjectionList = 4,
        Evaluate = 8,
        Bulk = 16,
        RepoMethod = 32,
        DbSetMethod = 64,
        EvaluatorMethod = 128,
    }

    private static ExecutionKind ClassifyExecutionMethod(string name) => name switch
    {
        "PagedListAsync" => ExecutionKind.Paged | ExecutionKind.RejectsPostProcessing | ExecutionKind.RepoMethod,
        "ToPagedListAsync" => ExecutionKind.Paged | ExecutionKind.RejectsPostProcessing | ExecutionKind.DbSetMethod,
        "EvaluatePaged" => ExecutionKind.Paged | ExecutionKind.RejectsPostProcessing | ExecutionKind.EvaluatorMethod,
        "FirstOrDefaultAsync" or "SingleOrDefaultAsync" or "CountAsync" or "AnyAsync" or "AsAsyncEnumerable"
            => ExecutionKind.RejectsPostProcessing | ExecutionKind.RepoMethod | ExecutionKind.DbSetMethod,
        "ListAsync" => ExecutionKind.ProjectionList | ExecutionKind.RepoMethod,
        "ToListAsync" or "ToEnumerableAsync" => ExecutionKind.ProjectionList | ExecutionKind.DbSetMethod,
        "Evaluate" => ExecutionKind.Evaluate | ExecutionKind.EvaluatorMethod,
        "DeleteRangeAsync" => ExecutionKind.RejectsPostProcessing | ExecutionKind.Bulk | ExecutionKind.RepoMethod,
        "ExecuteDeleteAsync" or "ExecuteUpdateAsync"
            => ExecutionKind.RejectsPostProcessing | ExecutionKind.Bulk | ExecutionKind.RepoMethod | ExecutionKind.DbSetMethod,
        _ => ExecutionKind.None,
    };

    [Flags]
    private enum Traps
    {
        None = 0,
        Skip = 1,
        Take = 2,
        ProjectedSkip = 4,
        ProjectedTake = 8,
        GroupSkip = 16,
        GroupTake = 32,
        MixedPaging = 64,
        AnyPostProcessing = 128,
        EntityPostProcessing = 256,
        ProjectionPostProcessing = 512,
        Grouped = 1024,
        EntityPaging = Skip | Take,
        ProjectionPaging = ProjectedSkip | ProjectedTake | GroupSkip | GroupTake,
        Paging = EntityPaging | ProjectionPaging | MixedPaging,
    }

    private readonly struct DiagnosticSink
    {
        private readonly OperationAnalysisContext _context;
        private readonly Action<Diagnostic>? _report;

        public DiagnosticSink(OperationAnalysisContext context)
        {
            _context = context;
            _report = null;
        }

        public DiagnosticSink(Action<Diagnostic> report)
        {
            _context = default;
            _report = report;
        }

        public void Report(Diagnostic diagnostic)
        {
            if (_report is not null)
            {
                _report(diagnostic);
            }
            else
            {
                _context.ReportDiagnostic(diagnostic);
            }
        }
    }

    // Per-executable-body local variable table built lazily on the first triggering execution call in a single O(N)
    // walk of the body's IOperation blocks, giving O(1) single-assignment lookup for every subsequent call in the body.
    internal sealed class BodyLocalState
    {
        private readonly Dictionary<ILocalSymbol, IOperation> _initializers;
        private readonly HashSet<ILocalSymbol> _writtenLocals;

        private BodyLocalState(Dictionary<ILocalSymbol, IOperation> initializers, HashSet<ILocalSymbol> writtenLocals)
        {
            _initializers = initializers;
            _writtenLocals = writtenLocals;
        }

        public IOperation? TryGetSingleAssignmentInitializer(ILocalSymbol local)
            => !_writtenLocals.Contains(local) && _initializers.TryGetValue(local, out var initializer)
                ? initializer
                : null;

        public static BodyLocalState Analyze(IOperation root)
        {
            var initializers = new Dictionary<ILocalSymbol, IOperation>(SymbolEqualityComparer.Default);
            var writtenLocals = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);

            foreach (var operation in root.DescendantsAndSelf())
            {
                if (operation is IVariableDeclaratorOperation declarator)
                {
                    if (!declarator.Symbol.IsRef)
                    {
                        var init = declarator.Initializer?.Value
                            ?? (declarator.Parent is IVariableDeclarationOperation decl ? decl.Initializer?.Value : null);
                        if (init is not null)
                        {
                            initializers[declarator.Symbol] = init;
                        }
                    }
                }
                else if (operation is ILocalReferenceOperation reference && IsMutableUse(reference))
                {
                    writtenLocals.Add(reference.Local);
                }
            }

            return new BodyLocalState(initializers, writtenLocals);
        }

        private static bool IsMutableUse(ILocalReferenceOperation reference)
        {
            IOperation current = reference;
            while (true)
            {
                var parent = current.Parent;
                if (parent is ITupleOperation or IConditionalOperation { IsRef: true })
                {
                    current = parent;
                    continue;
                }

                if (UnwrapParentheses(current.Syntax.Parent) is RefExpressionSyntax)
                {
                    return parent is not IVariableInitializerOperation
                    {
                        Parent: IVariableDeclaratorOperation { Symbol: { IsRef: true, RefKind: RefKind.RefReadOnly } }
                    };
                }

                if (parent is IConversionOperation conversion
                    && (conversion.Parent is ITupleOperation
                        || (conversion.Parent is IAssignmentOperation convAssign && ReferenceEquals(convAssign.Target, conversion))))
                {
                    current = conversion;
                    continue;
                }

                switch (parent)
                {
                    case IAssignmentOperation assignment when ReferenceEquals(assignment.Target, current):
                    case ISimpleAssignmentOperation { IsRef: true }:
                    case IIncrementOrDecrementOperation:
                    case IAddressOfOperation:
                    case IInvalidOperation:
                        return true;
                    case IArgumentOperation argument:
                        return argument.Parameter?.RefKind is RefKind.Ref or RefKind.Out
                            || (argument.Parameter is null
                                && argument.Syntax is ArgumentSyntax { RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword });
                    case IDynamicInvocationOperation or IDynamicObjectCreationOperation or IDynamicIndexerAccessOperation:
                        return UnwrapParentheses(current.Syntax.Parent) is ArgumentSyntax
                        {
                            RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword
                        };
                    case IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol: { IsRef: true, RefKind: not RefKind.RefReadOnly } } }:
                        return true;
                    default:
                        return false;
                }
            }
        }

        private static SyntaxNode? UnwrapParentheses(SyntaxNode? node)
        {
            while (node is ParenthesizedExpressionSyntax)
            {
                node = node.Parent;
            }

            return node;
        }
    }

    internal sealed class CompilationAnalysis
    {
        private static readonly ConditionalWeakTable<IOperation, BodyLocalState>.CreateValueCallback AnalyzeBodyCallback =
            static root => BodyLocalState.Analyze(root);

        private readonly Compilation _compilation;
        private readonly KnownSymbols _symbols;
        private readonly Func<SyntaxTree, SemanticModel> _getSemanticModel;
        private readonly Func<IMethodSymbol, Root?> _computeRoot;
        private readonly ConcurrentDictionary<SyntaxTree, SemanticModel> _models = new();
        private readonly ConcurrentDictionary<IMethodSymbol, Root?> _roots = new(SymbolEqualityComparer.Default);
        private readonly ConcurrentDictionary<IMethodSymbol, Traps> _constructorTraps = new(SymbolEqualityComparer.Default);
        private readonly ConcurrentDictionary<INamedTypeSymbol, Traps> _typeTraps = new(SymbolEqualityComparer.Default);
        private readonly ConditionalWeakTable<IOperation, BodyLocalState> _bodyLocals = new();

        public CompilationAnalysis(Compilation compilation, KnownSymbols symbols)
        {
            _compilation = compilation;
            _symbols = symbols;
            _getSemanticModel = tree => _compilation.GetSemanticModel(tree);
            _computeRoot = ComputeRoot;
        }

        // OSPEC001, 002, 005 and 006 for a specification subclass.
        public void AnalyzeType(SymbolAnalysisContext context)
        {
            if (context.Symbol is not INamedTypeSymbol { TypeKind: TypeKind.Class } type || !_symbols.DerivesFromSpecification(type))
            {
                return;
            }

            var name = type.Name;
            var isProjection = _symbols.IsProjection(type);
            foreach (var constructor in type.InstanceConstructors)
            {
                if (RootOf(constructor) is { } root)
                {
                    AnalyzeRoot(root, name, isProjection, context.ReportDiagnostic, ChainedCalls(constructor));
                }
            }

            // OSPEC001 reads the class itself only when it projects straight from Specification<T, TResult>: a subclass
            // of the user's own base may get its selector from that base, and an abstract one from its subclasses.
            if (!type.IsAbstract
                && type.BaseType is { } baseType
                && SymbolEqualityComparer.Default.Equals(baseType.OriginalDefinition, _symbols.ProjectionSpecification))
            {
                ReportMissingSelectors(type, baseType, context.ReportDiagnostic);
            }
        }

        public void AnalyzeInvocation(OperationAnalysisContext context)
        {
            var invocation = (IInvocationOperation)context.Operation;
            if (_symbols.IsSpecificationFor(invocation.TargetMethod))
            {
                AnalyzeInlineSpecification(invocation, context.ReportDiagnostic);
                return;
            }

            AnalyzeExecution(invocation, new DiagnosticSink(context));
        }

        // OSPEC001, 002, 005 and 006 for a Specification.For lambda.
        private void AnalyzeInlineSpecification(IInvocationOperation invocation, Action<Diagnostic> report)
        {
            if (LambdaOf(invocation) is not { } lambda)
            {
                return;
            }

            var name = InlineName(invocation);
            var isProjection = invocation.TargetMethod.TypeArguments.Length == 2;
            AnalyzeRoot(new Root(_symbols, lambda, lambda.Symbol.Parameters[0]), name, isProjection, report, []);

            if (!isProjection)
            {
                return;
            }

            var parameter = lambda.Symbol.Parameters[0];
            var maySetSelector = false;
            foreach (var operation in lambda.Descendants())
            {
                if ((operation is IInvocationOperation call && SetsSelector(call, ownStart: start => start is IParameterReferenceOperation own
                        && SymbolEqualityComparer.Default.Equals(own.Parameter, parameter)))
                    || (operation is IParameterReferenceOperation reference
                        && SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter)
                        && Root.Escapes(_symbols, reference)))
                {
                    maySetSelector = true;
                    break;
                }
            }

            if (!maySetSelector)
            {
                report(Diagnostic.Create(
                    Descriptors.MissingSelector,
                    NameLocation(invocation),
                    name,
                    invocation.TargetMethod.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
            }
        }

        // The chained calls are those the constructors that this(...) or base(...) runs first make on the same
        // instance; they count toward a duplicate here, and report their own duplicates on their own constructors.
        private static void AnalyzeRoot(Root root, string name, bool isProjection, Action<Diagnostic> report, IReadOnlyList<BuilderCall> chained)
        {
            var calls = root.Unconditional.ToList();
            ReportDuplicates(chained, calls, name, report);

            if (!isProjection)
            {
                return;
            }

            ReportConcurrentSelectors(chained, calls, name, report);
            ReportOrderAndGroupConflicts(chained, calls, name, report);
        }

        private static bool IsEntitySelector(BuilderCall call)
            => call is { Name: "Select" or "SelectMany" or "GroupBy", Stage: Stage.Entity };

        // OSPEC006: any two distinct selector families among Select, SelectMany and GroupBy, including across chained
        // constructors (reported only when this constructor calls a conflicting selector).
        private static void ReportConcurrentSelectors(IReadOnlyList<BuilderCall> chained, List<BuilderCall> calls, string name, Action<Diagnostic> report)
        {
            BuilderCall? first = null;
            foreach (var call in chained)
            {
                if (IsEntitySelector(call))
                {
                    first = call;
                    break;
                }
            }

            foreach (var call in calls)
            {
                if (!IsEntitySelector(call))
                {
                    continue;
                }

                if (first is null)
                {
                    first = call;
                }
                else if (call.Name != first.Name)
                {
                    report(Diagnostic.Create(Descriptors.ConcurrentSelectors, call.Location, name, first.Name, call.Name));
                    return;
                }
            }
        }

        // OSPEC002: ordering, paging and GroupBy combinations that throw NotSupportedException at evaluation, including
        // across chained constructors (reported only when this constructor contributes to the conflict).
        private static void ReportOrderAndGroupConflicts(IReadOnlyList<BuilderCall> chained, List<BuilderCall> calls, string name, Action<Diagnostic> report)
        {
            var ownGroupBy = calls.FirstOrDefault(static call => call is { Name: "GroupBy", Stage: Stage.Entity });
            var chainedGroupBy = chained.FirstOrDefault(static call => call is { Name: "GroupBy", Stage: Stage.Entity });
            var anyGroupBy = ownGroupBy ?? chainedGroupBy;

            var ownEntityOrder = calls.FirstOrDefault(static call => call is { IsPrimaryOrder: true, Stage: Stage.Entity });
            var chainedEntityOrder = chained.FirstOrDefault(static call => call is { IsPrimaryOrder: true, Stage: Stage.Entity });
            var anyEntityOrder = ownEntityOrder ?? chainedEntityOrder;

            var ownDistinct = calls.FirstOrDefault(static call => call.Name == "Distinct");
            var chainedDistinct = chained.FirstOrDefault(static call => call.Name == "Distinct");
            var anyDistinct = ownDistinct ?? chainedDistinct;

            var ownEntityPaging = calls.FirstOrDefault(static call => call is { Name: "Skip" or "Take", Stage: Stage.Entity });
            var chainedEntityPaging = chained.FirstOrDefault(static call => call is { Name: "Skip" or "Take", Stage: Stage.Entity });
            var anyEntityPaging = ownEntityPaging ?? chainedEntityPaging;

            if (anyGroupBy is not null)
            {
                if (anyEntityOrder is not null && (ownEntityOrder is not null || ownGroupBy is not null))
                {
                    var location = ownEntityOrder?.Location ?? ownGroupBy!.Location;
                    report(Diagnostic.Create(
                        Descriptors.EntityOrderWithProjectionOrder,
                        location,
                        name,
                        $"orders entities with {anyEntityOrder.Name} before GroupBy",
                        $"Order groups with Query.GroupBy(...).OrderBy(...) or results after Select, and remove the entity {anyEntityOrder.Name}."));
                }

                if (anyEntityPaging is not null && (ownEntityPaging is not null || ownGroupBy is not null))
                {
                    var location = ownEntityPaging?.Location ?? ownGroupBy!.Location;
                    report(Diagnostic.Create(
                        Descriptors.EntityOrderWithProjectionOrder,
                        location,
                        name,
                        $"applies entity {anyEntityPaging.Name} before GroupBy",
                        $"Apply Skip or Take on the grouped builder after GroupBy(...), and remove the entity {anyEntityPaging.Name}."));
                }

                var ownGroupOrder = calls.FirstOrDefault(static call => call is { IsPrimaryOrder: true, Stage: Stage.Grouped });
                var chainedGroupOrder = chained.FirstOrDefault(static call => call is { IsPrimaryOrder: true, Stage: Stage.Grouped });
                var anyGroupOrder = ownGroupOrder ?? chainedGroupOrder;
                if (anyGroupOrder is not null)
                {
                    var ownGroupedResultOrder = calls.FirstOrDefault(static call => call is { IsPrimaryOrder: true, Stage: Stage.GroupedResult });
                    var chainedGroupedResultOrder = chained.FirstOrDefault(static call => call is { IsPrimaryOrder: true, Stage: Stage.GroupedResult });
                    var anyGroupedResultOrder = ownGroupedResultOrder ?? chainedGroupedResultOrder;

                    if (anyDistinct is not null && (ownGroupOrder is not null || ownDistinct is not null))
                    {
                        var location = ownGroupOrder?.Location ?? ownDistinct!.Location;
                        report(Diagnostic.Create(
                            Descriptors.EntityOrderWithProjectionOrder,
                            location,
                            name,
                            $"orders groups with GroupBy(...).{anyGroupOrder.Name}(...) and also calls Distinct()",
                            $"Order after Select(...).Distinct() with .OrderBy(...), or remove the group {anyGroupOrder.Name}."));
                    }
                    else if (anyGroupedResultOrder is not null && (ownGroupOrder is not null || ownGroupedResultOrder is not null))
                    {
                        var location = ownGroupOrder?.Location ?? ownGroupedResultOrder!.Location;
                        report(Diagnostic.Create(
                            Descriptors.EntityOrderWithProjectionOrder,
                            location,
                            name,
                            $"combines group {anyGroupOrder.Name} with post-select {anyGroupedResultOrder.Name}",
                            $"Keep either group {anyGroupOrder.Name} or post-select {anyGroupedResultOrder.Name}."));
                    }
                }

                return;
            }

            if (anyEntityOrder is null && anyEntityPaging is null)
            {
                return;
            }

            var ownProjectedOrder = calls.FirstOrDefault(static call => call is { IsPrimaryOrder: true, Stage: Stage.Projected });
            var chainedProjectedOrder = chained.FirstOrDefault(static call => call is { IsPrimaryOrder: true, Stage: Stage.Projected });
            var anyProjectedOrder = ownProjectedOrder ?? chainedProjectedOrder;

            if (anyEntityOrder is not null)
            {
                if (anyDistinct is not null && (ownEntityOrder is not null || ownDistinct is not null))
                {
                    var location = ownEntityOrder?.Location ?? ownDistinct!.Location;
                    report(Diagnostic.Create(
                        Descriptors.EntityOrderWithProjectionOrder,
                        location,
                        name,
                        $"orders entities with {anyEntityOrder.Name} and also calls Distinct()",
                        $"Order after the projection with Query.Select(...).OrderBy(...), or remove the entity {anyEntityOrder.Name}."));
                }
                else if (anyProjectedOrder is not null && (ownEntityOrder is not null || ownProjectedOrder is not null))
                {
                    var location = ownEntityOrder?.Location ?? ownProjectedOrder!.Location;
                    report(Diagnostic.Create(
                        Descriptors.EntityOrderWithProjectionOrder,
                        location,
                        name,
                        $"orders entities with {anyEntityOrder.Name} and also orders the projected results with Select(...).OrderBy(...)",
                        $"Order after the projection with Query.Select(...).OrderBy(...), or remove the entity {anyEntityOrder.Name}."));
                }
            }

            if (anyEntityPaging is not null)
            {
                if (anyDistinct is not null && (ownEntityPaging is not null || ownDistinct is not null))
                {
                    var location = ownEntityPaging?.Location ?? ownDistinct!.Location;
                    report(Diagnostic.Create(
                        Descriptors.EntityOrderWithProjectionOrder,
                        location,
                        name,
                        $"applies entity {anyEntityPaging.Name} before Distinct()",
                        "Move Skip and Take after Select(...).Distinct() or SelectMany(...).Distinct()."));
                }
                else if (anyProjectedOrder is not null && (ownEntityPaging is not null || ownProjectedOrder is not null))
                {
                    var location = ownEntityPaging?.Location ?? ownProjectedOrder!.Location;
                    report(Diagnostic.Create(
                        Descriptors.EntityOrderWithProjectionOrder,
                        location,
                        name,
                        $"applies entity {anyEntityPaging.Name} before post-projection {anyProjectedOrder.Name}",
                        "Move Skip and Take after Select(...).OrderBy(...) or SelectMany(...).OrderBy(...)."));
                }
                else
                {
                    var ownEntitySkip = calls.FirstOrDefault(static call => call is { Name: "Skip", Stage: Stage.Entity });
                    var chainedEntitySkip = chained.FirstOrDefault(static call => call is { Name: "Skip", Stage: Stage.Entity });
                    var anyEntitySkip = ownEntitySkip ?? chainedEntitySkip;
                    var ownProjectedTake = calls.FirstOrDefault(static call => call is { Name: "Take", Stage: Stage.Projected });
                    var chainedProjectedTake = chained.FirstOrDefault(static call => call is { Name: "Take", Stage: Stage.Projected });
                    var anyProjectedTake = ownProjectedTake ?? chainedProjectedTake;

                    if (anyEntitySkip is not null && anyProjectedTake is not null
                        && (ownEntitySkip is not null || ownProjectedTake is not null))
                    {
                        var location = ownEntitySkip?.Location ?? ownProjectedTake!.Location;
                        report(Diagnostic.Create(
                            Descriptors.EntityOrderWithProjectionOrder,
                            location,
                            name,
                            "combines entity Skip with post-projection Take",
                            "Use either entity Skip/Take before Select/SelectMany or post-projection Skip/Take after it, not both."));
                    }
                    else
                    {
                        var ownEntityTake = calls.FirstOrDefault(static call => call is { Name: "Take", Stage: Stage.Entity });
                        var chainedEntityTake = chained.FirstOrDefault(static call => call is { Name: "Take", Stage: Stage.Entity });
                        var anyEntityTake = ownEntityTake ?? chainedEntityTake;
                        var ownProjectedSkip = calls.FirstOrDefault(static call => call is { Name: "Skip", Stage: Stage.Projected });
                        var chainedProjectedSkip = chained.FirstOrDefault(static call => call is { Name: "Skip", Stage: Stage.Projected });
                        var anyProjectedSkip = ownProjectedSkip ?? chainedProjectedSkip;

                        if (anyEntityTake is not null && anyProjectedSkip is not null
                            && (ownEntityTake is not null || ownProjectedSkip is not null))
                        {
                            var location = ownEntityTake?.Location ?? ownProjectedSkip!.Location;
                            report(Diagnostic.Create(
                                Descriptors.EntityOrderWithProjectionOrder,
                                location,
                                name,
                                "combines entity Take with post-projection Skip",
                                "Use either entity Skip/Take before Select/SelectMany or post-projection Skip/Take after it, not both."));
                        }
                    }
                }
            }
        }

        // OSPEC005: the second unconditional Skip, Take, GroupBy or primary OrderBy chain of one root.
        private static void ReportDuplicates(IReadOnlyList<BuilderCall> chained, List<BuilderCall> calls, string name, Action<Diagnostic> report)
        {
            var seen = new HashSet<string>();
            foreach (var call in chained)
            {
                if (DuplicateKey(call).Key is { } key)
                {
                    seen.Add(key);
                }
            }

            foreach (var call in calls)
            {
                var (key, shown, exception) = DuplicateKey(call);
                if (key is null || seen.Add(key))
                {
                    continue;
                }

                var hint = call.IsPrimaryOrder
                    ? "Use ThenBy or ThenByDescending for secondary ordering."
                    : "Remove the duplicate call.";
                report(Diagnostic.Create(Descriptors.DuplicateCall, call.Location, name, shown, exception, hint));
            }
        }

        private static (string? Key, string? Shown, string? Exception) DuplicateKey(BuilderCall call)
            => call switch
                {
                    { Name: "Skip", Stage: Stage.Grouped or Stage.GroupedResult } => ("group Skip", "the group Skip", "DuplicateSkipException"),
                    { Name: "Take", Stage: Stage.Grouped or Stage.GroupedResult } => ("group Take", "the group Take", "DuplicateTakeException"),
                    { Name: "Skip" } => ("Skip", "Skip", "DuplicateSkipException"),
                    { Name: "Take" } => ("Take", "Take", "DuplicateTakeException"),
                    { Name: "GroupBy" } => ("GroupBy", "GroupBy", "DuplicateGroupByException"),
                    { IsPrimaryOrder: true, Stage: Stage.Entity } => ("OrderBy", call.Name, "DuplicateOrderChainException"),
                    { IsPrimaryOrder: true, Stage: Stage.Projected } => ("projected OrderBy", "Select(...)." + call.Name, "DuplicateOrderChainException"),
                    { IsPrimaryOrder: true, Stage: Stage.Grouped } => ("group OrderBy", "GroupBy(...)." + call.Name, "DuplicateOrderChainException"),
                    { IsPrimaryOrder: true, Stage: Stage.GroupedResult } => ("grouped result OrderBy", "GroupBy(...).Select(...)." + call.Name, "DuplicateOrderChainException"),
                    _ => (null, null, null),
                };

        // The unconditional builder calls of the source constructors a constructor's this(...) or base(...) runs; without
        // an initializer, that is the base class's implicit base() constructor. Uses a visited set instead of a fixed
        // depth cap so arbitrarily deep valid inheritance hierarchies are followed while invalid cycles stop cleanly.
        private List<BuilderCall> ChainedCalls(IMethodSymbol constructor)
        {
            var chain = new List<IMethodSymbol>();
            var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default) { constructor.OriginalDefinition };
            var current = constructor.OriginalDefinition;
            while (ChainedConstructor(current) is { } chained)
            {
                chained = chained.OriginalDefinition;
                if (!visited.Add(chained))
                {
                    break;
                }

                chain.Add(chained);
                current = chained;
            }

            var calls = new List<BuilderCall>();
            for (var i = chain.Count - 1; i >= 0; i--)
            {
                if (RootOf(chain[i]) is { } root)
                {
                    calls.AddRange(root.Unconditional);
                }
            }

            return calls;
        }

        private bool IsInCurrentCompilation(ISymbol symbol)
            => SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, _compilation.Assembly);

        private IMethodSymbol? ChainedConstructor(IMethodSymbol constructor)
        {
            if (!IsInCurrentCompilation(constructor)
                || (!constructor.IsImplicitlyDeclared && constructor.DeclaringSyntaxReferences.IsEmpty))
            {
                return null;
            }

            var syntax = constructor.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
            if (syntax is ConstructorDeclarationSyntax ctorSyntax)
            {
                if (ModelFor(ctorSyntax.SyntaxTree) is not { } model)
                {
                    return null;
                }

                if (ctorSyntax.Initializer is { } initializer)
                {
                    return model.GetSymbolInfo(initializer).Symbol as IMethodSymbol;
                }

                if (model.GetOperation(ctorSyntax) is IConstructorBodyOperation
                    {
                        Initializer: IExpressionStatementOperation { Operation: IInvocationOperation init }
                    })
                {
                    return init.TargetMethod;
                }
            }
            else if (syntax is TypeDeclarationSyntax { BaseList: { } baseList })
            {
                if (ModelFor(syntax.SyntaxTree) is not { } model)
                {
                    return null;
                }

                foreach (var baseType in baseList.Types)
                {
                    if (baseType is PrimaryConstructorBaseTypeSyntax primaryBase)
                    {
                        return model.GetSymbolInfo(primaryBase).Symbol as IMethodSymbol;
                    }
                }
            }

            return DefaultBaseConstructor(constructor.ContainingType, constructor.ContainingType.BaseType);
        }

        // Resolves the base constructor C# implicitly invokes for a 0-argument base() call in the declaring type's
        // accessibility context, applying C# 13 [OverloadResolutionPriority] first and then C#'s 0-argument betterness
        // tiers: exact parameterless -> all optional -> expanded params without omitted optionals -> expanded params
        // with omitted optionals.
        private IMethodSymbol? DefaultBaseConstructor(INamedTypeSymbol derivedType, INamedTypeSymbol? baseType)
        {
            if (baseType is null)
            {
                return null;
            }

            var bestPriority = int.MinValue;
            var bestTier = int.MaxValue;
            IMethodSymbol? winner = null;
            var winnerCount = 0;

            foreach (var candidate in baseType.InstanceConstructors)
            {
                if (candidate.IsStatic || !_compilation.IsSymbolAccessibleWithin(candidate, derivedType))
                {
                    continue;
                }

                var tier = ZeroArgConstructorTier(candidate);
                if (tier < 0)
                {
                    continue;
                }

                var priority = OverloadResolutionPriority(candidate);
                if (priority > bestPriority || (priority == bestPriority && tier < bestTier))
                {
                    bestPriority = priority;
                    bestTier = tier;
                    winner = candidate;
                    winnerCount = 1;
                }
                else if (priority == bestPriority && tier == bestTier)
                {
                    winnerCount++;
                }
            }

            return winnerCount == 1 ? winner : null;
        }

        private static int ZeroArgConstructorTier(IMethodSymbol candidate)
        {
            var parameters = candidate.Parameters;
            if (parameters.IsEmpty)
            {
                return 0;
            }

            if (parameters.All(static p => p.IsOptional))
            {
                return 1;
            }

            var last = parameters[parameters.Length - 1];
            if (!last.IsParams)
            {
                return -1;
            }

            if (parameters.Length == 1)
            {
                return 2;
            }

            for (var i = 0; i < parameters.Length - 1; i++)
            {
                if (!parameters[i].IsOptional)
                {
                    return -1;
                }
            }

            return 3;
        }

        private static int OverloadResolutionPriority(IMethodSymbol method)
        {
            foreach (var attribute in method.GetAttributes())
            {
                if (attribute.AttributeClass is
                    {
                        Name: "OverloadResolutionPriorityAttribute",
                        ContainingNamespace:
                        {
                            Name: "CompilerServices",
                            ContainingNamespace:
                            {
                                Name: "Runtime",
                                ContainingNamespace:
                                {
                                    Name: "System",
                                    ContainingNamespace.IsGlobalNamespace: true,
                                },
                            },
                        },
                    }
                    && attribute.ConstructorArguments.Length == 1
                    && attribute.ConstructorArguments[0].Value is int priority)
                {
                    return priority;
                }
            }

            return 0;
        }

        // OSPEC003, 004 and 007: a specification passed to an OpenSpecification or EF Core repository, evaluator,
        // DbSetExtensions, or specification execution method. Unrelated user service methods with the same names are
        // ignored.
        internal void AnalyzeExecution(IInvocationOperation invocation, Action<Diagnostic> report)
            => AnalyzeExecution(invocation, new DiagnosticSink(report));

        private void AnalyzeExecution(IInvocationOperation invocation, in DiagnosticSink sink)
        {
            var method = invocation.TargetMethod.Name;
            var kind = ClassifyExecutionMethod(method);
            if (kind == ExecutionKind.None)
            {
                return;
            }

            var targetFlags = _symbols.GetExecutionTargetFlags(invocation.TargetMethod.ContainingType);
            if ((kind & ExecutionKind.EvaluatorMethod) != 0
                && invocation.Instance is { } instance
                && (targetFlags & ExecutionTargetFlags.Specification) != 0)
            {
                var isProjectionCall = (targetFlags & ExecutionTargetFlags.Projection) != 0;
                AnalyzeExecutionCandidate(
                    invocation,
                    method,
                    kind,
                    instance,
                    isProjectionCall,
                    entityType: null,
                    in sink);
                return;
            }

            var isAllowedArgumentTarget =
                ((kind & ExecutionKind.DbSetMethod) != 0 && (targetFlags & ExecutionTargetFlags.DbSetExtensions) != 0)
                || ((kind & ExecutionKind.RepoMethod) != 0 && ((kind & ExecutionKind.Bulk) != 0
                    ? (targetFlags & ExecutionTargetFlags.Repository) != 0
                    : (targetFlags & ExecutionTargetFlags.ReadRepository) != 0))
                || ((kind & ExecutionKind.EvaluatorMethod) != 0 && (targetFlags & ExecutionTargetFlags.InMemorySpecificationEvaluator) != 0);

            if (!isAllowedArgumentTarget)
            {
                return;
            }

            var arguments = invocation.Arguments;
            for (var i = 0; i < arguments.Length; i++)
            {
                var argument = arguments[i];
                if (argument.Parameter?.Type is INamedTypeSymbol paramType && _symbols.IsSpecificationInterface(paramType))
                {
                    AnalyzeExecutionCandidate(
                        invocation,
                        method,
                        kind,
                        argument.Value,
                        _symbols.IsProjectionInterface(paramType),
                        entityType: paramType.TypeArguments.Length > 0 ? paramType.TypeArguments[0] : null,
                        in sink);
                }
            }
        }

        private void AnalyzeExecutionCandidate(
            IInvocationOperation invocation,
            string method,
            ExecutionKind kind,
            IOperation value,
            bool isProjectionParameter,
            ITypeSymbol? entityType,
            in DiagnosticSink sink)
        {
            var paged = (kind & ExecutionKind.Paged) != 0;
            var rejectsPostProcessing = (kind & ExecutionKind.RejectsPostProcessing) != 0;
            var projectionList = (kind & ExecutionKind.ProjectionList) != 0;
            var evaluate = (kind & ExecutionKind.Evaluate) != 0;
            var bulk = (kind & ExecutionKind.Bulk) != 0;

            // Short-circuit before resolving locals or traps when this overload can never emit OSPEC003, 004 or 007
            // (for example, entity ListAsync / ToListAsync / ToEnumerableAsync / Evaluate).
            if (!paged && !rejectsPostProcessing && !bulk
                && !((projectionList || evaluate) && isProjectionParameter))
            {
                return;
            }

            var location = NameLocation(invocation);

            if (bulk && !isProjectionParameter && entityType is not null
                && FindKnownProjection(value, entityType) is { } projectionName)
            {
                sink.Report(Diagnostic.Create(Descriptors.BulkProjectionNotSupported, location, projectionName, method));
            }

            if (TrapsOf(value, visitedLocals: null) is not { } found || found.Traps == Traps.None)
            {
                return;
            }

            var (traps, name) = found;

            var relevantPaging = traps & (isProjectionParameter ? Traps.Paging : Traps.EntityPaging);
            if (paged && relevantPaging != Traps.None)
            {
                sink.Report(Diagnostic.Create(Descriptors.PagedWithSkipTake, location, name, Describe(relevantPaging), method));
            }

            if (rejectsPostProcessing && (traps & Traps.AnyPostProcessing) != 0)
            {
                sink.Report(Diagnostic.Create(
                    Descriptors.PostProcessingNotSupported,
                    location,
                    name,
                    "a PostProcessingAction",
                    method,
                    "Remove the PostProcessingAction, or use ListAsync, ToListAsync, ToEnumerableAsync or Evaluate."));
            }
            else if (projectionList && isProjectionParameter && (traps & Traps.EntityPostProcessing) != 0)
            {
                sink.Report(Diagnostic.Create(
                    Descriptors.PostProcessingNotSupported,
                    location,
                    name,
                    "an entity-level PostProcessingAction",
                    method,
                    "Remove the entity-level PostProcessingAction or move it to a projection-level PostProcessingAction."));
            }
            else if (evaluate && isProjectionParameter && (traps & Traps.Grouped) != 0 && (traps & Traps.EntityPostProcessing) != 0)
            {
                sink.Report(Diagnostic.Create(
                    Descriptors.PostProcessingNotSupported,
                    location,
                    name,
                    "an entity-level PostProcessingAction",
                    method,
                    "Remove the entity-level PostProcessingAction or move it to a projection-level PostProcessingAction."));
            }
        }

        private string? FindKnownProjection(IOperation value, ITypeSymbol entityType)
        {
            HashSet<ILocalSymbol>? visitedLocals = null;
            var current = value;
            while (true)
            {
                ITypeSymbol? matchedType = null;
                IOperation? matchedOp = null;
                var cursor = current;
                while (cursor is IConversionOperation conversion)
                {
                    if (cursor.Type is { } convType && _symbols.ImplementsProjectionFor(convType, entityType))
                    {
                        matchedType = convType;
                        matchedOp = cursor;
                    }

                    cursor = conversion.Operand;
                }

                if (cursor.Type is { } innerType && _symbols.ImplementsProjectionFor(innerType, entityType))
                {
                    return DisplaySpecName(cursor, innerType);
                }

                if (matchedType is not null)
                {
                    return DisplaySpecName(matchedOp!, matchedType);
                }

                if (cursor is ILocalReferenceOperation localRef)
                {
                    visitedLocals ??= new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
                    if (visitedLocals.Add(localRef.Local)
                        && ResolveSingleAssignmentLocal(localRef) is { } init)
                    {
                        current = init;
                        continue;
                    }
                }

                return null;
            }
        }

        private string DisplaySpecName(IOperation operation, ITypeSymbol type)
        {
            if (operation is IInvocationOperation invocation)
            {
                if (_symbols.IsSpecificationFor(invocation.TargetMethod))
                {
                    return InlineName(invocation);
                }

                if (_symbols.IsWithProjectionOf(invocation.TargetMethod)
                    && WithProjectionOfArguments(invocation) is { } args)
                {
                    var sourceName = FormatSpecOperandName(args.Source);
                    var projName = FormatSpecOperandName(args.Projection);
                    return $"{sourceName}.WithProjectionOf({projName})";
                }
            }

            return FormatTypeName(type);
        }

        private string FormatSpecOperandName(IOperation operand)
        {
            operand = Root.Strip(operand);
            return operand switch
            {
                IInvocationOperation invocation when _symbols.IsSpecificationFor(invocation.TargetMethod) => InlineName(invocation),
                _ => FormatTypeName(operand.Type),
            };
        }

        private static string FormatTypeName(ITypeSymbol? type)
        {
            if (type is null)
            {
                return "Specification";
            }

            return type is INamedTypeSymbol { TypeArguments.Length: > 0 }
                ? type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
                : type.Name;
        }

        private (Traps Traps, string Name)? TrapsOf(IOperation value, HashSet<ILocalSymbol>? visitedLocals)
        {
            value = Root.Strip(value);
            if (value is ILocalReferenceOperation localRef)
            {
                visitedLocals ??= new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
                if (visitedLocals.Add(localRef.Local))
                {
                    try
                    {
                        if (ResolveSingleAssignmentLocal(localRef) is { } init
                            && TrapsOf(init, visitedLocals) is { } resolved)
                        {
                            return resolved;
                        }
                    }
                    finally
                    {
                        visitedLocals.Remove(localRef.Local);
                    }
                }
            }

            switch (value)
            {
                case IObjectCreationOperation { Constructor: { } constructor, Type: INamedTypeSymbol created }:
                    return (ConstructorTraps(constructor), created.Name);
                case IInvocationOperation invocation when _symbols.IsSpecificationFor(invocation.TargetMethod):
                    return LambdaOf(invocation) is { } lambda
                        ? (TrapsOf(new Root(_symbols, lambda, lambda.Symbol.Parameters[0])), InlineName(invocation))
                        : null;
                case IInvocationOperation invocation when _symbols.IsWithProjectionOf(invocation.TargetMethod):
                    return WithProjectionOfTraps(invocation, visitedLocals);
                case { Type: INamedTypeSymbol { TypeKind: TypeKind.Class } type }:
                    return (TypeTraps(type), type.Name);
                default:
                    return null;
            }
        }

        private (Traps Traps, string Name)? WithProjectionOfTraps(IInvocationOperation invocation, HashSet<ILocalSymbol>? visitedLocals)
        {
            if (WithProjectionOfArguments(invocation) is not { } args)
            {
                return null;
            }

            var source = TrapsOf(args.Source, visitedLocals);
            var projection = TrapsOf(args.Projection, visitedLocals);

            var sourceTraps = source?.Traps ?? Traps.None;
            var projectionTraps = projection?.Traps ?? Traps.None;

            var combined = (sourceTraps & (Traps.EntityPaging | Traps.EntityPostProcessing))
                | (projectionTraps & (Traps.ProjectionPaging | Traps.ProjectionPostProcessing | Traps.Grouped));

            if ((combined & (Traps.EntityPostProcessing | Traps.ProjectionPostProcessing)) != 0)
            {
                combined |= Traps.AnyPostProcessing;
            }

            var sourceName = source?.Name ?? FormatSpecOperandName(args.Source);
            var projectionName = projection?.Name ?? FormatSpecOperandName(args.Projection);
            return (combined, $"{sourceName}.WithProjectionOf({projectionName})");
        }

        private static (IOperation Source, IOperation Projection)? WithProjectionOfArguments(IInvocationOperation invocation)
        {
            IOperation? source = null;
            IOperation? projection = null;
            var arguments = invocation.Arguments;
            for (var i = 0; i < arguments.Length; i++)
            {
                var argument = arguments[i];
                if (argument.Parameter?.Ordinal == 0)
                {
                    source = argument.Value;
                }
                else if (argument.Parameter?.Ordinal == 1)
                {
                    projection = argument.Value;
                }
            }

            return source is not null && projection is not null ? (source, projection) : null;
        }

        // Resolves a single-assignment local variable initialized at its declaration within the enclosing executable
        // body in O(1) after a single lazy O(N) pass over that body's root IOperation, cached weakly so finished
        // method bodies are never retained.
        private IOperation? ResolveSingleAssignmentLocal(ILocalReferenceOperation localRef)
        {
            var local = localRef.Local;
            if (local.IsRef)
            {
                return null;
            }

            var root = (IOperation)localRef;
            while (root.Parent is not null)
            {
                root = root.Parent;
            }

            var state = _bodyLocals.GetValue(root, AnalyzeBodyCallback);
            return state.TryGetSingleAssignmentInitializer(local);
        }

        // What every constructor of the type sets, or what its base sets. A trap one constructor sets and another
        // doesn't is no trap for a value of that type.
        private Traps TypeTraps(INamedTypeSymbol type)
        {
            var hitCycle = false;
            return TypeTraps(type, new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default), ref hitCycle);
        }

        private Traps TypeTraps(INamedTypeSymbol type, HashSet<INamedTypeSymbol> visiting, ref bool hitCycle)
        {
            type = type.OriginalDefinition;
            if (!IsInCurrentCompilation(type) || _symbols.IsSpecificationType(type) || !_symbols.DerivesFromSpecification(type))
            {
                return Traps.None;
            }

            if (_typeTraps.TryGetValue(type, out var cached))
            {
                return cached;
            }

            if (!visiting.Add(type))
            {
                hitCycle = true;
                return Traps.None;
            }

            var constructors = type.InstanceConstructors.Where(static c => !c.IsImplicitlyDeclared).ToList();
            Traps result;
            if (constructors.Count == 0)
            {
                var ctorCycle = false;
                result = type.InstanceConstructors.FirstOrDefault(static c => !c.IsStatic) is { } implicitCtor
                    ? ConstructorTraps(implicitCtor, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default), ref ctorCycle)
                    : Traps.None;
                hitCycle |= ctorCycle;
            }
            else
            {
                // A paged query rejects Skip and Take alike, so a type whose every constructor sets one of them is a trap
                // even when they don't all set the same one. Keep entity paging, projection-only paging, and mixed
                // entity/projection paging separate so neither upcast ISpecification<T> paged calls nor WithProjectionOf
                // compositions (which copy only projection/group paging from projectionSpec) warn on uncopied paging.
                var traps = ~Traps.None;
                var entityPaging = Traps.None;
                var projectionPaging = Traps.None;
                var everyEntityPages = true;
                var everyProjectionOnlyPages = true;
                var everyAnyPages = true;
                foreach (var constructor in constructors)
                {
                    var ctorCycle = false;
                    var own = ConstructorTraps(constructor, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default), ref ctorCycle);
                    hitCycle |= ctorCycle;
                    traps &= own;
                    entityPaging |= own & Traps.EntityPaging;
                    projectionPaging |= own & Traps.ProjectionPaging;
                    everyEntityPages &= (own & Traps.EntityPaging) != 0;
                    everyProjectionOnlyPages &= (own & Traps.ProjectionPaging) != 0;
                    everyAnyPages &= (own & Traps.Paging) != 0;
                }

                if (everyEntityPages)
                {
                    traps |= entityPaging;
                }

                if (everyProjectionOnlyPages)
                {
                    traps |= projectionPaging;
                }
                else if (!everyEntityPages && everyAnyPages)
                {
                    traps |= Traps.MixedPaging;
                }

                result = traps;
            }

            visiting.Remove(type);
            if (!hitCycle)
            {
                _typeTraps.TryAdd(type, result);
            }

            return result;
        }

        // What a constructor sets, with the constructor it chains to: this(...), base(...), primary-ctor base(...), or
        // the base type's implicit base() constructor.
        private Traps ConstructorTraps(IMethodSymbol constructor)
        {
            var hitCycle = false;
            return ConstructorTraps(constructor, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default), ref hitCycle);
        }

        private Traps ConstructorTraps(IMethodSymbol constructor, HashSet<IMethodSymbol> visiting, ref bool hitCycle)
        {
            constructor = constructor.OriginalDefinition;
            if (!IsInCurrentCompilation(constructor) || _symbols.IsSpecificationType(constructor.ContainingType))
            {
                return Traps.None;
            }

            if (_constructorTraps.TryGetValue(constructor, out var cached))
            {
                return cached;
            }

            if (!constructor.IsImplicitlyDeclared && constructor.DeclaringSyntaxReferences.IsEmpty)
            {
                return Traps.None;
            }

            if (!visiting.Add(constructor))
            {
                hitCycle = true;
                return Traps.None;
            }

            var traps = RootOf(constructor) is { } root ? TrapsOf(root) : Traps.None;
            if (ChainedConstructor(constructor) is { } chained)
            {
                traps |= ConstructorTraps(chained, visiting, ref hitCycle);
            }

            visiting.Remove(constructor);
            if (!hitCycle)
            {
                _constructorTraps.TryAdd(constructor, traps);
            }

            return traps;
        }

        // A paged query rejects Skip > 0 and Take >= 0; negative Skip/Take throw ArgumentOutOfRangeException in the
        // builder (#182), leaving Skip(0) as the only non-trapping constant.
        private static Traps TrapsOf(Root root)
        {
            var traps = Traps.None;
            foreach (var call in root.Unconditional)
            {
                traps |= call switch
                {
                    { Name: "Skip", ConstantCount: 0 } => Traps.None,
                    { Name: "Skip", Stage: Stage.Grouped or Stage.GroupedResult } => Traps.GroupSkip,
                    { Name: "Take", Stage: Stage.Grouped or Stage.GroupedResult } => Traps.GroupTake,
                    { Name: "Skip", Stage: Stage.Projected } => Traps.ProjectedSkip,
                    { Name: "Take", Stage: Stage.Projected } => Traps.ProjectedTake,
                    { Name: "Skip" } => Traps.Skip,
                    { Name: "Take" } => Traps.Take,
                    { IsEntityPostProcessing: true } => Traps.AnyPostProcessing | Traps.EntityPostProcessing,
                    { Name: "PostProcessingAction" } => Traps.AnyPostProcessing | Traps.ProjectionPostProcessing,
                    { Name: "GroupBy", Stage: Stage.Entity } => Traps.Grouped,
                    _ => Traps.None,
                };
            }

            return traps;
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
            if (parts.Count == 0 && (traps & Traps.MixedPaging) != 0) parts.Add("Skip or Take");
            return string.Join(" and ", parts);
        }

        // Whether a Select, SelectMany, grouped Select, or 2-arg GroupBy(key, result) call may set this
        // specification's selector: its chain starts at the specification's own builder, or at a builder the analyzer
        // can't place, such as a helper's parameter. A chain on another specification's Query, or on another
        // Specification.For lambda's parameter, sets that one's.
        private bool SetsSelector(IInvocationOperation call, Func<IOperation, bool> ownStart, bool allowUnknownStart = true)
        {
            var method = call.TargetMethod;
            if (!_symbols.IsBuilderExtension(method)
                || !(method.Name is "Select" or "SelectMany"
                    || (method.Name == "GroupBy" && _symbols.IsGroupedResultBuilder(method.ReturnType))))
            {
                return false;
            }

            var start = Root.ChainStart(_symbols, call);
            if (start is null)
            {
                return allowUnknownStart;
            }

            if (ownStart(start))
            {
                return true;
            }

            if (!allowUnknownStart)
            {
                return false;
            }

            return start switch
            {
                IPropertyReferenceOperation { Property.Name: "Query" } query when _symbols.IsSpecificationType(query.Property.ContainingType) => false,
                IParameterReferenceOperation { Parameter.ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } } => false,
                _ => true,
            };
        }

        // OSPEC001 for a concrete direct subclass of Specification<T, TResult>. Suppresses when ISpecification<T, TResult>'s
        // Selector or SelectorMany is implemented outside Specification<T, TResult>, when a static member configures
        // Query on an instance of this type (e.g. static factory), or when a non-private instance member may set a
        // selector (directly or through private helpers). Otherwise checks each explicit constructor individually so a
        // multi-constructor class doesn't hide a non-chaining constructor that omits a selector.
        private void ReportMissingSelectors(INamedTypeSymbol type, INamedTypeSymbol baseType, Action<Diagnostic> report)
        {
            if (ImplementsSelectorOnInterface(type, baseType))
            {
                return;
            }

            List<(MemberDeclarationSyntax Syntax, SemanticModel Model, bool IsNonPrivate)>? instanceMembers = null;

            foreach (var reference in type.DeclaringSyntaxReferences)
            {
                if (reference.GetSyntax() is not TypeDeclarationSyntax declaration
                    || ModelFor(declaration.SyntaxTree) is not { } model)
                {
                    continue;
                }

                foreach (var member in declaration.Members)
                {
                    if (member is BaseTypeDeclarationSyntax)
                    {
                        continue;
                    }

                    if (member.Modifiers.Any(SyntaxKind.StaticKeyword))
                    {
                        if (SyntaxMaySetSelector(member, model, type, isStaticMember: true, helperMethodNames: null, selectingHelpers: null))
                        {
                            return;
                        }

                        continue;
                    }

                    if (member is ConstructorDeclarationSyntax)
                    {
                        continue;
                    }

                    instanceMembers ??= [];
                    instanceMembers.Add((member, model, IsNonPrivateMember(member)));
                }
            }

            HashSet<IMethodSymbol>? selectingHelpers = null;
            HashSet<string>? helperMethodNames = null;
            if (instanceMembers is not null)
            {
                var changed = true;
                while (changed)
                {
                    changed = false;
                    foreach (var (member, model, isNonPrivate) in instanceMembers)
                    {
                        if (member is not MethodDeclarationSyntax methodSyntax)
                        {
                            if (SyntaxMaySetSelector(member, model, type, isStaticMember: false, helperMethodNames, selectingHelpers))
                            {
                                return;
                            }

                            continue;
                        }

                        if (model.GetDeclaredSymbol(methodSyntax) is not IMethodSymbol methodSymbol)
                        {
                            continue;
                        }

                        var original = methodSymbol.OriginalDefinition;
                        if (selectingHelpers is not null && selectingHelpers.Contains(original))
                        {
                            continue;
                        }

                        if (SyntaxMaySetSelector(methodSyntax, model, type, isStaticMember: false, helperMethodNames, selectingHelpers))
                        {
                            if (isNonPrivate)
                            {
                                return;
                            }

                            selectingHelpers ??= new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
                            helperMethodNames ??= new HashSet<string>(StringComparer.Ordinal);
                            if (selectingHelpers.Add(original))
                            {
                                helperMethodNames.Add(original.Name);
                                changed = true;
                            }
                        }
                    }
                }
            }

            var resultTypeName = baseType.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
            var explicitConstructors = type.InstanceConstructors.Where(static c => !c.IsImplicitlyDeclared && !c.IsStatic).ToList();
            if (explicitConstructors.Count == 0)
            {
                var location = type.Locations.FirstOrDefault(static location => location.IsInSource) ?? Location.None;
                report(Diagnostic.Create(Descriptors.MissingSelector, location, type.Name, resultTypeName));
                return;
            }

            var directMaySet = new Dictionary<IMethodSymbol, bool>(SymbolEqualityComparer.Default);
            var chainedThis = new Dictionary<IMethodSymbol, IMethodSymbol>(SymbolEqualityComparer.Default);
            HashSet<IMethodSymbol>? chainedTargets = null;

            foreach (var constructor in explicitConstructors)
            {
                var original = constructor.OriginalDefinition;
                var maySet = false;
                if (original.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is ConstructorDeclarationSyntax ctorSyntax
                    && ModelFor(ctorSyntax.SyntaxTree) is { } model)
                {
                    maySet = SyntaxMaySetSelector(ctorSyntax, model, type, isStaticMember: false, helperMethodNames, selectingHelpers);
                }

                directMaySet[original] = maySet;

                if (ChainedConstructor(original) is { } chained
                    && SymbolEqualityComparer.Default.Equals(chained.ContainingType.OriginalDefinition, type.OriginalDefinition))
                {
                    var chainedOriginal = chained.OriginalDefinition;
                    chainedThis[original] = chainedOriginal;
                    chainedTargets ??= new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
                    chainedTargets.Add(chainedOriginal);
                }
            }

            var effectiveMaySet = new Dictionary<IMethodSymbol, bool>(SymbolEqualityComparer.Default);
            var anyMaySet = false;
            foreach (var constructor in explicitConstructors)
            {
                var original = constructor.OriginalDefinition;
                var maySet = ConstructorChainMaySetSelector(original, directMaySet, chainedThis);
                effectiveMaySet[original] = maySet;
                anyMaySet |= maySet;
            }

            if (!anyMaySet)
            {
                var location = type.Locations.FirstOrDefault(static location => location.IsInSource) ?? Location.None;
                report(Diagnostic.Create(Descriptors.MissingSelector, location, type.Name, resultTypeName));
                return;
            }

            bool IsExcused(IMethodSymbol ctor)
                => (ctor.DeclaredAccessibility == Accessibility.Private
                        && chainedTargets is not null
                        && chainedTargets.Contains(ctor))
                    || (ctor.DeclaredAccessibility is Accessibility.Protected or Accessibility.ProtectedAndInternal
                        && !type.IsSealed);

            foreach (var constructor in explicitConstructors)
            {
                var original = constructor.OriginalDefinition;
                if (effectiveMaySet[original] || IsExcused(original))
                {
                    continue;
                }

                if (chainedThis.TryGetValue(original, out var target) && !IsExcused(target))
                {
                    continue;
                }

                var location = original.Locations.FirstOrDefault(static location => location.IsInSource) ?? Location.None;
                report(Diagnostic.Create(Descriptors.MissingSelector, location, type.Name, resultTypeName));
            }
        }

        private static bool ConstructorChainMaySetSelector(
            IMethodSymbol constructor,
            Dictionary<IMethodSymbol, bool> directMaySet,
            Dictionary<IMethodSymbol, IMethodSymbol> chainedThis)
        {
            var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
            var current = constructor;
            while (visited.Add(current))
            {
                if (directMaySet.TryGetValue(current, out var maySet) && maySet)
                {
                    return true;
                }

                if (!chainedThis.TryGetValue(current, out current!))
                {
                    break;
                }
            }

            return false;
        }

        private bool ImplementsSelectorOnInterface(INamedTypeSymbol type, INamedTypeSymbol baseType)
        {
            var projectionInterface = _symbols.ProjectionSpecificationInterface.Construct(
                baseType.TypeArguments[0],
                baseType.TypeArguments[1]);

            return IsImplementedOutsideBase(type, projectionInterface, "Selector")
                || IsImplementedOutsideBase(type, projectionInterface, "SelectorMany");
        }

        private bool IsImplementedOutsideBase(INamedTypeSymbol type, INamedTypeSymbol projectionInterface, string propertyName)
        {
            foreach (var member in projectionInterface.GetMembers(propertyName))
            {
                if (member is IPropertySymbol property
                    && type.FindImplementationForInterfaceMember(property) is { } implementation
                    && !SymbolEqualityComparer.Default.Equals(implementation.ContainingType.OriginalDefinition, _symbols.ProjectionSpecification))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsNonPrivateMember(MemberDeclarationSyntax member)
        {
            foreach (var modifier in member.Modifiers)
            {
                if (modifier.Kind() is SyntaxKind.PublicKeyword or SyntaxKind.InternalKeyword or SyntaxKind.ProtectedKeyword)
                {
                    return true;
                }
            }

            return member switch
            {
                MethodDeclarationSyntax { ExplicitInterfaceSpecifier: not null } => true,
                BasePropertyDeclarationSyntax { ExplicitInterfaceSpecifier: not null } => true,
                EventDeclarationSyntax { ExplicitInterfaceSpecifier: not null } => true,
                _ => false,
            };
        }

        private bool SyntaxMaySetSelector(
            SyntaxNode root,
            SemanticModel model,
            INamedTypeSymbol type,
            bool isStaticMember,
            HashSet<string>? helperMethodNames,
            HashSet<IMethodSymbol>? selectingHelpers)
        {
            foreach (var node in root.DescendantNodes(node => node == root || node is not BaseTypeDeclarationSyntax))
            {
                if (node is InvocationExpressionSyntax invocation)
                {
                    if (!isStaticMember && invocation.Expression is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax })
                    {
                        if (model.GetOperation(invocation) is IInvocationOperation thisCall)
                        {
                            // Classic extension methods and C# 14 extension-block members hand `this` to external code
                            // that may configure Query; invoking an own delegate field/property/event through `this.`
                            // does not pass `this` to Delegate.Invoke.
                            if (PassesThisToExternalCode(thisCall, type))
                            {
                                return true;
                            }

                            if (selectingHelpers is not null
                                && IsOwnInstanceHelperCall(thisCall, selectingHelpers))
                            {
                                return true;
                            }
                        }

                        continue;
                    }

                    var invokedName = InvokedName(invocation);
                    var isSelectorName = invokedName is "Select" or "SelectMany" or "GroupBy";
                    var isHelperName = !isStaticMember
                        && helperMethodNames is not null
                        && invokedName is not null
                        && helperMethodNames.Contains(invokedName);

                    if ((isSelectorName || isHelperName)
                        && model.GetOperation(invocation) is IInvocationOperation call)
                    {
                        if (isSelectorName
                            && SetsSelector(call, ownStart: op => IsOwnQuery(op, type, isStaticMember), allowUnknownStart: !isStaticMember))
                        {
                            return true;
                        }

                        if (isHelperName && IsOwnInstanceHelperCall(call, selectingHelpers!))
                        {
                            return true;
                        }
                    }

                    continue;
                }

                // The instance handed to other code, which may configure its public Query.
                if (!isStaticMember && node is ThisExpressionSyntax { Parent: not MemberAccessExpressionSyntax })
                {
                    return true;
                }

                if (node is IdentifierNameSyntax { Identifier.ValueText: "Query" } identifier)
                {
                    var target = identifier.Parent is MemberAccessExpressionSyntax access && access.Name == identifier ? access : (SyntaxNode)identifier;
                    if (model.GetOperation(target) is { } operation
                        && IsOwnQuery(operation, type, isStaticMember)
                        && Root.Escapes(_symbols, operation))
                    {
                        return true;
                    }

                    continue;
                }

                if (!isStaticMember
                    && helperMethodNames is not null
                    && node is SimpleNameSyntax simpleName
                    && helperMethodNames.Contains(simpleName.Identifier.ValueText))
                {
                    var target = simpleName.Parent is MemberAccessExpressionSyntax access && access.Name == simpleName
                        ? (SyntaxNode)access
                        : simpleName;
                    if (target.Parent is not InvocationExpressionSyntax
                        && model.GetOperation(target) is IMethodReferenceOperation { Method: { IsStatic: false } methodRef, Instance: { } instance }
                        && IsThisInstance(instance)
                        && selectingHelpers!.Contains(methodRef.OriginalDefinition))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsThisInstance(IOperation? operation)
            => operation is not null
                && Root.Strip(operation) is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance };

        private static bool PassesThisToExternalCode(IInvocationOperation call, INamedTypeSymbol type)
        {
            if (call.TargetMethod.IsExtensionMethod)
            {
                return IsThisInstance(Root.ReceiverOf(call));
            }

            if (call.Instance is null)
            {
                return false;
            }

            var instance = Root.Strip(call.Instance);
            if (instance is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance })
            {
                return !IsTypeOrBaseOf(call.TargetMethod.ContainingType, type);
            }

            // Delegate returned from a C# 14 extension-block property: this.BlockDelegate().
            if (instance is IPropertyReferenceOperation property)
            {
                return IsThisInstance(property.Instance)
                    && !IsTypeOrBaseOf(property.Property.ContainingType, type);
            }

            return false;
        }

        private static bool IsOwnInstanceHelperCall(IInvocationOperation call, HashSet<IMethodSymbol> selectingHelpers)
            => !call.TargetMethod.IsStatic
                && !call.TargetMethod.IsExtensionMethod
                && IsThisInstance(call.Instance)
                && selectingHelpers.Contains(call.TargetMethod.OriginalDefinition);

        private static bool IsTypeOrBaseOf(INamedTypeSymbol? candidate, INamedTypeSymbol type)
        {
            if (candidate is null)
            {
                return false;
            }

            var candidateDef = candidate.OriginalDefinition;
            for (var current = (INamedTypeSymbol?)type; current is not null; current = current.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, candidateDef))
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsOwnQuery(IOperation operation, INamedTypeSymbol type, bool isStaticMember)
        {
            if (!isStaticMember)
            {
                return _symbols.IsQueryOnThis(operation);
            }

            return operation is IPropertyReferenceOperation { Property.Name: "Query", Instance: { } instance } reference
                && _symbols.IsSpecificationType(reference.Property.ContainingType)
                && Root.Strip(instance).Type is INamedTypeSymbol instanceType
                && SymbolEqualityComparer.Default.Equals(instanceType.OriginalDefinition, type.OriginalDefinition);
        }

        private static string? InvokedName(InvocationExpressionSyntax invocation) => invocation.Expression switch
        {
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
            _ => null,
        };

        private Root? RootOf(IMethodSymbol constructor)
        {
            constructor = constructor.OriginalDefinition;
            if (_roots.TryGetValue(constructor, out var cached))
            {
                return cached;
            }

            return _roots.GetOrAdd(constructor, _computeRoot);
        }

        private Root? ComputeRoot(IMethodSymbol constructor)
        {
            if (!IsInCurrentCompilation(constructor)
                || constructor.IsImplicitlyDeclared || constructor.IsStatic
                || constructor.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not ConstructorDeclarationSyntax syntax
                || ModelFor(syntax.SyntaxTree) is not { } model)
            {
                return null;
            }

            return model.GetOperation(syntax) is { } body ? new Root(_symbols, body, null) : null;
        }

#pragma warning disable RS1030 // A specification's traps live in its own constructors, which may sit in any tree; each model is made once.
        private SemanticModel? ModelFor(SyntaxTree tree)
        {
            if (_models.TryGetValue(tree, out var model))
            {
                return model;
            }

            return _compilation.ContainsSyntaxTree(tree)
                ? _models.GetOrAdd(tree, _getSemanticModel)
                : null;
        }
#pragma warning restore RS1030

        private static IAnonymousFunctionOperation? LambdaOf(IInvocationOperation invocation)
            => invocation.Arguments.Length == 1
                && Root.Strip(invocation.Arguments[0].Value) is IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda }
                && lambda.Symbol.Parameters.Length == 1
                ? lambda
                : null;

        private static string InlineName(IInvocationOperation invocation)
            => "Specification.For<" + string.Join(", ", invocation.TargetMethod.TypeArguments.Select(
                static type => type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat))) + ">";

        private static Location NameLocation(IInvocationOperation invocation)
            => invocation.Syntax is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access }
                ? access.Name.GetLocation()
                : invocation.Syntax.GetLocation();
    }
}
