using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace OpenSpecification.Analyzers;

// The OpenSpecification types the rules read, resolved once per compilation. A compilation without them doesn't
// reference the library, and the analyzer does nothing in it.
internal sealed class KnownSymbols
{
    private KnownSymbols(
        INamedTypeSymbol specification,
        INamedTypeSymbol projectionSpecification,
        INamedTypeSymbol specificationInterface,
        INamedTypeSymbol projectionSpecificationInterface,
        INamedTypeSymbol builderExtensions,
        INamedTypeSymbol factory,
        INamedTypeSymbol? groupedResultBuilder,
        INamedTypeSymbol? specificationExtensions,
        INamedTypeSymbol? readRepositoryBase,
        INamedTypeSymbol? repositoryBase,
        INamedTypeSymbol? inMemorySpecificationEvaluator,
        INamedTypeSymbol? dbSetExtensions)
    {
        Specification = specification;
        ProjectionSpecification = projectionSpecification;
        SpecificationInterface = specificationInterface;
        ProjectionSpecificationInterface = projectionSpecificationInterface;
        BuilderExtensions = builderExtensions;
        Factory = factory;
        GroupedResultBuilder = groupedResultBuilder;
        SpecificationExtensions = specificationExtensions;
        ReadRepositoryBase = readRepositoryBase;
        RepositoryBase = repositoryBase;
        InMemorySpecificationEvaluator = inMemorySpecificationEvaluator;
        DbSetExtensions = dbSetExtensions;
    }

    public INamedTypeSymbol Specification { get; }

    public INamedTypeSymbol ProjectionSpecification { get; }

    public INamedTypeSymbol SpecificationInterface { get; }

    public INamedTypeSymbol ProjectionSpecificationInterface { get; }

    public INamedTypeSymbol BuilderExtensions { get; }

    // The static Specification class that holds Specification.For.
    public INamedTypeSymbol Factory { get; }

    public INamedTypeSymbol? GroupedResultBuilder { get; }

    public INamedTypeSymbol? SpecificationExtensions { get; }

    public INamedTypeSymbol? ReadRepositoryBase { get; }

    public INamedTypeSymbol? RepositoryBase { get; }

    public INamedTypeSymbol? InMemorySpecificationEvaluator { get; }

    public INamedTypeSymbol? DbSetExtensions { get; }

    public static KnownSymbols? Create(Compilation compilation)
    {
        var extensions = FindBuilderExtensions(compilation);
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

        var groupedResultBuilder = coreAssembly.GetTypeByMetadataName("OpenSpecification.IGroupedResultSpecificationBuilder`2");
        var specificationExtensions = coreAssembly.GetTypeByMetadataName("OpenSpecification.SpecificationExtensions");
        var readRepositoryBase = coreAssembly.GetTypeByMetadataName("OpenSpecification.IReadRepositoryBase`1");
        var repositoryBase = coreAssembly.GetTypeByMetadataName("OpenSpecification.IRepositoryBase`1");
        var inMemorySpecificationEvaluator = coreAssembly.GetTypeByMetadataName("OpenSpecification.IInMemorySpecificationEvaluator");
        var dbSetExtensions = FindDbSetExtensions(compilation);

        return new KnownSymbols(
            specification,
            projection,
            specificationInterface,
            projectionInterface,
            extensions,
            factory,
            groupedResultBuilder,
            specificationExtensions,
            readRepositoryBase,
            repositoryBase,
            inMemorySpecificationEvaluator,
            dbSetExtensions);
    }

    private static INamedTypeSymbol? FindBuilderExtensions(Compilation compilation)
    {
        if (compilation.Assembly.Name == "OpenSpecification"
            && compilation.Assembly.GetTypeByMetadataName("OpenSpecification.SpecificationBuilderExtensions") is { } self)
        {
            return self;
        }

        foreach (var referenced in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            if (referenced.Name == "OpenSpecification"
                && referenced.GetTypeByMetadataName("OpenSpecification.SpecificationBuilderExtensions") is { } found)
            {
                return found;
            }
        }

        return compilation.GetTypeByMetadataName("OpenSpecification.SpecificationBuilderExtensions");
    }

    private static INamedTypeSymbol? FindDbSetExtensions(Compilation compilation)
    {
        if (compilation.Assembly.Name == "OpenSpecification.EntityFrameworkCore"
            && compilation.Assembly.GetTypeByMetadataName("OpenSpecification.EntityFrameworkCore.DbSetExtensions") is { } self)
        {
            return self;
        }

        foreach (var referenced in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            if (referenced.Name == "OpenSpecification.EntityFrameworkCore"
                && referenced.GetTypeByMetadataName("OpenSpecification.EntityFrameworkCore.DbSetExtensions") is { } found)
            {
                return found;
            }
        }

        return compilation.GetTypeByMetadataName("OpenSpecification.EntityFrameworkCore.DbSetExtensions");
    }

    public bool IsGroupedResultBuilder(ITypeSymbol type)
        => GroupedResultBuilder is not null
            && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, GroupedResultBuilder);

    public bool IsBuilderExtension(IMethodSymbol method)
        => method.IsExtensionMethod && SymbolEqualityComparer.Default.Equals(method.ContainingType, BuilderExtensions);

    public bool IsSpecificationFor(IMethodSymbol method)
        => method.Name == "For" && SymbolEqualityComparer.Default.Equals(method.ContainingType, Factory);

    public bool IsWithProjectionOf(IMethodSymbol method)
        => SpecificationExtensions is not null
            && method.Name == "WithProjectionOf"
            && SymbolEqualityComparer.Default.Equals(method.ContainingType, SpecificationExtensions);

    public bool IsDbSetExtensions(INamedTypeSymbol? type)
        => DbSetExtensions is not null
            && type is not null
            && SymbolEqualityComparer.Default.Equals(type, DbSetExtensions);

    public bool IsReadRepository(INamedTypeSymbol? type)
        => ImplementsOrIsInterface(type, ReadRepositoryBase);

    public bool IsRepository(INamedTypeSymbol? type)
        => ImplementsOrIsInterface(type, RepositoryBase);

    public bool IsInMemorySpecificationEvaluator(INamedTypeSymbol? type)
        => ImplementsOrIsInterface(type, InMemorySpecificationEvaluator);

    public bool IsSpecificationOrImplementation(INamedTypeSymbol? type)
        => ImplementsOrIsInterface(type, SpecificationInterface);

    public bool IsProjectionOrImplementation(INamedTypeSymbol? type)
        => ImplementsOrIsInterface(type, ProjectionSpecificationInterface);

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

    private static bool ImplementsOrIsInterface(INamedTypeSymbol? type, INamedTypeSymbol? targetInterface)
    {
        if (type is null || targetInterface is null)
        {
            return false;
        }

        if (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, targetInterface))
        {
            return true;
        }

        var interfaces = type.AllInterfaces;
        for (var i = 0; i < interfaces.Length; i++)
        {
            if (SymbolEqualityComparer.Default.Equals(interfaces[i].OriginalDefinition, targetInterface))
            {
                return true;
            }
        }

        return false;
    }

    // Query read on this (or base) inside a specification subclass.
    public bool IsQueryOnThis(IOperation operation)
        => operation is IPropertyReferenceOperation { Property.Name: "Query" } reference
            && IsSpecificationType(reference.Property.ContainingType)
            && reference.Instance is not null
            && Root.Strip(reference.Instance) is IInstanceReferenceOperation;

    public bool IsSpecificationType(INamedTypeSymbol? type)
        => type is not null
            && (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, Specification)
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
            && (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, SpecificationInterface)
                || SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, ProjectionSpecificationInterface));

    public bool IsProjectionInterface(INamedTypeSymbol? type)
        => type is not null
            && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, ProjectionSpecificationInterface);

    public bool IsSpecificationParameter(IParameterSymbol? parameter)
        => parameter?.Type is INamedTypeSymbol type && IsSpecificationInterface(type);

    public bool IsProjectionParameter(IParameterSymbol? parameter)
        => parameter?.Type is INamedTypeSymbol type && IsProjectionInterface(type);
}
