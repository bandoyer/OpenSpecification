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
        INamedTypeSymbol? groupedResultBuilder)
    {
        Specification = specification;
        ProjectionSpecification = projectionSpecification;
        SpecificationInterface = specificationInterface;
        ProjectionSpecificationInterface = projectionSpecificationInterface;
        BuilderExtensions = builderExtensions;
        Factory = factory;
        GroupedResultBuilder = groupedResultBuilder;
    }

    public INamedTypeSymbol Specification { get; }

    public INamedTypeSymbol ProjectionSpecification { get; }

    public INamedTypeSymbol SpecificationInterface { get; }

    public INamedTypeSymbol ProjectionSpecificationInterface { get; }

    public INamedTypeSymbol BuilderExtensions { get; }

    // The static Specification class that holds Specification.For.
    public INamedTypeSymbol Factory { get; }

    public INamedTypeSymbol? GroupedResultBuilder { get; }

    public static KnownSymbols? Create(Compilation compilation)
    {
        var specification = compilation.GetTypeByMetadataName("OpenSpecification.Specification`1");
        var projection = compilation.GetTypeByMetadataName("OpenSpecification.Specification`2");
        var specificationInterface = compilation.GetTypeByMetadataName("OpenSpecification.ISpecification`1");
        var projectionInterface = compilation.GetTypeByMetadataName("OpenSpecification.ISpecification`2");
        var extensions = compilation.GetTypeByMetadataName("OpenSpecification.SpecificationBuilderExtensions");
        var factory = compilation.GetTypeByMetadataName("OpenSpecification.Specification");
        var groupedResultBuilder = extensions?.ContainingAssembly.GetTypeByMetadataName("OpenSpecification.IGroupedResultSpecificationBuilder`2");
        return specification is null || projection is null || specificationInterface is null || projectionInterface is null
            || extensions is null || factory is null
            ? null
            : new KnownSymbols(specification, projection, specificationInterface, projectionInterface, extensions, factory, groupedResultBuilder);
    }

    public bool IsGroupedResultBuilder(ITypeSymbol type)
        => GroupedResultBuilder is not null
            && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, GroupedResultBuilder);

    public bool IsBuilderExtension(IMethodSymbol method)
        => method.IsExtensionMethod && SymbolEqualityComparer.Default.Equals(method.ContainingType, BuilderExtensions);

    public bool IsSpecificationFor(IMethodSymbol method)
        => method.Name == "For" && SymbolEqualityComparer.Default.Equals(method.ContainingType, Factory);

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
