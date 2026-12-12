using FluentAssertions;
using Xunit;
using static Tests.AnalyzerHarness;

namespace Tests;

public class HybridSpecificationTests
{
    [Fact]
    public async Task NamesThePropertyAndBothMigrationOptions()
    {
        var diagnostics = await VerifyAsync("""
            public class ActiveProducts : Specification<Product>, ISpecification<Product> // OSPEC008
            {
                public ActiveProducts() => Query.Where(p => p.Id == 1);
                IEnumerable<WhereExpressionInfo<Product>> ISpecification<Product>.WhereExpressions => [new(p => p.Id == 2)];
            }
            """);

        var warning = diagnostics.Should().ContainSingle().Which;
        warning.GetMessage().Should().Contain("ActiveProducts").And.Contain("ISpecification<Product>.WhereExpressions")
            .And.Contain("Query").And.Contain("implement the specification interface directly");
        warning.Location.SourceTree!.GetText().ToString(warning.Location.SourceSpan).Should().Be("ActiveProducts");
    }

    [Fact]
    public Task ReportsOnlyTheClassThatChangesTheImplementation() => VerifyAsync("""
        public interface IProducts : ISpecification<Product> { }
        public abstract class Base<T> : Specification<T>, ISpecification<T> // OSPEC008
        {
            public new int Take => 5;
            public new int Skip => 1;
        }
        public class Inherits : Base<Product> { }
        public class Repeats : Base<Product>, ISpecification<Product> { }
        public class Replaces : Base<Product>, IProducts // OSPEC008
        {
            int ISpecification<Product>.Skip => 2;
        }
        public class Hides : Specification<Product> { public new int Take => 3; }
        public class Rebinds : Hides, ISpecification<Product> { } // OSPEC008
        """);

    [Fact]
    public Task AllowsOrdinarySubclassesAndUnchangedInterfaceMappings() => VerifyAsync("""
        public interface IMarker { int Take { get; } }
        public class Plain : Specification<Product>, ISpecification<Product>
        {
            public Plain() => Query.Take(1);
            public override bool IsSatisfiedBy(Product entity) => entity.Id > 0;
        }
        public class Named : Plain, IMarker { public new int Take => 2; }
        public class Projected : Specification<Product, string>, ISpecification<Product, string>
        {
            public Projected() => Query.Select(p => p.Name);
        }
        public class Grouped : Specification<Product, string>
        {
            public Grouped() => Query.GroupBy(p => p.Category).Select(g => g.Key);
        }
        """);

    [Fact]
    public Task ReportsOneMigrationWarningAndKeepsOtherRulesActiveAcrossPartialDeclarations() => VerifyAsync("""
        public partial class Hybrid : Specification<Product>, ISpecification<Product> // OSPEC008
        {
            public Hybrid()
            {
                Query.Take(1);
                Query.Take(2); // OSPEC005
            }
        }
        public partial class Hybrid
        {
            int ISpecification<Product>.Skip => 1;
            int ISpecification<Product>.Take => 5;
        }
        """);
}
