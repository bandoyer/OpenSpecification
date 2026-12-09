using OpenSpecification.Paging;
using System.Linq.Expressions;

namespace Tests.Evaluators;

[Collection("SharedCollection")]
public class IncludeEvaluatorTests(TestFactory factory) : IntegrationTest(factory)
{
    private static readonly IncludeEvaluator _evaluator = IncludeEvaluator.Instance;

    [Fact]
    public void QueriesMatch_GivenNoIncludeExpression()
    {
        var spec = new Specification<Store>();

        var actual = _evaluator
            .GetQuery(DbContext.Stores, spec)
            .ToQueryString();

        var expected = DbContext.Stores
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void QueriesMatch_GivenSingleIncludeExpression()
    {
        var spec = new Specification<Store>();
        spec.Query
            .Include(x => x.Products.Where(x => x.Id > 10));

        var actual = _evaluator
            .GetQuery(DbContext.Stores, spec)
            .ToQueryString();

        var expected = DbContext.Stores
            .Include(x => x.Products.Where(x => x.Id > 10))
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void QueriesMatch_GivenIncludeExpressions()
    {
        var spec = new Specification<Store>();
        spec.Query
            .Include(x => x.Products.Where(x => x.Id > 10))
                .ThenInclude(x => x.Images)
            .Include(x => x.Company)
                .ThenInclude(x => x.Country);

        var actual = _evaluator
            .GetQuery(DbContext.Stores, spec)
            .ToQueryString();

        var expected = DbContext.Stores
            .Include(x => x.Products.Where(x => x.Id > 10))
                .ThenInclude(x => x.Images)
            .Include(x => x.Company)
                .ThenInclude(x => x.Country)
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void QueriesMatch_GivenInheritanceModel()
    {
        var spec = new Specification<Bar>();
        spec.Query
            .Include(x => x.BarChildren)
            .ThenInclude(x => (x as BarDerived)!.BarDerivedInfo);

        var actual = _evaluator
            .GetQuery(DbContext.Bars, spec)
            .ToQueryString();

        var expected = DbContext.Bars
            .Include(x => x.BarChildren)
            .ThenInclude(x => (x as BarDerived)!.BarDerivedInfo)
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void QueriesMatch_GivenThenIncludeWithVariousNavigationCollectionTypes()
    {
        var spec = new Specification<Foo>();
        spec.Query
            .Include(x => x.OuterNavigation)
                .ThenInclude(x => x.InnerNavigation)
                .ThenInclude(x => x.InnerNavigation2)
            .Include(x => x.OuterNavigation)
                .ThenInclude(x => x.ListNavigation)
                .ThenInclude(x => x.InnerNavigation2)
            .Include(x => x.OuterNavigation)
                .ThenInclude(x => x.IEnumerableNavigation)
                .ThenInclude(x => x.InnerNavigation2)
            .Include(x => x.OuterNavigation)
                .ThenInclude(x => x.IReadOnlyCollectionNavigation)
                .ThenInclude(x => x.InnerNavigation2)
            .Include(x => x.OuterNavigation)
                .ThenInclude(x => x.IReadOnlyListNavigation)
                .ThenInclude(x => x.InnerNavigation2)
            .Include(x => x.ListNavigation)
                .ThenInclude(x => x.ListNavigation2)
            .Include(x => x.IEnumerableNavigation)
                .ThenInclude(x => x.ListNavigation2)
            .Include(x => x.IReadOnlyCollectionNavigation)
                .ThenInclude(x => x.ListNavigation2)
            .Include(x => x.IReadOnlyListNavigation)
                .ThenInclude(x => x.ListNavigation2);

        var actual = _evaluator
            .GetQuery(DbContext.Foos, spec)
            .ToQueryString();

        var expected = DbContext.Foos
            .Include(x => x.OuterNavigation)
                .ThenInclude(x => x.InnerNavigation)
                .ThenInclude(x => x.InnerNavigation2)
            .Include(x => x.OuterNavigation)
                .ThenInclude(x => x.ListNavigation)
                .ThenInclude(x => x.InnerNavigation2)
            .Include(x => x.OuterNavigation)
                .ThenInclude(x => x.IEnumerableNavigation)
                .ThenInclude(x => x.InnerNavigation2)
            .Include(x => x.OuterNavigation)
                .ThenInclude(x => x.IReadOnlyCollectionNavigation)
                .ThenInclude(x => x.InnerNavigation2)
            .Include(x => x.OuterNavigation)
                .ThenInclude(x => x.IReadOnlyListNavigation)
                .ThenInclude(x => x.InnerNavigation2)
            .Include(x => x.ListNavigation)
                .ThenInclude(x => x.ListNavigation2)
            .Include(x => x.IEnumerableNavigation)
                .ThenInclude(x => x.ListNavigation2)
            .Include(x => x.IReadOnlyCollectionNavigation)
                .ThenInclude(x => x.ListNavigation2)
            .Include(x => x.IReadOnlyListNavigation)
                .ThenInclude(x => x.ListNavigation2)
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void DoesNotApplyRootInclude_GivenSingleThenIncludeOnSpecificationFastPath()
    {
        Expression<Func<Store, Company?>> company = x => x.Company;
        var spec = new Specification<Store>();
        spec.Add(IncludeExpressionInfo<Store>.ThenInclude(company));

        var action = () => _evaluator.GetQuery(DbContext.Stores, spec);

        action.Should().Throw<InvalidCastException>()
            .Where(ex => ex.GetType() == typeof(InvalidCastException))
            .WithMessage("*Specification 'Specification<Store>'*ThenInclude*");
    }

    [Fact]
    public void DoesNotApplyRootInclude_GivenSingleThenIncludeAfterEnumerableOnSpecificationFastPath()
    {
        Expression<Func<Product, List<ProductImage>?>> images = x => x.Images;
        var spec = new Specification<Store>();
        spec.Add(IncludeExpressionInfo<Store>.ThenIncludeAfterEnumerable(images));

        var action = () => _evaluator.GetQuery(DbContext.Stores, spec);

        action.Should().Throw<InvalidCastException>()
            .Where(ex => ex.GetType() == typeof(InvalidCastException))
            .WithMessage("*Specification 'Specification<Store>'*ThenIncludeAfterEnumerable*");
    }

    [Fact]
    public void ThrowsInvalidCastException_GivenMismatchedThenIncludeChain()
    {
        var spec = new Specification<Store>();
        spec.Add(IncludeExpressionInfo<Store>.Include(x => x.Company));
        spec.Add(IncludeExpressionInfo<Store>.ThenIncludeAfterEnumerable((Product x) => x.Images));

        var action = () => _evaluator.GetQuery(DbContext.Stores, spec);

        action.Should().Throw<InvalidCastException>()
            .Where(ex => ex.GetType() == typeof(InvalidCastException))
            .WithMessage("*Specification 'Specification<Store>'*ThenIncludeAfterEnumerable*Product*");
    }

    [Fact]
    public void ThrowsActionableInvalidCastExceptionNamingSpecification_GivenMalformedIncludeChains()
    {
        var namedOrphan = new NamedOrphanThenIncludeSpec();
        var namedMismatched = new NamedMismatchedIncludeSpec();
        var customOrphan = new CustomOrphanIncludeStoreSpec();

        FluentActions.Invoking(() => _evaluator.GetQuery(DbContext.Stores, namedOrphan))
            .Should().Throw<InvalidCastException>()
            .Where(ex => ex.GetType() == typeof(InvalidCastException))
            .WithMessage("*Specification 'NamedOrphanThenIncludeSpec'*ThenInclude*Company*");

        FluentActions.Invoking(() => _evaluator.GetQuery(DbContext.Stores, namedMismatched))
            .Should().Throw<InvalidCastException>()
            .Where(ex => ex.GetType() == typeof(InvalidCastException))
            .WithMessage("*Specification 'NamedMismatchedIncludeSpec'*ThenIncludeAfterEnumerable*Product*");

        FluentActions.Invoking(() => _evaluator.GetQuery(DbContext.Stores, customOrphan))
            .Should().Throw<InvalidCastException>()
            .Where(ex => ex.GetType() == typeof(InvalidCastException))
            .WithMessage("*Specification 'CustomOrphanIncludeStoreSpec'*ThenInclude*Company*");
    }

    private sealed class NamedOrphanThenIncludeSpec : Specification<Store>
    {
        public NamedOrphanThenIncludeSpec()
            => Add(IncludeExpressionInfo<Store>.ThenInclude((Company c) => c.Country));
    }

    private sealed class NamedMismatchedIncludeSpec : Specification<Store>
    {
        public NamedMismatchedIncludeSpec()
        {
            Add(IncludeExpressionInfo<Store>.Include(x => x.Company));
            Add(IncludeExpressionInfo<Store>.ThenIncludeAfterEnumerable((Product p) => p.Images));
        }
    }

    private sealed class CustomOrphanIncludeStoreSpec : ISpecification<Store>
    {
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Store>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Store>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<Store>> IncludeExpressions { get; } =
        [
            IncludeExpressionInfo<Store>.ThenInclude((Company c) => c.Country),
        ];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Store>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => -1;
        public Func<IEnumerable<Store>, IEnumerable<Store>>? PostProcessingAction => null;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<Store> Evaluate(IEnumerable<Store> entities) => entities;
        public bool IsSatisfiedBy(Store entity) => true;
        public bool IsDistinct => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public PagedResult<Store> EvaluatePaged(IEnumerable<Store> entities, IPagingFilter filter) => throw new NotImplementedException();
        public PagedResult<Store> EvaluatePaged(IEnumerable<Store> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    [Fact]
    public void QueriesMatch_GivenCustomISpecificationWithTypedIncludeFactories()
    {
        var spec = new CustomIncludeStoreSpec();

        var actual = _evaluator
            .GetQuery(DbContext.Stores, spec)
            .ToQueryString();

        var expected = DbContext.Stores
            .Include(x => x.Products.Where(p => p.Id > 10))
                .ThenInclude(p => p.Images)
            .Include(x => x.Company)
                .ThenInclude(c => c!.Country)
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void IncludeEvaluator_InstanceIsReadOnlyStaticProperty()
    {
        var prop = typeof(IncludeEvaluator).GetProperty(
            nameof(IncludeEvaluator.Instance),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        var field = typeof(IncludeEvaluator).GetField(
            nameof(IncludeEvaluator.Instance),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);

        prop.Should().NotBeNull();
        prop!.CanRead.Should().BeTrue();
        prop.CanWrite.Should().BeFalse();
        field.Should().BeNull();
        IncludeEvaluator.Instance.Should().NotBeNull();
    }

    [Fact]
    public void IncludeEvaluator_HasNoReflectionOrDelegateCacheFields()
    {
        var fields = typeof(IncludeEvaluator).GetFields(
            System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Static
            | System.Reflection.BindingFlags.Instance);

        fields.Should().NotContain(f =>
            f.FieldType == typeof(System.Reflection.MethodInfo)
            || (f.FieldType.IsGenericType
                && f.FieldType.GetGenericTypeDefinition() == typeof(System.Collections.Concurrent.ConcurrentDictionary<,>)));
    }

    private sealed class CustomIncludeStoreSpec : ISpecification<Store>
    {
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Store>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Store>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<Store>> IncludeExpressions { get; } =
        [
            IncludeExpressionInfo<Store>.Include(x => x.Products.Where(p => p.Id > 10)),
            IncludeExpressionInfo<Store>.ThenIncludeAfterEnumerable((Product p) => p.Images),
            IncludeExpressionInfo<Store>.Include(x => x.Company),
            IncludeExpressionInfo<Store>.ThenInclude((Company? c) => c!.Country),
        ];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Store>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => -1;
        public Func<IEnumerable<Store>, IEnumerable<Store>>? PostProcessingAction => null;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<Store> Evaluate(IEnumerable<Store> entities) => entities;
        public bool IsSatisfiedBy(Store entity) => true;
        public bool IsDistinct => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public PagedResult<Store> EvaluatePaged(IEnumerable<Store> entities, IPagingFilter filter) => throw new NotImplementedException();
        public PagedResult<Store> EvaluatePaged(IEnumerable<Store> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }
}
