using OpenSpecification.Paging;
namespace Tests.Evaluators;

public class DistinctEvaluatorTests
{
    private static readonly DistinctEvaluator _evaluator = DistinctEvaluator.Instance;

    public record Customer(int Id, string Name);
    public record Product(int Id, string Name);

    [Fact]
    public void AppliesTo_MatchesFullAndCriteriaOnly()
    {
        _evaluator.AppliesTo(SpecificationEvaluationStage.Full).Should().BeTrue();
        _evaluator.AppliesTo(SpecificationEvaluationStage.CriteriaOnly).Should().BeTrue();
        _evaluator.AppliesTo(SpecificationEvaluationStage.ProjectionInput).Should().BeFalse();
        _evaluator.AppliesTo((SpecificationEvaluationStage)99).Should().BeFalse();
    }

    [Fact]
    public void Evaluate_Deduplicates_GivenEntitySpecWithDistinct()
    {
        List<Customer> input =
        [
            new(1, "A"),
            new(1, "A"),
            new(2, "B"),
        ];

        var spec = new Specification<Customer>();
        spec.Query.Distinct();

        var actual = _evaluator.Evaluate(input, spec).ToList();

        actual.Should().Equal([new Customer(1, "A"), new Customer(2, "B")]);
    }

    [Fact]
    public void Evaluate_SkipsEntityDistinct_GivenProjectionSpec()
    {
        List<Customer> input =
        [
            new(1, "A"),
            new(1, "A"),
        ];

        var spec = new Specification<Customer, string>();
        spec.Query.Distinct().Select(x => x.Name);

        var actual = _evaluator.Evaluate(input, spec).ToList();

        actual.Should().HaveCount(2);
    }

    [Fact]
    public void GetQuery_AppliesDistinct_GivenEntitySpecWithDistinct()
    {
        var source = new List<Customer> { new(1, "A"), new(1, "A"), new(2, "B") }.AsQueryable();
        var spec = new Specification<Customer>();
        spec.Query.Distinct();

        var query = _evaluator.GetQuery(source, spec);

        query.Expression.ToString().Should().Contain(".Distinct()");
        query.ToList().Should().Equal([new Customer(1, "A"), new Customer(2, "B")]);
    }

    [Fact]
    public void GetQuery_SkipsEntityDistinct_GivenProjectionSpec()
    {
        var source = new List<Customer> { new(1, "A"), new(1, "A") }.AsQueryable();
        var spec = new Specification<Customer, string>();
        spec.Query.Distinct().Select(x => x.Name);

        var query = _evaluator.GetQuery(source, spec);

        query.Expression.ToString().Should().NotContain(".Distinct()");
    }

    [Fact]
    public void GetQuery_AppliesDistinct_GivenCustomEntityDistinctSpecification()
    {
        var source = new List<Customer> { new(1, "A"), new(1, "A"), new(2, "B") }.AsQueryable();
        var spec = new CustomEntityDistinctSpec(isDistinct: true);

        var query = _evaluator.GetQuery(source, spec);

        query.Expression.ToString().Should().Contain(".Distinct()");
        query.ToList().Should().Equal([new Customer(1, "A"), new Customer(2, "B")]);
    }

    [Fact]
    public void GetQuery_SkipsEntityDistinct_GivenCustomProjectionDistinctSpecification()
    {
        var source = new List<Customer> { new(1, "A"), new(1, "A") }.AsQueryable();
        var spec = new CustomProjectionDistinctSpec(isDistinct: true);

        var query = _evaluator.GetQuery(source, spec);

        query.Expression.ToString().Should().NotContain(".Distinct()");
    }

    [Fact]
    public void EvaluateAndGetQuery_ApplyEntityDistinct_GivenCrossEntityCustomSpec()
    {
        List<Customer> input = [new(1, "A"), new(1, "A"), new(2, "B")];
        var spec = new CrossEntityCustomDistinctSpec(isDistinct: true);

        var evaluated = _evaluator.Evaluate(input, (ISpecification<Customer>)spec).ToList();
        var query = _evaluator.GetQuery(input.AsQueryable(), (ISpecification<Customer>)spec);

        evaluated.Should().Equal([new Customer(1, "A"), new Customer(2, "B")]);
        query.Expression.ToString().Should().Contain(".Distinct()");
        query.ToList().Should().Equal([new Customer(1, "A"), new Customer(2, "B")]);
    }

    [Fact]
    public void EvaluateAndGetQuery_ApplyEntityDistinct_GivenCrossEntityHybridSpec()
    {
        List<Customer> input = [new(1, "A"), new(1, "A"), new(2, "B")];
        var spec = new CrossEntityHybridDistinctSpec();

        var evaluated = _evaluator.Evaluate(input, (ISpecification<Customer>)spec).ToList();
        var query = _evaluator.GetQuery(input.AsQueryable(), (ISpecification<Customer>)spec);

        evaluated.Should().Equal([new Customer(1, "A"), new Customer(2, "B")]);
        query.Expression.ToString().Should().Contain(".Distinct()");
        query.ToList().Should().Equal([new Customer(1, "A"), new Customer(2, "B")]);
    }

    [Fact]
    public void EvaluateAndGetQuery_SkipEntityDistinct_GivenHybridProjectionSpec()
    {
        List<Customer> input = [new(1, "A"), new(1, "A"), new(2, "A")];
        var spec = new HybridProjectionDistinctSpec();

        var evaluated = _evaluator.Evaluate(input, (ISpecification<Customer>)spec).ToList();
        var query = _evaluator.GetQuery(input.AsQueryable(), (ISpecification<Customer>)spec);
        Action project = () => InMemorySpecificationEvaluator.Default.Evaluate(input, (ISpecification<Customer, string>)spec);

        evaluated.Should().HaveCount(3);
        query.Expression.ToString().Should().NotContain(".Distinct()");
        project.Should().Throw<NotSupportedException>().WithMessage("*projection interface*");
    }

    private class CustomEntityDistinctSpec(bool isDistinct) : ISpecification<Customer>
    {
        public bool IsDistinct { get; } = isDistinct;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => -1;
        public Func<IEnumerable<Customer>, IEnumerable<Customer>>? PostProcessingAction => null;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => entities;
        public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
        public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
        public bool IsSatisfiedBy(Customer entity) => true;
    }

    private sealed class CustomProjectionDistinctSpec(bool isDistinct) : CustomEntityDistinctSpec(isDistinct), ISpecification<Customer, string>
    {
        public Expression<Func<Customer, string>>? Selector => x => x.Name;
        public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
        public new Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public new IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => entities.Select(x => x.Name);
        public new PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
        public new PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class CrossEntityCustomDistinctSpec(bool isDistinct) : CustomEntityDistinctSpec(isDistinct), ISpecification<Product, string>
    {
        public Expression<Func<Product, string>>? Selector => x => x.Name;
        public Expression<Func<Product, IEnumerable<string>>>? SelectorMany => null;
        Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Product, string>.PostProcessingAction => null;
        Func<IEnumerable<Product>, IEnumerable<Product>>? ISpecification<Product>.PostProcessingAction => null;
        IEnumerable<WhereExpressionInfo<Product>> ISpecification<Product>.WhereExpressions => [];
        IEnumerable<OrderExpressionInfo<Product>> ISpecification<Product>.OrderExpressions => [];
        IEnumerable<IncludeExpressionInfo<Product>> ISpecification<Product>.IncludeExpressions => [];
        IEnumerable<SearchExpressionInfo<Product>> ISpecification<Product>.SearchCriterias => [];
        IEnumerable<Product> ISpecification<Product>.Evaluate(IEnumerable<Product> entities) => entities;
        IEnumerable<string> ISpecification<Product, string>.Evaluate(IEnumerable<Product> entities) => entities.Select(x => x.Name);
        bool ISpecification<Product>.IsSatisfiedBy(Product entity) => true;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
        PagedResult<string> ISpecification<Product, string>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<string> ISpecification<Product, string>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class CrossEntityHybridDistinctSpec : Specification<Customer>, ISpecification<Product, string>
    {
        public CrossEntityHybridDistinctSpec()
        {
            Query.Distinct();
        }

        public Expression<Func<Product, string>>? Selector => x => x.Name;
        public Expression<Func<Product, IEnumerable<string>>>? SelectorMany => null;
        Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Product, string>.PostProcessingAction => null;
        Func<IEnumerable<Product>, IEnumerable<Product>>? ISpecification<Product>.PostProcessingAction => null;
        IEnumerable<WhereExpressionInfo<Product>> ISpecification<Product>.WhereExpressions => [];
        IEnumerable<OrderExpressionInfo<Product>> ISpecification<Product>.OrderExpressions => [];
        IEnumerable<IncludeExpressionInfo<Product>> ISpecification<Product>.IncludeExpressions => [];
        IEnumerable<SearchExpressionInfo<Product>> ISpecification<Product>.SearchCriterias => [];
        IEnumerable<Product> ISpecification<Product>.Evaluate(IEnumerable<Product> entities) => entities;
        IEnumerable<string> ISpecification<Product, string>.Evaluate(IEnumerable<Product> entities) => entities.Select(x => x.Name);
        bool ISpecification<Product>.IsSatisfiedBy(Product entity) => true;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
        PagedResult<string> ISpecification<Product, string>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<string> ISpecification<Product, string>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class HybridProjectionDistinctSpec : Specification<Customer>, ISpecification<Customer, string>
    {
        public HybridProjectionDistinctSpec()
        {
            Query.Distinct();
        }

        public Expression<Func<Customer, string>>? Selector => x => x.Name;
        public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
        Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Customer, string>.PostProcessingAction => null;
        IEnumerable<string> ISpecification<Customer, string>.Evaluate(IEnumerable<Customer> entities) => entities.Select(x => x.Name);
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        PagedResult<string> ISpecification<Customer, string>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<string> ISpecification<Customer, string>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }
}
