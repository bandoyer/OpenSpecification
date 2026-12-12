using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace OpenSpecification.Analyzers;

// Which builder a SpecificationBuilderExtensions call extends: the entity builder (ISpecificationBuilder<T> and its
// ordered and includable forms), the projected builder that Select and SelectMany return, a grouped builder, or the
// grouped result builder that a grouped Select returns.
internal enum Stage
{
    Entity,
    Projected,
    Grouped,
    GroupedResult,
}

// Keep the syntax for diagnostic locations without retaining a whole operation tree
// in each cached constructor summary.
internal sealed class BuilderCall
{
    public BuilderCall(IInvocationOperation operation, Stage stage)
    {
        Syntax = operation.Syntax;
        Name = operation.TargetMethod.Name;
        Stage = stage;
        IsEntityPostProcessing = Name == "PostProcessingAction" && operation.TargetMethod.TypeParameters.Length == 1;
        if (Name is "Skip" or "Take"
            && operation.Arguments.FirstOrDefault(static a => a.Parameter?.Ordinal == 1)?.Value.ConstantValue
                is { HasValue: true, Value: int count })
        {
            ConstantCount = count;
        }
    }

    public SyntaxNode Syntax { get; }
    public string Name { get; }
    public Stage Stage { get; }
    public bool IsEntityPostProcessing { get; }
    public int? ConstantCount { get; }
    public bool IsPrimaryOrder => Name is "OrderBy" or "OrderByDescending";
    public Location Location => BuilderCalls.NameLocation(Syntax);
}

// A root is one constructor body or the lambda passed to Specification.For.
internal static class BuilderCalls
{
    public static IAnonymousFunctionOperation? LambdaOf(IInvocationOperation invocation)
        => invocation.Arguments.Length == 1
            && Strip(invocation.Arguments[0].Value) is IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda }
            && lambda.Symbol.Parameters.Length == 1
            ? lambda
            : null;

    // Defer formatting the generic type arguments of Specification.For until a rule fires.
    public static string SpecificationName(ISymbol declaration)
        => declaration is IMethodSymbol factory
            ? "Specification.For<" + string.Join(", ", factory.TypeArguments.Select(
                static type => type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat))) + ">"
            : declaration.Name;

    public static Location NameLocation(SyntaxNode syntax)
        => syntax is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access }
            ? access.Name.GetLocation()
            : syntax.GetLocation();

    // Whether a reference to a builder escapes its own chains: passed to a method, stored, returned, or its chain's
    // result used for anything but a statement of its own. A specification whose builder escapes may be configured
    // somewhere the analyzer doesn't read.
    public static bool Escapes(KnownSymbols symbols, IOperation reference)
    {
        return ChainStatement(symbols, reference) is null;
    }

    // Walks body.Descendants() once to find both the first top-level return/goto and unconditional builder calls on
    // this root's builder. Throws are excluded because a thrown guard aborts construction without returning a spec.
    public static IReadOnlyList<BuilderCall> Collect(KnownSymbols symbols, IOperation body, IParameterSymbol? parameter)
    {
        var firstExit = int.MaxValue;
        var calls = new List<BuilderCall>();

        foreach (var operation in body.Descendants())
        {
            if (operation is IReturnOperation { IsImplicit: false } or IBranchOperation { BranchKind: BranchKind.GoTo })
            {
                if (operation.Syntax.SpanStart < firstExit && !InsideNestedFunction(operation, body))
                {
                    firstExit = operation.Syntax.SpanStart;
                }

                continue;
            }

            if (operation is not IInvocationOperation invocation || !symbols.IsBuilderExtension(invocation.TargetMethod))
            {
                continue;
            }

            if (StartsAtBuilder(symbols, invocation, parameter) && IsTopLevelWithoutCondition(symbols, body, invocation))
            {
                calls.Add(new BuilderCall(invocation, StageOf(invocation.TargetMethod)));
            }
        }

        if (firstExit != int.MaxValue)
        {
            calls.RemoveAll(call => call.Syntax.SpanStart >= firstExit);
        }

        if (calls.Count > 1)
        {
            // Descendants lists outer calls of a chain before inner ones; source order is what runs first.
            calls.Sort(static (a, b) => a.Syntax.SpanStart.CompareTo(b.Syntax.SpanStart) is var c && c != 0
                ? c
                : a.Syntax.Span.Length.CompareTo(b.Syntax.Span.Length));
        }

        return calls;
    }

    private static bool IsBuilder(KnownSymbols symbols, IOperation operation, IParameterSymbol? parameter)
    {
        operation = Strip(operation);
        if (parameter is not null)
        {
            return operation is IParameterReferenceOperation reference
                && SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter);
        }

        return symbols.IsQueryOnThis(operation);
    }

    private static bool InsideNestedFunction(IOperation operation, IOperation body)
    {
        for (var parent = operation.Parent; parent is not null && !ReferenceEquals(parent, body); parent = parent.Parent)
        {
            if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation)
            {
                return true;
            }
        }

        return false;
    }

    private static bool StartsAtBuilder(KnownSymbols symbols, IInvocationOperation invocation, IParameterSymbol? parameter)
        => ChainStart(symbols, invocation) is { } start && IsBuilder(symbols, start, parameter);

    // The operation a chain of builder calls starts from: Query, a lambda's parameter, or anything else.
    internal static IOperation? ChainStart(KnownSymbols symbols, IInvocationOperation invocation)
    {
        IOperation? current = invocation;
        while (current is IInvocationOperation call && symbols.IsBuilderExtension(call.TargetMethod))
        {
            current = ReceiverOf(call);
        }

        return current;
    }

    private static bool IsTopLevelWithoutCondition(KnownSymbols symbols, IOperation body, IInvocationOperation invocation)
    {
        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter is { Name: "condition", Type.SpecialType: SpecialType.System_Boolean })
            {
                return false;
            }
        }

        return IsTopLevelStatement(symbols, body, invocation);
    }

    // A builder used only as the receiver of a chain ending in a statement stays local.
    private static IExpressionStatementOperation? ChainStatement(KnownSymbols symbols, IOperation operation)
    {
        var current = operation;
        while (true)
        {
            var parent = current.Parent;
            if (parent is IConversionOperation
                || (parent is IArgumentOperation { Parameter.Ordinal: 0 } && parent.Parent is IInvocationOperation outer
                    && symbols.IsBuilderExtension(outer.TargetMethod)))
            {
                current = parent is IArgumentOperation ? parent.Parent! : parent;
                continue;
            }

            return parent as IExpressionStatementOperation;
        }
    }

    private static bool IsTopLevelStatement(KnownSymbols symbols, IOperation body, IOperation operation)
    {
        var statement = ChainStatement(symbols, operation);
        for (var parent = statement?.Parent; parent is not null; parent = parent.Parent)
        {
            if (ReferenceEquals(parent, body))
            {
                return true;
            }

            if (parent is not IBlockOperation)
            {
                return false;
            }
        }

        return false;
    }

    internal static IOperation? ReceiverOf(IInvocationOperation invocation)
    {
        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter?.Ordinal == 0)
            {
                return Strip(argument.Value);
            }
        }

        return null;
    }

    internal static IOperation Strip(IOperation operation)
    {
        while (operation is IConversionOperation conversion)
        {
            operation = conversion.Operand;
        }

        return operation;
    }

    private static Stage StageOf(IMethodSymbol method)
    {
        var name = method.Parameters.Length > 0 ? method.Parameters[0].Type.Name : string.Empty;
        if (name.Contains("GroupedResult"))
        {
            return Stage.GroupedResult;
        }

        if (name.Contains("Grouped"))
        {
            return Stage.Grouped;
        }

        return name.Contains("Projected") ? Stage.Projected : Stage.Entity;
    }
}
