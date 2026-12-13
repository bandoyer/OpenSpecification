using System.Data.Common;
using System.Linq.Expressions;
using System.Threading;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification.Paging;

namespace Tests.Evaluators;

// #136: through EF Core, a misbuilt specification's exception names its type and says how to fix it, before any SQL.
[Collection("SharedCollection")]
public class ActionableExceptionMessagesTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly TestFactory _factory = factory;

    private sealed class CommandCounter : DbCommandInterceptor
    {
        public int Count;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Count);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Count);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Count);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class NoSelectorSpec : Specification<Country, string?>
    {
        public NoSelectorSpec() => Query.Where(c => c.Id > 0);
    }

    private sealed class TwoOrderChainsSpec : Specification<Country>
    {
        public TwoOrderChainsSpec()
        {
            Query.OrderBy(c => c.Name);
            Query.OrderBy(c => c.No);
        }
    }

    private sealed class EntityAndResultOrderSpec : Specification<Country, string?>
    {
        public EntityAndResultOrderSpec()
        {
            Query.OrderBy(c => c.No);
            Query.Select(c => c.Name).OrderBy(n => n);
        }
    }

    // A hand-written specification: only OrderExpressions are set.
    private sealed class CustomOrderSpec(params OrderExpressionInfo<Country>[] orders) : ISpecification<Country>
    {
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Country>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Country>> OrderExpressions => orders;
        public IEnumerable<IncludeExpressionInfo<Country>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Country>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => -1;
        public Func<IEnumerable<Country>, IEnumerable<Country>>? PostProcessingAction => null;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IsDistinct => false;
        public IEnumerable<Country> Evaluate(IEnumerable<Country> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
        public bool IsSatisfiedBy(Country entity) => true;
        public PagedResult<Country> EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter) => throw new NotImplementedException();
        public PagedResult<Country> EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class CustomProjectedOrderSpec(
        bool isDistinct,
        OrderExpressionInfo<Country>[] entityOrders,
        OrderExpressionInfo<string?>[] resultOrders,
        int skip = -1) : ISpecification<Country, string?>
    {
        public Expression<Func<Country, string?>>? Selector => c => c.Name;
        public Expression<Func<Country, IEnumerable<string?>>>? SelectorMany => null;
        public Func<IEnumerable<string?>, IEnumerable<string?>>? PostProcessingAction => null;
        Func<IEnumerable<Country>, IEnumerable<Country>>? ISpecification<Country>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string?>> ResultOrderExpressions => resultOrders;
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Country>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Country>> OrderExpressions => entityOrders;
        public IEnumerable<IncludeExpressionInfo<Country>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Country>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => skip;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IsDistinct => isDistinct;
        public IEnumerable<string?> Evaluate(IEnumerable<Country> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
        IEnumerable<Country> ISpecification<Country>.Evaluate(IEnumerable<Country> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, (ISpecification<Country>)this);
        public bool IsSatisfiedBy(Country entity) => true;
        public PagedResult<string?> EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
        public PagedResult<string?> EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
        PagedResult<Country> ISpecification<Country>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Country>)this, filter);
        PagedResult<Country> ISpecification<Country>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Country>)this, filter, settings);
    }

    private sealed class InjectedResultOrderCountrySpec : Specification<Country, string?>
    {
        public InjectedResultOrderCountrySpec(params OrderTypeEnum[] steps)
        {
            Query.Select(c => c.Name);
            foreach (var step in steps) AddResultOrderStep(n => n, step);
        }
    }

    private sealed class GroupedInjectedResultOrderCountrySpec : Specification<Country, string?>
    {
        public GroupedInjectedResultOrderCountrySpec(bool withGroupOrder, params OrderTypeEnum[] steps)
        {
            if (withGroupOrder)
            {
                Query.GroupBy(c => c.Name).OrderBy(g => g.Key).Select(g => g.Key);
            }
            else
            {
                Query.GroupBy(c => c.Name).Select(g => g.Key);
            }
            foreach (var step in steps) AddResultOrderStep(n => n, step);
        }
    }

    private sealed class OwnSingleThenByCountrySpec : Specification<Country>
    {
        public OwnSingleThenByCountrySpec(OrderTypeEnum orderType)
            => Add(OrderExpressionInfo<Country>.Create(c => c.Name, orderType));
    }

    private sealed class InjectedGroupOrderCountrySpec : Specification<Country, string?>
    {
        public InjectedGroupOrderCountrySpec(params OrderTypeEnum[] steps)
        {
            var grouped = Query.GroupBy(c => c.Name);
            var plan = (GroupingStagePlan<Country, string?, string?>)GroupByPlan!;
            foreach (var step in steps)
            {
                plan.AddOrderStep(g => g.Key, step);
            }

            grouped.Select(g => g.Key);
        }
    }

    private (Repository<Country> Repository, TestDbContext Context, CommandCounter Commands) CreateRepository()
    {
        var commands = new CommandCounter();
        var options = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions).AddInterceptors(commands).Options;
        var context = new TestDbContext(options);
        return (new Repository<Country>(context), context, commands);
    }

    [Fact]
    public async Task SelectorNotFound_NamesTheSpecification_BeforeAnySql()
    {
        var (repo, context, commands) = CreateRepository();
        await using var _ = context;
        var spec = new NoSelectorSpec();
        const string expected = "Specification 'NoSelectorSpec' has no selector transform defined. Use Select(), SelectMany(), or GroupBy(...).Select(...)*";

        await FluentActions.Awaiting(() => repo.ListAsync(spec)).Should().ThrowAsync<SelectorNotFoundException>().WithMessage(expected);
        await FluentActions.Awaiting(() => repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 2 })).Should().ThrowAsync<SelectorNotFoundException>().WithMessage(expected);
        commands.Count.Should().Be(0);
    }

    [Fact]
    public async Task DuplicateOrderChain_NamesTheSpecification_BeforeAnySql()
    {
        var (repo, context, commands) = CreateRepository();
        await using var _ = context;

        await FluentActions.Awaiting(() => repo.ListAsync(new TwoOrderChainsSpec())).Should().ThrowAsync<DuplicateOrderChainException>()
            .WithMessage("Specification 'TwoOrderChainsSpec' contains more than one order chain. Start the ordering with a single OrderBy()*ThenBy() or ThenByDescending().");
        commands.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(OrderTypeEnum.ThenBy)]
    [InlineData(OrderTypeEnum.ThenByDescending)]
    public async Task LeadingThenBy_ThrowsArgumentException_NamingTheSpecification_BeforeAnySql(OrderTypeEnum orderType)
    {
        var (repo, context, commands) = CreateRepository();
        await using var _ = context;
        var spec = new CustomOrderSpec(OrderExpressionInfo<Country>.Create(c => c.Name, orderType));

        (await FluentActions.Awaiting(() => repo.ListAsync(spec)).Should().ThrowAsync<ArgumentException>()
                .WithParameterName("specification")
                .WithMessage("Specification 'CustomOrderSpec' starts its OrderExpressions with ThenBy or ThenByDescending. An order chain needs a leading OrderBy or OrderByDescending step*"))
            .Which.GetType().Should().Be<ArgumentException>();
        commands.Count.Should().Be(0);
    }

    [Fact]
    public async Task ShapeNotSupported_NamesTheSpecification_BeforeAnySql()
    {
        var (repo, context, commands) = CreateRepository();
        await using var _ = context;

        await FluentActions.Awaiting(() => repo.ListAsync(new EntityAndResultOrderSpec())).Should().ThrowAsync<NotSupportedException>()
            .WithMessage("Specification 'EntityAndResultOrderSpec' combines entity OrderBy with post-projection OrderBy, which is not supported. Remove either entity OrderBy or post-projection OrderBy from the specification.");
        await FluentActions.Awaiting(() => repo.ExecuteDeleteAsync(new NoSelectorSpec())).Should().ThrowAsync<NotSupportedException>()
            .WithMessage("Specification 'NoSelectorSpec' is a projection specification*");
        commands.Count.Should().Be(0);
    }

    [Fact]
    public async Task OrderBySkipZeroSelectOrderBy_ConsistentlyReportsEntityPagingBeforeResultOrder_BeforeAnySql()
    {
        var (repo, context, commands) = CreateRepository();
        await using var _ = context;
        var filter = new PagingFilter { Page = 1, PageSize = 2 };
        var spec = Specification.For<Country, int>(q =>
        {
            q.OrderBy(c => c.Id);
            q.Skip(0);
            q.Select(c => c.Id).OrderBy(x => x);
        });
        const string expected = "*applies entity Skip or Take before post-projection OrderBy*";

        FluentActions.Invoking(() => SpecificationEvaluator.Default.GetQuery(context.Countries, spec))
            .Should().Throw<NotSupportedException>().WithMessage(expected);
        await FluentActions.Awaiting(() => repo.ListAsync(spec))
            .Should().ThrowAsync<NotSupportedException>().WithMessage(expected);
        await FluentActions.Awaiting(() => repo.CountAsync(spec))
            .Should().ThrowAsync<NotSupportedException>().WithMessage(expected);
        await FluentActions.Awaiting(() => repo.AnyAsync(spec))
            .Should().ThrowAsync<NotSupportedException>().WithMessage(expected);
        await FluentActions.Awaiting(() => repo.PagedListAsync(spec, filter))
            .Should().ThrowAsync<NotSupportedException>().WithMessage(expected);
        await FluentActions.Awaiting(() => context.Countries.ToListAsync(spec))
            .Should().ThrowAsync<NotSupportedException>().WithMessage(expected);
        await FluentActions.Awaiting(() => context.Countries.CountAsync(spec))
            .Should().ThrowAsync<NotSupportedException>().WithMessage(expected);
        await FluentActions.Awaiting(() => context.Countries.AnyAsync(spec))
            .Should().ThrowAsync<NotSupportedException>().WithMessage(expected);
        await FluentActions.Awaiting(() => context.Countries.ToPagedListAsync(spec, filter))
            .Should().ThrowAsync<NotSupportedException>().WithMessage(expected);

        commands.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(false, new[] { OrderTypeEnum.ThenBy })]
    [InlineData(false, new[] { OrderTypeEnum.ThenByDescending })]
    [InlineData(false, new[] { OrderTypeEnum.ThenBy, OrderTypeEnum.OrderBy })]
    [InlineData(false, new[] { OrderTypeEnum.ThenBy, OrderTypeEnum.ThenByDescending })]
    [InlineData(true, new[] { OrderTypeEnum.ThenBy })]
    public async Task LeadingThenBy_CustomResultOrderExpressions_ThrowsArgumentException_BeforeAnySql(bool isDistinct, OrderTypeEnum[] steps)
    {
        var (repo, context, commands) = CreateRepository();
        await using var _ = context;
        var orderInfos = steps.Select(s => OrderExpressionInfo<string?>.Create(n => n, s)).ToArray();
        var spec = new CustomProjectedOrderSpec(isDistinct, [], orderInfos);
        var filter = new PagingFilter { Page = 1, PageSize = 2 };
        const string expected = "Specification 'CustomProjectedOrderSpec' starts its ResultOrderExpressions with ThenBy or ThenByDescending. " +
            "An order chain needs a leading OrderBy or OrderByDescending step before any ThenBy or ThenByDescending step.*";

        (await FluentActions.Awaiting(() => repo.ListAsync(spec)).Should().ThrowAsync<ArgumentException>()
                .WithParameterName("specification").WithMessage(expected))
            .Which.GetType().Should().Be<ArgumentException>();
        (await FluentActions.Awaiting(() => repo.PagedListAsync(spec, filter)).Should().ThrowAsync<ArgumentException>()
                .WithParameterName("specification").WithMessage(expected))
            .Which.GetType().Should().Be<ArgumentException>();
        (await FluentActions.Awaiting(() => context.Countries.ToListAsync(spec)).Should().ThrowAsync<ArgumentException>()
                .WithParameterName("specification").WithMessage(expected))
            .Which.GetType().Should().Be<ArgumentException>();
        FluentActions.Invoking(() => SpecificationEvaluator.Default.GetQuery(context.Countries, spec)).Should().Throw<ArgumentException>()
            .Where(ex => ex.GetType() == typeof(ArgumentException)).WithParameterName("specification").WithMessage(expected);
        commands.Count.Should().Be(0);
    }

    [Fact]
    public async Task LeadingThenBy_BuiltInResultOrderExpressions_ThrowsArgumentException_BeforeAnySql()
    {
        var (repo, context, commands) = CreateRepository();
        await using var _ = context;
        var filter = new PagingFilter { Page = 1, PageSize = 2 };

        foreach (var spec in new ISpecification<Country, string?>[]
        {
            new InjectedResultOrderCountrySpec(OrderTypeEnum.ThenBy),
            new InjectedResultOrderCountrySpec(OrderTypeEnum.ThenByDescending, OrderTypeEnum.OrderBy),
            new GroupedInjectedResultOrderCountrySpec(withGroupOrder: false, OrderTypeEnum.ThenBy),
        })
        {
            var expected = $"Specification '{spec.GetType().Name}' starts its ResultOrderExpressions with ThenBy or ThenByDescending. " +
                "An order chain needs a leading OrderBy or OrderByDescending step before any ThenBy or ThenByDescending step.*";

            (await FluentActions.Awaiting(() => repo.ListAsync(spec)).Should().ThrowAsync<ArgumentException>()
                    .WithParameterName("specification").WithMessage(expected))
                .Which.GetType().Should().Be<ArgumentException>();
            (await FluentActions.Awaiting(() => repo.PagedListAsync(spec, filter)).Should().ThrowAsync<ArgumentException>()
                    .WithParameterName("specification").WithMessage(expected))
                .Which.GetType().Should().Be<ArgumentException>();
        }

        commands.Count.Should().Be(0);
    }

    [Fact]
    public async Task LeadingThenBy_ResultOrderHasOrderingConflicts_ThrowNotSupported_BeforeAnySql()
    {
        var (repo, context, commands) = CreateRepository();
        await using var _ = context;

        var entityOrderPlusThenBy = new CustomProjectedOrderSpec(
            isDistinct: false,
            entityOrders: [OrderExpressionInfo<Country>.Create(c => c.Name, OrderTypeEnum.OrderBy)],
            resultOrders: [OrderExpressionInfo<string?>.Create(n => n, OrderTypeEnum.ThenBy)]);

        var entitySkipPlusThenBy = new CustomProjectedOrderSpec(
            isDistinct: false,
            entityOrders: [],
            resultOrders: [OrderExpressionInfo<string?>.Create(n => n, OrderTypeEnum.ThenByDescending)],
            skip: 1);

        var groupOrderPlusThenBy = new GroupedInjectedResultOrderCountrySpec(withGroupOrder: true, OrderTypeEnum.ThenBy);

        await FluentActions.Awaiting(() => repo.ListAsync(entityOrderPlusThenBy))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*combines entity OrderBy with post-projection OrderBy*");
        await FluentActions.Awaiting(() => repo.CountAsync(entityOrderPlusThenBy))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*combines entity OrderBy with post-projection OrderBy*");
        await FluentActions.Awaiting(() => repo.AnyAsync(entityOrderPlusThenBy))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*combines entity OrderBy with post-projection OrderBy*");

        await FluentActions.Awaiting(() => repo.CountAsync(entitySkipPlusThenBy))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*applies entity Skip or Take before post-projection OrderBy*");
        await FluentActions.Awaiting(() => repo.AnyAsync(entitySkipPlusThenBy))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*applies entity Skip or Take before post-projection OrderBy*");

        await FluentActions.Awaiting(() => repo.CountAsync(groupOrderPlusThenBy))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*combines group OrderBy with post-select OrderBy*");
        await FluentActions.Awaiting(() => repo.AnyAsync(groupOrderPlusThenBy))
            .Should().ThrowAsync<NotSupportedException>().WithMessage("*combines group OrderBy with post-select OrderBy*");

        commands.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(OrderTypeEnum.ThenBy)]
    [InlineData(OrderTypeEnum.ThenByDescending)]
    public async Task LeadingThenBy_OwnSingleEntityOrder_ThrowsArgumentException_BeforeAnySql(OrderTypeEnum orderType)
    {
        var (repo, context, commands) = CreateRepository();
        await using var _ = context;
        var spec = new OwnSingleThenByCountrySpec(orderType);

        (await FluentActions.Awaiting(() => repo.ListAsync(spec)).Should().ThrowAsync<ArgumentException>()
                .WithParameterName("specification")
                .WithMessage("Specification 'OwnSingleThenByCountrySpec' starts its OrderExpressions with ThenBy or ThenByDescending. An order chain needs a leading OrderBy or OrderByDescending step*"))
            .Which.GetType().Should().Be<ArgumentException>();
        commands.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(new[] { OrderTypeEnum.ThenBy })]
    [InlineData(new[] { OrderTypeEnum.ThenByDescending })]
    [InlineData(new[] { OrderTypeEnum.ThenBy, OrderTypeEnum.OrderBy })]
    [InlineData(new[] { OrderTypeEnum.ThenBy, OrderTypeEnum.ThenByDescending })]
    public async Task LeadingThenBy_GroupingStagePlan_ThrowsArgumentException_BeforeAnySql(OrderTypeEnum[] steps)
    {
        var (repo, context, commands) = CreateRepository();
        await using var _ = context;
        var spec = new InjectedGroupOrderCountrySpec(steps);

        (await FluentActions.Awaiting(() => repo.ListAsync(spec)).Should().ThrowAsync<ArgumentException>()
                .WithParameterName("specification")
                .WithMessage("Specification 'InjectedGroupOrderCountrySpec' starts its group ordering with ThenBy or ThenByDescending. An order chain needs a leading OrderBy or OrderByDescending step*"))
            .Which.GetType().Should().Be<ArgumentException>();
        commands.Count.Should().Be(0);
    }
}
