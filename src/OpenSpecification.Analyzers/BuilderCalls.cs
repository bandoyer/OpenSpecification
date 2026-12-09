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

// One SpecificationBuilderExtensions call on a root's own builder. Unconditional means it always runs when the root
// runs: it isn't the bool condition overload (a condition guards only its own call), its statement sits directly in
// the root's body, outside any if, switch, loop, try, local function or lambda, and no return or goto comes before it
// there. A throw aborts construction without returning a specification, so unconditional calls after a throw guard
// still run for every constructed instance.
internal sealed class BuilderCall
{
    public BuilderCall(IInvocationOperation operation, Stage stage, bool unconditional)
    {
        Operation = operation;
        Stage = stage;
        Unconditional = unconditional;
    }

    public IInvocationOperation Operation { get; }

    public string Name => Operation.TargetMethod.Name;

    public Stage Stage { get; }

    public bool Unconditional { get; }

    // The entity-level PostProcessingAction is the overload on ISpecificationBuilder<T>, the one with one type parameter.
    public bool IsEntityPostProcessing => Name == "PostProcessingAction" && Operation.TargetMethod.TypeParameters.Length == 1;

    public bool IsPrimaryOrder => Name is "OrderBy" or "OrderByDescending";

    // The constant count a Skip or Take call passes, when it passes one.
    public int? ConstantCount => Operation.Arguments.FirstOrDefault(static a => a.Parameter?.Ordinal == 1)?.Value.ConstantValue is { HasValue: true, Value: int count }
        ? count
        : null;

    public Location Location => Operation.Syntax is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access }
        ? access.Name.GetLocation()
        : Operation.Syntax.GetLocation();
}

// A root is the code that configures one specification: a constructor body of a Specification<T> subclass, or the
// lambda passed to Specification.For. Its builder is Query on the instance, or the lambda's parameter.
internal sealed class Root
{
    public Root(KnownSymbols symbols, IOperation body, IParameterSymbol? parameter)
    {
        Calls = Collect(symbols, body, parameter);
    }

    public IReadOnlyList<BuilderCall> Calls { get; }

    public IEnumerable<BuilderCall> Unconditional => Calls.Where(static call => call.Unconditional);

    // Whether a reference to a builder escapes its own chains: passed to a method, stored, returned, or its chain's
    // result used for anything but a statement of its own. A specification whose builder escapes may be configured
    // somewhere the analyzer doesn't read.
    public static bool Escapes(KnownSymbols symbols, IOperation reference)
    {
        var current = reference;
        while (true)
        {
            var parent = current.Parent;
            if (parent is IConversionOperation)
            {
                current = parent;
                continue;
            }

            if (parent is IArgumentOperation { Parameter.Ordinal: 0 } && parent.Parent is IInvocationOperation invocation
                && symbols.IsBuilderExtension(invocation.TargetMethod))
            {
                current = invocation;
                continue;
            }

            return parent is not IExpressionStatementOperation;
        }
    }

    // Walks body.Descendants() once to find both the first top-level return/goto and every builder extension call on
    // this root's builder. Throws are excluded because a thrown guard aborts construction without returning a spec.
    private static IReadOnlyList<BuilderCall> Collect(KnownSymbols symbols, IOperation body, IParameterSymbol? parameter)
    {
        var firstExit = int.MaxValue;
        List<(IInvocationOperation Invocation, Stage Stage, bool TopLevelWithoutCondition)>? candidates = null;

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

            // Only calls whose chain starts at this root's builder; another specification's Query is another root.
            if (!StartsAtBuilder(symbols, invocation, parameter))
            {
                continue;
            }

            candidates ??= [];
            candidates.Add((invocation, StageOf(invocation.TargetMethod), IsTopLevelWithoutCondition(symbols, body, invocation)));
        }

        if (candidates is null)
        {
            return [];
        }

        var calls = new List<BuilderCall>(candidates.Count);
        foreach (var (invocation, stage, topLevelWithoutCondition) in candidates)
        {
            calls.Add(new BuilderCall(invocation, stage, topLevelWithoutCondition && invocation.Syntax.SpanStart < firstExit));
        }

        if (calls.Count > 1)
        {
            // Descendants lists outer calls of a chain before inner ones; source order is what runs first.
            calls.Sort(static (a, b) => a.Operation.Syntax.SpanStart.CompareTo(b.Operation.Syntax.SpanStart) is var c && c != 0
                ? c
                : a.Operation.Syntax.Span.Length.CompareTo(b.Operation.Syntax.Span.Length));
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

    // Whether the chain holding the invocation is a statement of its own directly in the root's body (blocks aside).
    private static bool IsTopLevelStatement(KnownSymbols symbols, IOperation body, IOperation operation)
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

            if (parent is not IExpressionStatementOperation statement)
            {
                return false;
            }

            current = statement;
            break;
        }

        for (var parent = current.Parent; parent is not null; parent = parent.Parent)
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
