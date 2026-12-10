namespace Tests.Evaluators;

public class SearchMemoryEvaluatorTests
{
    private static readonly SearchMemoryEvaluator _evaluator = SearchMemoryEvaluator.Instance;

    public record Customer(int Id, string FirstName, string? LastName);

    [Fact]
    public void Filters_GivenSingleSearch()
    {
        List<Customer> input =
        [
            new(1, "axxa", "axya"),
            new(2, "aaaa", "aaaa"),
            new(3, "aaaa", "axya"),
            new(4, "aaaa", null)
        ];

        List<Customer> expected =
        [
            new(2, "aaaa", "aaaa"),
        ];

        var spec = new Specification<Customer>();
        spec.Query
            .Search(x => x.LastName, "%aa%");

        // Not materializing with ToList() intentionally to test cloning in the iterator
        var actual = _evaluator.Evaluate(input, spec);

        // Multiple iterations will force cloning
        actual.Should().HaveSameCount(expected);
        actual.Should().Equal(expected);
    }

    [Fact]
    public void Filters_GivenSearchInSameGroup()
    {
        List<Customer> input =
        [
            new(1, "axxa", "axya"),
            new(2, "aaaa", "aaaa"),
            new(3, "aaaa", "axya"),
            new(4, "aaaa", null)
        ];

        List<Customer> expected =
        [
            new(1, "axxa", "axya"),
            new(3, "aaaa", "axya")
        ];

        var spec = new Specification<Customer>();
        spec.Query
            .Search(x => x.FirstName, "%xx%")
            .Search(x => x.LastName, "%xy%");

        // Not materializing with ToList() intentionally to test cloning in the iterator
        var actual = _evaluator.Evaluate(input, spec);

        // Multiple iterations will force cloning
        actual.Should().HaveSameCount(expected);
        actual.Should().Equal(expected);
    }

    [Fact]
    public void Filters_GivenSearchInDifferentGroup()
    {
        List<Customer> input =
        [
            new(1, "axxa", "axya"),
            new(2, "aaaa", "aaaa"),
            new(3, "aaaa", "axya"),
            new(4, "aaaa", null)
        ];

        List<Customer> expected =
        [
            new(1, "axxa", "axya")
        ];

        var spec = new Specification<Customer>();
        spec.Query
            .Search(x => x.FirstName, "%xx%", 1)
            .Search(x => x.LastName, "%xy%", 2);

        var actual = _evaluator.Evaluate(input, spec).ToList();

        actual.Should().Equal(expected);
    }

    [Fact]
    public void Filters_GivenSearchComplexGrouping()
    {
        List<Customer> input =
        [
            new(1, "axxa", "axya"),
            new(2, "aaaa", "aaaa"),
            new(3, "axxa", "axza"),
            new(4, "aaaa", null),
            new(5, "axxa", null)
        ];

        List<Customer> expected =
        [
            new(1, "axxa", "axya"),
            new(3, "axxa", "axza"),
        ];

        var spec = new Specification<Customer>();
        spec.Query
            .Search(x => x.FirstName, "%xx%", 1)
            .Search(x => x.LastName, "%xy%", 2)
            .Search(x => x.LastName, "%xz%", 2);

        var actual = _evaluator.Evaluate(input, spec).ToList();

        actual.Should().Equal(expected);
    }

    [Fact]
    public void DoesNotFilter_GivenNoSearch()
    {
        List<Customer> input =
        [
            new(1, "axxa", "axya"),
            new(2, "aaaa", "aaaa"),
            new(3, "aaaa", "axya")
        ];

        List<Customer> expected =
        [
            new(1, "axxa", "axya"),
            new(2, "aaaa", "aaaa"),
            new(3, "aaaa", "axya")
        ];

        var spec = new Specification<Customer>();
        spec.Query
            .Where(x => x.Id > 0);

        var actual = _evaluator.Evaluate(input, spec);

        actual.Should().Equal(expected);
    }

    [Fact]
    public void DoesNotFilter_GivenEmptySpec()
    {
        List<Customer> input =
        [
            new(1, "axxa", "axya"),
            new(2, "aaaa", "aaaa"),
            new(3, "aaaa", "axya")
        ];

        List<Customer> expected =
        [
            new(1, "axxa", "axya"),
            new(2, "aaaa", "aaaa"),
            new(3, "aaaa", "axya")
        ];

        var spec = new Specification<Customer>();

        var actual = _evaluator.Evaluate(input, spec);

        actual.Should().Equal(expected);
    }

    [Fact]
    public void ReimplementedSearchCriterias_EmptySingleMultiAndClear_HonorsInterface()
    {
        List<Customer> input =
        [
            new(1, "alpha", "x"),
            new(2, "beta", "y"),
            new(3, "gamma", "z"),
        ];

        _evaluator.Evaluate(input, new ReimplSearchEmptyBuilderSpec()).Should().Equal([input[2]]);
        _evaluator.Evaluate(input, new ReimplSearchSingleBuilderSpec()).Should().Equal([input[2]]);
        _evaluator.Evaluate(input, new ReimplSearchMultiBuilderSpec()).Should().Equal([input[2]]);
        _evaluator.Evaluate(input, new ReimplSearchClearBuilderSpec()).Should().Equal(input);
    }

    [Theory]
    [InlineData("[abc")]
    [InlineData("[]")]
    [InlineData("[")]
    public void InvalidSearchPattern_ThrowsUpfront_OnEmptyNullPropertyAndShortCircuitedOr(string invalidPattern)
    {
        var single = new Specification<Customer>();
        single.Query.Search(x => x.LastName, invalidPattern);

        var shortCircuitOr = new Specification<Customer>();
        shortCircuitOr.Query.Search(x => x.FirstName, "%axxa%", 1).Search(x => x.LastName, invalidPattern, 1);

        var shortCircuitAnd = new Specification<Customer>();
        shortCircuitAnd.Query.Search(x => x.FirstName, "%nomatch%", 1).Search(x => x.LastName, invalidPattern, 2);

        List<Customer> nullLastName = [new(1, "axxa", null)];

        FluentActions.Invoking(() => _evaluator.Evaluate([], single).ToList()).Should().Throw<InvalidSearchPatternException>();
        FluentActions.Invoking(() => _evaluator.Evaluate(nullLastName, single).ToList()).Should().Throw<InvalidSearchPatternException>();
        FluentActions.Invoking(() => _evaluator.Evaluate(nullLastName, shortCircuitOr).ToList()).Should().Throw<InvalidSearchPatternException>();
        FluentActions.Invoking(() => _evaluator.Evaluate(nullLastName, shortCircuitAnd).ToList()).Should().Throw<InvalidSearchPatternException>();
    }

    [Fact]
    public void DeferredEvaluate_AppendedInvalidPatternBeforeEnumeration_ThrowsInvalidSearchPatternException()
    {
        var spec = new Specification<Customer>();
        spec.Query.Search(x => x.FirstName, "%").Search(x => x.LastName, "unused");

        var deferredNonEmpty = _evaluator.Evaluate([new Customer(1, "alpha", "x")], spec);
        var deferredEmpty = _evaluator.Evaluate([], spec);

        spec.Query.Search(x => x.FirstName, "z[", 2);

        FluentActions.Invoking(() => deferredNonEmpty.ToList()).Should().Throw<InvalidSearchPatternException>();
        FluentActions.Invoking(() => deferredEmpty.ToList()).Should().Throw<InvalidSearchPatternException>();
    }

    private sealed class ReimplSearchEmptyBuilderSpec : Specification<Customer>, ISpecification<Customer>
    {
        IEnumerable<SearchExpressionInfo<Customer>> ISpecification<Customer>.SearchCriterias =>
            [new(x => x.FirstName, "%gam%")];
    }

    private sealed class ReimplSearchSingleBuilderSpec : Specification<Customer>, ISpecification<Customer>
    {
        public ReimplSearchSingleBuilderSpec() => Query.Search(x => x.FirstName, "%alp%");
        IEnumerable<SearchExpressionInfo<Customer>> ISpecification<Customer>.SearchCriterias =>
            [new(x => x.FirstName, "%gam%")];
    }

    private sealed class ReimplSearchMultiBuilderSpec : Specification<Customer>, ISpecification<Customer>
    {
        public ReimplSearchMultiBuilderSpec() => Query.Search(x => x.FirstName, "%alp%", 1).Search(x => x.LastName, "%x%", 2);
        IEnumerable<SearchExpressionInfo<Customer>> ISpecification<Customer>.SearchCriterias =>
            [new(x => x.FirstName, "%gam%")];
    }

    private sealed class ReimplSearchClearBuilderSpec : Specification<Customer>, ISpecification<Customer>
    {
        public ReimplSearchClearBuilderSpec() => Query.Search(x => x.FirstName, "%alp%");
        IEnumerable<SearchExpressionInfo<Customer>> ISpecification<Customer>.SearchCriterias => [];
    }
}
