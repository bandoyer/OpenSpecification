using System.Linq.Expressions;
using OpenSpecification.Paging;

namespace Tests.Evaluators;

// #130: Specification<T, TResult> compiles its Selector and SelectorMany once and reuses the delegate across
// Evaluate and EvaluatePaged calls, compiling again only for a different selector expression.
public class ProjectionSelectorCacheTests
{
    public record Person(int Id, string Name, List<string> Tags);

    private static readonly List<Person> _people =
    [
        new(1, "ann", ["a", "b"]),
        new(2, "bob", ["c"]),
        new(3, "cid", ["d", "e"]),
    ];

    [Fact]
    public void Selector_CompilesOnce_AcrossCalls()
    {
        var spec = new Specification<Person, string>();
        spec.Query.Select(x => x.Name);

        var first = ProjectionSelectors.Selector(spec);
        var second = ProjectionSelectors.Selector(spec);

        second.Should().BeSameAs(first);
        first(_people[0]).Should().Be("ann");
    }

    [Fact]
    public void SelectorMany_CompilesOnce_AcrossCalls()
    {
        var spec = new Specification<Person, string>();
        spec.Query.SelectMany(x => x.Tags);

        var first = ProjectionSelectors.SelectorMany(spec);
        var second = ProjectionSelectors.SelectorMany(spec);

        second.Should().BeSameAs(first);
        first(_people[0]).Should().Equal("a", "b");
    }

    [Fact]
    public void Selector_CompilesAgain_AfterReassignment()
    {
        var spec = new Specification<Person, string>();
        spec.Query.Select(x => x.Name);
        var first = ProjectionSelectors.Selector(spec);

        spec.Query.Select(x => x.Name.ToUpperInvariant());
        var second = ProjectionSelectors.Selector(spec);

        second.Should().NotBeSameAs(first);
        second(_people[0]).Should().Be("ANN");
    }

    [Fact]
    public void SelectorMany_CompilesAgain_AfterReassignment()
    {
        var spec = new Specification<Person, string>();
        spec.Query.SelectMany(x => x.Tags);
        var first = ProjectionSelectors.SelectorMany(spec);

        spec.Query.SelectMany(x => new[] { x.Name });
        var second = ProjectionSelectors.SelectorMany(spec);

        second.Should().NotBeSameAs(first);
        second(_people[0]).Should().Equal("ann");
    }

    [Fact]
    public void WithProjectionOf_CompilesItsOwnSelector()
    {
        var projection = new Specification<Person, string>();
        projection.Query.Select(x => x.Name);
        var projectionFunc = ProjectionSelectors.Selector(projection);

        var combined = new Specification<Person>().WithProjectionOf(projection);
        var combinedFunc = ProjectionSelectors.Selector(combined);

        ProjectionSelectors.Selector(combined).Should().BeSameAs(combinedFunc);
        combinedFunc(_people[1]).Should().Be("bob");
        ProjectionSelectors.Selector(projection).Should().BeSameAs(projectionFunc);
    }

    [Fact]
    public void Evaluate_UsesReassignedSelector()
    {
        var spec = new Specification<Person, string>();
        spec.Query.Select(x => x.Name);
        spec.Evaluate(_people).Should().Equal("ann", "bob", "cid");
        spec.EvaluatePaged(_people, new PagingFilter { Page = 1, PageSize = 2 }).Items.Should().Equal("ann", "bob");

        spec.Query.Select(x => "#" + x.Id);

        spec.Evaluate(_people).Should().Equal("#1", "#2", "#3");
        spec.EvaluatePaged(_people, new PagingFilter { Page = 1, PageSize = 2 }).Items.Should().Equal("#1", "#2");
    }

    [Fact]
    public void Evaluate_UsesReassignedSelectorMany_OnDistinctAndOrderedPaths()
    {
        var distinct = new Specification<Person, string>();
        distinct.Query.SelectMany(x => x.Tags).Distinct();
        distinct.Evaluate(_people).Should().Equal("a", "b", "c", "d", "e");
        distinct.Query.SelectMany(x => new[] { x.Name, x.Name });
        distinct.Evaluate(_people).Should().Equal("ann", "bob", "cid");

        var ordered = new Specification<Person, string>();
        ordered.Query.Select(x => x.Name).OrderByDescending(x => x);
        ordered.Evaluate(_people).Should().Equal("cid", "bob", "ann");
        ordered.Query.Select(x => x.Tags[0]);
        ordered.Evaluate(_people).Should().Equal("d", "c", "a");
        ordered.EvaluatePaged(_people, new PagingFilter { Page = 2, PageSize = 2 }).Items.Should().Equal("a");
    }

    [Fact]
    public void Evaluate_UsesTheBuilderSelectorEvenWhenTheInterfaceIsReimplemented()
    {
        var spec = new ReimplementedSelectorSpec();
        FluentActions.Invoking(() => spec.Evaluate(_people)).Should().Throw<SelectorNotFoundException>();

        spec.Query.Select(x => x.Name);
        spec.Evaluate(_people).Should().Equal("ann", "bob", "cid");
        spec.EvaluatePaged(_people, new PagingFilter { Page = 2, PageSize = 2 }).Items.Should().Equal("cid");
    }

    [Fact]
    public void Evaluate_UsesTheBuilderSelectorManyEvenWhenTheInterfaceIsReimplemented()
    {
        var spec = new ReimplementedSelectorManySpec();
        FluentActions.Invoking(() => spec.Evaluate(_people)).Should().Throw<SelectorNotFoundException>();

        spec.Query.SelectMany(x => x.Tags);
        spec.Evaluate(_people).Should().Equal("a", "b", "c", "d", "e");
        spec.EvaluatePaged(_people, new PagingFilter { Page = 1, PageSize = 2 }).Items.Should().Equal("a", "b");
    }

    private sealed class ReimplementedSelectorSpec : Specification<Person, string>, ISpecification<Person, string>
    {
        Expression<Func<Person, string>>? ISpecification<Person, string>.Selector => x => x.Name.ToUpperInvariant();
    }

    // InMemoryRepository<T>'s projected CountAsync and AnyAsync (#134) count through the same cached delegate.
    [Fact]
    public async System.Threading.Tasks.Task RepositoryCountAndAny_UseTheCachedSelectorMany_AndFollowAReassignment()
    {
        var repository = new OpenSpecification.Testing.InMemoryRepository<Person>(_people, x => x.Id);
        var spec = new Specification<Person, string>();
        spec.Query.SelectMany(x => x.Tags);

        (await repository.CountAsync(spec)).Should().Be(5);
        (await repository.AnyAsync(spec)).Should().BeTrue();
        var cached = CachedDelegate(spec, "_compiledSelectorMany");
        cached.Should().NotBeNull().And.BeSameAs(ProjectionSelectors.SelectorMany(spec));

        spec.Query.SelectMany(x => x.Tags.Where(t => t == "c"));
        (await repository.CountAsync(spec)).Should().Be(1);
        CachedDelegate(spec, "_compiledSelectorMany").Should().NotBeSameAs(cached);
    }

    [Fact]
    public async System.Threading.Tasks.Task RepositoryCount_GivenDistinctSelect_UsesTheCachedSelector()
    {
        var repository = new OpenSpecification.Testing.InMemoryRepository<Person>(_people, x => x.Id);
        var spec = new Specification<Person, int>();
        spec.Query.Select(x => x.Name.Length).Distinct();

        (await repository.CountAsync(spec)).Should().Be(1);
        CachedDelegate(spec, "_compiledSelector").Should().NotBeNull().And.BeSameAs(ProjectionSelectors.Selector(spec));
    }

    private static object? CachedDelegate(object spec, string field)
    {
        var tuple = typeof(Specification<,>).MakeGenericType(spec.GetType().GetGenericArguments())
            .GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(spec);
        return tuple?.GetType().GetProperty("Item2")!.GetValue(tuple);
    }

    private sealed class ReimplementedSelectorManySpec : Specification<Person, string>, ISpecification<Person, string>
    {
        Expression<Func<Person, IEnumerable<string>>>? ISpecification<Person, string>.SelectorMany => x => x.Tags.Select(t => t + "!");
    }
}
