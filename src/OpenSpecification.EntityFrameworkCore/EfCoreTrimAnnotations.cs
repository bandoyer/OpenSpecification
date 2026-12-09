using System.Diagnostics.CodeAnalysis;

namespace OpenSpecification.EntityFrameworkCore;

internal static class EfCoreTrimAnnotations
{
    // Matches Microsoft.EntityFrameworkCore.DbContext.Set<TEntity>() and DbSet<TEntity>.
    internal const DynamicallyAccessedMemberTypes EntityMemberTypes =
        DynamicallyAccessedMemberTypes.PublicConstructors
        | DynamicallyAccessedMemberTypes.NonPublicConstructors
        | DynamicallyAccessedMemberTypes.PublicFields
        | DynamicallyAccessedMemberTypes.NonPublicFields
        | DynamicallyAccessedMemberTypes.PublicProperties
        | DynamicallyAccessedMemberTypes.NonPublicProperties
        | DynamicallyAccessedMemberTypes.Interfaces;

    // Matches Microsoft.EntityFrameworkCore.IDbContextFactory<TContext>.
    internal const DynamicallyAccessedMemberTypes ContextMemberTypes =
        DynamicallyAccessedMemberTypes.PublicConstructors
        | DynamicallyAccessedMemberTypes.NonPublicConstructors
        | DynamicallyAccessedMemberTypes.PublicProperties;
}
