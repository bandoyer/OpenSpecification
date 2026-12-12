using System.Reflection;
using OpenSpecification.Paging;

namespace Tests;

// #84: IsDistinct, IgnoredQueryFilters, ResultOrderExpressions, IsGrouped and EvaluatePaged live on the interfaces, so
// a reader or a hand-written implementation sees what Specification<T> / Specification<T, TResult> carry.
public class InterfaceConsolidationTests
{
    private sealed record City(int Id, string Name, string Continent);

    private static readonly City[] Cities =
    [
        new(1, "Paris", "Europe"),
        new(2, "Lima", "America"),
        new(3, "Rome", "Europe"),
        new(4, "Oslo", "Europe"),
        new(5, "Quito", "America"),
        new(6, "Accra", "Africa"),
    ];

    [Fact]
    public void BuilderOutput_ReadThroughTheInterfaces()
    {
        var entity = new Specification<City>();
        entity.Query.Distinct().IgnoreQueryFilters("Tenant");
        var ordered = new Specification<City, string>();
        ordered.Query.Select(c => c.Name).OrderBy(n => n.Length).ThenByDescending(n => n).Skip(1).Take(2);
        var grouped = new Specification<City, string>();
        grouped.Query.GroupBy(c => c.Continent).Select(g => g.Key);
        var plain = new Specification<City, string>();
        plain.Query.Select(c => c.Name);

        ISpecification<City> entityInterface = entity;
        ISpecification<City, string> orderedInterface = ordered;
        ISpecification<City, string> groupedInterface = grouped;
        ISpecification<City, string> plainInterface = plain;

        entityInterface.IsDistinct.Should().BeTrue();
        entityInterface.IgnoredQueryFilters.Should().Equal("Tenant");
        orderedInterface.ResultOrderExpressions.Select(o => (o.OrderType, o.KeySelector.ReturnType)).Should().Equal(
            (OrderTypeEnum.OrderBy, typeof(int)),
            (OrderTypeEnum.ThenByDescending, typeof(string)));
        orderedInterface.IsGrouped.Should().BeFalse();
        orderedInterface.ResultSkip.Should().Be(1);
        orderedInterface.ResultTake.Should().Be(2);
        groupedInterface.IsGrouped.Should().BeTrue();
        plainInterface.IsDistinct.Should().BeFalse();
        plainInterface.IgnoredQueryFilters.Should().BeEmpty();
        plainInterface.ResultOrderExpressions.Should().BeEmpty();
        plainInterface.ResultSkip.Should().Be(-1);
        plainInterface.ResultTake.Should().Be(-1);
        plainInterface.IsGrouped.Should().BeFalse();
    }

    [Fact]
    public void ResultOrderExpressions_IncludesAStepAddedAfterARead()
    {
        var spec = new Specification<City, string>();
        var ordered = spec.Query.Select(c => c.Name).OrderBy(n => n.Length);
        spec.ResultOrderExpressions.Should().HaveCount(1);

        ordered.ThenBy(n => n);

        spec.ResultOrderExpressions.Select(o => o.OrderType).Should().Equal(OrderTypeEnum.OrderBy, OrderTypeEnum.ThenBy);
    }

    [Fact]
    public void HandWrittenDistinctSpec_EvaluatesLikeTheBuiltOne()
    {
        var inner = new Specification<City, string>();
        inner.Query.Select(c => c.Continent);
        var handWritten = new HandWrittenSpec<City, string>(inner) { IsDistinct = true };
        var built = new Specification<City, string>();
        built.Query.Select(c => c.Continent).Distinct();

        var expected = built.Evaluate(Cities).ToList();

        expected.Should().Equal("Europe", "America", "Africa");
        InMemorySpecificationEvaluator.Default.Evaluate(Cities, handWritten).Should().Equal(expected);
        InMemorySpecificationEvaluator.Default.Evaluate(Cities, (ISpecification<City>)handWritten).Should().HaveCount(6);
    }

    [Fact]
    public void HandWrittenResultOrderedSpec_EvaluatesLikeTheBuiltOne()
    {
        var inner = new Specification<City, string>();
        inner.Query.Select(c => c.Name);
        var handWritten = new HandWrittenSpec<City, string>(inner)
        {
            ResultOrderExpressions =
            [
                OrderExpressionInfo<string>.Create(n => n.Length, OrderTypeEnum.OrderBy),
                OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.ThenByDescending),
            ],
        };
        var built = new Specification<City, string>();
        built.Query.Select(c => c.Name).OrderBy(n => n.Length).ThenByDescending(n => n);

        var expected = built.Evaluate(Cities).ToList();

        expected.Should().Equal("Rome", "Oslo", "Lima", "Quito", "Paris", "Accra");
        InMemorySpecificationEvaluator.Default.Evaluate(Cities, handWritten).Should().Equal(expected);
        handWritten.EvaluatePaged(Cities, new PagingFilter { Page = 2, PageSize = 2 }).Items.Should().Equal("Lima", "Quito");
    }

    [Fact]
    public void HandWrittenSpec_WithResultOrderingAndEntityOrderBy_Throws()
    {
        var inner = new Specification<City, string>();
        inner.Query.OrderBy(c => c.Id).Select(c => c.Name);
        var handWritten = new HandWrittenSpec<City, string>(inner)
        {
            ResultOrderExpressions = [OrderExpressionInfo<string>.Create(n => n, OrderTypeEnum.OrderBy)],
        };

        FluentActions.Invoking(() => InMemorySpecificationEvaluator.Default.Evaluate(Cities, handWritten).ToList())
            .Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void HandWrittenSpec_ReturningIsGroupedTrue_ThrowsNotSupportedException()
    {
        var inner = new Specification<City, string>();
        inner.Query.Select(c => c.Name);
        var handWritten = new HandWrittenSpec<City, string>(inner) { IsGrouped = true };

        FluentActions.Invoking(() => InMemorySpecificationEvaluator.Default.Evaluate(Cities, handWritten).ToList())
            .Should().Throw<NotSupportedException>()
            .WithMessage("*HandWrittenSpec*IsGrouped = true*Specification<T, TResult>*");
        FluentActions.Invoking(() => handWritten.EvaluatePaged(Cities, new PagingFilter { Page = 1, PageSize = 2 }))
            .Should().Throw<NotSupportedException>()
            .WithMessage("*HandWrittenSpec*IsGrouped = true*");
    }

    [Fact]
    public void EvaluatePaged_ThroughTheInterfaces_ReturnsTheClassCallsPage()
    {
        var entity = new Specification<City>();
        entity.Query.OrderBy(c => c.Name);
        var projection = new Specification<City, string>();
        projection.Query.Select(c => c.Name).OrderBy(n => n);
        var filter = new PagingFilter { Page = 2, PageSize = 2 };
        var settings = new PaginationSettings(2, 10);
        ISpecification<City> entityInterface = entity;
        ISpecification<City, string> projectionInterface = projection;
        IInMemorySpecificationEvaluator evaluator = InMemorySpecificationEvaluator.Default;

        var entityPage = entity.EvaluatePaged(Cities, filter);
        var projectionPage = projection.EvaluatePaged(Cities, filter);

        entityPage.Items.Select(c => c.Name).Should().Equal("Oslo", "Paris");
        projectionPage.Items.Should().Equal("Oslo", "Paris");
        foreach (var page in new[] { entityInterface.EvaluatePaged(Cities, filter), entityInterface.EvaluatePaged(Cities, filter, settings), evaluator.EvaluatePaged(Cities, entityInterface, filter), evaluator.EvaluatePaged(Cities, entityInterface, filter, settings) })
        {
            page.Items.Should().Equal(entityPage.Items);
            page.Pagination.Should().BeEquivalentTo(entityPage.Pagination);
        }
        foreach (var page in new[] { projectionInterface.EvaluatePaged(Cities, filter), projectionInterface.EvaluatePaged(Cities, filter, settings), evaluator.EvaluatePaged(Cities, projectionInterface, filter), evaluator.EvaluatePaged(Cities, projectionInterface, filter, settings) })
        {
            page.Items.Should().Equal(projectionPage.Items);
            page.Pagination.Should().BeEquivalentTo(projectionPage.Pagination);
        }
    }

    [Fact]
    public void BuiltInOrderingUsesTheBuilderEvenWhenTheInterfaceIsReimplemented()
    {
        string[] names = ["Z", "A", "A"];
        ISpecification<string, string> ordered = new ReimplementedOrdering();
        ISpecification<string, string> grouped = new ReimplementedGrouped();
        ISpecification<string> distinct = new ReimplementedDistinct();

        InMemorySpecificationEvaluator.Default.Evaluate(names, ordered).Should().Equal("Z", "A", "A");
        ordered.EvaluatePaged(names, new PagingFilter { Page = 1, PageSize = 2 }).Items.Should().Equal("Z", "A");
        InMemorySpecificationEvaluator.Default.Evaluate(names, distinct).Should().Equal("Z", "A");
        FluentActions.Invoking(() => InMemorySpecificationEvaluator.Default.Evaluate(names, grouped).ToList())
            .Should().Throw<NotSupportedException>().WithMessage("*ReimplementedGrouped*IsGrouped = true*");
    }

    [Fact]
    public void RemovedSideInterfacesAndResultOrderStep_NoLongerExist()
    {
        var types = typeof(ISpecification<>).Assembly.GetTypes().Select(t => t.Name.Split('`')[0]).ToHashSet();

        types.Should().NotContain(["IDistinctSpecification", "IIgnoredQueryFiltersSpecification", "ResultOrderStep"]);
    }

    [Theory]
    [InlineData(typeof(ISpecification<>), "IsDistinct", "IgnoredQueryFilters", "EvaluatePaged(IEnumerable`1,IPagingFilter)", "EvaluatePaged(IEnumerable`1,IPagingFilter,PaginationSettings)")]
    [InlineData(typeof(ISpecification<,>), "ResultOrderExpressions", "ResultSkip", "ResultTake", "IsGrouped", "EvaluatePaged(IEnumerable`1,IPagingFilter)", "EvaluatePaged(IEnumerable`1,IPagingFilter,PaginationSettings)")]
    [InlineData(typeof(IInMemorySpecificationEvaluator), "EvaluatePaged(IEnumerable`1,ISpecification`2,IPagingFilter)", "EvaluatePaged(IEnumerable`1,ISpecification`2,IPagingFilter,PaginationSettings)", "EvaluatePaged(IEnumerable`1,ISpecification`1,IPagingFilter)", "EvaluatePaged(IEnumerable`1,ISpecification`1,IPagingFilter,PaginationSettings)")]
    [InlineData(typeof(IReadRepositoryBase<>), "CountAsync(ISpecification`2,CancellationToken)", "AnyAsync(ISpecification`2,CancellationToken)", "PagedListAsync(ISpecification`1,IPagingFilter,CancellationToken)", "PagedListAsync(ISpecification`2,IPagingFilter,CancellationToken)")]
    [InlineData(typeof(IRepositoryBase<>), "ExecuteDeleteAsync(ISpecification`1,CancellationToken)")]
    public void Interfaces_DeclareTheV11Members(Type type, params string[] members)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var declared = type.GetProperties(flags).Select(p => p.Name)
            .Concat(type.GetMethods(flags).Where(m => !m.IsSpecialName)
                .Select(m => $"{m.Name}({string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name))})"));

        declared.Should().Contain(members);
    }

    private sealed class ReimplementedOrdering : Specification<string, string>, ISpecification<string, string>
    {
        public ReimplementedOrdering() => Query.Select(x => x).OrderByDescending(x => x);

        IEnumerable<OrderExpressionInfo<string>> ISpecification<string, string>.ResultOrderExpressions
            => [OrderExpressionInfo<string>.Create(x => x, OrderTypeEnum.OrderBy)];
    }

    private sealed class ReimplementedGrouped : Specification<string, string>, ISpecification<string, string>
    {
        public ReimplementedGrouped() => Query.Select(x => x);

        bool ISpecification<string, string>.IsGrouped => true;
    }

    private sealed class ReimplementedDistinct : Specification<string>, ISpecification<string>
    {
        bool ISpecification<string>.IsDistinct => true;
    }

    // Hand-written: forwards the 10.x members to a built specification and returns its own v11 members.
    private sealed class HandWrittenSpec<T, TResult>(Specification<T, TResult> inner) : ISpecification<T, TResult>
    {
        private ISpecification<T, TResult> Inner => inner;

        public bool IsDistinct { get; init; }
        public IEnumerable<string> IgnoredQueryFilters { get; init; } = [];
        public IEnumerable<OrderExpressionInfo<TResult>> ResultOrderExpressions { get; init; } = [];
        public int ResultSkip { get; init; } = -1;
        public int ResultTake { get; init; } = -1;
        public bool IsGrouped { get; init; }

        public Expression<Func<T, TResult>>? Selector => Inner.Selector;
        public Expression<Func<T, IEnumerable<TResult>>>? SelectorMany => Inner.SelectorMany;
        public Func<IEnumerable<TResult>, IEnumerable<TResult>>? PostProcessingAction => null;
        public Dictionary<string, object> Items => Inner.Items;
        public IEnumerable<WhereExpressionInfo<T>> WhereExpressions => Inner.WhereExpressions;
        public IEnumerable<OrderExpressionInfo<T>> OrderExpressions => Inner.OrderExpressions;
        public IEnumerable<IncludeExpressionInfo<T>> IncludeExpressions => Inner.IncludeExpressions;
        public IEnumerable<string> IncludeStrings => Inner.IncludeStrings;
        public IEnumerable<SearchExpressionInfo<T>> SearchCriterias => Inner.SearchCriterias;
        public int Take => Inner.Take;
        public int Skip => Inner.Skip;
        Func<IEnumerable<T>, IEnumerable<T>>? ISpecification<T>.PostProcessingAction => null;
        public IEnumerable<string> QueryTags => Inner.QueryTags;
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;

        public IEnumerable<TResult> Evaluate(IEnumerable<T> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
        IEnumerable<T> ISpecification<T>.Evaluate(IEnumerable<T> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, (ISpecification<T>)this);
        public bool IsSatisfiedBy(T entity) => Inner.IsSatisfiedBy(entity);
        public PagedResult<TResult> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
        public PagedResult<TResult> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
        PagedResult<T> ISpecification<T>.EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<T>)this, filter);
        PagedResult<T> ISpecification<T>.EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<T>)this, filter, settings);
    }
}
