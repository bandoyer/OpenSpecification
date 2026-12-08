namespace Tests.Evaluators;

public class PaginationEvaluatorTests
{
    private static readonly PaginationEvaluator _evaluator = PaginationEvaluator.Instance;

    public record Customer(int Id);

    [Fact]
    public void AppliesTo_MatchesFullOnly()
    {
        _evaluator.AppliesTo(SpecificationEvaluationStage.Full).Should().BeTrue();
        _evaluator.AppliesTo(SpecificationEvaluationStage.CriteriaOnly).Should().BeFalse();
        _evaluator.AppliesTo(SpecificationEvaluationStage.ProjectionInput).Should().BeFalse();
        _evaluator.AppliesTo((SpecificationEvaluationStage)99).Should().BeFalse();
    }

    [Fact]
    public void SkipsAndTakes_GivenSkipAndTake()
    {
        List<Customer> input = [new(1), new(2), new(3), new(4), new(5)];
        List<Customer> expected = [new(3), new(4)];

        var spec = new Specification<Customer>();
        spec.Query.Skip(2).Take(2);

        Assert(spec, input, expected);
    }

    [Fact]
    public void Takes_GivenTakeOnly()
    {
        List<Customer> input = [new(1), new(2), new(3), new(4), new(5)];
        List<Customer> expected = [new(1), new(2), new(3)];

        var spec = new Specification<Customer>();
        spec.Query.Take(3);

        Assert(spec, input, expected);
    }

    [Fact]
    public void Skips_GivenSkipOnly()
    {
        List<Customer> input = [new(1), new(2), new(3), new(4), new(5)];
        List<Customer> expected = [new(4), new(5)];

        var spec = new Specification<Customer>();
        spec.Query.Skip(3);

        Assert(spec, input, expected);
    }

    [Fact]
    public void DoesNotPaginate_GivenNoSkipOrTake()
    {
        List<Customer> input = [new(1), new(2), new(3), new(4), new(5)];
        List<Customer> expected = [new(1), new(2), new(3), new(4), new(5)];

        var spec = new Specification<Customer>();

        Assert(spec, input, expected);
    }

    [Fact]
    public void TakesAll_GivenTakeIsLarge()
    {
        List<Customer> input = [new(1), new(2), new(3)];
        List<Customer> expected = [new(1), new(2), new(3)];

        var spec = new Specification<Customer>();
        spec.Query.Take(100);

        Assert(spec, input, expected);
    }

    [Fact]
    public void TakesNone_GivenTakeIsZero()
    {
        List<Customer> input = [new(1), new(2), new(3)];
        List<Customer> expected = new();

        var spec = new Specification<Customer>();
        spec.Query.Take(0);

        Assert(spec, input, expected);
    }

    [Fact]
    public void TakesAll_GivenHandWrittenSpecificationWithNegativeTake()
    {
        List<Customer> input = [new(1), new(2), new(3)];
        List<Customer> expected = [new(1), new(2), new(3)];

        var spec = new HandWrittenPagingSpec<Customer>(skip: -1, take: -5);

        Assert(spec, input, expected);
    }

    [Fact]
    public void SkipsNone_GivenSkipIsZero()
    {
        List<Customer> input = [new(1), new(2), new(3)];
        List<Customer> expected = [new(1), new(2), new(3)];

        var spec = new Specification<Customer>();
        spec.Query.Skip(0);

        Assert(spec, input, expected);
    }

    [Fact]
    public void SkipsNone_GivenHandWrittenSpecificationWithNegativeSkip()
    {
        List<Customer> input = [new(1), new(2), new(3)];
        List<Customer> expected = [new(1), new(2), new(3)];

        var spec = new HandWrittenPagingSpec<Customer>(skip: -5, take: -1);

        Assert(spec, input, expected);
    }

    private static void Assert<T>(ISpecification<T> spec, List<T> input, List<T> expected) where T : class
    {
        var actualForIEnumerable = _evaluator.Evaluate(input, spec);
        actualForIEnumerable.Should().NotBeNull();
        actualForIEnumerable.Should().Equal(expected);

        var actualForIQueryable = _evaluator.GetQuery(input.AsQueryable(), spec);
        actualForIQueryable.Should().NotBeNull();
        actualForIQueryable.Should().Equal(expected);
    }

    private sealed class HandWrittenPagingSpec<T>(int skip, int take) : ISpecification<T>
    {
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<T>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<T>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<T>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<T>> SearchCriterias => [];
        public int Take => take;
        public int Skip => skip;
        public Func<IEnumerable<T>, IEnumerable<T>>? PostProcessingAction => null;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IsDistinct => false;
        public IEnumerable<T> Evaluate(IEnumerable<T> entities) => entities;
        public bool IsSatisfiedBy(T entity) => true;
        public OpenSpecification.Paging.PagedResult<T> EvaluatePaged(IEnumerable<T> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public OpenSpecification.Paging.PagedResult<T> EvaluatePaged(IEnumerable<T> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }
}
