using OpenSpecification.Paging;
namespace Tests.Evaluators;

[Collection("SharedCollection")]
public class IgnoreQueryFiltersEvaluatorTests(TestFactory factory) : IntegrationTest(factory)
{
    private static readonly IgnoreQueryFiltersEvaluator _evaluator = IgnoreQueryFiltersEvaluator.Instance;

    [Fact]
    public void QueriesMatch_GivenIgnoreQueryFilters()
    {
        var spec = new Specification<Country>();
        spec.Query.IgnoreQueryFilters();

        var actual = _evaluator.GetQuery(DbContext.Countries, spec)
            .ToQueryString();

        var expected = DbContext.Countries
            .IgnoreQueryFilters()
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void Applies_GivenIgnoreQueryFilters()
    {
        var spec = new Specification<Country>();
        spec.Query.IgnoreQueryFilters();

        var actual = _evaluator.GetQuery(DbContext.Countries, spec)
            .Expression
            .ToString();

        var expected = DbContext.Countries
            .IgnoreQueryFilters()
            .Expression
            .ToString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void QueriesMatch_GivenSingleNamedFilterKey()
    {
        using var namedContext = CreateNamedFiltersContext();

        var spec = new Specification<FilteredEntity>();
        spec.Query.IgnoreQueryFilters("SoftDelete");

        var actual = _evaluator.GetQuery(namedContext.Entities, spec)
            .ToQueryString();

        var expected = namedContext.Entities
            .IgnoreQueryFilters(["SoftDelete"])
            .ToQueryString();

        actual.Should().Be(expected);
        actual.Should().Contain("WHERE [e].[TenantId] = 1");
        actual.Should().NotContain("[e].[IsDeleted] =");
    }

    [Fact]
    public void Applies_GivenSingleNamedFilterKey()
    {
        using var namedContext = CreateNamedFiltersContext();

        var spec = new Specification<FilteredEntity>();
        spec.Query.IgnoreQueryFilters("SoftDelete");

        var actual = _evaluator.GetQuery(namedContext.Entities, spec)
            .Expression
            .ToString();

        var expected = namedContext.Entities
            .IgnoreQueryFilters(new[] { "SoftDelete" })
            .Expression
            .ToString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void QueriesMatch_GivenMultipleAndChainedNamedFilterKeys()
    {
        using var namedContext = CreateNamedFiltersContext();

        var multiSpec = new Specification<FilteredEntity>();
        multiSpec.Query.IgnoreQueryFilters("SoftDelete", "MultiTenant");

        var chainedSpec = new Specification<FilteredEntity>();
        chainedSpec.Query
            .IgnoreQueryFilters("SoftDelete")
            .IgnoreQueryFilters("MultiTenant");

        var expected = namedContext.Entities
            .IgnoreQueryFilters(["SoftDelete", "MultiTenant"])
            .ToQueryString();

        _evaluator.GetQuery(namedContext.Entities, multiSpec).ToQueryString().Should().Be(expected);
        _evaluator.GetQuery(namedContext.Entities, chainedSpec).ToQueryString().Should().Be(expected);
        expected.Should().NotContain("WHERE");
    }

    [Fact]
    public void ParameterlessIgnoreQueryFilters_TakesPrecedenceOverNamedKeysInEitherOrder()
    {
        using var namedContext = CreateNamedFiltersContext();

        var namedThenAll = new Specification<FilteredEntity>();
        namedThenAll.Query.IgnoreQueryFilters("SoftDelete").IgnoreQueryFilters();

        var allThenNamed = new Specification<FilteredEntity>();
        allThenNamed.Query.IgnoreQueryFilters().IgnoreQueryFilters("SoftDelete");

        var expected = namedContext.Entities
            .IgnoreQueryFilters()
            .ToQueryString();

        _evaluator.GetQuery(namedContext.Entities, namedThenAll).ToQueryString().Should().Be(expected);
        _evaluator.GetQuery(namedContext.Entities, allThenNamed).ToQueryString().Should().Be(expected);
    }

    [Fact]
    public void KeepsFiltersActive_GivenEmptyNamedKeysFalseConditionUnknownOrWrongCaseKey()
    {
        using var namedContext = CreateNamedFiltersContext();
        var expected = namedContext.Entities.ToQueryString();

        var emptySpec = new Specification<FilteredEntity>();
        emptySpec.Query.IgnoreQueryFilters(Array.Empty<string>());

        var falseCondSpec = new Specification<FilteredEntity>();
        falseCondSpec.Query.IgnoreQueryFilters(false, "SoftDelete");

        var unknownKeySpec = new Specification<FilteredEntity>();
        unknownKeySpec.Query.IgnoreQueryFilters("NonExistent");

        var wrongCaseSpec = new Specification<FilteredEntity>();
        wrongCaseSpec.Query.IgnoreQueryFilters("softdelete");

        _evaluator.GetQuery(namedContext.Entities, emptySpec).ToQueryString().Should().Be(expected);
        _evaluator.GetQuery(namedContext.Entities, falseCondSpec).ToQueryString().Should().Be(expected);
        _evaluator.GetQuery(namedContext.Entities, unknownKeySpec).ToQueryString().Should().Be(expected);
        _evaluator.GetQuery(namedContext.Entities, wrongCaseSpec).ToQueryString().Should().Be(expected);
    }

    [Fact]
    public void KeepsUnnamedQueryFilterActive_GivenNamedFilterKey()
    {
        var spec = new Specification<Country>();
        spec.Query.IgnoreQueryFilters("SoftDelete");

        var actual = _evaluator.GetQuery(DbContext.Countries, spec).ToQueryString();
        var expected = DbContext.Countries.ToQueryString();

        actual.Should().Be(expected);
        actual.Should().Contain("IsDeleted");
    }

    [Fact]
    public void AppliesCustomIgnoredQueryFilters_AndHandlesPlainOrEmptyCustomSpecs()
    {
        using var namedContext = CreateNamedFiltersContext();

        var customNamed = new CustomNamedSpec(["SoftDelete"]);
        var expected = namedContext.Entities.IgnoreQueryFilters(["SoftDelete"]).ToQueryString();
        _evaluator.GetQuery(namedContext.Entities, customNamed).ToQueryString().Should().Be(expected);

        var customNullCollection = new CustomNamedSpec(null!);
        var customEmpty = new CustomNamedSpec([]);
        var plainCustom = new PlainCustomSpec();
        var defaultSql = namedContext.Entities.ToQueryString();

        _evaluator.GetQuery(namedContext.Entities, customNullCollection).ToQueryString().Should().Be(defaultSql);
        _evaluator.GetQuery(namedContext.Entities, customEmpty).ToQueryString().Should().Be(defaultSql);
        _evaluator.GetQuery(namedContext.Entities, plainCustom).ToQueryString().Should().Be(defaultSql);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ThrowsArgumentException_GivenCustomIgnoredQueryFiltersWithInvalidKey(string? badKey)
    {
        using var namedContext = CreateNamedFiltersContext();
        var custom = new CustomNamedSpec(["SoftDelete", badKey!]);

        Action act = () => _evaluator.GetQuery(namedContext.Entities, custom);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void AppliesDerivedSpecification_WithExplicitIgnoredQueryFiltersImplementation()
    {
        using var namedContext = CreateNamedFiltersContext();
        var derived = new DerivedExplicitNamedSpec(["SoftDelete"]);

        var actual = _evaluator.GetQuery(namedContext.Entities, derived).ToQueryString();
        var expected = namedContext.Entities.IgnoreQueryFilters(["SoftDelete"]).ToQueryString();

        actual.Should().Be(expected);
        actual.Should().Contain("WHERE [e].[TenantId] = 1");
        actual.Should().NotContain("[e].[IsDeleted] =");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ThrowsArgumentException_GivenDerivedSpecificationWithExplicitInvalidKey(string? badKey)
    {
        using var namedContext = CreateNamedFiltersContext();
        var derived = new DerivedExplicitNamedSpec(["SoftDelete", badKey!]);

        Action act = () => _evaluator.GetQuery(namedContext.Entities, derived);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void AppliesDerivedSpecification_WithBaseFilterAndExplicitIgnoredQueryFiltersImplementation()
    {
        using var namedContext = CreateNamedFiltersContext();
        var derived = new DerivedWithBaseAndExplicitNamedSpec(["MultiTenant"]);

        var actual = _evaluator.GetQuery(namedContext.Entities, derived).ToQueryString();
        var expected = namedContext.Entities.IgnoreQueryFilters(["MultiTenant"]).ToQueryString();

        actual.Should().Be(expected);
        actual.Should().Contain("[e].[IsDeleted] =");
        actual.Should().NotContain("[e].[TenantId] = 1");
    }

    [Fact]
    public void AppliesCustomListAndDeferredIgnoredQueryFilters_AndValidatesInvalidKeys()
    {
        using var namedContext = CreateNamedFiltersContext();
        var expected = namedContext.Entities.IgnoreQueryFilters(["SoftDelete", "MultiTenant"]).ToQueryString();

        var listSpec = new CustomNamedSpec(new List<string> { "SoftDelete", "MultiTenant" });
        var deferredSpec = new CustomNamedSpec(YieldKeys());

        _evaluator.GetQuery(namedContext.Entities, listSpec).ToQueryString().Should().Be(expected);
        _evaluator.GetQuery(namedContext.Entities, deferredSpec).ToQueryString().Should().Be(expected);

        var badListSpec = new CustomNamedSpec(new List<string> { "SoftDelete", " " });
        FluentActions.Invoking(() => _evaluator.GetQuery(namedContext.Entities, badListSpec))
            .Should().Throw<ArgumentException>().WithParameterName("specification");

        var listSubtypeSpec = new DerivedExplicitNamedSpec(new WhitespaceEnumeratorList { "SoftDelete" });
        FluentActions.Invoking(() => _evaluator.GetQuery(namedContext.Entities, listSubtypeSpec))
            .Should().Throw<ArgumentException>().WithParameterName("specification");

        static IEnumerable<string> YieldKeys()
        {
            yield return "SoftDelete";
            yield return "MultiTenant";
        }
    }

    [Fact]
    public void NamedSubclass_UsesOwnFastPath_ForZeroOneAndMultipleNamedFilterKeys_AndHonorsConditionalBaseDelegation()
    {
        using var namedContext = CreateNamedFiltersContext();

        var emptyNamed = new EmptyNamedFilterSpec();
        var oneNamed = new SingleNamedFilterSpec();
        var twoNamed = new MultiNamedFilterSpec();

        _evaluator.GetQuery(namedContext.Entities, emptyNamed).ToQueryString()
            .Should().Be(namedContext.Entities.ToQueryString());
        _evaluator.GetQuery(namedContext.Entities, oneNamed).ToQueryString()
            .Should().Be(namedContext.Entities.IgnoreQueryFilters(["SoftDelete"]).ToQueryString());
        _evaluator.GetQuery(namedContext.Entities, twoNamed).ToQueryString()
            .Should().Be(namedContext.Entities.IgnoreQueryFilters(["SoftDelete", "MultiTenant"]).ToQueryString());

        // Single-filter repeated calls reuse cached array on OneOrMany without re-allocating.
        var cachedRef = oneNamed.IgnoredQueryFilters;
        ReferenceEquals(cachedRef, oneNamed.IgnoredQueryFilters).Should().BeTrue();

        // Conditional delegation to base.IgnoredQueryFilters must NOT falsely cache Own.
        var conditional = new ConditionalBaseIgnoredFilterSpec { UseCustom = false };
        _evaluator.GetQuery(namedContext.Entities, conditional).ToQueryString()
            .Should().Be(namedContext.Entities.IgnoreQueryFilters(["SoftDelete"]).ToQueryString());
        conditional.UseCustom = true;
        FluentActions.Invoking(() => _evaluator.GetQuery(namedContext.Entities, conditional))
            .Should().Throw<ArgumentException>().WithParameterName("specification");
    }

    private sealed class EmptyNamedFilterSpec : Specification<FilteredEntity>;

    private sealed class SingleNamedFilterSpec : Specification<FilteredEntity>
    {
        public SingleNamedFilterSpec() => Query.IgnoreQueryFilters("SoftDelete");
    }

    private sealed class MultiNamedFilterSpec : Specification<FilteredEntity>
    {
        public MultiNamedFilterSpec() => Query.IgnoreQueryFilters("SoftDelete", "MultiTenant");
    }

    private sealed class ConditionalBaseIgnoredFilterSpec : Specification<FilteredEntity>, ISpecification<FilteredEntity>
    {
        public bool UseCustom { get; set; }

        public ConditionalBaseIgnoredFilterSpec() => Query.IgnoreQueryFilters("SoftDelete");

        IEnumerable<string> ISpecification<FilteredEntity>.IgnoredQueryFilters
            => UseCustom ? ["SoftDelete", "   "] : base.IgnoredQueryFilters;
    }

    private NamedFiltersTestDbContext CreateNamedFiltersContext()
    {
        var options = new DbContextOptionsBuilder<NamedFiltersTestDbContext>()
            .UseSqlServer(DbContext.Database.GetConnectionString())
            .Options;
        return new NamedFiltersTestDbContext(options);
    }

    private sealed class FilteredEntity
    {
        public int Id { get; set; }
        public bool IsDeleted { get; set; }
        public int TenantId { get; set; }
    }

    private sealed class NamedFiltersTestDbContext(DbContextOptions<NamedFiltersTestDbContext> options) : DbContext(options)
    {
        public DbSet<FilteredEntity> Entities => Set<FilteredEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<FilteredEntity>()
                .HasQueryFilter("SoftDelete", x => !x.IsDeleted)
                .HasQueryFilter("MultiTenant", x => x.TenantId == 1);
        }
    }

    private class PlainCustomSpec : ISpecification<FilteredEntity>
    {
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<FilteredEntity>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<FilteredEntity>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<FilteredEntity>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<FilteredEntity>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => -1;
        public Func<IEnumerable<FilteredEntity>, IEnumerable<FilteredEntity>>? PostProcessingAction => null;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<FilteredEntity> Evaluate(IEnumerable<FilteredEntity> entities) => entities;
        public bool IsSatisfiedBy(FilteredEntity entity) => true;
        public bool IsDistinct => false;
        public virtual IEnumerable<string> IgnoredQueryFilters => [];
        public PagedResult<FilteredEntity> EvaluatePaged(IEnumerable<FilteredEntity> entities, IPagingFilter filter) => throw new NotImplementedException();
        public PagedResult<FilteredEntity> EvaluatePaged(IEnumerable<FilteredEntity> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class CustomNamedSpec(IEnumerable<string> keys) : PlainCustomSpec
    {
        public override IEnumerable<string> IgnoredQueryFilters => keys;
    }

    private sealed class DerivedExplicitNamedSpec(IEnumerable<string> keys) : Specification<FilteredEntity>, ISpecification<FilteredEntity>
    {
        IEnumerable<string> ISpecification<FilteredEntity>.IgnoredQueryFilters => keys;
    }

    private sealed class DerivedWithBaseAndExplicitNamedSpec : Specification<FilteredEntity>, ISpecification<FilteredEntity>
    {
        private readonly IEnumerable<string> _keys;

        public DerivedWithBaseAndExplicitNamedSpec(IEnumerable<string> keys)
        {
            _keys = keys;
            Query.IgnoreQueryFilters("SoftDelete");
        }

        IEnumerable<string> ISpecification<FilteredEntity>.IgnoredQueryFilters => _keys;
    }

    private sealed class WhitespaceEnumeratorList : List<string>, IEnumerable<string>
    {
        IEnumerator<string> IEnumerable<string>.GetEnumerator()
        {
            yield return " ";
        }
    }
}
