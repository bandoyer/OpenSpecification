using System.Collections;
using OpenSpecification.Paging;

namespace Tests.Evaluators;

public class InMemorySpecificationEvaluatorPagedTests
{
    private static readonly InMemorySpecificationEvaluator _evaluator = InMemorySpecificationEvaluator.Default;

    public sealed record Customer(int Id, string FirstName, string LastName, string Group = "A");
    public sealed record CustomerWithMails(int Id, string FirstName, List<string> Emails);

    [Fact]
    public void EvaluatePaged_PagesMatchingOrderedEntities_ViaEvaluatorAndSpecification()
    {
        List<Customer> input =
        [
            new(5, "E", "xy"),
            new(1, "A", "zz"),
            new(3, "C", "xy"),
            new(2, "B", "xy"),
            new(4, "D", "xy"),
            new(6, "F", "xy"),
        ];

        var spec = new Specification<Customer>();
        spec.Query
            .Where(x => x.Id > 1)
            .Search(x => x.LastName, "%xy%")
            .OrderBy(x => x.Id);

        var filter = new PagingFilter { Page = 2, PageSize = 2 };

        var fromEvaluator = _evaluator.EvaluatePaged(input, spec, filter);
        var fromSpec = spec.EvaluatePaged(input, filter);

        List<Customer> expected = [new(4, "D", "xy"), new(5, "E", "xy")];
        var expectedPagination = new Pagination(page: 2, pageSize: 2, totalItems: 5, totalPages: 3, hasPrevious: true, hasNext: true);

        fromEvaluator.Items.Should().Equal(expected);
        fromEvaluator.Pagination.Should().BeEquivalentTo(expectedPagination);
        fromSpec.Items.Should().Equal(expected);
        fromSpec.Pagination.Should().BeEquivalentTo(expectedPagination);
    }

    [Fact]
    public void EvaluatePaged_UsesExplicitPaginationSettings_WhenProvided()
    {
        List<Customer> input = Enumerable.Range(1, 25).Select(i => new Customer(i, $"C{i:00}", "xy")).ToList();
        var spec = new Specification<Customer>();
        spec.Query.OrderBy(x => x.Id);

        var settings = new PaginationSettings(defaultPageSize: 5, pageSizeLimit: 12);

        var defaultSized = spec.EvaluatePaged(input, new PagingFilter { Page = 2 }, settings);
        var cappedSized = _evaluator.EvaluatePaged(input, spec, new PagingFilter { Page = 1, PageSize = 50 }, settings);

        defaultSized.Items.Select(x => x.Id).Should().Equal(6, 7, 8, 9, 10);
        defaultSized.Pagination.Should().BeEquivalentTo(new Pagination(2, 5, 25, 5, true, true));

        cappedSized.Items.Select(x => x.Id).Should().Equal(Enumerable.Range(1, 12));
        cappedSized.Pagination.Should().BeEquivalentTo(new Pagination(1, 12, 25, 3, false, true));
    }

    [Fact]
    public void EvaluatePaged_DeduplicatesBeforeCountingAndPaging_GivenEntityDistinctSpec()
    {
        List<Customer> input =
        [
            new(3, "C", "xy"),
            new(1, "A", "xy"),
            new(2, "B", "xy"),
            new(1, "A", "xy"),
            new(4, "D", "xy"),
            new(3, "C", "xy"),
        ];

        var spec = new Specification<Customer>();
        spec.Query.Distinct().OrderBy(x => x.Id);

        var result = spec.EvaluatePaged(input, new PagingFilter { Page = 2, PageSize = 2 });

        result.Items.Should().Equal(new Customer(3, "C", "xy"), new Customer(4, "D", "xy"));
        result.Pagination.Should().BeEquivalentTo(new Pagination(2, 2, 4, 2, true, false));
    }

    [Fact]
    public void EvaluatePaged_PagesSelectProjection_WithEntityOrderAndPostProjectionOrderBy()
    {
        List<Customer> input = Enumerable.Range(1, 15).Reverse().Select(i => new Customer(i, $"N{i:00}", "xy")).ToList();

        var entityOrdered = new Specification<Customer, string>();
        entityOrdered.Query.OrderBy(x => x.Id).Select(x => x.FirstName);

        var resultOrdered = new Specification<Customer, string>();
        resultOrdered.Query.Select(x => x.FirstName).OrderByDescending(x => x);

        var filter = new PagingFilter { Page = 2, PageSize = 4 };
        var fromSpec = entityOrdered.EvaluatePaged(input, filter);
        var fromEvaluator = _evaluator.EvaluatePaged(input, entityOrdered, filter);
        var fromResultOrder = resultOrdered.EvaluatePaged(input, filter, new PaginationSettings(3, 10));

        fromSpec.Items.Should().Equal("N05", "N06", "N07", "N08");
        fromSpec.Pagination.Should().BeEquivalentTo(new Pagination(2, 4, 15, 4, true, true));
        fromEvaluator.Items.Should().Equal(fromSpec.Items);
        fromEvaluator.Pagination.Should().BeEquivalentTo(fromSpec.Pagination);

        fromResultOrder.Items.Should().Equal("N11", "N10", "N09", "N08");
        fromResultOrder.Pagination.Should().BeEquivalentTo(new Pagination(2, 4, 15, 4, true, true));
    }

    [Fact]
    public void EvaluatePaged_CountsAndPagesFlattenedRows_GivenSelectManySpec()
    {
        List<CustomerWithMails> input =
        [
            new(2, "B", ["b1", "b2", "b3"]),
            new(1, "A", ["a1", "a2"]),
            new(3, "C", []),
            new(4, "D", ["d1", "d2"]),
        ];

        var entityOrdered = new Specification<CustomerWithMails, string>();
        entityOrdered.Query.OrderBy(x => x.Id).SelectMany(x => x.Emails);

        var resultOrdered = new Specification<CustomerWithMails, string>();
        resultOrdered.Query.SelectMany(x => x.Emails).OrderByDescending(x => x);

        var page1 = entityOrdered.EvaluatePaged(input, new PagingFilter { Page = 2, PageSize = 3 });
        var page2 = resultOrdered.EvaluatePaged(input, new PagingFilter { Page = 3, PageSize = 3 });

        page1.Items.Should().Equal("b2", "b3", "d1");
        page1.Pagination.Should().BeEquivalentTo(new Pagination(2, 3, 7, 3, true, true));

        page2.Items.Should().Equal("a1");
        page2.Pagination.Should().BeEquivalentTo(new Pagination(3, 3, 7, 3, true, false));
    }

    [Fact]
    public void EvaluatePaged_CountsAndPagesDeduplicatedRows_GivenDistinctProjections()
    {
        List<Customer> customers =
        [
            new(1, "A", "xy", "G3"),
            new(2, "B", "xy", "G1"),
            new(3, "C", "xy", "G2"),
            new(4, "D", "xy", "G1"),
            new(5, "E", "xy", "G3"),
            new(6, "F", "xy", "G4"),
        ];

        var distinctSelect = new Specification<Customer, string>();
        distinctSelect.Query.Select(x => x.Group).Distinct().OrderBy(g => g);

        var selectPage = distinctSelect.EvaluatePaged(customers, new PagingFilter { Page = 2, PageSize = 2 });
        selectPage.Items.Should().Equal("G3", "G4");
        selectPage.Pagination.Should().BeEquivalentTo(new Pagination(2, 2, 4, 2, true, false));

        List<CustomerWithMails> withMails =
        [
            new(1, "A", ["m3", "m1"]),
            new(2, "B", ["m1", "m2"]),
            new(3, "C", ["m4", "m2"]),
        ];

        var distinctSelectMany = new Specification<CustomerWithMails, string>();
        distinctSelectMany.Query.SelectMany(x => x.Emails).Distinct().OrderBy(m => m);

        var selectManyPage = _evaluator.EvaluatePaged(withMails, distinctSelectMany, new PagingFilter { Page = 2, PageSize = 2 });
        selectManyPage.Items.Should().Equal("m3", "m4");
        selectManyPage.Pagination.Should().BeEquivalentTo(new Pagination(2, 2, 4, 2, true, false));
    }

    [Fact]
    public void EvaluatePaged_CountsAndPagesGroups_GivenGroupBySpecs()
    {
        List<Customer> customers =
        [
            new(1, "A", "xy", "G1"),
            new(2, "B", "xy", "G1"),
            new(3, "C", "xy", "G2"),
            new(4, "D", "xy", "G2"),
            new(5, "E", "xy", "G3"),
            new(6, "F", "xy", "G3"),
            new(7, "G", "xy", "G4"),
        ];

        var groupHavingOrdered = new Specification<Customer, string>();
        groupHavingOrdered.Query
            .GroupBy(x => x.Group)
            .Having(g => g.Count() >= 2)
            .OrderBy(g => g.Key)
            .Select(g => $"{g.Key}:{g.Count()}");

        var havingPage = groupHavingOrdered.EvaluatePaged(customers, new PagingFilter { Page = 2, PageSize = 2 });
        havingPage.Items.Should().Equal("G3:2");
        havingPage.Pagination.Should().BeEquivalentTo(new Pagination(2, 2, 3, 2, true, false));

        var postSelectOrdered = new Specification<Customer, string>();
        postSelectOrdered.Query
            .GroupBy(x => x.Group, g => $"{g.Key}:{g.Count()}")
            .OrderByDescending(x => x);

        var postSelectPage = postSelectOrdered.EvaluatePaged(customers, new PagingFilter { Page = 2, PageSize = 2 });
        postSelectPage.Items.Should().Equal("G2:2", "G1:2");
        postSelectPage.Pagination.Should().BeEquivalentTo(new Pagination(2, 2, 4, 2, true, false));

        var groupDistinct = new Specification<Customer, int>();
        groupDistinct.Query
            .GroupBy(x => x.Group)
            .Select(g => g.Count())
            .Distinct()
            .OrderBy(c => c);

        var distinctPage = _evaluator.EvaluatePaged(customers, groupDistinct, new PagingFilter { Page = 1, PageSize = 10 });
        distinctPage.Items.Should().Equal(1, 2);
        distinctPage.Pagination.Should().BeEquivalentTo(new Pagination(1, 10, 2, 1, false, false));
    }

    [Theory]
    [InlineData(null, 10, 1, 10, 1, 10)]
    [InlineData(0, 10, 1, 10, 1, 10)]
    [InlineData(-3, 10, 1, 10, 1, 10)]
    [InlineData(99, 10, 3, 10, 21, 5)]
    [InlineData(1, null, 1, 10, 1, 10)]
    [InlineData(1, 0, 1, 10, 1, 10)]
    [InlineData(1, -5, 1, 10, 1, 10)]
    [InlineData(1, 500, 1, 100, 1, 25)]
    public void EvaluatePaged_ClampsOutOfRangeFilter(
        int? requestedPage,
        int? requestedPageSize,
        int expectedPage,
        int expectedPageSize,
        int expectedFirstId,
        int expectedCount)
    {
        List<Customer> input = Enumerable.Range(1, 25).Select(i => new Customer(i, $"C{i:00}", "xy")).ToList();
        var spec = new Specification<Customer>();
        spec.Query.OrderBy(x => x.Id);

        var result = spec.EvaluatePaged(input, new PagingFilter { Page = requestedPage, PageSize = requestedPageSize });

        result.Pagination.Page.Should().Be(expectedPage);
        result.Pagination.PageSize.Should().Be(expectedPageSize);
        result.Pagination.TotalItems.Should().Be(25);
        result.Items.Should().HaveCount(expectedCount);
        result.Items[0].Id.Should().Be(expectedFirstId);
    }

    [Fact]
    public void EvaluatePaged_ReturnsOneEmptyPage_GivenNoMatches()
    {
        List<Customer> input = [new(1, "A", "xy"), new(2, "B", "xy")];
        var spec = new Specification<Customer>();
        spec.Query.Where(x => x.Id > 100).OrderBy(x => x.Id);

        var result = spec.EvaluatePaged(input, new PagingFilter { Page = 3, PageSize = 10 });

        result.Items.Should().BeEmpty();
        result.Pagination.Should().BeEquivalentTo(new Pagination(1, 10, 0, 1, false, false));
    }

    [Fact]
    public void EvaluatePaged_EnumeratesSinglePassSourceOnce_AndProjectsOnlyPageItemsForPlainSelect()
    {
        List<Customer> data = Enumerable.Range(1, 25).Select(i => new Customer(i, $"C{i:00}", "xy")).ToList();
        var singlePass = new SinglePassEnumerable<Customer>(data);
        var selectorCalls = 0;
        Action onSelect = () => selectorCalls++;

        var spec = new Specification<Customer, string>();
        spec.Query
            .Where(x => x.Id > 0)
            .OrderBy(x => x.Id)
            .Select(x => RecordSelect(x, onSelect));

        var result = spec.EvaluatePaged(singlePass, new PagingFilter { Page = 2, PageSize = 5 });

        singlePass.EnumerationCount.Should().Be(1);
        selectorCalls.Should().Be(5);
        result.Items.Should().Equal("C06", "C07", "C08", "C09", "C10");
        result.Pagination.Should().BeEquivalentTo(new Pagination(2, 5, 25, 5, true, true));

        var emptySelectCalls = 0;
        Action onEmptySelect = () => emptySelectCalls++;
        var emptySpec = new Specification<Customer, string>();
        emptySpec.Query
            .Where(x => x.Id > 100)
            .OrderBy(x => x.Id)
            .Select(x => RecordSelect(x, onEmptySelect));

        var emptyResult = emptySpec.EvaluatePaged(new SinglePassEnumerable<Customer>(data), new PagingFilter { Page = 1, PageSize = 5 });
        emptySelectCalls.Should().Be(0);
        emptyResult.Items.Should().BeEmpty();
        emptyResult.Pagination.Should().BeEquivalentTo(new Pagination(1, 5, 0, 1, false, false));
    }

    [Fact]
    public void EvaluatePaged_ThrowsNotSupportedException_GivenPostProcessingAction_AcrossAllShapes()
    {
        List<Customer> data = Enumerable.Range(1, 10).Select(i => new Customer(i, $"C{i:00}", "xy", $"G{(i - 1) % 3 + 1}")).ToList();

        var entitySpec = new Specification<Customer>();
        entitySpec.Query
            .OrderBy(x => x.Id)
            .PostProcessingAction(_ => throw new InvalidOperationException("Entity post-processing must not run"));

        Action entityAct = () => entitySpec.EvaluatePaged(data, new PagingFilter { Page = 2, PageSize = 3 });
        entityAct.Should().Throw<NotSupportedException>().WithMessage("*PostProcessingAction*EvaluatePaged*");

        var selectSpec = new Specification<Customer, string>();
        ((Specification<Customer>)selectSpec).Query.PostProcessingAction(_ => throw new InvalidOperationException("Entity post-processing must not run"));
        selectSpec.Query
            .OrderBy(x => x.Id)
            .PostProcessingAction(_ => throw new InvalidOperationException("Projection post-processing must not run"))
            .Select(x => x.FirstName);

        Action selectAct = () => selectSpec.EvaluatePaged(data, new PagingFilter { Page = 2, PageSize = 3 });
        selectAct.Should().Throw<NotSupportedException>().WithMessage("*PostProcessingAction*EvaluatePaged*");

        var distinctOrderResultSpec = new Specification<Customer, string>();
        ((Specification<Customer>)distinctOrderResultSpec).Query.PostProcessingAction(_ => throw new InvalidOperationException("Entity post-processing must not run"));
        distinctOrderResultSpec.Query
            .Select(x => x.Group)
            .Distinct()
            .OrderBy(g => g)
            .PostProcessingAction(_ => throw new InvalidOperationException("Projection post-processing must not run"));

        Action distinctAct = () => distinctOrderResultSpec.EvaluatePaged(data, new PagingFilter { Page = 1, PageSize = 2 });
        distinctAct.Should().Throw<NotSupportedException>().WithMessage("*PostProcessingAction*EvaluatePaged*");

        var groupSpec = new Specification<Customer, string>();
        groupSpec.Query
            .GroupBy(x => x.Group)
            .OrderBy(g => g.Key)
            .Select(g => g.Key)
            .PostProcessingAction(_ => throw new InvalidOperationException("Group post-processing must not run"));

        Action groupAct = () => groupSpec.EvaluatePaged(data, new PagingFilter { Page = 1, PageSize = 2 });
        groupAct.Should().Throw<NotSupportedException>().WithMessage("*PostProcessingAction*EvaluatePaged*");
    }

    [Fact]
    public void EvaluatePaged_ThrowsArgumentNullException_BeforeEnumeratingSource()
    {
        var filter = new PagingFilter { Page = 1, PageSize = 10 };
        var entitySpec = new Specification<Customer>();
        var projSpec = new Specification<Customer, string>();
        projSpec.Query.Select(x => x.FirstName);
        var source = new SinglePassEnumerable<Customer>([new(1, "A", "xy")]);

        Action nullSourceEntity = () => _evaluator.EvaluatePaged<Customer>(null!, entitySpec, filter);
        Action nullSourceProj = () => _evaluator.EvaluatePaged<Customer, string>(null!, projSpec, filter);
        Action nullEntitiesSpec = () => entitySpec.EvaluatePaged(null!, filter);
        Action nullEntitiesProjSpec = () => projSpec.EvaluatePaged(null!, filter);
        Action nullSpecEntity = () => _evaluator.EvaluatePaged<Customer>(source, null!, filter);
        Action nullSpecProj = () => _evaluator.EvaluatePaged<Customer, string>(source, null!, filter);
        Action nullFilterEntity = () => entitySpec.EvaluatePaged(source, null!);
        Action nullFilterProj = () => projSpec.EvaluatePaged(source, null!);
        Action nullSettingsEntity = () => entitySpec.EvaluatePaged(source, filter, null!);
        Action nullSettingsProj = () => projSpec.EvaluatePaged(source, filter, null!);

        nullSourceEntity.Should().Throw<ArgumentNullException>().WithParameterName("source");
        nullSourceProj.Should().Throw<ArgumentNullException>().WithParameterName("source");
        nullEntitiesSpec.Should().Throw<ArgumentNullException>().WithParameterName("entities");
        nullEntitiesProjSpec.Should().Throw<ArgumentNullException>().WithParameterName("entities");
        nullSpecEntity.Should().Throw<ArgumentNullException>().WithParameterName("specification");
        nullSpecProj.Should().Throw<ArgumentNullException>().WithParameterName("specification");
        nullFilterEntity.Should().Throw<ArgumentNullException>().WithParameterName("filter");
        nullFilterProj.Should().Throw<ArgumentNullException>().WithParameterName("filter");
        nullSettingsEntity.Should().Throw<ArgumentNullException>().WithParameterName("settings");
        nullSettingsProj.Should().Throw<ArgumentNullException>().WithParameterName("settings");
        source.EnumerationCount.Should().Be(0);
    }

    [Fact]
    public void EvaluatePaged_RefusesSkipAndTake_BeforeEnumeratingSource_AndAllowsSkipZero()
    {
        var filter = new PagingFilter { Page = 1, PageSize = 10 };
        var source = new SinglePassEnumerable<Customer>([new(1, "A", "xy"), new(2, "B", "xy")]);

        var entitySkip = new Specification<Customer>();
        entitySkip.Query.Skip(1);
        var entityTake = new Specification<Customer>();
        entityTake.Query.Take(1);
        var entityTakeZero = new Specification<Customer>();
        entityTakeZero.Query.Take(0);
        var groupSkip = new Specification<Customer, string>();
        groupSkip.Query.GroupBy(x => x.Group).Skip(1).Select(g => g.Key);
        var groupTake = new Specification<Customer, string>();
        groupTake.Query.GroupBy(x => x.Group).Select(g => g.Key).Take(1);
        var resultSkip = new Specification<Customer, string>();
        resultSkip.Query.Select(x => x.FirstName).Skip(1);
        var resultTake = new Specification<Customer, string>();
        resultTake.Query.Select(x => x.FirstName).Take(1);
        var resultTakeZero = new Specification<Customer, string>();
        resultTakeZero.Query.Select(x => x.FirstName).Take(0);

        Action a1 = () => entitySkip.EvaluatePaged(source, filter);
        Action a2 = () => entityTake.EvaluatePaged(source, filter);
        Action a3 = () => entityTakeZero.EvaluatePaged(source, filter);
        Action a4 = () => groupSkip.EvaluatePaged(source, filter);
        Action a5 = () => groupTake.EvaluatePaged(source, filter);
        Action a6 = () => resultSkip.EvaluatePaged(source, filter);
        Action a7 = () => resultTake.EvaluatePaged(source, filter);
        Action a8 = () => resultTakeZero.EvaluatePaged(source, filter);

        a1.Should().Throw<ArgumentException>().WithParameterName("specification");
        a2.Should().Throw<ArgumentException>().WithParameterName("specification");
        a3.Should().Throw<ArgumentException>().WithParameterName("specification");
        a4.Should().Throw<ArgumentException>().WithParameterName("specification");
        a5.Should().Throw<ArgumentException>().WithParameterName("specification");
        a6.Should().Throw<ArgumentException>().WithParameterName("specification");
        a7.Should().Throw<ArgumentException>().WithParameterName("specification");
        a8.Should().Throw<ArgumentException>().WithParameterName("specification");
        source.EnumerationCount.Should().Be(0);

        var entitySkipZero = new Specification<Customer>();
        entitySkipZero.Query.OrderBy(x => x.Id).Skip(0);
        var okEntity = entitySkipZero.EvaluatePaged(source, filter);
        okEntity.Items.Select(x => x.Id).Should().Equal(1, 2);

        var groupSkipZero = new Specification<Customer, string>();
        groupSkipZero.Query.GroupBy(x => x.Group).Skip(0).Select(g => g.Key);
        var okGroup = groupSkipZero.EvaluatePaged([new(1, "A", "xy", "G1")], filter);
        okGroup.Items.Should().Equal("G1");

        var resultSkipZero = new Specification<Customer, string>();
        resultSkipZero.Query.Select(x => x.FirstName).Skip(0);
        var okResult = resultSkipZero.EvaluatePaged([new(1, "A", "xy", "G1"), new(2, "B", "xy", "G2")], filter);
        okResult.Items.Should().Equal("A", "B");

        var groupedWithInterfaceResultTakeZero = new GroupedWithExplicitResultTakeZeroSpec();
        var unenumeratedSource = new SinglePassEnumerable<Customer>([new(1, "A", "xy", "G1")]);
        FluentActions.Invoking(() => groupedWithInterfaceResultTakeZero.EvaluatePaged(unenumeratedSource, filter))
            .Should().Throw<NotSupportedException>()
            .WithMessage("*GroupedWithExplicitResultTakeZeroSpec*");
        unenumeratedSource.EnumerationCount.Should().Be(0);

        var groupedWithInterfaceResultSkipZeroCustomOrder = new GroupedWithExplicitResultSkipZeroCustomOrderSpec();
        FluentActions.Invoking(() => groupedWithInterfaceResultSkipZeroCustomOrder.EvaluatePaged(unenumeratedSource, filter))
            .Should().Throw<NotSupportedException>()
            .WithMessage("*GroupedWithExplicitResultSkipZeroCustomOrderSpec*");
        unenumeratedSource.EnumerationCount.Should().Be(0);
    }

    private sealed class GroupedWithExplicitResultTakeZeroSpec : Specification<Customer, string>, ISpecification<Customer, string>
    {
        public GroupedWithExplicitResultTakeZeroSpec() => Query.GroupBy(x => x.Group).Select(g => g.Key);
        int ISpecification<Customer, string>.ResultTake => 0;
    }

    private sealed class GroupedWithExplicitResultSkipZeroCustomOrderSpec : Specification<Customer, string>, ISpecification<Customer, string>
    {
        public GroupedWithExplicitResultSkipZeroCustomOrderSpec() => Query.GroupBy(x => x.Group).Select(g => g.Key);
        int ISpecification<Customer, string>.ResultSkip => 0;
        IEnumerable<OrderExpressionInfo<string>> ISpecification<Customer, string>.ResultOrderExpressions => [];
    }

    [Fact]
    public void EvaluatePaged_MissingOrConcurrentSelectorWithSkipTakeDistinct_ThrowsSelectorExceptionFirst()
    {
        var filter = new PagingFilter { Page = 1, PageSize = 10 };
        var source = new SinglePassEnumerable<Customer>([new(1, "A", "xy", "G1")]);

        var missingWithSkip = new Specification<Customer, string>();
        missingWithSkip.Query.Skip(1);

        var missingWithTake = new Specification<Customer, string>();
        missingWithTake.Query.Take(1);

        var missingWithSkipDistinct = new Specification<Customer, string>();
        missingWithSkipDistinct.Query.Skip(1).Distinct();

        var missingWithSkipZeroDistinct = new Specification<Customer, string>();
        missingWithSkipZeroDistinct.Query.Skip(0).Distinct();

        var concurrentWithTake = new Specification<CustomerWithMails, string>();
        concurrentWithTake.Query.Select(x => x.FirstName);
        concurrentWithTake.Query.SelectMany(x => x.Emails);
        concurrentWithTake.Query.Take(1);

        FluentActions.Invoking(() => missingWithSkip.EvaluatePaged(source, filter)).Should().Throw<SelectorNotFoundException>();
        FluentActions.Invoking(() => missingWithTake.EvaluatePaged(source, filter)).Should().Throw<SelectorNotFoundException>();
        FluentActions.Invoking(() => missingWithSkipDistinct.EvaluatePaged(source, filter)).Should().Throw<SelectorNotFoundException>();
        FluentActions.Invoking(() => missingWithSkipZeroDistinct.EvaluatePaged(source, filter)).Should().Throw<SelectorNotFoundException>();
        FluentActions.Invoking(() => concurrentWithTake.EvaluatePaged([], filter)).Should().Throw<ConcurrentSelectorsException>();
        source.EnumerationCount.Should().Be(0);
    }

    [Fact]
    public void EvaluatePaged_ValidatesInvalidSpecifications_EvenOnEmptySource()
    {
        var empty = Array.Empty<Customer>();
        var filter = new PagingFilter { Page = 1, PageSize = 10 };

        var missingSelector = new Specification<Customer, string>();
        Action a1 = () => missingSelector.EvaluatePaged(empty, filter);
        a1.Should().Throw<SelectorNotFoundException>();

        var concurrentSelectors = new Specification<CustomerWithMails, string>();
        concurrentSelectors.Query.Select(x => x.FirstName);
        concurrentSelectors.Query.SelectMany(x => x.Emails);
        Action a2 = () => concurrentSelectors.EvaluatePaged([], filter);
        a2.Should().Throw<ConcurrentSelectorsException>();

        var dupEntityOrder = new Specification<Customer>();
        dupEntityOrder.Query.OrderBy(x => x.Id);
        dupEntityOrder.Query.OrderByDescending(x => x.FirstName);
        Action a3 = () => dupEntityOrder.EvaluatePaged(empty, filter);
        a3.Should().Throw<DuplicateOrderChainException>();

        var dupResultOrder = new Specification<Customer, string>();
        dupResultOrder.Query.Select(x => x.FirstName).OrderBy(x => x).OrderByDescending(x => x);
        Action a4 = () => dupResultOrder.EvaluatePaged(empty, filter);
        a4.Should().Throw<DuplicateOrderChainException>();

        var dupGroupOrder = new Specification<Customer, string>();
        var grouped = dupGroupOrder.Query.GroupBy(x => x.Group);
        grouped.OrderBy(g => g.Key);
        grouped.OrderByDescending(g => g.Count());
        grouped.Select(g => g.Key);
        Action a5 = () => dupGroupOrder.EvaluatePaged(empty, filter);
        a5.Should().Throw<DuplicateOrderChainException>();

        var orderWithDistinctProj = new Specification<Customer, string>();
        orderWithDistinctProj.Query.OrderBy(x => x.Id).Distinct().Select(x => x.Group);
        Action a6 = () => orderWithDistinctProj.EvaluatePaged(empty, filter);
        a6.Should().Throw<NotSupportedException>();

        var orderWithProjectedOrderBy = new Specification<Customer, string>();
        orderWithProjectedOrderBy.Query.OrderBy(x => x.Id).Select(x => x.FirstName).OrderBy(x => x);
        Action a7 = () => orderWithProjectedOrderBy.EvaluatePaged(empty, filter);
        a7.Should().Throw<NotSupportedException>();

        var orderWithGroupBy = new Specification<Customer, string>();
        orderWithGroupBy.Query.OrderBy(x => x.Id).GroupBy(x => x.Group).Select(g => g.Key);
        Action a8 = () => orderWithGroupBy.EvaluatePaged(empty, filter);
        a8.Should().Throw<NotSupportedException>();

        var groupOrderWithDistinct = new Specification<Customer, string>();
        groupOrderWithDistinct.Query.GroupBy(x => x.Group).OrderBy(g => g.Key).Select(g => g.Key).Distinct();
        Action a9 = () => groupOrderWithDistinct.EvaluatePaged(empty, filter);
        a9.Should().Throw<NotSupportedException>();

        var groupOrderWithPostSelect = new Specification<Customer, string>();
        groupOrderWithPostSelect.Query.GroupBy(x => x.Group).OrderBy(g => g.Key).Select(g => g.Key).OrderBy(k => k);
        Action a10 = () => groupOrderWithPostSelect.EvaluatePaged(empty, filter);
        a10.Should().Throw<NotSupportedException>();

        var mixedCrossStage = new Specification<Customer, string>();
        mixedCrossStage.Query.Skip(1).Select(x => x.FirstName).Take(2);
        FluentActions.Invoking(() => mixedCrossStage.EvaluatePaged(empty, filter))
            .Should().Throw<NotSupportedException>().WithMessage("*combines entity Skip or Take with post-projection Skip or Take*");

        var entitySkipWithDistinct = new Specification<Customer, string>();
        entitySkipWithDistinct.Query.Skip(1).Select(x => x.Group).Distinct();
        FluentActions.Invoking(() => entitySkipWithDistinct.EvaluatePaged(empty, filter))
            .Should().Throw<NotSupportedException>().WithMessage("*entity Skip or Take before a distinct projection*");

        var entitySkipWithResultOrder = new Specification<Customer, string>();
        entitySkipWithResultOrder.Query.Skip(1).Select(x => x.FirstName).OrderBy(n => n);
        FluentActions.Invoking(() => entitySkipWithResultOrder.EvaluatePaged(empty, filter))
            .Should().Throw<NotSupportedException>().WithMessage("*entity Skip or Take before post-projection OrderBy*");

        var entityTakeZeroGroupBy = new Specification<Customer, string>();
        entityTakeZeroGroupBy.Query.Take(0).GroupBy(x => x.Group).Select(g => g.Key);
        FluentActions.Invoking(() => entityTakeZeroGroupBy.EvaluatePaged(empty, filter))
            .Should().Throw<NotSupportedException>().WithMessage("*entity Skip or Take before GroupBy*");
    }

    [Fact]
    public void EvaluatePaged_RespectsDerivedEvaluator_AndRoutesToForeignIInMemorySpecificationEvaluator()
    {
        List<Customer> data = [new(1, "A", "xy", "G1"), new(2, "B", "xy", "G2"), new(3, "C", "xy", "G1")];
        var filter = new PagingFilter { Page = 1, PageSize = 10 };

        var derivedSpec = new DerivedEvaluatorSpec();
        var derivedResult = derivedSpec.EvaluatePaged(data, filter);
        derivedResult.Items.Select(x => x.Id).Should().Equal(1, 3);
        derivedResult.Pagination.TotalItems.Should().Be(2);

        // An evaluator that doesn't derive from InMemorySpecificationEvaluator gets both overloads of each EvaluatePaged.
        var foreignEntitySpec = new ForeignEvaluatorEntitySpec();
        foreignEntitySpec.EvaluatePaged(data, filter).Pagination.Page.Should().Be(ForeignEvaluator.MarkerPage);
        foreignEntitySpec.EvaluatePaged(data, filter, PaginationSettings.Default).Pagination.PageSize.Should().Be(ForeignEvaluator.MarkerSettingsPageSize);

        var foreignProjSpec = new ForeignEvaluatorProjectionSpec();
        foreignProjSpec.EvaluatePaged(data, filter).Pagination.Page.Should().Be(ForeignEvaluator.MarkerPage);
        foreignProjSpec.EvaluatePaged(data, filter, PaginationSettings.Default).Pagination.PageSize.Should().Be(ForeignEvaluator.MarkerSettingsPageSize);
    }

    [Fact]
    public void EvaluatePaged_HandlesIListAndIReadOnlyListSources_OnEmptySpec()
    {
        var spec = new Specification<Customer>();
        var filter = new PagingFilter { Page = 2, PageSize = 2 };

        IList<Customer> arraySource = new[]
        {
            new Customer(1, "A", "xy"),
            new Customer(2, "B", "xy"),
            new Customer(3, "C", "xy"),
            new Customer(4, "D", "xy"),
            new Customer(5, "E", "xy"),
        };
        var fromArray = spec.EvaluatePaged(arraySource, filter);
        fromArray.Items.Select(x => x.Id).Should().Equal(3, 4);
        fromArray.Pagination.Should().BeEquivalentTo(new Pagination(2, 2, 5, 3, true, true));

        IReadOnlyList<Customer> readOnlyOnly = new ReadOnlyListOnly<Customer>(arraySource);
        var fromReadOnly = spec.EvaluatePaged(readOnlyOnly, filter);
        fromReadOnly.Items.Select(x => x.Id).Should().Equal(3, 4);
        fromReadOnly.Pagination.Should().BeEquivalentTo(new Pagination(2, 2, 5, 3, true, true));

        var emptyArray = Array.Empty<Customer>();
        var fromEmptyArray = spec.EvaluatePaged(emptyArray, filter);
        fromEmptyArray.Items.Should().BeEmpty();
        fromEmptyArray.Pagination.Should().BeEquivalentTo(new Pagination(1, 2, 0, 1, false, false));
    }

    [Fact]
    public void EvaluatePaged_EnumeratesSinglePassSourceOnce_AcrossSelectManyDistinctProjectedOrderByAndGroupBy()
    {
        List<CustomerWithMails> withMails =
        [
            new(1, "A", ["m2", "m1"]),
            new(2, "B", ["m1", "m3"]),
            new(3, "C", ["m4"]),
        ];
        var filter = new PagingFilter { Page = 1, PageSize = 2 };

        var selectManySpec = new Specification<CustomerWithMails, string>();
        selectManySpec.Query.OrderBy(x => x.Id).SelectMany(x => x.Emails);
        var s1 = new SinglePassEnumerable<CustomerWithMails>(withMails);
        selectManySpec.EvaluatePaged(s1, filter).Pagination.TotalItems.Should().Be(5);
        s1.EnumerationCount.Should().Be(1);

        var distinctSpec = new Specification<CustomerWithMails, string>();
        distinctSpec.Query.SelectMany(x => x.Emails).Distinct().OrderBy(x => x);
        var s2 = new SinglePassEnumerable<CustomerWithMails>(withMails);
        distinctSpec.EvaluatePaged(s2, filter).Pagination.TotalItems.Should().Be(4);
        s2.EnumerationCount.Should().Be(1);

        var groupSpec = new Specification<CustomerWithMails, string>();
        groupSpec.Query.GroupBy(x => x.FirstName).OrderBy(g => g.Key).Select(g => g.Key);
        var s3 = new SinglePassEnumerable<CustomerWithMails>(withMails);
        groupSpec.EvaluatePaged(s3, filter).Pagination.TotalItems.Should().Be(3);
        s3.EnumerationCount.Should().Be(1);
    }

    [Fact]
    public void EvaluatePaged_DispatchesToOverriddenEvaluatePaged_AndRejectsEntitySkipZeroWithGroupBy()
    {
        var filter = new PagingFilter { Page = 1, PageSize = 10 };
        var entityOverride = new OverridingEvaluatorEntitySpec();
        entityOverride.EvaluatePaged([new(1, "A", "xy")], filter).Pagination.TotalItems.Should().Be(99);

        var projOverride = new OverridingEvaluatorProjectionSpec();
        projOverride.EvaluatePaged([new(1, "A", "xy")], filter).Items.Should().Equal("overridden");

        var entitySkipZeroGroupBy = new Specification<Customer, string>();
        entitySkipZeroGroupBy.Query.Skip(0).GroupBy(x => x.Group).Select(g => g.Key);
        Action act = () => entitySkipZeroGroupBy.EvaluatePaged([], filter);
        act.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void EvaluatePaged_ProjectsStreamingPlainSelectLive_AndHandlesClampedAndExtremeFilters()
    {
        var selectorCalls = 0;
        Action onSelect = () => selectorCalls++;

        var spec = new Specification<int[], int>();
        spec.Query.Select(row => ReadBufferedRow(row, onSelect));

        var interior = spec.EvaluatePaged(BufferedRows(5), new PagingFilter { Page = 2, PageSize = 2 });
        interior.Items.Should().Equal(3, 4);
        interior.Pagination.Should().BeEquivalentTo(new Pagination(2, 2, 5, 3, true, true));
        selectorCalls.Should().Be(2);

        selectorCalls = 0;
        var singlePass = new SinglePassEnumerable<int[]>([[1], [2], [3], [4], [5]]);
        var clamped = spec.EvaluatePaged(singlePass, new PagingFilter { Page = 99, PageSize = 2 });
        clamped.Items.Should().Equal(5);
        clamped.Pagination.Should().BeEquivalentTo(new Pagination(3, 2, 5, 3, true, false));
        singlePass.EnumerationCount.Should().Be(1);
        selectorCalls.Should().Be(1);

        var maxSettings = new PaginationSettings(10, int.MaxValue);
        var extreme = spec.EvaluatePaged(new SinglePassEnumerable<int[]>([[1], [2], [3]]), new PagingFilter { Page = int.MaxValue, PageSize = int.MaxValue }, maxSettings);
        extreme.Items.Should().Equal(1, 2, 3);
        extreme.Pagination.Should().BeEquivalentTo(new Pagination(1, int.MaxValue, 3, 1, false, false));

        static IEnumerable<int[]> BufferedRows(int count)
        {
            var buffer = new int[1];
            for (var i = 1; i <= count; i++)
            {
                buffer[0] = i;
                yield return buffer;
            }
        }
    }

    [Fact]
    public void EvaluatePaged_FilterOnlySpecificationOverloads_DispatchToEvaluatorsFilterOnlyOverride()
    {
        int[] rows = [1, 2, 3];
        var filter = new PagingFilter();

        var entitySpec = new SmallPagesEntitySpec();
        var directEntity = SmallPagesEvaluator.Instance.EvaluatePaged(rows, entitySpec, filter);
        var viaEntitySpec = entitySpec.EvaluatePaged(rows, filter);
        directEntity.Items.Should().Equal(1);
        viaEntitySpec.Items.Should().Equal(1);
        viaEntitySpec.Pagination.Should().BeEquivalentTo(directEntity.Pagination);

        var projSpec = new SmallPagesProjectionSpec();
        var directProj = SmallPagesEvaluator.Instance.EvaluatePaged(rows, projSpec, filter);
        var viaProjSpec = projSpec.EvaluatePaged(rows, filter);
        directProj.Items.Should().Equal("1");
        viaProjSpec.Items.Should().Equal("1");
        viaProjSpec.Pagination.Should().BeEquivalentTo(directProj.Pagination);
    }

    [Fact]
    public void EvaluatePaged_SnapshotsFilterOnceBeforeEnumerating_AcrossEntityAndPlainSelect()
    {
        var entityFilter = new CountingPagingFilter { Page = 1, PageSize = 2 };
        var entityResult = new Specification<int>().EvaluatePaged(MutatingRows(entityFilter), entityFilter);

        entityFilter.PageReads.Should().Be(1);
        entityFilter.PageSizeReads.Should().Be(1);
        entityResult.Items.Should().Equal(1, 2);
        entityResult.Pagination.Should().BeEquivalentTo(new Pagination(1, 2, 6, 3, false, true));

        var selectFilter = new CountingPagingFilter { Page = 1, PageSize = 2 };
        var selectSpec = new Specification<int, int>();
        selectSpec.Query.Select(x => x * 10);
        var selectResult = selectSpec.EvaluatePaged(MutatingRows(selectFilter), selectFilter);

        selectFilter.PageReads.Should().Be(1);
        selectFilter.PageSizeReads.Should().Be(1);
        selectResult.Items.Should().Equal(10, 20);
        selectResult.Pagination.Should().BeEquivalentTo(new Pagination(1, 2, 6, 3, false, true));

        static IEnumerable<int> MutatingRows(CountingPagingFilter filter)
        {
            for (var i = 1; i <= 6; i++)
                yield return i;
            filter.Page = 3;
            filter.PageSize = 5;
        }
    }

    [Fact]
    public void EvaluatePaged_ThrowsOverflowException_WhenStreamingCountExceedsIntMaxValue()
    {
        var filter = new PagingFilter { Page = 1, PageSize = 2 };

        var entitySpec = new Specification<int>();
        Action entityAct = () => entitySpec.EvaluatePaged(new OverflowEnumerable(), filter);
        entityAct.Should().Throw<OverflowException>();

        var selectSpec = new Specification<int, int>();
        selectSpec.Query.Select(x => x);
        Action selectAct = () => selectSpec.EvaluatePaged(new OverflowEnumerable(), filter);
        selectAct.Should().Throw<OverflowException>();
    }

    private static int ReadBufferedRow(int[] row, Action onSelect)
    {
        onSelect();
        return row[0];
    }

    private static string RecordSelect(Customer c, Action onSelect)
    {
        onSelect();
        return c.FirstName;
    }

    private sealed class SinglePassEnumerable<T>(IEnumerable<T> inner) : IEnumerable<T>
    {
        public int EnumerationCount { get; private set; }

        public IEnumerator<T> GetEnumerator()
        {
            EnumerationCount++;
            if (EnumerationCount > 1)
                throw new InvalidOperationException("Enumerated more than once.");
            return inner.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ReadOnlyListOnly<T>(IList<T> inner) : IReadOnlyList<T>
    {
        public T this[int index] => inner[index];
        public int Count => inner.Count;
        public IEnumerator<T> GetEnumerator() => inner.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ForeignEvaluator : IInMemorySpecificationEvaluator
    {
        public IEnumerable<TResult> Evaluate<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification) => [];
        public IEnumerable<T> Evaluate<T>(IEnumerable<T> source, ISpecification<T> specification) => [];

        public const int MarkerPage = 42;
        public const int MarkerSettingsPageSize = 7;

        public PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter)
            => new([], new Pagination(MarkerPage, 1, 0, 0, false, false));
        public PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter, PaginationSettings settings)
            => new([], new Pagination(1, MarkerSettingsPageSize, 0, 0, false, false));
        public PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter)
            => new([], new Pagination(MarkerPage, 1, 0, 0, false, false));
        public PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter, PaginationSettings settings)
            => new([], new Pagination(1, MarkerSettingsPageSize, 0, 0, false, false));
    }

    private sealed class ForeignEvaluatorEntitySpec : Specification<Customer>
    {
        protected override IInMemorySpecificationEvaluator Evaluator { get; } = new ForeignEvaluator();
    }

    private sealed class ForeignEvaluatorProjectionSpec : Specification<Customer, string>
    {
        protected override IInMemorySpecificationEvaluator Evaluator { get; } = new ForeignEvaluator();
        public ForeignEvaluatorProjectionSpec() => Query.Select(x => x.FirstName);
    }

    private sealed class G1OnlyEvaluator : IInMemoryEvaluator
    {
        public bool AppliesTo(SpecificationEvaluationStage stage) => true;

        public IEnumerable<T> Evaluate<T>(IEnumerable<T> query, ISpecification<T> specification)
            => query.Where(item => item is not Customer c || c.Group == "G1");
    }

    private sealed class DerivedEvaluator : InMemorySpecificationEvaluator
    {
        public DerivedEvaluator()
        {
            Evaluators.Insert(0, new G1OnlyEvaluator());
        }
    }

    private sealed class DerivedEvaluatorSpec : Specification<Customer>
    {
        protected override IInMemorySpecificationEvaluator Evaluator { get; } = new DerivedEvaluator();
        public DerivedEvaluatorSpec() => Query.OrderBy(x => x.Id);
    }

    private sealed class OverridingInMemoryEvaluator : InMemorySpecificationEvaluator
    {
        public override PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter, PaginationSettings settings)
            => new([], new Pagination(1, 10, 99, 10, false, true));

        public override PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter, PaginationSettings settings)
            => new([(TResult)(object)"overridden"], new Pagination(1, 10, 1, 1, false, false));
    }

    private sealed class OverridingEvaluatorEntitySpec : Specification<Customer>
    {
        protected override IInMemorySpecificationEvaluator Evaluator { get; } = new OverridingInMemoryEvaluator();
    }

    private sealed class OverridingEvaluatorProjectionSpec : Specification<Customer, string>
    {
        protected override IInMemorySpecificationEvaluator Evaluator { get; } = new OverridingInMemoryEvaluator();
        public OverridingEvaluatorProjectionSpec() => Query.Select(x => x.FirstName);
    }

    private sealed class SmallPagesEvaluator : InMemorySpecificationEvaluator
    {
        public static SmallPagesEvaluator Instance { get; } = new();

        public override PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter)
            => base.EvaluatePaged(source, specification, filter, new PaginationSettings(1, 1));

        public override PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter)
            => base.EvaluatePaged(source, specification, filter, new PaginationSettings(1, 1));
    }

    private sealed class SmallPagesEntitySpec : Specification<int>
    {
        protected override IInMemorySpecificationEvaluator Evaluator => SmallPagesEvaluator.Instance;
    }

    private sealed class SmallPagesProjectionSpec : Specification<int, string>
    {
        public SmallPagesProjectionSpec() => Query.Select(x => x.ToString());
        protected override IInMemorySpecificationEvaluator Evaluator => SmallPagesEvaluator.Instance;
    }

    private sealed class CountingPagingFilter : IPagingFilter
    {
        private int? _page;
        private int? _pageSize;

        public int PageReads { get; private set; }
        public int PageSizeReads { get; private set; }

        public int? Page
        {
            get
            {
                PageReads++;
                return _page;
            }
            set => _page = value;
        }

        public int? PageSize
        {
            get
            {
                PageSizeReads++;
                return _pageSize;
            }
            set => _pageSize = value;
        }
    }

    private sealed class OverflowEnumerable : IEnumerable<int>
    {
        public IEnumerator<int> GetEnumerator() => new Enumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private sealed class Enumerator : IEnumerator<int>
        {
            private long _remaining = (long)int.MaxValue + 1;

            public int Current => 0;
            object IEnumerator.Current => 0;

            public bool MoveNext()
            {
                if (_remaining <= 0)
                    return false;
                _remaining--;
                return true;
            }

            public void Reset() => _remaining = (long)int.MaxValue + 1;
            public void Dispose() { }
        }
    }

    [Fact]
    public void SinglePassOrdering_EvaluatePaged_EnumeratedAtMostOnce()
    {
        var source = new Customer[]
        {
            new(1, "A", "x", "G1"),
            new(2, "B", "y", "G1"),
            new(3, "C", "z", "G2"),
        };
        var filter = new PagingFilter { Page = 1, PageSize = 2 };

        var reimplEntity = new SinglePassReimplOrderPagedSpec();
        reimplEntity.EvaluatePaged(source, filter).Items.Should().Equal(3, 2);
        reimplEntity.OrderEnumerations.Should().Be(1);

        var reimplGroup = new SinglePassReimplGroupedPagedSpec();
        reimplGroup.EvaluatePaged(source, filter).Items.Should().Equal("G2", "G1");
        reimplGroup.OrderEnumerations.Should().BeLessThanOrEqualTo(1);
        reimplGroup.ResultOrderEnumerations.Should().Be(1);

        var customSkipZero = new CustomSinglePassSkipZeroPagedSpec();
        customSkipZero.EvaluatePaged(source, filter).Items.Should().Equal(3, 2);
        customSkipZero.OrderEnumerations.Should().Be(1);
        customSkipZero.ResultOrderEnumerations.Should().BeLessThanOrEqualTo(1);
    }

    [Fact]
    public void SkipZero_InvalidNormalSpecs_PreserveValidationPrecedence()
    {
        var source = new Customer[] { new(1, "A", "x", "G1"), new(2, "B", "y", "G2") };
        var filter = new PagingFilter { Page = 1, PageSize = 2 };

        var skipZeroDistinctNoSelect = Specification.For<Customer, int>(q =>
        {
            q.Skip(0);
            q.Distinct();
        });
        FluentActions.Invoking(() => skipZeroDistinctNoSelect.EvaluatePaged(source, filter))
            .Should().Throw<SelectorNotFoundException>();

        var skipZeroDistinctWithSelect = Specification.For<Customer, int>(q =>
        {
            q.Skip(0);
            q.Distinct();
            q.Select(c => c.Id);
        });
        FluentActions.Invoking(() => skipZeroDistinctWithSelect.EvaluatePaged(source, filter))
            .Should().Throw<NotSupportedException>().WithMessage("*applies entity Skip or Take before a distinct projection*");

        var orderSkipZeroResultOrder = Specification.For<Customer, int>(q =>
        {
            q.OrderBy(c => c.Id);
            q.Skip(0);
            q.Select(c => c.Id).OrderBy(x => x);
        });
        FluentActions.Invoking(() => orderSkipZeroResultOrder.EvaluatePaged(source, filter))
            .Should().Throw<NotSupportedException>().WithMessage("*applies entity Skip or Take before post-projection OrderBy*");
    }

    private sealed class StrictOnceEnumerable<T>(params T[] items) : IEnumerable<T>
    {
        public int Enumerations { get; private set; }

        public IEnumerator<T> GetEnumerator()
        {
            Enumerations++;
            if (Enumerations > 1)
                throw new InvalidOperationException($"Enumerated {Enumerations} times.");

            foreach (var item in items)
                yield return item;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class SinglePassReimplOrderPagedSpec : Specification<Customer, int>, ISpecification<Customer>
    {
        private readonly StrictOnceEnumerable<OrderExpressionInfo<Customer>> _orders =
            new(OrderExpressionInfo<Customer>.Create(c => c.Id, OrderTypeEnum.OrderByDescending));

        public SinglePassReimplOrderPagedSpec() => Query.Select(c => c.Id);
        public int OrderEnumerations => _orders.Enumerations;
        IEnumerable<OrderExpressionInfo<Customer>> ISpecification<Customer>.OrderExpressions => _orders;
    }

    private sealed class SinglePassReimplGroupedPagedSpec : Specification<Customer, string>, ISpecification<Customer, string>
    {
        private readonly StrictOnceEnumerable<OrderExpressionInfo<Customer>> _orders = new();
        private readonly StrictOnceEnumerable<OrderExpressionInfo<string>> _resultOrders =
            new(OrderExpressionInfo<string>.Create(k => k, OrderTypeEnum.OrderByDescending));

        public SinglePassReimplGroupedPagedSpec() => Query.GroupBy(c => c.Group).Select(g => g.Key);
        public int OrderEnumerations => _orders.Enumerations;
        public int ResultOrderEnumerations => _resultOrders.Enumerations;
        IEnumerable<OrderExpressionInfo<Customer>> ISpecification<Customer>.OrderExpressions => _orders;
        IEnumerable<OrderExpressionInfo<string>> ISpecification<Customer, string>.ResultOrderExpressions => _resultOrders;
    }

    private sealed class CustomSinglePassSkipZeroPagedSpec : ISpecification<Customer, int>
    {
        private readonly StrictOnceEnumerable<OrderExpressionInfo<Customer>> _orders =
            new(OrderExpressionInfo<Customer>.Create(c => c.Id, OrderTypeEnum.OrderByDescending));
        private readonly StrictOnceEnumerable<OrderExpressionInfo<int>> _resultOrders = new();

        public int OrderEnumerations => _orders.Enumerations;
        public int ResultOrderEnumerations => _resultOrders.Enumerations;

        public Expression<Func<Customer, int>>? Selector => c => c.Id;
        public Expression<Func<Customer, IEnumerable<int>>>? SelectorMany => null;
        public Func<IEnumerable<int>, IEnumerable<int>>? PostProcessingAction => null;
        Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<int>> ResultOrderExpressions => _resultOrders;
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => _orders;
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => 0;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IsDistinct => false;
        public IEnumerable<int> Evaluate(IEnumerable<Customer> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
        IEnumerable<Customer> ISpecification<Customer>.Evaluate(IEnumerable<Customer> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, (ISpecification<Customer>)this);
        public bool IsSatisfiedBy(Customer entity) => true;
        public PagedResult<int> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
        public PagedResult<int> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
        PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Customer>)this, filter);
        PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Customer>)this, filter, settings);
    }
}
