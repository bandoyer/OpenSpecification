using System.Data.Common;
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
}
