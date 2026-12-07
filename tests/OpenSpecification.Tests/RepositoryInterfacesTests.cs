using System.Threading;
using System.Threading.Tasks;

namespace Tests;

// #128: committing staged writes is IUnitOfWork's job, not IRepositoryBase<T>'s.
public class RepositoryInterfacesTests
{
    [Fact]
    public void IRepositoryBase_AndTheInterfacesItExtends_DeclareNoSaveChangesAsync()
    {
        var interfaces = typeof(IRepositoryBase<>).GetInterfaces().Prepend(typeof(IRepositoryBase<>));

        interfaces.SelectMany(i => i.GetMethods()).Where(m => m.Name == "SaveChangesAsync").Should().BeEmpty();
    }

    [Fact]
    public void IUnitOfWork_IsAPublicNonGenericInterface_WithOnlySaveChangesAsync()
    {
        var type = typeof(IUnitOfWork);
        var save = type.GetMethod(nameof(IUnitOfWork.SaveChangesAsync))!;

        type.IsInterface.Should().BeTrue();
        type.IsPublic.Should().BeTrue();
        type.IsGenericType.Should().BeFalse();
        type.GetMembers().Should().ContainSingle().Which.Should().BeSameAs(save);
        save.ReturnType.Should().Be<Task<int>>();
        save.GetParameters().Should().ContainSingle()
            .Which.Should().Match<System.Reflection.ParameterInfo>(p => p.ParameterType == typeof(CancellationToken) && p.HasDefaultValue);
    }
}
