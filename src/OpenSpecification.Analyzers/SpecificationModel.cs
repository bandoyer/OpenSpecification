using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace OpenSpecification.Analyzers;

// Declaration and execution diagnostics share the facts for a single Roslyn compilation.
internal sealed class SpecificationModel
{
    private readonly Compilation _compilation;
    private readonly ConditionalWeakTable<IAnonymousFunctionOperation, ClauseFacts>.CreateValueCallback _collectInline;
    private readonly Func<SyntaxTree, SemanticModel> _getSemanticModel;
    private readonly ConcurrentDictionary<SyntaxTree, SemanticModel> _models = new();
    private readonly ConcurrentDictionary<IMethodSymbol, ClauseFacts> _constructors = new(SymbolEqualityComparer.Default);
    private readonly ConditionalWeakTable<IAnonymousFunctionOperation, ClauseFacts> _inline = new();
    private readonly ConcurrentDictionary<INamedTypeSymbol, Traps> _typeTraps = new(SymbolEqualityComparer.Default);

    public KnownSymbols Symbols { get; }

    public SpecificationModel(Compilation compilation, KnownSymbols symbols)
    {
        _compilation = compilation;
        Symbols = symbols;
        _getSemanticModel = tree => compilation.GetSemanticModel(tree);
        _collectInline = body => new ClauseFacts(BuilderCalls.Collect(symbols, body, body.Symbol.Parameters[0]));
    }

    public ClauseFacts InlineFacts(IAnonymousFunctionOperation lambda) => _inline.GetValue(lambda, _collectInline);

    // Build from the earliest initializer toward the requested constructor. The cache
    // holds complete, immutable summaries, so sibling constructors can share a prefix.
    public ClauseFacts? ConstructorFacts(IMethodSymbol constructor)
    {
        constructor = constructor.OriginalDefinition;
        if (_constructors.TryGetValue(constructor, out var cached)) return cached;
        if (!IsInCurrentCompilation(constructor)) return null;

        var chain = new Stack<IMethodSymbol>();
        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        ClauseFacts? facts = null;
        IMethodSymbol? current = constructor;
        while (current is not null && IsInCurrentCompilation(current) && !Symbols.IsSpecificationType(current.ContainingType))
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
            var calls = body is null ? [] : BuilderCalls.Collect(Symbols, body, null);
            facts = _constructors.GetOrAdd(member, new ClauseFacts(calls, facts));
        }

        return facts;
    }

    private bool IsInCurrentCompilation(ISymbol symbol)
        => SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, _compilation.Assembly);

    public IMethodSymbol? ChainedConstructor(IMethodSymbol constructor)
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

    // Without a specific creation site, only use facts shared by all constructors.
    // In particular, do not combine paging from different stages or constructor paths.
    public Traps TypeTraps(INamedTypeSymbol type)
    {
        type = type.OriginalDefinition;
        if (!IsInCurrentCompilation(type) || Symbols.IsSpecificationType(type) || !Symbols.DerivesFromSpecification(type))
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

#pragma warning disable RS1030 // A specification's traps live in its own constructors, which may sit in any tree; each model is made once.
    public SemanticModel? ModelFor(SyntaxTree tree)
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
}
