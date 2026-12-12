using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace OpenSpecification.Analyzers;

/// <summary>
/// Roslyn diagnostic analyzer that reports OpenSpecification usage and migration warnings at build time.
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
        Descriptors.HybridSpecification,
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

    internal sealed class CompilationAnalysis
    {
        private readonly SpecificationModel _model;
        private readonly SelectorDiagnostics _selectors;
        private readonly ExecutionDiagnostics _execution;

        public CompilationAnalysis(Compilation compilation, KnownSymbols symbols)
        {
            _model = new SpecificationModel(compilation, symbols);
            _selectors = new SelectorDiagnostics(_model);
            _execution = new ExecutionDiagnostics(_model);
        }

        public void AnalyzeType(SymbolAnalysisContext context)
        {
            if (context.Symbol is not INamedTypeSymbol { TypeKind: TypeKind.Class } type
                || !_model.Symbols.DerivesFromSpecification(type)) return;

            if (_model.Symbols.HybridMember(type) is { } member)
            {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.HybridSpecification,
                    type.Locations[0], type.Name, member.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)));
            }

            var projected = _model.Symbols.IsProjection(type);
            foreach (var constructor in type.InstanceConstructors)
            {
                _model.ConstructorFacts(constructor)?.Report(type, projected, context.ReportDiagnostic);
            }

            if (projected) _selectors.CheckType(type, context.ReportDiagnostic);
        }

        public void AnalyzeInvocation(OperationAnalysisContext context)
        {
            var invocation = (IInvocationOperation)context.Operation;
            if (!_model.Symbols.IsSpecificationFor(invocation.TargetMethod))
            {
                _execution.Analyze(invocation, in context);
                return;
            }

            if (BuilderCalls.LambdaOf(invocation) is not { } lambda) return;
            var projected = invocation.TargetMethod.TypeArguments.Length == 2;
            _model.InlineFacts(lambda).Report(invocation.TargetMethod, projected, context.ReportDiagnostic);
            if (projected) _selectors.CheckInline(invocation, lambda, context.ReportDiagnostic);
        }
    }
}
