using System.Reflection;

namespace Tests;

public class TrimmingAndAotMetadataTests
{
    [Fact]
    public void OpenSpecificationAssembly_DeclaresIsTrimmableAndIsAotCompatible()
    {
        var metadata = typeof(Specification<>).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);

        metadata.Should().ContainKey("IsTrimmable").WhoseValue.Should().Be("True");
        metadata.Should().ContainKey("IsAotCompatible").WhoseValue.Should().Be("True");
    }
}
