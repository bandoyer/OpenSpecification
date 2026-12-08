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

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
    [
        Descriptors.MissingSelector,
        Descriptors.EntityOrderWithProjectionOrder,
        Descriptors.PagedWithSkipTake,
        Descriptors.PostProcessingNotSupported,
        Descriptors.DuplicateCall,
        Descriptors.ConcurrentSelectors,
    ];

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
                    AnalyzeRoot(root, name, isProjection, context.ReportDiagnostic, ChainedCalls(constructor, 0));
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

        public void AnalyzeInvocation(OperationAnalysisContext context)
        {
            var invocation = (IInvocationOperation)context.Operation;
            if (_symbols.IsSpecificationFor(invocation.TargetMethod))
            {
                AnalyzeInlineSpecification(invocation, context.ReportDiagnostic);
                return;
            }

            AnalyzeExecution(invocation, context.ReportDiagnostic);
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
        // an initializer, that is the base class's parameterless constructor.
        private List<BuilderCall> ChainedCalls(IMethodSymbol constructor, int depth)
        {
            var calls = new List<BuilderCall>();
            if (depth > 16 || ChainedConstructor(constructor) is not { } chained)
            {
                return calls;
            }

            calls.AddRange(ChainedCalls(chained.OriginalDefinition, depth + 1));
            if (RootOf(chained.OriginalDefinition) is { } root)
            {
                calls.AddRange(root.Unconditional);
            }

            return calls;
        }

        private IMethodSymbol? ChainedConstructor(IMethodSymbol constructor)
        {
            if (!constructor.IsImplicitlyDeclared && constructor.DeclaringSyntaxReferences.IsEmpty)
            {
                return null;
            }

            var syntax = constructor.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
            if (syntax is ConstructorDeclarationSyntax ctorSyntax)
            {
                if (ctorSyntax.Initializer is { } initializer)
                {
                    return ModelFor(ctorSyntax.SyntaxTree).GetSymbolInfo(initializer).Symbol as IMethodSymbol;
                }

                if (ModelFor(ctorSyntax.SyntaxTree).GetOperation(ctorSyntax) is IConstructorBodyOperation
                    {
                        Initializer: IExpressionStatementOperation { Operation: IInvocationOperation init }
                    })
                {
                    return init.TargetMethod;
                }
            }
            else if (syntax is TypeDeclarationSyntax { BaseList: { } baseList })
            {
                foreach (var baseType in baseList.Types)
                {
                    if (baseType is PrimaryConstructorBaseTypeSyntax primaryBase)
                    {
                        return ModelFor(primaryBase.SyntaxTree).GetSymbolInfo(primaryBase).Symbol as IMethodSymbol;
                    }
                }
            }

            return DefaultBaseConstructor(constructor.ContainingType.BaseType);
        }

        private static IMethodSymbol? DefaultBaseConstructor(INamedTypeSymbol? baseType)
        {
            if (baseType is null)
            {
                return null;
            }

            return baseType.InstanceConstructors.FirstOrDefault(static c => !c.IsStatic && c.DeclaredAccessibility != Accessibility.Private && c.Parameters.IsEmpty)
                ?? baseType.InstanceConstructors.FirstOrDefault(static c => !c.IsStatic && c.DeclaredAccessibility != Accessibility.Private && c.Parameters.All(static p => p.IsOptional));
        }

        // OSPEC003 and 004: a specification whose own code sets a trap, passed to a method that springs it. The
        // specification counts when the argument creates it, is a Specification.For call, or has a class type of the
        // user's own; an ISpecification<T> variable or a type from another assembly never does.
        internal void AnalyzeExecution(IInvocationOperation invocation, Action<Diagnostic> report)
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
            Action<Diagnostic> report)
        {
            if (TrapsOf(value) is not { } found || found.Traps == Traps.None)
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

        private (Traps Traps, string Name)? TrapsOf(IOperation value)
        {
            value = Root.Strip(value);
            if (value is ILocalReferenceOperation localRef && ResolveSingleAssignmentLocal(localRef) is { } init)
            {
                switch (init)
                {
                    case IObjectCreationOperation { Constructor: { } constructor, Type: INamedTypeSymbol created }:
                        return (ConstructorTraps(constructor, 0), created.Name);
                    case IInvocationOperation invocation when _symbols.IsSpecificationFor(invocation.TargetMethod):
                        return LambdaOf(invocation) is { } lambda
                            ? (TrapsOf(new Root(_symbols, lambda, lambda.Symbol.Parameters[0])), InlineName(invocation))
                            : null;
                }
            }

            switch (value)
            {
                case IObjectCreationOperation { Constructor: { } constructor, Type: INamedTypeSymbol created }:
                    return (ConstructorTraps(constructor, 0), created.Name);
                case IInvocationOperation invocation when _symbols.IsSpecificationFor(invocation.TargetMethod):
                    return LambdaOf(invocation) is { } lambda
                        ? (TrapsOf(new Root(_symbols, lambda, lambda.Symbol.Parameters[0])), InlineName(invocation))
                        : null;
                case { Type: INamedTypeSymbol { TypeKind: TypeKind.Class } type }:
                    return (TypeTraps(type, 0), type.Name);
                default:
                    return null;
            }
        }

        // Resolves a single-assignment local variable initialized at its declaration within the same executable body,
        // returning null if the local is ever reassigned, passed by ref/out, or has no initializer.
        private static IOperation? ResolveSingleAssignmentLocal(ILocalReferenceOperation localRef)
        {
            var local = localRef.Local;
            if (local.IsRef)
            {
                return null;
            }

            IVariableDeclaratorOperation? declarator = null;
            IOperation? scope = null;
            for (var current = localRef.Parent; current is not null; current = current.Parent)
            {
                if (FindDeclaratorInScope(current, local) is { } found)
                {
                    declarator = found;
                    scope = current;
                    break;
                }
            }

            if (declarator is null || scope is null)
            {
                return null;
            }

            var initializer = declarator.Initializer?.Value
                ?? (declarator.Parent is IVariableDeclarationOperation declaration ? declaration.Initializer?.Value : null);
            if (initializer is null)
            {
                return null;
            }

            foreach (var descendant in scope.Descendants())
            {
                if (descendant is ILocalReferenceOperation reference
                    && SymbolEqualityComparer.Default.Equals(reference.Local, local)
                    && IsWriteOrRef(reference))
                {
                    return null;
                }
            }

            return Root.Strip(initializer);
        }

        private static IVariableDeclaratorOperation? FindDeclaratorInScope(IOperation scope, ILocalSymbol local)
        {
            switch (scope)
            {
                case IBlockOperation block:
                    foreach (var operation in block.Operations)
                    {
                        if (FindDeclaratorInStatement(operation, local) is { } found)
                        {
                            return found;
                        }
                    }

                    return null;
                case IUsingOperation usingOp:
                    return FindDeclaratorInStatement(usingOp.Resources, local);
                case ISwitchCaseOperation switchCase:
                    foreach (var operation in switchCase.Body)
                    {
                        if (FindDeclaratorInStatement(operation, local) is { } found)
                        {
                            return found;
                        }
                    }

                    return null;
                case IForLoopOperation forLoop:
                    foreach (var operation in forLoop.Before)
                    {
                        if (FindDeclaratorInStatement(operation, local) is { } found)
                        {
                            return found;
                        }
                    }

                    return null;
                default:
                    return null;
            }
        }

        private static IVariableDeclaratorOperation? FindDeclaratorInStatement(IOperation? statement, ILocalSymbol local)
        {
            var group = statement switch
            {
                IVariableDeclarationGroupOperation g => g,
                IUsingDeclarationOperation u => u.DeclarationGroup,
                _ => null,
            };
            if (group is null)
            {
                return null;
            }

            foreach (var declaration in group.Declarations)
            {
                foreach (var declarator in declaration.Declarators)
                {
                    if (SymbolEqualityComparer.Default.Equals(declarator.Symbol, local))
                    {
                        return declarator;
                    }
                }
            }

            return null;
        }

        private static bool IsWriteOrRef(ILocalReferenceOperation reference)
        {
            IOperation current = reference;
            while (current.Parent is ITupleOperation tuple)
            {
                current = tuple;
            }

            return current.Parent switch
            {
                IAssignmentOperation assignment when ReferenceEquals(assignment.Target, current) => true,
                ISimpleAssignmentOperation { IsRef: true } => true,
                IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } => true,
                IIncrementOrDecrementOperation => true,
                IAddressOfOperation => true,
                IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol.IsRef: true } } => true,
                _ => false,
            };
        }

        // What every constructor of the type sets, or what its base sets. A trap one constructor sets and another
        // doesn't is no trap for a value of that type.
        private Traps TypeTraps(INamedTypeSymbol type, int depth)
        {
            type = type.OriginalDefinition;
            if (depth > 16 || _symbols.IsSpecificationType(type) || !_symbols.DerivesFromSpecification(type))
            {
                return Traps.None;
            }

            return _typeTraps.GetOrAdd(type, t =>
            {
                var constructors = t.InstanceConstructors.Where(static c => !c.IsImplicitlyDeclared).ToList();
                if (constructors.Count == 0)
                {
                    return t.InstanceConstructors.FirstOrDefault(static c => !c.IsStatic) is { } implicitCtor
                        ? ConstructorTraps(implicitCtor, depth + 1)
                        : Traps.None;
                }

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
                    var own = ConstructorTraps(constructor, depth + 1);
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

                return traps;
            });
        }

        // What a constructor sets, with the constructor it chains to: this(...), base(...), primary-ctor base(...), or
        // the base type's implicit parameterless constructor.
        private Traps ConstructorTraps(IMethodSymbol constructor, int depth)
        {
            constructor = constructor.OriginalDefinition;
            if (depth > 16 || _symbols.IsSpecificationType(constructor.ContainingType))
            {
                return Traps.None;
            }

            return _constructorTraps.GetOrAdd(constructor, c =>
            {
                if (!c.IsImplicitlyDeclared && c.DeclaringSyntaxReferences.IsEmpty)
                {
                    return Traps.None;
                }

                var traps = RootOf(c) is { } root ? TrapsOf(root) : Traps.None;
                if (ChainedConstructor(c) is { } chained)
                {
                    traps |= ConstructorTraps(chained, depth + 1);
                }

                return traps;
            });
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
                var model = ModelFor(declaration.SyntaxTree);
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
            if (constructor.IsImplicitlyDeclared || constructor.IsStatic
                || constructor.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not ConstructorDeclarationSyntax syntax)
            {
                return null;
            }

            return ModelFor(syntax.SyntaxTree).GetOperation(syntax) is { } body ? new Root(_symbols, body, null) : null;
        }

#pragma warning disable RS1030 // A specification's traps live in its own constructors, which may sit in any tree; each model is made once.
        private SemanticModel ModelFor(SyntaxTree tree) => _models.GetOrAdd(tree, t => _compilation.GetSemanticModel(t));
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
