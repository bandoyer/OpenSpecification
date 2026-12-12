using System;
using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace OpenSpecification.Analyzers;

[Flags]
internal enum ExecutionTargetFlags : byte
{
    None = 0,
    DbSetExtensions = 1,
    ReadRepository = 2,
    Repository = 4,
    InMemorySpecificationEvaluator = 8,
    Specification = 16,
    Projection = 32,
}

// The OpenSpecification types the rules read, resolved once per compilation. A compilation without them doesn't
// reference the library, and the analyzer does nothing in it.
internal sealed class KnownSymbols
{
    private readonly ConcurrentDictionary<INamedTypeSymbol, ExecutionTargetFlags> _targetFlags = new(SymbolEqualityComparer.Default);
    private readonly INamedTypeSymbol _specification;
    private readonly INamedTypeSymbol _specificationInterface;
    private readonly INamedTypeSymbol _builderExtensions;
    private readonly INamedTypeSymbol _factory;
    private readonly INamedTypeSymbol? _groupedResultBuilder;
    private readonly INamedTypeSymbol? _specificationExtensions;
    private readonly INamedTypeSymbol? _readRepositoryBase;
    private readonly INamedTypeSymbol? _repositoryBase;
    private readonly INamedTypeSymbol? _inMemoryEvaluator;
    private readonly INamedTypeSymbol? _dbSetExtensions;

    public INamedTypeSymbol ProjectionSpecification { get; }
    public INamedTypeSymbol ProjectionSpecificationInterface { get; }

    private KnownSymbols(INamedTypeSymbol specification, INamedTypeSymbol projection,
        INamedTypeSymbol specificationInterface, INamedTypeSymbol projectionInterface,
        INamedTypeSymbol builderExtensions, INamedTypeSymbol factory, INamedTypeSymbol? dbSetExtensions)
    {
        _specification = specification;
        ProjectionSpecification = projection;
        _specificationInterface = specificationInterface;
        ProjectionSpecificationInterface = projectionInterface;
        _builderExtensions = builderExtensions;
        _factory = factory;
        _dbSetExtensions = dbSetExtensions;

        var core = builderExtensions.ContainingAssembly;
        _groupedResultBuilder = core.GetTypeByMetadataName("OpenSpecification.IGroupedResultSpecificationBuilder`2");
        _specificationExtensions = core.GetTypeByMetadataName("OpenSpecification.SpecificationExtensions");
        _readRepositoryBase = core.GetTypeByMetadataName("OpenSpecification.IReadRepositoryBase`1");
        _repositoryBase = core.GetTypeByMetadataName("OpenSpecification.IRepositoryBase`1");
        _inMemoryEvaluator = core.GetTypeByMetadataName("OpenSpecification.IInMemorySpecificationEvaluator");
    }

    public static KnownSymbols? Create(Compilation compilation)
    {
        var extensions = compilation.GetTypeByMetadataName("OpenSpecification.SpecificationBuilderExtensions");
        var coreAssembly = extensions?.ContainingAssembly;
        if (extensions is null || coreAssembly is null)
        {
            return null;
        }

        var specification = coreAssembly.GetTypeByMetadataName("OpenSpecification.Specification`1");
        var projection = coreAssembly.GetTypeByMetadataName("OpenSpecification.Specification`2");
        var specificationInterface = coreAssembly.GetTypeByMetadataName("OpenSpecification.ISpecification`1");
        var projectionInterface = coreAssembly.GetTypeByMetadataName("OpenSpecification.ISpecification`2");
        var factory = coreAssembly.GetTypeByMetadataName("OpenSpecification.Specification");
        if (specification is null || projection is null || specificationInterface is null
            || projectionInterface is null || factory is null)
        {
            return null;
        }

        var dbSetExtensions = compilation.GetTypeByMetadataName("OpenSpecification.EntityFrameworkCore.DbSetExtensions");
        if (dbSetExtensions?.ContainingAssembly.Name != "OpenSpecification.EntityFrameworkCore")
        {
            dbSetExtensions = null;
        }

        return new KnownSymbols(specification, projection, specificationInterface, projectionInterface,
            extensions, factory, dbSetExtensions);
    }

    public bool IsGroupedResultBuilder(ITypeSymbol type)
        => SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, _groupedResultBuilder);

    public bool IsBuilderExtension(IMethodSymbol method)
        => method.IsExtensionMethod && SymbolEqualityComparer.Default.Equals(method.ContainingType, _builderExtensions);

    public bool IsSpecificationFor(IMethodSymbol method)
        => method.Name == "For" && SymbolEqualityComparer.Default.Equals(method.ContainingType, _factory);

    public bool IsWithProjectionOf(IMethodSymbol method)
        => method.Name == "WithProjectionOf" && _specificationExtensions is not null
            && SymbolEqualityComparer.Default.Equals(method.ContainingType, _specificationExtensions);

    // A concrete repository can implement more than one execution interface.
    public ExecutionTargetFlags GetExecutionTargetFlags(INamedTypeSymbol? type)
    {
        if (type is null) return ExecutionTargetFlags.None;
        var key = type.OriginalDefinition;
        if (_targetFlags.TryGetValue(key, out var cached)) return cached;

        var flags = SymbolEqualityComparer.Default.Equals(key, _dbSetExtensions)
            ? ExecutionTargetFlags.DbSetExtensions
            : InterfaceFlag(key);
        foreach (var implemented in key.AllInterfaces)
        {
            flags |= InterfaceFlag(implemented.OriginalDefinition);
        }

        _targetFlags.TryAdd(key, flags);
        return flags;
    }

    private ExecutionTargetFlags InterfaceFlag(INamedTypeSymbol type)
    {
        var comparer = SymbolEqualityComparer.Default;
        if (comparer.Equals(type, _readRepositoryBase)) return ExecutionTargetFlags.ReadRepository;
        if (comparer.Equals(type, _repositoryBase)) return ExecutionTargetFlags.Repository;
        if (comparer.Equals(type, _inMemoryEvaluator)) return ExecutionTargetFlags.InMemorySpecificationEvaluator;
        if (comparer.Equals(type, _specificationInterface)) return ExecutionTargetFlags.Specification;
        if (comparer.Equals(type, ProjectionSpecificationInterface)) return ExecutionTargetFlags.Projection;
        return ExecutionTargetFlags.None;
    }

    public bool ImplementsProjectionFor(ITypeSymbol? type, ITypeSymbol entityType)
        => ImplementsProjectionFor(type, entityType, depth: 0);

    private bool ImplementsProjectionFor(ITypeSymbol? type, ITypeSymbol entityType, int depth)
    {
        if (type is null || depth > 8)
        {
            return false;
        }

        if (type is ITypeParameterSymbol typeParameter)
        {
            var constraints = typeParameter.ConstraintTypes;
            for (var i = 0; i < constraints.Length; i++)
            {
                if (ImplementsProjectionFor(constraints[i], entityType, depth + 1))
                {
                    return true;
                }
            }

            return false;
        }

        if (type is INamedTypeSymbol named && IsProjectionInterfaceFor(named, entityType))
        {
            return true;
        }

        var interfaces = type.AllInterfaces;
        for (var i = 0; i < interfaces.Length; i++)
        {
            if (IsProjectionInterfaceFor(interfaces[i], entityType))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsProjectionInterfaceFor(INamedTypeSymbol type, ITypeSymbol entityType)
        => SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, ProjectionSpecificationInterface)
            && type.TypeArguments.Length == 2
            && SymbolEqualityComparer.Default.Equals(type.TypeArguments[0], entityType);

    // Query read on this (or base) inside a specification subclass.
    public bool IsQueryOnThis(IOperation operation)
        => operation is IPropertyReferenceOperation { Property.Name: "Query" } reference
            && IsSpecificationType(reference.Property.ContainingType)
            && reference.Instance is not null
            && BuilderCalls.Strip(reference.Instance) is IInstanceReferenceOperation;

    public bool IsSpecificationType(INamedTypeSymbol? type)
        => type is not null
            && (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, _specification)
                || SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, ProjectionSpecification));

    // Whether the type derives from Specification<T> or Specification<T, TResult>, directly or not.
    public bool DerivesFromSpecification(INamedTypeSymbol type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (IsSpecificationType(current))
            {
                return true;
            }
        }

        return false;
    }

    public bool IsProjection(INamedTypeSymbol type)
    {
        for (var current = (INamedTypeSymbol?)type; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, ProjectionSpecification))
            {
                return true;
            }
        }

        return false;
    }

    public bool IsSpecificationInterface(INamedTypeSymbol? type)
        => type is not null
            && (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, _specificationInterface)
                || SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, ProjectionSpecificationInterface));

    public bool IsProjectionInterface(INamedTypeSymbol? type)
        => type is not null
            && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, ProjectionSpecificationInterface);

    // Report once where the subclass changes the contract. Hiding a property
    // or listing an inherited interface again need not change its implementation.
    public ISymbol? HybridMember(INamedTypeSymbol type)
    {
        if (type.Interfaces.IsEmpty || type.BaseType is not { } parent || IsSpecificationType(type)) return null;

        var comparer = SymbolEqualityComparer.Default;
        foreach (var contract in type.AllInterfaces)
        {
            if (!IsSpecificationInterface(contract)) continue;
            if (!parent.AllInterfaces.Contains(contract, comparer))
            {
                if (IsProjectionInterface(contract)) return contract;
                continue;
            }

            foreach (var member in contract.GetMembers())
            {
                if (member is IPropertySymbol
                    && type.FindImplementationForInterfaceMember(member) is { } implementation
                    && !comparer.Equals(implementation, parent.FindImplementationForInterfaceMember(member)))
                    return member;
            }
        }

        return null;
    }
}
