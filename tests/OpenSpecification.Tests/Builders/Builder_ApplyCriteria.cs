namespace Tests.Builders;

public class Builder_ApplyCriteria
{
    public record Customer(int Id, string FirstName, string LastName, int Age);

    private sealed class Adults : Specification<Customer>
    {
        public Adults() => Query.Where(x => x.Age >= 18).Where(x => x.Id > 0);
    }

    private sealed class NameLike : Specification<Customer>
    {
        public NameLike(string term) => Query.Search(x => x.FirstName, term).Search(x => x.LastName, term);
    }

    [Fact]
    public void CopiesWhereExpressions_InOrder_AfterTheTargetsOwn()
    {
        var other = new Adults();
        Expression<Func<Customer, bool>> own = x => x.FirstName == "a";

        var spec1 = new Specification<Customer>();
        spec1.Query.Where(own).ApplyCriteria(other);
        var spec2 = new Specification<Customer, string>();
        spec2.Query.Where(own).ApplyCriteria(other);

        var expected = new[] { own }.Concat(other.WhereExpressions.Select(w => w.Filter)).ToArray();
        spec1.WhereExpressions.Select(w => w.Filter).Should().Equal(expected);
        spec2.WhereExpressions.Select(w => w.Filter).Should().Equal(expected);
    }

    [Fact]
    public void ReturnsTheSameBuilder_ForBothBuilderTypes()
    {
        var spec1 = new Specification<Customer>();
        var spec2 = new Specification<Customer, string>();

        spec1.Query.ApplyCriteria(new Adults()).Should().BeAssignableTo<ISpecificationBuilder<Customer>>();
        ISpecificationBuilder<Customer, string> projected = spec2.Query.ApplyCriteria(new Adults(), true);
        projected.Specification.Should().BeSameAs(spec2);
    }

    [Fact]
    public void DoesNothing_GivenFalseCondition()
    {
        var spec1 = new Specification<Customer>();
        spec1.Query.ApplyCriteria(new Adults(), false).ApplyCriteria(new NameLike("%a%"), false);
        var spec2 = new Specification<Customer, string>();
        spec2.Query.ApplyCriteria(new Adults(), false);

        spec1.WhereExpressions.Should().BeEmpty();
        spec1.SearchCriterias.Should().BeEmpty();
        spec2.WhereExpressions.Should().BeEmpty();
    }

    [Fact]
    public void Throws_GivenNullSpecification()
    {
        var spec1 = new Specification<Customer>();
        var spec2 = new Specification<Customer, string>();

        FluentActions.Invoking(() => spec1.Query.ApplyCriteria(null!)).Should().Throw<ArgumentNullException>().WithParameterName("specification");
        FluentActions.Invoking(() => spec2.Query.ApplyCriteria(null!, true)).Should().Throw<ArgumentNullException>().WithParameterName("specification");
    }

    [Fact]
    public void Throws_GivenNullSpecification_EvenWithFalseCondition()
    {
        var spec = new Specification<Customer>();

        FluentActions.Invoking(() => spec.Query.ApplyCriteria(null!, false)).Should().Throw<ArgumentNullException>().WithParameterName("specification");
    }

    [Fact]
    public void RenumbersSearchGroups_AboveOne_WhenTargetHasNoSearch()
    {
        var spec = new Specification<Customer>();
        spec.Query.ApplyCriteria(new NameLike("%a%")).Search(x => x.LastName, "%b%");

        spec.SearchCriterias.Select(s => (s.SearchTerm, s.SearchGroup)).Should().Equal(("%b%", 1), ("%a%", 2), ("%a%", 2));
    }

    [Fact]
    public void RenumbersSearchGroups_AboveTheTargetsHighestGroup_KeepingTheirGrouping()
    {
        var other = new Specification<Customer>();
        other.Query.Search(x => x.FirstName, "%x%", 3).Search(x => x.LastName, "%y%", 7).Search(x => x.FirstName, "%z%", 3);

        var spec = new Specification<Customer, string>();
        spec.Query.Search(x => x.FirstName, "%a%", 4).Search(x => x.LastName, "%b%", 1).ApplyCriteria(other);

        spec.SearchCriterias.Select(s => (s.SearchTerm, s.SearchGroup)).Should()
            .Equal(("%b%", 1), ("%a%", 4), ("%x%", 5), ("%z%", 5), ("%y%", 6));
    }

    [Fact]
    public void RenumbersSearchGroups_AboveOne_WhenTargetsGroupsAreNegative()
    {
        var other = new NameLike("%a%");
        var spec = new Specification<Customer>();
        spec.Query.Search(x => x.FirstName, "%b%", -3).ApplyCriteria(other);

        spec.SearchCriterias.Select(s => s.SearchGroup).Should().Equal(-3, 2, 2);
    }

    [Fact]
    public void Throws_AndAddsNothing_WhenNoSearchGroupIsLeftAboveTheTargets()
    {
        var other = new NameLike("%a%");
        other.Query.Where(x => x.Age > 1);
        var spec = new Specification<Customer>();
        spec.Query.Search(x => x.LastName, "%p%", int.MaxValue);

        FluentActions.Invoking(() => spec.Query.ApplyCriteria(other)).Should().Throw<InvalidOperationException>()
            .WithMessage("*NameLike*search group above 2147483647*");
        spec.WhereExpressions.Should().BeEmpty();
        spec.SearchCriterias.Select(s => s.SearchGroup).Should().Equal(int.MaxValue);
    }

    [Fact]
    public void UsesTheLastGroupNumber_WhenItIsFree()
    {
        var spec = new Specification<Customer>();
        spec.Query.Search(x => x.LastName, "%p%", int.MaxValue - 1).ApplyCriteria(new NameLike("%a%"));

        spec.SearchCriterias.Select(s => s.SearchGroup).Should().Equal(int.MaxValue - 1, int.MaxValue, int.MaxValue);
    }

    [Fact]
    public void AddsWhereOnly_WhenTheTargetsHighestGroupIsMaxValue_AndTheOtherHasNoSearch()
    {
        var spec = new Specification<Customer>();
        spec.Query.Search(x => x.LastName, "%p%", int.MaxValue).ApplyCriteria(new Adults());

        spec.WhereExpressions.Should().HaveCount(2);
    }

    [Fact]
    public void KeepsTheSelectorAndTerm_OfEachCopiedSearch()
    {
        var other = new NameLike("%a%");
        var spec = new Specification<Customer>();
        spec.Query.ApplyCriteria(other);

        spec.SearchCriterias.Select(s => s.Selector).Should().Equal(other.SearchCriterias.Select(s => s.Selector));
    }

    [Fact]
    public void LeavesNonCriteriaClausesBehind()
    {
        var other = new Specification<Customer, string>();
        other.Query.Where(x => x.Age > 1);
        other.Query.OrderBy(x => x.Id);
        other.Query.Skip(1).Take(2);
        other.Query.AsNoTracking().AsSplitQuery().IgnoreQueryFilters().IgnoreAutoIncludes();
        other.Query.TagWith("tag");
        other.Query.Select(x => x.FirstName);
        other.Query.PostProcessingAction(x => x);
        other.Items["key"] = 1;

        var spec = new Specification<Customer, string>();
        spec.Query.ApplyCriteria(other);

        spec.WhereExpressions.Should().ContainSingle();
        spec.OrderExpressions.Should().BeEmpty();
        spec.Skip.Should().Be(-1);
        spec.Take.Should().Be(-1);
        spec.AsNoTracking.Should().BeFalse();
        spec.AsSplitQuery.Should().BeFalse();
        spec.IgnoreQueryFilters.Should().BeFalse();
        spec.IgnoreAutoIncludes.Should().BeFalse();
        spec.QueryTags.Should().BeEmpty();
        spec.Selector.Should().BeNull();
        spec.PostProcessingAction.Should().BeNull();
        spec.Items.Should().BeEmpty();
    }

    [Fact]
    public void LeavesTheAppliedSpecificationUnchanged()
    {
        var other = new NameLike("%a%");
        other.Query.Where(x => x.Age > 1);
        var spec = new Specification<Customer>();
        spec.Query.ApplyCriteria(other).Where(x => x.Id > 2).Search(x => x.FirstName, "%c%", 2);

        other.WhereExpressions.Should().ContainSingle();
        other.SearchCriterias.Select(s => s.SearchGroup).Should().Equal(1, 1);
        spec.WhereExpressions.Should().HaveCount(2);
        spec.SearchCriterias.Should().HaveCount(3);
    }

    [Fact]
    public void AppliesItsOwnCriteriaOnce_GivenItself()
    {
        var spec = new Specification<Customer>();
        spec.Query.Where(x => x.Age > 1).Search(x => x.FirstName, "%a%");
        spec.Query.ApplyCriteria(spec);

        spec.WhereExpressions.Should().HaveCount(2);
        spec.SearchCriterias.Select(s => s.SearchGroup).Should().Equal(1, 2);
    }

    [Fact]
    public void ReadsCriteria_FromACustomISpecificationImplementation()
    {
        Expression<Func<Customer, bool>> filter = x => x.Age > 1;
        var custom = Substitute.For<ISpecification<Customer>>();
        custom.WhereExpressions.Returns([new WhereExpressionInfo<Customer>(filter)]);
        custom.SearchCriterias.Returns([new SearchExpressionInfo<Customer>(x => x.FirstName, "%a%", 9)]);

        var spec = new Specification<Customer>();
        spec.Query.ApplyCriteria(custom);

        spec.WhereExpressions.Single().Filter.Should().BeSameAs(filter);
        spec.SearchCriterias.Single().SearchGroup.Should().Be(2);
    }

    [Fact]
    public void WorksAfterAnOrderedOrIncludableBuilder()
    {
        var spec = new Specification<Customer>();
        spec.Query.OrderBy(x => x.Id).ApplyCriteria(new Adults());

        spec.WhereExpressions.Should().HaveCount(2);
        spec.OrderExpressions.Should().ContainSingle();
    }

    [Fact]
    public void AppliesItsOwnCriteriaOnce_GivenMultipleWhereAndMultipleSearchGroups()
    {
        var spec = new Specification<Customer>();
        spec.Query
            .Where(x => x.Age >= 18)
            .Where(x => x.Id > 0)
            .Search(x => x.FirstName, "%a%", 1)
            .Search(x => x.LastName, "%b%", 3)
            .Search(x => x.FirstName, "%c%", 1);

        spec.Query.ApplyCriteria(spec);

        spec.WhereExpressions.Should().HaveCount(4);
        spec.SearchCriterias.Select(s => (s.SearchTerm, s.SearchGroup)).Should().Equal(
            ("%a%", 1),
            ("%c%", 1),
            ("%b%", 3),
            ("%a%", 4),
            ("%c%", 4),
            ("%b%", 5));
    }

    [Fact]
    public void AppliesSingleSearchClause_AndThrowsAtomicallyWhenOverflowingMultipleGroups()
    {
        var singleSearch = new Specification<Customer>();
        singleSearch.Query.Where(x => x.Id > 0).Search(x => x.FirstName, "%a%", 7);

        var target = new Specification<Customer>();
        target.Query.Search(x => x.LastName, "%z%", 4).ApplyCriteria(singleSearch);

        target.WhereExpressions.Should().ContainSingle();
        target.SearchCriterias.Select(s => (s.SearchTerm, s.SearchGroup)).Should().Equal(("%z%", 4), ("%a%", 5));

        // 2 distinct groups in source when only 1 group slot (int.MaxValue) remains: must throw atomically
        var twoGroups = new Specification<Customer>();
        twoGroups.Query
            .Where(x => x.Age > 1)
            .Search(x => x.FirstName, "%x%", 1)
            .Search(x => x.LastName, "%y%", 2);

        var nearMaxTarget = new Specification<Customer>();
        nearMaxTarget.Query.Search(x => x.LastName, "%p%", int.MaxValue - 1);

        FluentActions.Invoking(() => nearMaxTarget.Query.ApplyCriteria(twoGroups))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*Specification<Customer>*search group above 2147483646*");
        nearMaxTarget.WhereExpressions.Should().BeEmpty();
        nearMaxTarget.SearchCriterias.Select(s => s.SearchGroup).Should().Equal(int.MaxValue - 1);

        var customTwoGroups = new CustomTwoSearchGroupsSpec();
        FluentActions.Invoking(() => nearMaxTarget.Query.ApplyCriteria(customTwoGroups))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*CustomTwoSearchGroupsSpec*search group above 2147483646*");
        nearMaxTarget.WhereExpressions.Should().BeEmpty();
        nearMaxTarget.SearchCriterias.Select(s => s.SearchGroup).Should().Equal(int.MaxValue - 1);
    }

    [Fact]
    public void ToleratesNullWhereExpressionsAndSearchCriterias_FromCustomISpecification()
    {
        var customNulls = Substitute.For<ISpecification<Customer>>();
        customNulls.WhereExpressions.Returns((IEnumerable<WhereExpressionInfo<Customer>>)null!);
        customNulls.SearchCriterias.Returns((IEnumerable<SearchExpressionInfo<Customer>>)null!);

        var target = new Specification<Customer>();
        target.Query.ApplyCriteria(customNulls);

        target.WhereExpressions.Should().BeEmpty();
        target.SearchCriterias.Should().BeEmpty();
    }

    private sealed class CustomTwoSearchGroupsSpec : ISpecification<Customer>
    {
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias =>
        [
            new(x => x.FirstName, "%x%", 1),
            new(x => x.LastName, "%y%", 2),
        ];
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
        public bool IsDistinct => false;
        public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => entities;
        public bool IsSatisfiedBy(Customer entity) => true;
        public OpenSpecification.Paging.PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public OpenSpecification.Paging.PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    [Fact]
    public void HonorsExplicitlyReimplementedCriteriaMembers_OnSpecificationSubclass()
    {
        Expression<Func<Customer, bool>> explicitWhere = x => x.Age >= 21;
        var reimpl = new ExplicitCriteriaSubclass(
            [new WhereExpressionInfo<Customer>(explicitWhere)],
            [new SearchExpressionInfo<Customer>(x => x.LastName, "%exp%", 9)]);

        var target = new Specification<Customer>();
        target.Query.ApplyCriteria(reimpl);

        target.WhereExpressions.Select(w => w.Filter).Should().Equal(explicitWhere);
        target.SearchCriterias.Select(s => (s.SearchTerm, s.SearchGroup)).Should().Equal(("%exp%", 2));
    }

    [Fact]
    public void ReadsUnsortedAndZeroSearchCriteria_FromCustomISpecificationImplementation()
    {
        Expression<Func<Customer, bool>> filter = x => x.Age > 1;
        var zeroSearchCustom = Substitute.For<ISpecification<Customer>>();
        zeroSearchCustom.WhereExpressions.Returns([new WhereExpressionInfo<Customer>(filter)]);
        zeroSearchCustom.SearchCriterias.Returns(YieldNoSearches());

        var target1 = new Specification<Customer>();
        target1.Query.ApplyCriteria(zeroSearchCustom);
        target1.WhereExpressions.Select(w => w.Filter).Should().Equal(filter);
        target1.SearchCriterias.Should().BeEmpty();

        var unsortedSearchCustom = Substitute.For<ISpecification<Customer>>();
        unsortedSearchCustom.WhereExpressions.Returns([]);
        unsortedSearchCustom.SearchCriterias.Returns([
            new SearchExpressionInfo<Customer>(x => x.FirstName, "%nine%", 9),
            new SearchExpressionInfo<Customer>(x => x.LastName, "%three%", 3),
            new SearchExpressionInfo<Customer>(x => x.FirstName, "%nine2%", 9),
        ]);

        var target2 = new Specification<Customer>();
        target2.Query.ApplyCriteria(unsortedSearchCustom);
        target2.SearchCriterias.Select(s => (s.SearchTerm, s.SearchGroup)).Should().Equal(
            ("%three%", 2),
            ("%nine%", 3),
            ("%nine2%", 3));

        static IEnumerable<SearchExpressionInfo<Customer>> YieldNoSearches()
        {
            yield break;
        }
    }

    [Fact]
    public void SnapshotsAliasedWhereViews_AndStaysAtomicWhenFallbackWhereThrows()
    {
        var target = new Specification<Customer>();
        target.Query.Where(x => x.Age >= 18).Where(x => x.Id > 0);

        var customView = Substitute.For<ISpecification<Customer>>();
        customView.WhereExpressions.Returns(_ => target.WhereExpressions);
        customView.SearchCriterias.Returns(_ => target.SearchCriterias);

        target.Query.ApplyCriteria(customView);
        target.WhereExpressions.Should().HaveCount(4);

        var subclassView = new ExplicitWhereViewSubclass(target);
        subclassView.Query.Where(x => x.FirstName == "a");

        target.Query.ApplyCriteria(subclassView);
        target.WhereExpressions.Should().HaveCount(8);

        var throwingCustom = Substitute.For<ISpecification<Customer>>();
        throwingCustom.WhereExpressions.Returns(ThrowingWheres());
        throwingCustom.SearchCriterias.Returns([new SearchExpressionInfo<Customer>(x => x.FirstName, "%a%", 1)]);

        var atomicTarget = new Specification<Customer>();
        atomicTarget.Query.Where(x => x.Id > 0);

        FluentActions.Invoking(() => atomicTarget.Query.ApplyCriteria(throwingCustom))
            .Should().Throw<NotSupportedException>();
        atomicTarget.WhereExpressions.Should().ContainSingle();
        atomicTarget.SearchCriterias.Should().BeEmpty();

        static IEnumerable<WhereExpressionInfo<Customer>> ThrowingWheres()
        {
            yield return new WhereExpressionInfo<Customer>(x => x.Age > 1);
            throw new NotSupportedException("boom");
        }
    }

    private sealed class ExplicitWhereViewSubclass(Specification<Customer> target) : Specification<Customer>, ISpecification<Customer>
    {
        IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions
            => target.WhereExpressions.Where(_ => true);
    }

    private sealed class ExplicitCriteriaSubclass : Specification<Customer>, ISpecification<Customer>
    {
        private readonly IEnumerable<WhereExpressionInfo<Customer>> _wheres;
        private readonly IEnumerable<SearchExpressionInfo<Customer>> _searches;

        public ExplicitCriteriaSubclass(
            IEnumerable<WhereExpressionInfo<Customer>> wheres,
            IEnumerable<SearchExpressionInfo<Customer>> searches)
        {
            _wheres = wheres;
            _searches = searches;
            Query.Where(x => x.Id == -999).Search(x => x.FirstName, "%base%");
        }

        IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions => _wheres;
        IEnumerable<SearchExpressionInfo<Customer>> ISpecification<Customer>.SearchCriterias => _searches;
    }
}
