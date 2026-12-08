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
        GroupSkip = 4,
        GroupTake = 8,
        PostProcessing = 16,
        EntityPostProcessing = 32,
        Paging = Skip | Take | GroupSkip | GroupTake,
    }

    private sealed class CompilationAnalysis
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

            // OSPEC006: the second of Select and SelectMany.
            var select = calls.FirstOrDefault(static call => call is { Name: "Select", Stage: Stage.Entity });
            var selectMany = calls.FirstOrDefault(static call => call is { Name: "SelectMany", Stage: Stage.Entity });
            if (select is not null && selectMany is not null)
            {
                var later = calls.IndexOf(select) > calls.IndexOf(selectMany) ? select : selectMany;
                report(Diagnostic.Create(Descriptors.ConcurrentSelectors, later.Location, name));
            }

            // OSPEC002: a grouped projection orders its own way, so any GroupBy call, even a conditional one, skips it.
            if (root.Calls.Any(static call => call.Name == "GroupBy"))
            {
                return;
            }

            var entityOrder = calls.FirstOrDefault(static call => call is { IsPrimaryOrder: true, Stage: Stage.Entity });
            if (entityOrder is null)
            {
                return;
            }

            var conflict = calls.Any(static call => call.Name == "Distinct")
                ? "calls Distinct()"
                : calls.Any(static call => call is { IsPrimaryOrder: true, Stage: Stage.Projected })
                    ? "orders the projected results with Select(...).OrderBy(...)"
                    : null;
            if (conflict is not null)
            {
                report(Diagnostic.Create(Descriptors.EntityOrderWithProjectionOrder, entityOrder.Location, name, entityOrder.Name, conflict));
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
            if (constructor.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is ConstructorDeclarationSyntax { Initializer: { } initializer } syntax)
            {
                return ModelFor(syntax.SyntaxTree).GetSymbolInfo(initializer).Symbol as IMethodSymbol;
            }

            return constructor.ContainingType.BaseType?.InstanceConstructors.FirstOrDefault(static c => c.Parameters.IsEmpty);
        }

        // OSPEC003 and 004: a specification whose own code sets a trap, passed to a method that springs it. The
        // specification counts when the argument creates it, is a Specification.For call, or has a class type of the
        // user's own; an ISpecification<T> variable or a type from another assembly never does.
        private void AnalyzeExecution(IInvocationOperation invocation, Action<Diagnostic> report)
        {
            var method = invocation.TargetMethod.Name;
            var paged = PagedMethods.Contains(method);
            var rejectsPostProcessing = PostProcessingRejectingMethods.Contains(method);
            var projectionList = ProjectionListMethods.Contains(method);
            if (!paged && !rejectsPostProcessing && !projectionList)
            {
                return;
            }

            var candidates = new List<(IOperation Value, bool IsProjectionParameter)>();
            foreach (var argument in invocation.Arguments)
            {
                if (_symbols.IsSpecificationParameter(argument.Parameter))
                {
                    candidates.Add((argument.Value, _symbols.IsProjectionParameter(argument.Parameter)));
                }
            }

            if (method == "EvaluatePaged" && invocation.Instance is { Type: INamedTypeSymbol instanceType } instance
                && (_symbols.IsSpecificationType(instanceType) || _symbols.DerivesFromSpecification(instanceType)))
            {
                candidates.Add((instance, false));
            }

            foreach (var (value, isProjectionParameter) in candidates)
            {
                if (TrapsOf(value) is not { } found || found.Traps == Traps.None)
                {
                    continue;
                }

                var (traps, name) = found;

                var location = NameLocation(invocation);
                if (paged && (traps & Traps.Paging) != 0)
                {
                    report(Diagnostic.Create(Descriptors.PagedWithSkipTake, location, name, Describe(traps), method));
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
        }

        private (Traps Traps, string Name)? TrapsOf(IOperation value)
        {
            value = Root.Strip(value);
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
                    return t.BaseType is { } baseType ? TypeTraps(baseType, depth + 1) : Traps.None;
                }

                // A paged query rejects Skip and Take alike, so a type whose every constructor sets one of them is a trap
                // even when they don't all set the same one.
                var traps = ~Traps.None;
                var paging = Traps.None;
                var everyPages = true;
                foreach (var constructor in constructors)
                {
                    var own = ConstructorTraps(constructor, depth + 1);
                    traps &= own;
                    paging |= own & Traps.Paging;
                    everyPages &= (own & Traps.Paging) != 0;
                }

                return everyPages ? traps | paging : traps;
            });
        }

        // What a constructor sets, with the constructor it chains to: this(...) or the base type's.
        private Traps ConstructorTraps(IMethodSymbol constructor, int depth)
        {
            constructor = constructor.OriginalDefinition;
            if (depth > 16)
            {
                return Traps.None;
            }

            return _constructorTraps.GetOrAdd(constructor, c =>
            {
                if (c.IsImplicitlyDeclared || c.DeclaringSyntaxReferences.IsEmpty)
                {
                    return c.ContainingType.BaseType is { } implicitBase ? TypeTraps(implicitBase, depth + 1) : Traps.None;
                }

                var traps = RootOf(c) is { } root ? TrapsOf(root) : Traps.None;
                var syntax = c.DeclaringSyntaxReferences[0].GetSyntax() as ConstructorDeclarationSyntax;
                if (syntax?.Initializer is { } initializer
                    && ModelFor(syntax.SyntaxTree).GetSymbolInfo(initializer).Symbol is IMethodSymbol chained)
                {
                    traps |= ConstructorTraps(chained, depth + 1);
                }
                else if (c.ContainingType.BaseType is { } baseType)
                {
                    traps |= TypeTraps(baseType, depth + 1);
                }

                return traps;
            });
        }

        // A paged query rejects a Skip above 0 and a Take of 0 or more, so Skip(0) and a negative Take are no trap.
        private static Traps TrapsOf(Root root)
        {
            var traps = Traps.None;
            foreach (var call in root.Unconditional)
            {
                traps |= call switch
                {
                    { Name: "Skip", ConstantCount: <= 0 } or { Name: "Take", ConstantCount: < 0 } => Traps.None,
                    { Name: "Skip", Stage: Stage.Grouped or Stage.GroupedResult } => Traps.GroupSkip,
                    { Name: "Take", Stage: Stage.Grouped or Stage.GroupedResult } => Traps.GroupTake,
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
