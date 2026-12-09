using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Tests;

public class TrimmingMetadataTests
{
    private const DynamicallyAccessedMemberTypes ExpectedEfCoreEntityMemberTypes =
        DynamicallyAccessedMemberTypes.PublicConstructors
        | DynamicallyAccessedMemberTypes.NonPublicConstructors
        | DynamicallyAccessedMemberTypes.PublicFields
        | DynamicallyAccessedMemberTypes.NonPublicFields
        | DynamicallyAccessedMemberTypes.PublicProperties
        | DynamicallyAccessedMemberTypes.NonPublicProperties
        | DynamicallyAccessedMemberTypes.Interfaces;

    private const DynamicallyAccessedMemberTypes ExpectedEfCoreContextMemberTypes =
        DynamicallyAccessedMemberTypes.PublicConstructors
        | DynamicallyAccessedMemberTypes.NonPublicConstructors
        | DynamicallyAccessedMemberTypes.PublicProperties;

    [Fact]
    public void EfCoreAssembly_DeclaresIsTrimmable_WithoutIsAotCompatible()
    {
        var metadata = typeof(RepositoryBase<>).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);

        metadata.Should().ContainKey("IsTrimmable").WhoseValue.Should().Be("True");
        metadata.Should().NotContainKey("IsAotCompatible");
    }

    [Fact]
    public void RepositoryBase_PropagatesEfCoreDynamicallyAccessedMembersAnnotation()
    {
        var efSetEntityParam = typeof(DbContext)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Single(m => m.Name == nameof(DbContext.Set) && m.IsGenericMethodDefinition && m.GetParameters().Length == 0)
            .GetGenericArguments()[0];
        var efAttr = efSetEntityParam.GetCustomAttribute<DynamicallyAccessedMembersAttribute>();
        efAttr.Should().NotBeNull();
        efAttr!.MemberTypes.Should().Be(ExpectedEfCoreEntityMemberTypes);

        var repoTypeParam = typeof(RepositoryBase<>).GetGenericArguments()[0];
        var repoAttr = repoTypeParam.GetCustomAttribute<DynamicallyAccessedMembersAttribute>();
        repoAttr.Should().NotBeNull();
        repoAttr!.MemberTypes.Should().Be(efAttr.MemberTypes);
    }

    [Fact]
    public void ContextFactoryRepositoryBase_PropagatesEfCoreDynamicallyAccessedMembersAnnotations()
    {
        var efSetEntityParam = typeof(DbContext)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Single(m => m.Name == nameof(DbContext.Set) && m.IsGenericMethodDefinition && m.GetParameters().Length == 0)
            .GetGenericArguments()[0];
        var efEntityAttr = efSetEntityParam.GetCustomAttribute<DynamicallyAccessedMembersAttribute>();
        efEntityAttr.Should().NotBeNull();
        efEntityAttr!.MemberTypes.Should().Be(ExpectedEfCoreEntityMemberTypes);

        var efContextParam = typeof(IDbContextFactory<>).GetGenericArguments()[0];
        var efContextAttr = efContextParam.GetCustomAttribute<DynamicallyAccessedMembersAttribute>();
        efContextAttr.Should().NotBeNull();
        efContextAttr!.MemberTypes.Should().Be(ExpectedEfCoreContextMemberTypes);

        var repoTypeParams = typeof(ContextFactoryRepositoryBase<,>).GetGenericArguments();
        var entityAttr = repoTypeParams[0].GetCustomAttribute<DynamicallyAccessedMembersAttribute>();
        entityAttr.Should().NotBeNull();
        entityAttr!.MemberTypes.Should().Be(efEntityAttr.MemberTypes);

        var contextAttr = repoTypeParams[1].GetCustomAttribute<DynamicallyAccessedMembersAttribute>();
        contextAttr.Should().NotBeNull();
        contextAttr!.MemberTypes.Should().Be(efContextAttr.MemberTypes);
    }

    [Fact]
    public void DbSetExtensions_PropagatesEfCoreDynamicallyAccessedMembersAnnotationOnDbSetMethodsOnly()
    {
        var efDbSetParam = typeof(DbSet<>).GetGenericArguments()[0];
        var efDbSetAttr = efDbSetParam.GetCustomAttribute<DynamicallyAccessedMembersAttribute>();
        efDbSetAttr.Should().NotBeNull();
        efDbSetAttr!.MemberTypes.Should().Be(ExpectedEfCoreEntityMemberTypes);

        var publicMethods = typeof(DbSetExtensions)
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);

        var dbSetMethods = publicMethods
            .Where(m => m.GetParameters()[0].ParameterType.IsGenericType
                && m.GetParameters()[0].ParameterType.GetGenericTypeDefinition() == typeof(DbSet<>))
            .ToList();
        var queryableMethods = publicMethods
            .Where(m => m.GetParameters()[0].ParameterType.IsGenericType
                && m.GetParameters()[0].ParameterType.GetGenericTypeDefinition() == typeof(IQueryable<>))
            .ToList();

        dbSetMethods.Should().HaveCount(20);
        queryableMethods.Should().HaveCount(2);

        foreach (var method in dbSetMethods)
        {
            var sourceParam = method.GetGenericArguments()[0];
            var attr = sourceParam.GetCustomAttribute<DynamicallyAccessedMembersAttribute>();
            attr.Should().NotBeNull($"{method} takes DbSet<TSource> and must propagate DbSet<TEntity>'s annotation");
            attr!.MemberTypes.Should().Be(efDbSetAttr.MemberTypes, $"{method} must match DbSet<TEntity>'s flags");
        }

        foreach (var method in queryableMethods)
        {
            var sourceParam = method.GetGenericArguments()[0];
            sourceParam.GetCustomAttribute<DynamicallyAccessedMembersAttribute>()
                .Should().BeNull($"{method} takes IQueryable<TSource>, not DbSet<TSource>");
        }
    }
}
