using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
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
/// Roslyn diagnostic analyzer that reports OpenSpecification misuse at build time (<c>OSPEC001</c> to <c>OSPEC006</c>).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SpecificationAnalyzer : DiagnosticAnalyzer
{
    private static readonly HashSet<string> PagedMethods = ["PagedListAsync", "ToPagedListAsync", "EvaluatePaged"];

    // The execution paths that throw NotSupportedException for any PostProcessingAction (#129).
    private static readonly HashSet<string> PostProcessingRejectingMethods =
    [
        "FirstOrDefaultAsync", "SingleOrDefaultAsync", "CountAsync", "AnyAsync", "AsAsyncEnumerable", "PagedListAsync",
        "ToPagedListAsync", "EvaluatePaged", "ExecuteDeleteAsync", "ExecuteUpdateAsync", "DeleteRangeAsync",
    ];

    // The projection list paths, which apply a projection-level PostProcessingAction and reject an entity-level one.
    private static readonly HashSet<string> ProjectionListMethods = ["ListAsync", "ToListAsync", "ToEnumerableAsync"];

    private static readonly HashSet<string> SelectorMethods = ["Select", "SelectMany"];

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
    [
        Descriptors.MissingSelector,
        Descriptors.EntityOrderWithProjectionOrder,
        Descriptors.PagedWithSkipTake,
        Descriptors.PostProcessingNotSupported,
        Descriptors.DuplicateCall,
        Descriptors.ConcurrentSelectors,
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
            start.RegisterOperationBlockStartAction(blockStart =>
            {
                var blocks = blockStart.OperationBlocks;
                BodyLocalState? bodyLocals = null;
                blockStart.RegisterOperationAction(
                    operationContext => analysis.AnalyzeInvocation(operationContext, blocks, ref bodyLocals),
                    OperationKind.Invocation);
            });
        });
    }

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
        PostProcessing = 64,
        EntityPostProcessing = 128,
        EntityPaging = Skip | Take,
        ProjectionPaging = ProjectedSkip | ProjectedTake | GroupSkip | GroupTake,
        Paging = EntityPaging | ProjectionPaging,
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

        public static BodyLocalState Analyze(ImmutableArray<IOperation> blocks)
        {
            var initializers = new Dictionary<ILocalSymbol, IOperation>(SymbolEqualityComparer.Default);
            var writtenLocals = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);

            foreach (var block in blocks)
            {
                foreach (var operation in block.DescendantsAndSelf())
                {
                    if (operation is IVariableDeclaratorOperation declarator)
                    {
                        if (!declarator.Symbol.IsRef)
                        {
                            var init = declarator.Initializer?.Value
                                ?? (declarator.Parent is IVariableDeclarationOperation decl ? decl.Initializer?.Value : null);
                            if (init is not null)
                            {
                                initializers[declarator.Symbol] = Root.Strip(init);
                            }
                        }
                    }
                    else if (operation is ILocalReferenceOperation reference && IsMutableUse(reference))
                    {
                        writtenLocals.Add(reference.Local);
                    }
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
        private readonly Compilation _compilation;
        private readonly KnownSymbols _symbols;
        private readonly ConcurrentDictionary<SyntaxTree, SemanticModel> _models = new();
        private readonly ConcurrentDictionary<IMethodSymbol, Traps> _constructorTraps = new(SymbolEqualityComparer.Default);
        private readonly ConcurrentDictionary<INamedTypeSymbol, Traps> _typeTraps = new(SymbolEqualityComparer.Default);

        public CompilationAnalysis(Compilation compilation, KnownSymbols symbols)
        {
            _compilation = compilation;
            _symbols = symbols;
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
                && SymbolEqualityComparer.Default.Equals(baseType.OriginalDefinition, _symbols.ProjectionSpecification)
                && !ClassMaySetSelector(type))
            {
                var location = type.Locations.FirstOrDefault(static location => location.IsInSource) ?? Location.None;
                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.MissingSelector, location, name, baseType.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
            }
        }

        public void AnalyzeInvocation(
            OperationAnalysisContext context,
            ImmutableArray<IOperation> operationBlocks,
            ref BodyLocalState? bodyLocals)
        {
            var invocation = (IInvocationOperation)context.Operation;
            if (_symbols.IsSpecificationFor(invocation.TargetMethod))
            {
                AnalyzeInlineSpecification(invocation, context.ReportDiagnostic);
                return;
            }

            AnalyzeExecution(invocation, context.ReportDiagnostic, operationBlocks, ref bodyLocals);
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

                var ownEntityPaging = calls.FirstOrDefault(static call => call is { Name: "Skip" or "Take", Stage: Stage.Entity });
                var chainedEntityPaging = chained.FirstOrDefault(static call => call is { Name: "Skip" or "Take", Stage: Stage.Entity });
                var anyEntityPaging = ownEntityPaging ?? chainedEntityPaging;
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

            if (anyEntityOrder is null)
            {
                return;
            }

            var ownProjectedOrder = calls.FirstOrDefault(static call => call is { IsPrimaryOrder: true, Stage: Stage.Projected });
            var chainedProjectedOrder = chained.FirstOrDefault(static call => call is { IsPrimaryOrder: true, Stage: Stage.Projected });
            var anyProjectedOrder = ownProjectedOrder ?? chainedProjectedOrder;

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

        // OSPEC003 and 004: a specification whose own code sets a trap, passed to a method that springs it. The
        // specification counts when the argument creates it, is a Specification.For call, is a single-assignment local
        // initialized from either, or has a class type of the user's own; an ISpecification<T> parameter, reassigned
        // local, or type from another assembly never does.
        internal void AnalyzeExecution(IInvocationOperation invocation, Action<Diagnostic> report)
        {
            BodyLocalState? bodyLocals = null;
            AnalyzeExecution(invocation, report, default, ref bodyLocals);
        }

        private void AnalyzeExecution(
            IInvocationOperation invocation,
            Action<Diagnostic> report,
            ImmutableArray<IOperation> operationBlocks,
            ref BodyLocalState? bodyLocals)
        {
            var method = invocation.TargetMethod.Name;
            var paged = PagedMethods.Contains(method);
            var rejectsPostProcessing = PostProcessingRejectingMethods.Contains(method);
            var projectionList = ProjectionListMethods.Contains(method);
            if (!paged && !rejectsPostProcessing && !projectionList)
            {
                return;
            }

            foreach (var argument in invocation.Arguments)
            {
                if (_symbols.IsSpecificationParameter(argument.Parameter))
                {
                    AnalyzeExecutionCandidate(
                        invocation,
                        method,
                        paged,
                        rejectsPostProcessing,
                        projectionList,
                        argument.Value,
                        _symbols.IsProjectionParameter(argument.Parameter),
                        operationBlocks,
                        ref bodyLocals,
                        report);
                }
            }

            if (method == "EvaluatePaged" && invocation.Instance is { Type: INamedTypeSymbol instanceType } instance
                && (_symbols.IsSpecificationType(instanceType) || _symbols.DerivesFromSpecification(instanceType) || _symbols.IsSpecificationInterface(instanceType)))
            {
                var containing = invocation.TargetMethod.ContainingType;
                var isProjectionCall = _symbols.IsProjection(containing) || _symbols.IsProjectionInterface(containing);
                AnalyzeExecutionCandidate(
                    invocation,
                    method,
                    paged,
                    rejectsPostProcessing,
                    projectionList,
                    instance,
                    isProjectionCall,
                    operationBlocks,
                    ref bodyLocals,
                    report);
            }
        }

        private void AnalyzeExecutionCandidate(
            IInvocationOperation invocation,
            string method,
            bool paged,
            bool rejectsPostProcessing,
            bool projectionList,
            IOperation value,
            bool isProjectionParameter,
            ImmutableArray<IOperation> operationBlocks,
            ref BodyLocalState? bodyLocals,
            Action<Diagnostic> report)
        {
            // Short-circuit before resolving locals or traps when this overload can never emit OSPEC003 or OSPEC004
            // (for example, entity ListAsync / ToListAsync / ToEnumerableAsync).
            if (!paged && !rejectsPostProcessing && !(projectionList && isProjectionParameter))
            {
                return;
            }

            if (TrapsOf(value, operationBlocks, ref bodyLocals) is not { } found || found.Traps == Traps.None)
            {
                return;
            }

            var (traps, name) = found;

            var location = NameLocation(invocation);
            var relevantPaging = traps & (isProjectionParameter ? Traps.Paging : Traps.EntityPaging);
            if (paged && relevantPaging != Traps.None)
            {
                report(Diagnostic.Create(Descriptors.PagedWithSkipTake, location, name, Describe(relevantPaging), method));
            }

            if (rejectsPostProcessing && (traps & Traps.PostProcessing) != 0)
            {
                report(Diagnostic.Create(Descriptors.PostProcessingNotSupported, location, name, "a PostProcessingAction", method));
            }
            else if (projectionList && isProjectionParameter && (traps & Traps.EntityPostProcessing) != 0)
            {
                report(Diagnostic.Create(Descriptors.PostProcessingNotSupported, location, name, "an entity-level PostProcessingAction", method));
            }
        }

        private (Traps Traps, string Name)? TrapsOf(
            IOperation value,
            ImmutableArray<IOperation> operationBlocks,
            ref BodyLocalState? bodyLocals)
        {
            value = Root.Strip(value);
            if (value is ILocalReferenceOperation localRef
                && ResolveSingleAssignmentLocal(localRef, operationBlocks, ref bodyLocals) is { } init)
            {
                switch (init)
                {
                    case IObjectCreationOperation { Constructor: { } constructor, Type: INamedTypeSymbol created }:
                        return (ConstructorTraps(constructor), created.Name);
                    case IInvocationOperation invocation when _symbols.IsSpecificationFor(invocation.TargetMethod):
                        return LambdaOf(invocation) is { } lambda
                            ? (TrapsOf(new Root(_symbols, lambda, lambda.Symbol.Parameters[0])), InlineName(invocation))
                            : null;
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
                case { Type: INamedTypeSymbol { TypeKind: TypeKind.Class } type }:
                    return (TypeTraps(type), type.Name);
                default:
                    return null;
            }
        }

        // Resolves a single-assignment local variable initialized at its declaration within the enclosing executable
        // body in O(1) after a single O(N) pass over that body's IOperation blocks.
        private static IOperation? ResolveSingleAssignmentLocal(
            ILocalReferenceOperation localRef,
            ImmutableArray<IOperation> operationBlocks,
            ref BodyLocalState? bodyLocals)
        {
            var local = localRef.Local;
            if (local.IsRef)
            {
                return null;
            }

            var state = System.Threading.Volatile.Read(ref bodyLocals);
            if (state is null)
            {
                var blocks = operationBlocks;
                if (blocks.IsDefaultOrEmpty)
                {
                    var root = (IOperation)localRef;
                    while (root.Parent is not null)
                    {
                        root = root.Parent;
                    }

                    blocks = [root];
                }

                var computed = BodyLocalState.Analyze(blocks);
                state = System.Threading.Interlocked.CompareExchange(ref bodyLocals, computed, null) ?? computed;
            }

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
                // even when they don't all set the same one. Keep entity paging separate from projection/group paging so
                // an upcast ISpecification<T> paged call warns only when every constructor sets entity Skip or Take.
                var traps = ~Traps.None;
                var entityPaging = Traps.None;
                var projectionPaging = Traps.None;
                var everyEntityPages = true;
                var everyProjectionPages = true;
                foreach (var constructor in constructors)
                {
                    var ctorCycle = false;
                    var own = ConstructorTraps(constructor, new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default), ref ctorCycle);
                    hitCycle |= ctorCycle;
                    traps &= own;
                    entityPaging |= own & Traps.EntityPaging;
                    projectionPaging |= own & Traps.ProjectionPaging;
                    everyEntityPages &= (own & Traps.EntityPaging) != 0;
                    everyProjectionPages &= (own & Traps.Paging) != 0;
                }

                if (everyEntityPages)
                {
                    traps |= entityPaging;
                }

                if (everyProjectionPages)
                {
                    traps |= projectionPaging;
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
                    { IsEntityPostProcessing: true } => Traps.PostProcessing | Traps.EntityPostProcessing,
                    { Name: "PostProcessingAction" } => Traps.PostProcessing,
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
            return string.Join(" and ", parts);
        }

        // Whether a Select, SelectMany, grouped Select, or 2-arg GroupBy(key, result) call may set this
        // specification's selector: its chain starts at the specification's own builder, or at a builder the analyzer
        // can't place, such as a helper's parameter. A chain on another specification's Query, or on another
        // Specification.For lambda's parameter, sets that one's.
        private bool SetsSelector(IInvocationOperation call, Func<IOperation, bool> ownStart)
        {
            var method = call.TargetMethod;
            if (!_symbols.IsBuilderExtension(method)
                || !(SelectorMethods.Contains(method.Name)
                    || (method.Name == "GroupBy" && _symbols.IsGroupedResultBuilder(method.ReturnType))))
            {
                return false;
            }

            var start = Root.ChainStart(_symbols, call);
            if (start is null || ownStart(start))
            {
                return true;
            }

            return start switch
            {
                IPropertyReferenceOperation { Property.Name: "Query" } query when _symbols.IsSpecificationType(query.Property.ContainingType) => false,
                IParameterReferenceOperation { Parameter.ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } } => false,
                _ => true,
            };
        }

        // Whether any code in the class may set a selector: a Select, SelectMany, grouped Select, or 2-arg
        // GroupBy(key, result) call on its own Query anywhere in it, under a condition or not, or Query or the
        // instance handed to code the analyzer doesn't read.
        private bool ClassMaySetSelector(INamedTypeSymbol type)
        {
            foreach (var reference in type.DeclaringSyntaxReferences)
            {
                var declaration = reference.GetSyntax();
                if (ModelFor(declaration.SyntaxTree) is not { } model)
                {
                    continue;
                }
                foreach (var node in declaration.DescendantNodes(node => node == declaration || node is not BaseTypeDeclarationSyntax))
                {
                    if (node is InvocationExpressionSyntax
                        && model.GetOperation(node) is IInvocationOperation call
                        && SetsSelector(call, ownStart: _symbols.IsQueryOnThis))
                    {
                        return true;
                    }

                    // The instance handed to other code, which may configure its public Query.
                    if (node is ThisExpressionSyntax { Parent: not MemberAccessExpressionSyntax })
                    {
                        return true;
                    }

                    if (node is IdentifierNameSyntax { Identifier.ValueText: "Query" } identifier)
                    {
                        var target = identifier.Parent is MemberAccessExpressionSyntax access && access.Name == identifier ? access : (SyntaxNode)identifier;
                        if (model.GetOperation(target) is { } operation && _symbols.IsQueryOnThis(operation) && Root.Escapes(_symbols, operation))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private Root? RootOf(IMethodSymbol constructor)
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
            => _compilation.ContainsSyntaxTree(tree)
                ? _models.GetOrAdd(tree, t => _compilation.GetSemanticModel(t))
                : null;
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
