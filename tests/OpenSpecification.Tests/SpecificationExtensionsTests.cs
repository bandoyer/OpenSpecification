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

    [Fact]
    public void WithProjectionOf_PreservesZeroPagingAndDuplicateGuardsAtEachStage()
    {
        var source = Specification.For<Person>(q => q.Skip(0).Take(0));
        var names = Specification.For<Person, string>(q => q.Select(x => x.Name));
        var entityPage = source.WithProjectionOf(names);

        entityPage.Describe().Should().Be("Specification<Person, String>: Skip(0), Take(0), Select");
        FluentActions.Invoking(() => entityPage.Query.Select(x => x.Name).Skip(1)).Should().Throw<DuplicateSkipException>();
        FluentActions.Invoking(() => entityPage.Query.Select(x => x.Name).Take(1)).Should().Throw<DuplicateTakeException>();

        var projection = Specification.For<Person, string>(q => q.Select(x => x.Name).Skip(0).Take(0));
        var resultPage = new Specification<Person>().WithProjectionOf(projection);

        resultPage.Describe().Should().Be("Specification<Person, String>: Select, ResultSkip(0), ResultTake(0)");
        FluentActions.Invoking(() => resultPage.Query.Skip(1)).Should().Throw<DuplicateSkipException>();
        FluentActions.Invoking(() => resultPage.Query.Take(1)).Should().Throw<DuplicateTakeException>();
    }

    [Fact]
    public void WithProjectionOf_DefersConflictingZeroOffsetsUntilEvaluation()
    {
        var source = Specification.For<Person>(q => q.Skip(0));
        var projection = Specification.For<Person, string>(q => q.Select(x => x.Name).Skip(0));

        var combined = source.WithProjectionOf(projection);

        FluentActions.Invoking(() => combined.Evaluate([]).ToList())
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
    public void WithProjectionOf_IgnoresReimplementedResultSkipAndResultTake()
    {
        List<Person> people =
        [
            new(1, "A", ["a1"], new(1, "S1")),
            new(2, "B", ["b1"], new(2, "S2")),
        ];

        var projection = new ReimplementedResultPagingSpec();
        var composed = new Specification<Person>().WithProjectionOf(projection);

        composed.ResultSkip.Should().Be(-1);
        composed.ResultTake.Should().Be(-1);
        composed.Evaluate(people).Should().Equal("A", "B");
        composed.Query.Select(x => x.Name).Skip(1).Take(1);
        composed.Evaluate(people).Should().Equal("B");
    }

    [Fact]
    public void WithProjectionOf_CopiesNamedSourceCollectionsAndItemsIndependently()
    {
        var source = new NamedSource();
        var projection = Specification.For<Person, string>(q => q.Select(p => p.Name).OrderBy(n => n));
        var composed = source.WithProjectionOf(projection);
        source.Items["tenant"] = "changed";
        source.Query.Where(p => false).TagWith("changed");
        composed.WhereExpressions.Should().ContainSingle();
        composed.SearchCriterias.Should().ContainSingle();
        composed.IncludeExpressions.Should().ContainSingle();
        composed.IncludeStrings.Should().Equal("Address");
        composed.QueryTags.Should().Equal("source");
        composed.IgnoredQueryFilters.Should().Equal("SoftDelete");
        composed.Items["tenant"].Should().Be("eu");
        composed.ResultOrderExpressions.Should().ContainSingle();
    }

    private sealed class NamedSource : Specification<Person>
    {
        public NamedSource()
        {
            Query.Where(p => p.Id >= 2).Search(p => p.Name, "%a%")
                .Include(p => p.Address).Include("Address").TagWith("source").IgnoreQueryFilters("SoftDelete");
            Items["tenant"] = "eu";
        }
    }

    [Fact]
    public void WithProjectionOf_PreservesBuilderSkipAndItsDuplicateGuard()
    {
        var source = new ReimplementedClearedSkipSourceSpec();
        var composed = source.WithProjectionOf(Specification.For<Person, string>(q => q.Select(p => p.Name)));

        composed.Skip.Should().Be(5);
        composed.Describe().Should().Be("Specification<Person, String>: Skip(5), Select");
        FluentActions.Invoking(() => composed.Query.Skip(1)).Should().Throw<DuplicateSkipException>();
    }

    private sealed class ReimplementedClearedSkipSourceSpec : Specification<Person>, ISpecification<Person>
    {
        public ReimplementedClearedSkipSourceSpec() => Query.Skip(5);
        int ISpecification<Person>.Skip => -1;
    }
}
