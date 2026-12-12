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
                IInvocationOperation call => ReferenceEquals(call.Instance, current),
                IMemberReferenceOperation member => ReferenceEquals(member.Instance, current),
                IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol.IsRef: false } } => true,
                _ => false,
            };
        }
    }

    internal sealed class CompilationAnalysis
    {
        private static readonly ConditionalWeakTable<IOperation, BodyLocalState>.CreateValueCallback AnalyzeBodyCallback =
            static root => new BodyLocalState(root);

        private readonly Compilation _compilation;
        private readonly KnownSymbols _symbols;
        private readonly Func<SyntaxTree, SemanticModel> _getSemanticModel;
        private readonly ConcurrentDictionary<SyntaxTree, SemanticModel> _models = new();
        private readonly ConcurrentDictionary<IMethodSymbol, ClauseFacts> _constructors = new(SymbolEqualityComparer.Default);
        private readonly ConditionalWeakTable<IAnonymousFunctionOperation, ClauseFacts> _inline = new();
        private readonly ConcurrentDictionary<INamedTypeSymbol, Traps> _typeTraps = new(SymbolEqualityComparer.Default);
        private readonly ConditionalWeakTable<IOperation, BodyLocalState> _bodyLocals = new();

        public CompilationAnalysis(Compilation compilation, KnownSymbols symbols)
        {
            _compilation = compilation;
            _symbols = symbols;
            _getSemanticModel = tree => _compilation.GetSemanticModel(tree);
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
                ConstructorFacts(constructor)?.Report(name, isProjection, context.ReportDiagnostic);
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

            AnalyzeExecution(invocation, in context);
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
            InlineFacts(lambda).Report(name, isProjection, report);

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
                        && BuilderCalls.Escapes(_symbols, reference)))
                {
                    maySetSelector = true;
                    break;
                }
            }

            if (!maySetSelector)
            {
                report(Diagnostic.Create(
                    Descriptors.MissingSelector,
                    BuilderCalls.NameLocation(invocation.Syntax),
                    name,
                    invocation.TargetMethod.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
            }
        }

        private ClauseFacts InlineFacts(IAnonymousFunctionOperation lambda)
            => _inline.GetValue(lambda, body => new ClauseFacts(BuilderCalls.Collect(_symbols, body, body.Symbol.Parameters[0])));

        // Build from the earliest initializer toward the requested constructor. The cache
        // holds complete, immutable summaries, so sibling constructors can share a prefix.
        private ClauseFacts? ConstructorFacts(IMethodSymbol constructor)
        {
            constructor = constructor.OriginalDefinition;
            if (_constructors.TryGetValue(constructor, out var cached)) return cached;

            var chain = new Stack<IMethodSymbol>();
            var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
            ClauseFacts? facts = null;
            IMethodSymbol? current = constructor;
            while (current is not null && IsInCurrentCompilation(current) && !_symbols.IsSpecificationType(current.ContainingType))
            {
                if (_constructors.TryGetValue(current, out facts)) break;
                if (!visited.Add(current)) return null;
                chain.Push(current);
                current = ChainedConstructor(current)?.OriginalDefinition;
            }

            foreach (var member in chain)
            {
                var syntax = member.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
                var body = syntax is ConstructorDeclarationSyntax ? ModelFor(syntax.SyntaxTree)?.GetOperation(syntax) : null;
                var calls = body is null ? [] : BuilderCalls.Collect(_symbols, body, null);
                facts = _constructors.GetOrAdd(member, new ClauseFacts(calls, facts));
            }

            return facts;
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

        // Roslyn did not bind an initializer. Only follow an implicit base() if there is
        // one possible accessible target. Overload ranking belongs to the compiler.
        private IMethodSymbol? DefaultBaseConstructor(INamedTypeSymbol derivedType, INamedTypeSymbol? baseType)
        {
            if (baseType is null) return null;

            IMethodSymbol? target = null;
            foreach (var candidate in baseType.InstanceConstructors)
            {
                if (candidate.Parameters.All(static p => p.IsOptional || p.IsParams)
                    && _compilation.IsSymbolAccessibleWithin(candidate, derivedType))
                {
                    if (target is not null) return null;
                    target = candidate;
                }
            }

            return target;
        }

        // OSPEC003, 004 and 007: a specification passed to an OpenSpecification or EF Core repository, evaluator,
        // DbSetExtensions, or specification execution method. Unrelated user service methods with the same names are
        // ignored.
        private void AnalyzeExecution(IInvocationOperation invocation, in OperationAnalysisContext context)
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
                    in context);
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
                        in context);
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
            in OperationAnalysisContext context)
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

            var location = BuilderCalls.NameLocation(invocation.Syntax);

            if (bulk && !isProjectionParameter && entityType is not null
                && FindKnownProjection(value, entityType) is { } projectionName)
            {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.BulkProjectionNotSupported, location, projectionName, method));
            }

            if (TrapsOf(value) is not { } found || found.Traps == Traps.None)
            {
                return;
            }

            var (traps, name) = found;

            var relevantPaging = traps & (isProjectionParameter ? Traps.Paging : Traps.EntityPaging);
            if (paged && relevantPaging != Traps.None)
            {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.PagedWithSkipTake, location, name, Describe(relevantPaging), method));
            }

            if (rejectsPostProcessing && (traps & Traps.AnyPostProcessing) != 0)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.PostProcessingNotSupported,
                    location,
                    name,
                    "a PostProcessingAction",
                    method,
                    "Remove the PostProcessingAction, or use ListAsync, ToListAsync, ToEnumerableAsync or Evaluate."));
            }
            else if (projectionList && isProjectionParameter && (traps & Traps.EntityPostProcessing) != 0)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.PostProcessingNotSupported,
                    location,
                    name,
                    "an entity-level PostProcessingAction",
                    method,
                    "Remove the entity-level PostProcessingAction or move it to a projection-level PostProcessingAction."));
            }
            else if (evaluate && isProjectionParameter && (traps & Traps.Grouped) != 0 && (traps & Traps.EntityPostProcessing) != 0)
            {
                context.ReportDiagnostic(Diagnostic.Create(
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
            // A projection type is enough evidence, even for a parameter or an upcast.
            // If the type was erased, inspect the initializer once, never an alias chain.
            if (ProjectionName(value) is { } name) return name;
            return BuilderCalls.Strip(value) is ILocalReferenceOperation local
                && ResolveSingleAssignmentLocal(local) is { } initializer
                ? ProjectionName(initializer)
                : null;

            string? ProjectionName(IOperation operation)
            {
                IOperation? projection = null;
                while (true)
                {
                    if (_symbols.ImplementsProjectionFor(operation.Type, entityType))
                    {
                        projection = operation;
                    }

                    if (operation is not IConversionOperation conversion) break;
                    operation = conversion.Operand;
                }

                return projection is null ? null : DisplaySpecName(projection, projection.Type!);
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
            operand = BuilderCalls.Strip(operand);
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

        private (Traps Traps, string Name)? TrapsOf(IOperation value, bool allowComposition = true)
        {
            value = BuilderCalls.Strip(value);
            if (value is ILocalReferenceOperation local)
            {
                if (ResolveSingleAssignmentLocal(local) is not { } initializer) return null;
                value = BuilderCalls.Strip(initializer);
                if (value is ILocalReferenceOperation) return null;
            }

            switch (value)
            {
                case IObjectCreationOperation { Constructor: { } constructor, Type: INamedTypeSymbol created }:
                    return (ConstructorFacts(constructor)?.ExecutionTraps ?? Traps.None, created.Name);
                case IInvocationOperation invocation when _symbols.IsSpecificationFor(invocation.TargetMethod):
                    return LambdaOf(invocation) is { } lambda
                        ? (InlineFacts(lambda).ExecutionTraps, InlineName(invocation))
                        : null;
                case IInvocationOperation invocation when _symbols.IsWithProjectionOf(invocation.TargetMethod):
                    return allowComposition ? WithProjectionOfTraps(invocation) : null;
                case { Type: INamedTypeSymbol { TypeKind: TypeKind.Class } type }:
                    return (TypeTraps(type), type.Name);
                default:
                    return null;
            }
        }

        private (Traps Traps, string Name)? WithProjectionOfTraps(IInvocationOperation invocation)
        {
            if (WithProjectionOfArguments(invocation) is not { } args)
            {
                return null;
            }

            // Each operand may be a local, but do not recursively expand compositions.
            // A known contribution from one side is useful even if the other is opaque.
            var source = TrapsOf(args.Source, allowComposition: false);
            var projection = TrapsOf(args.Projection, allowComposition: false);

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

        // Without a specific creation site, only use facts shared by all constructors.
        // In particular, do not combine paging from different stages or constructor paths.
        private Traps TypeTraps(INamedTypeSymbol type)
        {
            type = type.OriginalDefinition;
            if (!IsInCurrentCompilation(type) || _symbols.IsSpecificationType(type) || !_symbols.DerivesFromSpecification(type))
            {
                return Traps.None;
            }

            if (_typeTraps.TryGetValue(type, out var cached)) return cached;

            var result = type.InstanceConstructors.IsEmpty ? Traps.None : ~Traps.None;
            foreach (var constructor in type.InstanceConstructors)
            {
                result &= ConstructorFacts(constructor)?.ExecutionTraps ?? Traps.None;
                if (result == Traps.None) break;
            }

            _typeTraps.TryAdd(type, result);
            return result;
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
        private bool SetsSelector(IInvocationOperation call, Func<IOperation, bool> ownStart, bool allowUnknownStart = true)
        {
            var method = call.TargetMethod;
            if (!_symbols.IsBuilderExtension(method)
                || !(method.Name is "Select" or "SelectMany"
                    || (method.Name == "GroupBy" && _symbols.IsGroupedResultBuilder(method.ReturnType))))
            {
                return false;
            }

            var start = BuilderCalls.ChainStart(_symbols, call);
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

            // Inspect each helper once. A constructor may call a simple filter helper without
            // supplying a selector. Indirect configuration is unknown, so we stay quiet.
            var nonSelectingHelpers = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
            foreach (var reference in type.DeclaringSyntaxReferences)
            {
                if (reference.GetSyntax() is not TypeDeclarationSyntax declaration
                    || ModelFor(declaration.SyntaxTree) is not { } model)
                {
                    continue;
                }

                foreach (var member in declaration.Members)
                {
                    var isStatic = member.Modifiers.Any(SyntaxKind.StaticKeyword);
                    if (member is BaseTypeDeclarationSyntax || (!isStatic && member is ConstructorDeclarationSyntax)) continue;

                    var maySelect = SyntaxMaySetSelector(member, model, type, isStatic);
                    if (!isStatic && member is MethodDeclarationSyntax method
                        && model.GetDeclaredSymbol(method) is IMethodSymbol { DeclaredAccessibility: Accessibility.Private } helper
                        && method.ExplicitInterfaceSpecifier is null)
                    {
                        if (!maySelect) nonSelectingHelpers.Add(helper.OriginalDefinition);
                    }
                    else if (maySelect)
                    {
                        // A factory or an independently callable member can configure any instance.
                        return;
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
                    maySet = SyntaxMaySetSelector(ctorSyntax, model, type, isStaticMember: false, nonSelectingHelpers);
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

        private bool SyntaxMaySetSelector(
            SyntaxNode root,
            SemanticModel model,
            INamedTypeSymbol type,
            bool isStaticMember,
            HashSet<IMethodSymbol>? nonSelectingHelpers = null)
        {
            foreach (var node in root.DescendantNodes(static node => node is not BaseTypeDeclarationSyntax))
            {
                if (!isStaticMember && node is ThisExpressionSyntax { Parent: not MemberAccessExpressionSyntax })
                {
                    return true;
                }

                if (node is IdentifierNameSyntax { Identifier.ValueText: "Query" } identifier)
                {
                    var target = identifier.Parent is MemberAccessExpressionSyntax access && access.Name == identifier ? access : (SyntaxNode)identifier;
                    if (model.GetOperation(target) is { } operation
                        && IsOwnQuery(operation, type, isStaticMember)
                        && BuilderCalls.Escapes(_symbols, operation))
                    {
                        return true;
                    }
                }

                if (node is not InvocationExpressionSyntax invocation) continue;
                var name = InvokedName(invocation);
                var selector = name is "Select" or "SelectMany" or "GroupBy";
                var direct = !isStaticMember && invocation.Expression is
                    SimpleNameSyntax or MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax };
                if (!direct && !selector && name != "Invoke") continue;
                if (model.GetOperation(invocation) is not IInvocationOperation call) continue;

                if (selector && SetsSelector(call, op => IsOwnQuery(op, type, isStaticMember), allowUnknownStart: !isStaticMember))
                {
                    return true;
                }

                var method = call.TargetMethod;
                if (!isStaticMember && method.MethodKind == MethodKind.DelegateInvoke) return true;
                if (!direct) continue;

                var receiver = method.IsExtensionMethod ? BuilderCalls.ReceiverOf(call) : call.Instance;
                if (receiver is not null
                    && BuilderCalls.Strip(receiver) is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }
                    && method.ContainingType.SpecialType != SpecialType.System_Object
                    && nonSelectingHelpers?.Contains(method.OriginalDefinition) != true)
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
                && BuilderCalls.Strip(instance).Type is INamedTypeSymbol instanceType
                && SymbolEqualityComparer.Default.Equals(instanceType.OriginalDefinition, type.OriginalDefinition);
        }

        private static string? InvokedName(InvocationExpressionSyntax invocation) => invocation.Expression switch
        {
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
            _ => null,
        };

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
                && BuilderCalls.Strip(invocation.Arguments[0].Value) is IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda }
                && lambda.Symbol.Parameters.Length == 1
                ? lambda
                : null;

        private static string InlineName(IInvocationOperation invocation)
            => "Specification.For<" + string.Join(", ", invocation.TargetMethod.TypeArguments.Select(
                static type => type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat))) + ">";
    }
}
