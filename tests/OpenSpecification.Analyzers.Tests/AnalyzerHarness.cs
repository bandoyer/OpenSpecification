using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using OpenSpecification.Analyzers;
using Xunit;

namespace Tests;

// Compiles C# source against this test run's own assemblies (the runtime, OpenSpecification, its EF Core provider and
// EF Core) and runs SpecificationAnalyzer on it, as a consumer's build would. A line ending in "// OSPEC00n" (several
// separated by commas) expects those diagnostics to start on it, and every other line expects none.
public static partial class AnalyzerHarness
{
    // Every test source starts with these lines, so line numbers in a test's own text are offset by them.
    private const string Prelude = """
        using Microsoft.EntityFrameworkCore;
        using OpenSpecification;
        using OpenSpecification.EntityFrameworkCore;
        using OpenSpecification.Paging;
        using OpenSpecification.Testing;

        public class Product { public int Id { get; set; } public string Name { get; set; } = ""; public string Category { get; set; } = ""; public decimal Price { get; set; } public List<string> Tags { get; set; } = []; }
        public class ShopContext(DbContextOptions options) : DbContext(options) { public DbSet<Product> Products => Set<Product>(); }
        public class ProductRepository(ShopContext db) : RepositoryBase<Product>(db) { }

        """;

    private static readonly Lazy<ImmutableArray<MetadataReference>> References = new(() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(path => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToImmutableArray());

    public static CSharpCompilation CreateCompilation(string source, LanguageVersion languageVersion = LanguageVersion.CSharp13)
    {
        var parseOptions = new CSharpParseOptions(languageVersion);
        var tree = CSharpSyntaxTree.ParseText(Prelude + source, parseOptions, path: "Test.cs");
        var compilation = CSharpCompilation.Create(
            "AnalyzerTest",
            [tree, CSharpSyntaxTree.ParseText("global using System; global using System.Collections.Generic; global using System.Linq; global using System.Threading.Tasks;", parseOptions, path: "Usings.cs")],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException("The test source doesn't compile:\n" + string.Join("\n", errors));
        }

        return compilation;
    }

    public static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source, LanguageVersion languageVersion = LanguageVersion.CSharp13)
    {
        var compilation = CreateCompilation(source, languageVersion);
        var diagnostics = await compilation
            .WithAnalyzers([new SpecificationAnalyzer()])
            .GetAnalyzerDiagnosticsAsync();
        Assert.DoesNotContain(diagnostics, d => d.Id == "AD0001");
        return diagnostics.Where(d => d.Id.StartsWith("OSPEC", StringComparison.Ordinal)).ToImmutableArray();
    }

    // Checks that the diagnostics are exactly the ones the source's "// OSPEC00n" comments expect, by line, and returns
    // them for message checks.
    public static async Task<ImmutableArray<Diagnostic>> VerifyAsync(string source, LanguageVersion languageVersion = LanguageVersion.CSharp13)
    {
        var offset = Prelude.Split('\n').Length - 1;
        var expected = source.Split('\n')
            .Select((line, index) => (Line: index + 1, Match: ExpectedPattern().Match(line)))
            .Where(x => x.Match.Success)
            .SelectMany(x => x.Match.Groups[1].Value.Split(',').Select(id => $"{x.Line}: {id.Trim()}"))
            .Order()
            .ToList();

        var diagnostics = await AnalyzeAsync(source, languageVersion);
        var actual = diagnostics
            .Select(d => $"{d.Location.GetLineSpan().StartLinePosition.Line + 1 - offset}: {d.Id}")
            .Order()
            .ToList();

        if (!expected.SequenceEqual(actual))
        {
            throw new Xunit.Sdk.XunitException(
                "Expected:\n  " + string.Join("\n  ", expected) + "\nActual:\n  " + string.Join("\n  ", diagnostics.Select(d => $"{d.Location.GetLineSpan().StartLinePosition.Line + 1 - offset}: {d.Id} {d.GetMessage()}")));
        }

        return diagnostics;
    }

    [GeneratedRegex(@"//\s*(OSPEC\d{3}(?:\s*,\s*OSPEC\d{3})*)\s*$")]
    private static partial Regex ExpectedPattern();
}
