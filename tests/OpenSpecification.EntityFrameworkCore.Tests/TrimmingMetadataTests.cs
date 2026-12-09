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
    public void ContextFactoryRepositoryBase_PropagatesEfCoreDynamicallyAccessedMembersAnnotation()
    {
        var efSetEntityParam = typeof(DbContext)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Single(m => m.Name == nameof(DbContext.Set) && m.IsGenericMethodDefinition && m.GetParameters().Length == 0)
            .GetGenericArguments()[0];
        var efAttr = efSetEntityParam.GetCustomAttribute<DynamicallyAccessedMembersAttribute>();
        efAttr.Should().NotBeNull();
        efAttr!.MemberTypes.Should().Be(ExpectedEfCoreEntityMemberTypes);

        var repoTypeParam = typeof(ContextFactoryRepositoryBase<,>).GetGenericArguments()[0];
        var repoAttr = repoTypeParam.GetCustomAttribute<DynamicallyAccessedMembersAttribute>();
        repoAttr.Should().NotBeNull();
        repoAttr!.MemberTypes.Should().Be(efAttr.MemberTypes);
    }
}
