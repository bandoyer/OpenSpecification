using OpenSpecification.Paging;

namespace Tests;

public class SpecificationFactoryTests
{
    public record Customer(int Id, string Name, int Age);
    public record CustomerDto(int Id, string Name);

    private static readonly Customer[] _customers =
    [
        new(1, "Ann", 30),
        new(2, "Bob", 17),
        new(3, "Cid", 45),
        new(4, "Dee", 52),
        new(5, "Eve", 21),
    ];

    private sealed class AdultsByName : Specification<Customer>
    {
        public AdultsByName()
        {
            Query.Where(x => x.Age >= 18)
                .OrderByDescending(x => x.Age)
                .ThenBy(x => x.Name)
                .Skip(1)
                .Take(2);
        }
    }

    private sealed class AdultNames : Specification<Customer, CustomerDto>
    {
        public AdultNames()
        {
            Query.Where(x => x.Age >= 18)
                .Select(x => new CustomerDto(x.Id, x.Name))
                .OrderByDescending(x => x.Name);
        }
    }

    [Fact]
    public void For_ReturnsPlainSpecification_WithTheStateConfigureSets()
    {
        var spec = Specification.For<Customer>(q => q
            .Where(x => x.Age >= 18)
            .OrderBy(x => x.Name)
            .Skip(1)
            .Take(2)
            .AsNoTracking()
            .TagWith("inline"));

        spec.Should().BeOfType<Specification<Customer>>();
        spec.WhereExpressions.Should().ContainSingle();
        spec.OrderExpressions.Should().ContainSingle();
        spec.Skip.Should().Be(1);
        spec.Take.Should().Be(2);
        spec.AsNoTracking.Should().BeTrue();
        spec.QueryTags.Should().Equal("inline");
    }

    [Fact]
    public void For_EvaluatesLikeANamedSpecification()
    {
        var inline = Specification.For<Customer>(q => q
            .Where(x => x.Age >= 18)
            .OrderByDescending(x => x.Age)
            .ThenBy(x => x.Name)
            .Skip(1)
            .Take(2));

        var expected = new AdultsByName().Evaluate(_customers).ToList();

        expected.Should().NotBeEmpty();
        inline.Evaluate(_customers).Should().Equal(expected);
    }

    [Fact]
    public void For_EvaluatesPagedLikeANamedSpecification()
    {
        var inline = Specification.For<Customer>(q => q.Where(x => x.Age >= 18).OrderBy(x => x.Name));
        var named = new Specification<Customer>();
        named.Query.Where(x => x.Age >= 18).OrderBy(x => x.Name);
        var filter = new PagingFilter { Page = 2, PageSize = 2 };

        var actual = inline.EvaluatePaged(_customers, filter);
        var expected = named.EvaluatePaged(_customers, filter);

        actual.Items.Should().Equal(expected.Items).And.NotBeEmpty();
        actual.Pagination.Should().BeEquivalentTo(expected.Pagination);
    }

    [Fact]
    public void ForProjection_ReturnsPlainProjectionSpecification_EvaluatingLikeANamedSpecification()
    {
        var inline = Specification.For<Customer, CustomerDto>(q => q
            .Where(x => x.Age >= 18)
            .Select(x => new CustomerDto(x.Id, x.Name))
            .OrderByDescending(x => x.Name));

        var expected = new AdultNames().Evaluate(_customers).ToList();

        inline.Should().BeOfType<Specification<Customer, CustomerDto>>();
        inline.Selector.Should().NotBeNull();
        expected.Should().NotBeEmpty();
        inline.Evaluate(_customers).Should().Equal(expected);
        inline.EvaluatePaged(_customers, new PagingFilter { Page = 1, PageSize = 2 }).Items
            .Should().Equal(expected.Take(2));
    }

    [Fact]
    public void For_CallsConfigureOnce_WithTheReturnedSpecificationsBuilder()
    {
        var calls = 0;
        ISpecificationBuilder<Customer>? received = null;

        var spec = Specification.For<Customer>(q =>
        {
            calls++;
            received = q;
        });

        calls.Should().Be(1);
        received!.Specification.Should().BeSameAs(spec);
    }

    [Fact]
    public void For_ReturnsANewInstancePerCall()
    {
        Action<ISpecificationBuilder<Customer>> configure = q => q.Where(x => x.Age > 18);

        Specification.For(configure).Should().NotBeSameAs(Specification.For(configure));
    }

    [Fact]
    public void Clone_CopiesAnInlineSpecification()
    {
        var inline = Specification.For<Customer>(q => q.Where(x => x.Age >= 18).OrderBy(x => x.Name).Take(2));

        var clone = inline.Clone();

        clone.Should().NotBeSameAs(inline).And.BeOfType<Specification<Customer>>();
        clone.Evaluate(_customers).Should().Equal(inline.Evaluate(_customers)).And.HaveCount(2);
    }

    [Fact]
    public void WithProjectionOf_CombinesInlineCriteriaWithAnInlineProjection()
    {
        var criteria = Specification.For<Customer>(q => q.Where(x => x.Age >= 18).OrderBy(x => x.Name));
        var projection = Specification.For<Customer, string>(q => q.Select(x => x.Name));

        var combined = criteria.WithProjectionOf(projection);

        combined.Evaluate(_customers).Should().Equal("Ann", "Cid", "Dee", "Eve");
    }

    [Fact]
    public void For_ThrowsArgumentNullException_GivenNullConfigure()
    {
        FluentActions.Invoking(() => Specification.For<Customer>(null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("configure");
    }

    [Fact]
    public void ForProjection_ThrowsArgumentNullException_GivenNullConfigure()
    {
        FluentActions.Invoking(() => Specification.For<Customer, CustomerDto>(null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("configure");
    }

    [Fact]
    public void For_LetsBuilderExceptionsThroughUnchanged()
    {
        FluentActions.Invoking(() => Specification.For<Customer>(q => q.Skip(1).Skip(2)))
            .Should().Throw<DuplicateSkipException>();
    }

    [Fact]
    public void ForProjection_WithoutSelect_ThrowsSelectorNotFoundException_OnEvaluate()
    {
        var inline = Specification.For<Customer, CustomerDto>(q => q.Where(x => x.Age >= 18));

        FluentActions.Invoking(() => inline.Evaluate(_customers).ToList())
            .Should().Throw<SelectorNotFoundException>();
    }
}
