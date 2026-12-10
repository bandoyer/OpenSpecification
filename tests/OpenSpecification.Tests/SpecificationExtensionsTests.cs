namespace Tests;

public class SpecificationExtensionsTests
{
    private record Address(int Id, string Street);
    private record Person(int Id, string Name, List<string> Names, Address Address);

    [Fact]
    public void WithProjectionOf_ReturnsCopyWithProjection()
    {
        var spec = new Specification<Person>();
        spec.Items.Add("test", "test");
        spec.Query
            .Where(x => x.Name == "test")
            .Include(x => x.Address)
            .Include("Address")
            .OrderBy(x => x.Id)
            .Search(x => x.Name, "test")
            .Take(2)
            .Skip(3)
            .IgnoreQueryFilters()
            .IgnoreQueryFilters("SoftDelete", "MultiTenant")
            .AsSplitQuery()
            .AsNoTracking()
            .TagWith("testQuery1")
            .PostProcessingAction(x => x.Where(x => x.Id > 0));

        var projectionSpec = new Specification<Person, string>();
        projectionSpec.Query.Select(x => x.Name);
        projectionSpec.Query.SelectMany(x => x.Names);
        projectionSpec.Query.PostProcessingAction(x => x.Select(x => x + "A"));

        var newSpec = spec.WithProjectionOf(projectionSpec);

        newSpec.Items.Should().NotBeSameAs(spec.Items);
        newSpec.Items.Should().BeEquivalentTo(spec.Items);

        newSpec.WhereExpressions.Should().NotBeSameAs(spec.WhereExpressions);
        newSpec.WhereExpressions.Should().Equal(spec.WhereExpressions);

        newSpec.IncludeExpressions.Should().NotBeSameAs(spec.IncludeExpressions);
        newSpec.IncludeExpressions.Should().Equal(spec.IncludeExpressions);

        newSpec.IncludeStrings.Should().NotBeSameAs(spec.IncludeStrings);
        newSpec.IncludeStrings.Should().Equal(spec.IncludeStrings);

        newSpec.OrderExpressions.Should().NotBeSameAs(spec.OrderExpressions);
        newSpec.OrderExpressions.Should().Equal(spec.OrderExpressions);

        newSpec.SearchCriterias.Should().NotBeSameAs(spec.SearchCriterias);
        newSpec.SearchCriterias.Should().Equal(spec.SearchCriterias);

        newSpec.QueryTags.Should().NotBeSameAs(spec.QueryTags);
        newSpec.QueryTags.Should().Equal(spec.QueryTags);

        newSpec.Take.Should().Be(spec.Take);
        newSpec.Skip.Should().Be(spec.Skip);
        newSpec.IgnoreQueryFilters.Should().Be(spec.IgnoreQueryFilters);
        newSpec.IgnoredQueryFilters.Should().NotBeSameAs(spec.IgnoredQueryFilters);
        newSpec.IgnoredQueryFilters.Should().Equal(spec.IgnoredQueryFilters);
        newSpec.IgnoreAutoIncludes.Should().Be(spec.IgnoreAutoIncludes);
        newSpec.AsSplitQuery.Should().Be(spec.AsSplitQuery);
        newSpec.AsNoTracking.Should().Be(spec.AsNoTracking);
        newSpec.AsNoTrackingWithIdentityResolution.Should().Be(spec.AsNoTrackingWithIdentityResolution);
        newSpec.AsTracking.Should().Be(spec.AsTracking);

        newSpec.PostProcessingAction.Should().BeSameAs(projectionSpec.PostProcessingAction);
        ((Specification<Person>)newSpec).PostProcessingAction.Should().BeSameAs(spec.PostProcessingAction);
    }

    [Fact]
    public void WithProjectionOf_ReturnsCopyWithProjection_GivenSpecWithMultipleTags()
    {
        var spec = new Specification<Person>();
        spec.Query
            .TagWith("testQuery1")
            .TagWith("testQuery2");

        var projectionSpec = new Specification<Person, string>();
        projectionSpec.Query.Select(x => x.Name);
        projectionSpec.Query.SelectMany(x => x.Names);

        var newSpec = spec.WithProjectionOf(projectionSpec);

        newSpec.QueryTags.Should().NotBeSameAs(spec.QueryTags);
        newSpec.QueryTags.Should().Equal(spec.QueryTags);
    }

    [Fact]
    public void WithProjectionOf_SetsIsDistinctFromProjectionSpec()
    {
        var distinctSource = new Specification<Person>();
        distinctSource.Query.Distinct();

        var nonDistinctSource = new Specification<Person>();

        var distinctProjection = new Specification<Person, string>();
        distinctProjection.Query.Distinct().Select(x => x.Name);

        var nonDistinctProjection = new Specification<Person, string>();
        nonDistinctProjection.Query.Select(x => x.Name);

        nonDistinctSource.WithProjectionOf(distinctProjection).IsDistinct.Should().BeTrue();
        distinctSource.WithProjectionOf(nonDistinctProjection).IsDistinct.Should().BeFalse();
        distinctSource.WithProjectionOf(distinctProjection).IsDistinct.Should().BeTrue();
        nonDistinctSource.WithProjectionOf(nonDistinctProjection).IsDistinct.Should().BeFalse();
    }

    [Fact]
    public void WithProjectionOf_CopiesAndIsolatesIgnoredQueryFiltersFromSource()
    {
        var source = new Specification<Person>();
        source.Query.IgnoreQueryFilters("SoftDelete");

        var projection = new Specification<Person, string>();
        projection.Query.Select(x => x.Name);

        var combined = source.WithProjectionOf(projection);
        combined.Query.IgnoreQueryFilters("MultiTenant");

        source.IgnoredQueryFilters.Should().Equal("SoftDelete");
        combined.IgnoredQueryFilters.Should().Equal("SoftDelete", "MultiTenant");
    }

    [Fact]
    public void WithProjectionOf_ThrowsArgumentNullException_GivenNullSourceOrProjectionSpec()
    {
        Specification<Person> nullSource = null!;
        Specification<Person, string> nullProjection = null!;
        var validSource = new Specification<Person>();
        var validProjection = new Specification<Person, string>();
        validProjection.Query.Select(x => x.Name);

        FluentActions.Invoking(() => nullSource.WithProjectionOf(validProjection))
            .Should().Throw<ArgumentNullException>().WithParameterName("source");
        FluentActions.Invoking(() => validSource.WithProjectionOf(nullProjection))
            .Should().Throw<ArgumentNullException>().WithParameterName("projectionSpec");
    }

    [Fact]
    public void WithProjectionOf_CopiesAndIsolatesPostProjectionPaging_AndRejectsConflictingEntityPagingOnEvaluate()
    {
        List<Person> people =
        [
            new(1, "A", ["a1", "a2", "a3"], new(1, "S1")),
            new(2, "B", ["b1", "b2"], new(2, "S2")),
        ];

        var source = new Specification<Person>();
        source.Query.Where(x => x.Id > 0);

        var projection = new Specification<Person, string>();
        projection.Query.SelectMany(x => x.Names).Skip(1).Take(2);

        var combined = source.WithProjectionOf(projection);
        combined.Skip.Should().Be(-1);
        combined.Take.Should().Be(-1);
        combined.ResultSkip.Should().Be(1);
        combined.ResultTake.Should().Be(2);
        combined.Evaluate(people).Should().Equal("a2", "a3");

        // Duplicate-guard state copied from projectionSpec
        FluentActions.Invoking(() => combined.Query.Select(x => x.Name).Skip(5)).Should().Throw<DuplicateSkipException>();
        FluentActions.Invoking(() => combined.Query.Select(x => x.Name).Take(5)).Should().Throw<DuplicateTakeException>();

        // Isolated from later mutations on projectionSpec
        var partialProj = new Specification<Person, string>();
        partialProj.Query.Select(x => x.Name);
        var isolated = source.WithProjectionOf(partialProj);
        partialProj.Query.Select(x => x.Name).Skip(1).Take(1);
        isolated.ResultSkip.Should().Be(-1);
        isolated.ResultTake.Should().Be(-1);

        // Source entity paging + projection post-projection paging fails fast on evaluation
        var pagedSource = new Specification<Person>();
        pagedSource.Query.Take(1);
        var conflicting = pagedSource.WithProjectionOf(projection);
        FluentActions.Invoking(() => conflicting.Evaluate(people).ToList())
            .Should().Throw<NotSupportedException>()
            .WithMessage("*combines entity Skip or Take with post-projection Skip or Take*");
    }

    private sealed class ReimplementedResultPagingSpec : Specification<Person, string>, ISpecification<Person, string>
    {
        public ReimplementedResultPagingSpec() => Query.Select(x => x.Name);

        int ISpecification<Person, string>.ResultSkip => 1;
        int ISpecification<Person, string>.ResultTake => 0;
    }

    [Fact]
    public void WithProjectionOf_CopiesExplicitlyReimplementedResultSkipAndResultTake()
    {
        List<Person> people =
        [
            new(1, "A", ["a1"], new(1, "S1")),
            new(2, "B", ["b1"], new(2, "S2")),
        ];

        var projection = new ReimplementedResultPagingSpec();
        var composed = new Specification<Person>().WithProjectionOf(projection);

        composed.ResultSkip.Should().Be(1);
        composed.ResultTake.Should().Be(0);
        composed.Evaluate(people).Should().BeEmpty();
        FluentActions.Invoking(() => composed.Query.Select(x => x.Name).Skip(2)).Should().Throw<DuplicateSkipException>();
        FluentActions.Invoking(() => composed.Query.Select(x => x.Name).Take(2)).Should().Throw<DuplicateTakeException>();
    }

    [Fact]
    public void WithProjectionOf_HonorsExplicitISpecificationReimplementations_OnSourceAndProjectionSpec()
    {
        List<Person> people =
        [
            new(1, "Alice", ["a1"], new(1, "S1")),
            new(2, "Bob", ["b1"], new(2, "S2")),
            new(3, "Cara", ["c1"], new(3, "S3")),
        ];

        var source = new ReimplementedFullSourceSpec();
        var projection = new ReimplementedFullProjectionSpec();
        var composed = source.WithProjectionOf(projection);

        composed.WhereExpressions.Should().ContainSingle();
        composed.SearchCriterias.Should().ContainSingle();
        composed.OrderExpressions.Should().BeEmpty();
        composed.IncludeExpressions.Should().ContainSingle();
        composed.IncludeStrings.Should().Equal("Address");
        composed.QueryTags.Should().Equal("reimpl-tag");
        composed.IgnoredQueryFilters.Should().Equal("SoftDelete");
        composed.AsNoTracking.Should().BeTrue();
        composed.AsSplitQuery.Should().BeTrue();
        composed.IgnoreQueryFilters.Should().BeTrue();
        composed.IgnoreAutoIncludes.Should().BeTrue();
        composed.Items.Should().ContainKey("tenant").WhoseValue.Should().Be("eu");
        composed.Items.Should().NotBeSameAs(((ISpecification<Person>)source).Items);
        composed.IsDistinct.Should().BeTrue();
        composed.ResultOrderExpressions.Should().ContainSingle();
        composed.ResultSkip.Should().Be(0);
        composed.ResultTake.Should().Be(1);
        composed.Evaluate(people).Should().Equal("CAR!");

        // Explicit Skip => -1 overriding base Query.Skip(5) must clear Skip and not emit Skip(-1) in Describe().
        var clearedSource = new ReimplementedClearedSkipSourceSpec();
        var plainProj = new Specification<Person, string>();
        plainProj.Query.Select(p => p.Name);
        var clearedComposed = clearedSource.WithProjectionOf(plainProj);
        clearedComposed.Skip.Should().Be(-1);
        clearedComposed.Describe().Should().Be("Specification<Person, String>: Select");
        clearedComposed.Query.Skip(1);
        clearedComposed.Skip.Should().Be(1);

        // Explicit null collection re-implementations must not throw during WithProjectionOf.
        var nullSource = new ReimplementedNullCollectionsSourceSpec();
        var nullComposed = nullSource.WithProjectionOf(plainProj);
        nullComposed.WhereExpressions.Should().BeEmpty();
        nullComposed.SearchCriterias.Should().BeEmpty();
        nullComposed.QueryTags.Should().BeEmpty();
        nullComposed.IgnoredQueryFilters.Should().BeEmpty();
        nullComposed.HasItems.Should().BeFalse();

        // Explicit Items dictionary with a custom comparer preserves its comparer across single and chained compositions.
        var caseInsensitiveSource = new ReimplementedCaseInsensitiveItemsSourceSpec();
        var firstComposed = caseInsensitiveSource.WithProjectionOf(plainProj);
        firstComposed.TryGetItem("tenant", out var tenantValue).Should().BeTrue();
        tenantValue.Should().Be("eu");
        firstComposed.Items.Comparer.Should().Be(StringComparer.OrdinalIgnoreCase);

        var secondProj = new Specification<Person, int>();
        secondProj.Query.Select(p => p.Id);
        var secondComposed = firstComposed.WithProjectionOf(secondProj);
        secondComposed.TryGetItem("tenant", out var chainedTenantValue).Should().BeTrue();
        chainedTenantValue.Should().Be("eu");
        secondComposed.Items.Comparer.Should().Be(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class ReimplementedCaseInsensitiveItemsSourceSpec : Specification<Person>, ISpecification<Person>
    {
        Dictionary<string, object> ISpecification<Person>.Items { get; } =
            new(StringComparer.OrdinalIgnoreCase) { ["Tenant"] = "eu" };
    }

    private sealed class ReimplementedFullSourceSpec : Specification<Person>, ISpecification<Person>
    {
        private readonly Dictionary<string, object> _items = new() { ["tenant"] = "eu" };
        IEnumerable<WhereExpressionInfo<Person>> ISpecification<Person>.WhereExpressions => [new(p => p.Id >= 2)];
        IEnumerable<SearchExpressionInfo<Person>> ISpecification<Person>.SearchCriterias => [new(p => p.Name, "%a%")];
        IEnumerable<IncludeExpressionInfo<Person>> ISpecification<Person>.IncludeExpressions => [IncludeExpressionInfo<Person>.Include(p => p.Address)];
        IEnumerable<string> ISpecification<Person>.IncludeStrings => ["Address"];
        IEnumerable<string> ISpecification<Person>.QueryTags => ["reimpl-tag"];
        IEnumerable<string> ISpecification<Person>.IgnoredQueryFilters => ["SoftDelete"];
        bool ISpecification<Person>.AsNoTracking => true;
        bool ISpecification<Person>.AsSplitQuery => true;
        bool ISpecification<Person>.IgnoreQueryFilters => true;
        bool ISpecification<Person>.IgnoreAutoIncludes => true;
        Dictionary<string, object> ISpecification<Person>.Items => _items;
    }

    private sealed class ReimplementedFullProjectionSpec : Specification<Person, string>, ISpecification<Person, string>
    {
        Expression<Func<Person, string>>? ISpecification<Person, string>.Selector => p => p.Name.Substring(0, 3).ToUpperInvariant();
        bool ISpecification<Person>.IsDistinct => true;
        IEnumerable<OrderExpressionInfo<string>> ISpecification<Person, string>.ResultOrderExpressions => [OrderExpressionInfo<string>.Create(s => s, OrderTypeEnum.OrderByDescending)];
        int ISpecification<Person, string>.ResultSkip => 0;
        int ISpecification<Person, string>.ResultTake => 1;
        Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Person, string>.PostProcessingAction => xs => xs.Select(x => x + "!");
    }

    private sealed class ReimplementedClearedSkipSourceSpec : Specification<Person>, ISpecification<Person>
    {
        public ReimplementedClearedSkipSourceSpec() => Query.Skip(5);
        int ISpecification<Person>.Skip => -1;
    }

    private sealed class ReimplementedNullCollectionsSourceSpec : Specification<Person>, ISpecification<Person>
    {
        IEnumerable<WhereExpressionInfo<Person>> ISpecification<Person>.WhereExpressions => null!;
        IEnumerable<SearchExpressionInfo<Person>> ISpecification<Person>.SearchCriterias => null!;
        IEnumerable<OrderExpressionInfo<Person>> ISpecification<Person>.OrderExpressions => null!;
        IEnumerable<IncludeExpressionInfo<Person>> ISpecification<Person>.IncludeExpressions => null!;
        IEnumerable<string> ISpecification<Person>.IncludeStrings => null!;
        IEnumerable<string> ISpecification<Person>.QueryTags => null!;
        IEnumerable<string> ISpecification<Person>.IgnoredQueryFilters => null!;
        Dictionary<string, object> ISpecification<Person>.Items => null!;
    }
}
