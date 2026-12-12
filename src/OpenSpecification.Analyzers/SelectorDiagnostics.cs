using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace OpenSpecification.Analyzers;

// OSPEC001 needs to know whether a selector might be provided. A conditional or
// indirect selector can suppress this warning without being an unconditional clause.
internal sealed class SelectorDiagnostics(SpecificationModel specifications)
{
    private readonly KnownSymbols _symbols = specifications.Symbols;

    public void CheckInline(IInvocationOperation invocation, IAnonymousFunctionOperation lambda, Action<Diagnostic> report)
    {
        var parameter = lambda.Symbol.Parameters[0];
        foreach (var operation in lambda.Descendants())
        {
            if ((operation is IInvocationOperation call && SetsSelector(call, IsParameter))
                || (IsParameter(operation) && BuilderCalls.Escapes(_symbols, operation)))
            {
                return;
            }
        }

        report(Diagnostic.Create(
            Descriptors.MissingSelector,
            BuilderCalls.NameLocation(invocation.Syntax),
            BuilderCalls.SpecificationName(invocation.TargetMethod),
            invocation.TargetMethod.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));

        bool IsParameter(IOperation start) => start is IParameterReferenceOperation reference
            && SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter);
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
    public void CheckType(INamedTypeSymbol type, Action<Diagnostic> report)
    {
        if (type.IsAbstract || type.BaseType is not { } baseType
            || !SymbolEqualityComparer.Default.Equals(baseType.OriginalDefinition, _symbols.ProjectionSpecification)
            || ImplementsSelectorOnInterface(type, baseType))
        {
            return;
        }

        // Inspect each private helper once before checking its callers. A helper can be
        // declared later, even in another part of a partial class.
        var nonSelectingHelpers = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        List<(MemberDeclarationSyntax Member, SemanticModel Model)>? instanceMembers = null;
        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is not TypeDeclarationSyntax declaration
                || specifications.ModelFor(declaration.SyntaxTree) is not { } model)
            {
                continue;
            }

            foreach (var member in declaration.Members)
            {
                var isStatic = member.Modifiers.Any(SyntaxKind.StaticKeyword);
                if (member is BaseTypeDeclarationSyntax || (!isStatic && member is ConstructorDeclarationSyntax)) continue;

                if (isStatic)
                {
                    if (SyntaxMaySetSelector(member, model, type, isStaticMember: true)) return;
                }
                else if (member is MethodDeclarationSyntax method
                    && model.GetDeclaredSymbol(method) is IMethodSymbol { DeclaredAccessibility: Accessibility.Private } helper
                    && method.ExplicitInterfaceSpecifier is null)
                {
                    if ((method.Body is not null || method.ExpressionBody is not null)
                        && !SyntaxMaySetSelector(method, model, type, isStaticMember: false))
                        nonSelectingHelpers.Add(helper.OriginalDefinition);
                }
                else
                {
                    (instanceMembers ??= []).Add((member, model));
                }
            }
        }

        if (instanceMembers is not null)
        {
            foreach (var (member, model) in instanceMembers)
            {
                if (SyntaxMaySetSelector(member, model, type, isStaticMember: false, nonSelectingHelpers)) return;
            }
        }

        void ReportMissing(Location location) => report(Diagnostic.Create(Descriptors.MissingSelector,
            location, type.Name, baseType.TypeArguments[1].ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));

        var explicitConstructors = type.InstanceConstructors.Where(static c => !c.IsImplicitlyDeclared && !c.IsStatic).ToList();
        if (explicitConstructors.Count == 0)
        {
            var location = type.Locations.FirstOrDefault(static location => location.IsInSource) ?? Location.None;
            ReportMissing(location);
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
                && specifications.ModelFor(ctorSyntax.SyntaxTree) is { } model)
            {
                maySet = SyntaxMaySetSelector(ctorSyntax, model, type, isStaticMember: false, nonSelectingHelpers);
            }

            directMaySet[original] = maySet;

            if (specifications.ChainedConstructor(original) is { } chained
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
            ReportMissing(location);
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
            ReportMissing(location);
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
                && !_symbols.IsSpecificationType(method.ContainingType)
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
}
