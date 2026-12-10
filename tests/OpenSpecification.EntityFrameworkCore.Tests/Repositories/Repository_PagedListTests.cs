using System.Data.Common;
using System.Threading;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification.Paging;

namespace Tests.Repositories;

[Collection("SharedCollection")]
public class Repository_PagedListTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly DbContextOptions<TestDbContext> _dbContextOptions = factory.DbContextOptions;

    public record Expected(int Page, int PageSize, int TotalItems, int TotalPages, bool HasPrevious, bool HasNext);

    [Fact]
    public async Task PagedListAsync_ReturnsTheAskedPageAndItsDetails()
    {
        await SeedMatchesAsync();
        var repo = new Repository<Country>(DbContext);

        var result = await repo.PagedListAsync(Matches(), new PagingFilter { Page = 2, PageSize = 10 });

        result.Items.Select(x => x.Name).Should().Equal(Names(11, 20));
        Details(result.Pagination).Should().Be(new Expected(2, 10, 25, 3, true, true));
    }

    [Fact]
    public async Task PagedListAsync_ReturnsTheLastPage_GivenPagePastTheLast()
    {
        await SeedMatchesAsync();
        var repo = new Repository<Country>(DbContext);

        var result = await repo.PagedListAsync(Matches(), new PagingFilter { Page = 99, PageSize = 10 });

        result.Items.Select(x => x.Name).Should().Equal(Names(21, 25));
        Details(result.Pagination).Should().Be(new Expected(3, 10, 25, 3, true, false));
    }

    [Fact]
    public async Task PagedListAsync_ReturnsOneEmptyPage_GivenNoMatch()
    {
        await SeedMatchesAsync();
        var repo = new Repository<Country>(DbContext);
        var spec = new Specification<Country>();
        spec.Query.Where(x => x.Name == "peru").OrderBy(x => x.Name);

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 });

        result.Items.Should().BeEmpty();
        Details(result.Pagination).Should().Be(new Expected(1, 10, 0, 1, false, false));
    }

    [Fact]
    public async Task PagedListAsync_ThrowsNotSupportedException_GivenPostProcessingAction()
    {
        await SeedMatchesAsync();
        var repo = new Repository<Country>(DbContext);
        var spec = new Specification<Country>();
        spec.Query.Where(x => x.Name!.StartsWith("m")).OrderBy(x => x.Name).PostProcessingAction(x => x.Reverse());

        await repo.Invoking(r => r.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 }))
            .Should().ThrowAsync<NotSupportedException>()
            .WithMessage("*PostProcessingAction*PagedListAsync*");
    }

    [Fact]
    public async Task PagedListAsync_UsesTheRepositorysSettings()
    {
        await SeedMatchesAsync();
        var repo = new SmallPageRepository(DbContext);

        var byDefault = await repo.PagedListAsync(Matches(), new PagingFilter { Page = 1 });
        var limited = await repo.PagedListAsync(Matches(), new PagingFilter { Page = 1, PageSize = 50 });

        Details(byDefault.Pagination).Should().Be(new Expected(1, 5, 25, 5, false, true));
        Details(limited.Pagination).Should().Be(new Expected(1, 20, 25, 2, false, true));
        limited.Items.Should().HaveCount(20);
    }

    [Fact]
    public async Task PagedListAsync_AppliesIncludes()
    {
        await SeedCompaniesAsync();
        var repo = new Repository<Company>(DbContext);
        var spec = new Specification<Company>();
        spec.Query.Include(x => x.Stores).OrderBy(x => x.Name);

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 2 });

        result.Items.Select(x => (x.Name, x.Stores.Count)).Should().Equal(("c3", 2));
        Details(result.Pagination).Should().Be(new Expected(2, 2, 3, 2, true, false));
    }

    [Fact]
    public async Task PagedListAsync_ReturnsTheAskedPageOfProjections_GivenSelect()
    {
        await SeedMatchesAsync();
        var repo = new Repository<Country>(DbContext);
        var spec = new Specification<Country, string?>();
        spec.Query.Where(x => x.Name!.StartsWith("m")).OrderBy(x => x.Name);
        spec.Query.Select(x => x.Name);

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 });

        result.Items.Should().Equal(Names(11, 20));
        Details(result.Pagination).Should().Be(new Expected(2, 10, 25, 3, true, true));
    }

    [Fact]
    public async Task PagedListAsync_CountsTheFlattenedResults_GivenSelectMany()
    {
        await SeedCompaniesAsync();
        var repo = new Repository<Company>(DbContext);
        var spec = new Specification<Company, string?>();
        spec.Query.OrderBy(x => x.Name);
        spec.Query.SelectMany(x => x.Stores.Select(s => s.Name));

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 4 });

        result.Items.Should().HaveCount(2);
        Details(result.Pagination).Should().Be(new Expected(2, 4, 6, 2, true, false));
    }

    [Fact]
    public async Task PagedListAsync_Throws_GivenSpecWithTake()
    {
        var repo = new Repository<Country>(DbContext);
        var spec = new Specification<Country>();
        spec.Query.OrderBy(x => x.Name).Take(5);

        var action = () => repo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 });

        await action.Should().ThrowAsync<ArgumentException>().WithParameterName("specification");
    }

    [Fact]
    public async Task PagedListAsync_Throws_GivenProjectionSpecWithSkip()
    {
        var repo = new Repository<Country>(DbContext);
        var spec = new Specification<Country, string?>();
        spec.Query.OrderBy(x => x.Name).Skip(5);
        spec.Query.Select(x => x.Name);

        var action = () => repo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 });

        await action.Should().ThrowAsync<ArgumentException>().WithParameterName("specification");
    }

    [Fact]
    public async Task PagedListAsync_Throws_GivenNullFilter()
    {
        var repo = new Repository<Country>(DbContext);

        var action = () => repo.PagedListAsync(Matches(), null!);

        await action.Should().ThrowAsync<ArgumentNullException>().WithParameterName("filter");
    }

    [Fact]
    public async Task PagedListAsync_ShortCircuitsPageQuery_WhenTableIsEmpty()
    {
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var repo = new Repository<Company>(context);
        var spec = new Specification<Company>();
        spec.Query.Include(x => x.Stores).OrderBy(x => x.Name);

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 });

        AssertZeroCountSingleSql(result, sql.Commands, expectedPageSize: 10);
    }

    [Fact]
    public async Task PagedListAsync_ShortCircuitsPageQuery_WhenNoEntityMatches()
    {
        await SeedCompaniesAsync();
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var repo = new Repository<Company>(context);
        var spec = new Specification<Company>();
        spec.Query.Where(x => x.Name == "missing").Include(x => x.Stores).OrderBy(x => x.Name);

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 });

        AssertZeroCountSingleSql(result, sql.Commands, expectedPageSize: 10);
    }

    [Fact]
    public async Task PagedListAsync_ShortCircuitsPageQuery_WhenNoSelectProjectionMatches()
    {
        await SeedMatchesAsync();
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var repo = new Repository<Country>(context);
        var spec = new Specification<Country, string?>();
        spec.Query.Where(x => x.Name == "missing").OrderBy(x => x.Name).Select(x => x.Name);

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 3, PageSize = 5 });

        AssertZeroCountSingleSql(result, sql.Commands, expectedPageSize: 5);
    }

    [Fact]
    public async Task PagedListAsync_ShortCircuitsPageQuery_WhenSelectManyProducesZeroRows()
    {
        var country = new Country { Name = "x" };
        await SeedAsync(new Company { Name = "empty-company", Country = country, Stores = [] });
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var repo = new Repository<Company>(context);
        var spec = new Specification<Company, string?>();
        spec.Query.Where(x => x.Name == "empty-company").OrderBy(x => x.Name).SelectMany(x => x.Stores.Select(s => s.Name));

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 });

        AssertZeroCountSingleSql(result, sql.Commands, expectedPageSize: 10);
    }

    [Fact]
    public async Task PagedListAsync_ShortCircuitsPageQuery_WhenDistinctProjectionMatchesNothing()
    {
        await SeedMatchesAsync();
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var repo = new Repository<Country>(context);
        var spec = new Specification<Country, string?>();
        spec.Query.Where(x => x.Name == "missing").Select(x => x.Name).Distinct();

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 });

        AssertZeroCountSingleSql(result, sql.Commands, expectedPageSize: 10);
    }

    [Fact]
    public async Task PagedListAsync_ShortCircuitsPageQuery_WhenDistinctPositionalRecordMatchesNothing()
    {
        await SeedMatchesAsync();
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var repo = new Repository<Country>(context);
        var spec = new Specification<Country, CountryNameRecord>();
        spec.Query.Where(x => x.Name == "missing").Select(x => new CountryNameRecord(x.Name)).Distinct();

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 });

        AssertZeroCountSingleSql(result, sql.Commands, expectedPageSize: 10);
    }

    [Fact]
    public async Task PagedListAsync_ShortCircuitsPageQuery_WhenGroupByHavingProducesZeroGroups()
    {
        await SeedMatchesAsync();
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var repo = new Repository<Country>(context);
        var spec = new Specification<Country, CountryGroupRow>();
        spec.Query.GroupBy(x => x.No)
            .Having(g => g.Count() > 1000)
            .OrderBy(g => g.Key)
            .Select(g => new CountryGroupRow(g.Key, g.Count()));

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 });

        AssertZeroCountSingleSql(result, sql.Commands, expectedPageSize: 10);
    }

    [Fact]
    public async Task PagedListAsync_ExecutesBothQueries_WhenCountIsOne()
    {
        await SeedAsync(new Country { Name = "solo" });
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var repo = new Repository<Country>(context);
        var spec = new Specification<Country>();
        spec.Query.Where(x => x.Name == "solo").OrderBy(x => x.Name);

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 });

        sql.Commands.Should().HaveCount(2);
        result.Items.Select(x => x.Name).Should().Equal("solo");
        Details(result.Pagination).Should().Be(new Expected(1, 10, 1, 1, false, false));
    }

    [Fact]
    public async Task PagedListAsync_DoesNotReturnItemsInsertedAfterZeroCount_ForEntitySpec()
    {
        var interceptor = new InsertAfterCountInterceptor(_dbContextOptions, "race-entity");
        var options = new DbContextOptionsBuilder<TestDbContext>(_dbContextOptions)
            .AddInterceptors(interceptor)
            .Options;
        await using var context = new TestDbContext(options);
        var repo = new Repository<Country>(context);
        var spec = new Specification<Country>();
        spec.Query.Where(x => x.Name == "race-entity").OrderBy(x => x.Name);

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 });

        AssertZeroCountSingleSql(result, interceptor.Commands, expectedPageSize: 10);
    }

    [Fact]
    public async Task PagedListAsync_DoesNotReturnItemsInsertedAfterZeroCount_ForProjectionSpec()
    {
        var interceptor = new InsertAfterCountInterceptor(_dbContextOptions, "race-projection");
        var options = new DbContextOptionsBuilder<TestDbContext>(_dbContextOptions)
            .AddInterceptors(interceptor)
            .Options;
        await using var context = new TestDbContext(options);
        var repo = new Repository<Country>(context);
        var spec = new Specification<Country, string?>();
        spec.Query.Where(x => x.Name == "race-projection").OrderBy(x => x.Name).Select(x => x.Name);

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 });

        AssertZeroCountSingleSql(result, interceptor.Commands, expectedPageSize: 10);
    }

    [Fact]
    public async Task PagedListAsync_ThrowsDuplicateOrderChain_OnEmptyTable_WithZeroSql()
    {
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var repo = new Repository<Country>(context);
        var spec = new Specification<Country>();
        spec.Query.OrderBy(x => x.Name).OrderBy(x => x.Id);

        await repo.Invoking(r => r.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 }))
            .Should().ThrowAsync<DuplicateOrderChainException>();
        sql.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task PagedListAsync_ThrowsSelectorNotFound_OnEmptyTable_WithZeroSql()
    {
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var repo = new Repository<Country>(context);
        var spec = new Specification<Country, string?>();
        spec.Query.Where(x => x.Name == "x");

        await repo.Invoking(r => r.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 }))
            .Should().ThrowAsync<SelectorNotFoundException>();
        sql.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task PagedListAsync_ThrowsConcurrentSelectors_OnEmptyTable_WithZeroSql()
    {
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var repo = new Repository<Company>(context);
        var spec = new Specification<Company, string?>();
        spec.Query.Select(x => x.Name);
        spec.Query.SelectMany(x => x.Stores.Select(s => s.Name));

        await repo.Invoking(r => r.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 }))
            .Should().ThrowAsync<ConcurrentSelectorsException>();
        sql.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task PagedListAsync_ThrowsArgumentException_GivenTake_OnEmptyTable_WithZeroSql()
    {
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var repo = new Repository<Country>(context);
        var spec = new Specification<Country>();
        spec.Query.OrderBy(x => x.Name).Take(5);

        await repo.Invoking(r => r.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 }))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("specification");
        sql.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task PagedListAsync_MissingOrConcurrentSelectorWithSkipTakeDistinct_ThrowsSelectorExceptionFirst_WithZeroSql()
    {
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var repo = new Repository<Company>(context);
        var filter = new PagingFilter { Page = 1, PageSize = 10 };

        var missingSkip = new Specification<Company, string?>();
        missingSkip.Query.Skip(1);
        var missingSkipDistinct = new Specification<Company, string?>();
        missingSkipDistinct.Query.Skip(1).Distinct();
        var missingSkipZeroDistinct = new Specification<Company, string?>();
        missingSkipZeroDistinct.Query.Skip(0).Distinct();
        var concurrentTake = new Specification<Company, string?>();
        concurrentTake.Query.Select(c => c.Name);
        concurrentTake.Query.SelectMany(c => c.Stores.Select(s => s.Name));
        concurrentTake.Query.Take(1);

        await repo.Invoking(r => r.PagedListAsync(missingSkip, filter)).Should().ThrowAsync<SelectorNotFoundException>();
        await repo.Invoking(r => r.PagedListAsync(missingSkipDistinct, filter)).Should().ThrowAsync<SelectorNotFoundException>();
        await context.Companies.Invoking(s => s.ToPagedListAsync(missingSkipZeroDistinct, filter)).Should().ThrowAsync<SelectorNotFoundException>();
        await repo.Invoking(r => r.PagedListAsync(concurrentTake, filter)).Should().ThrowAsync<ConcurrentSelectorsException>();
        sql.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task ListAsync_AndPagedListAsync_SucceedOnSqlServer_GivenNullCollectionCustomSpec()
    {
        await SeedRangeAsync([new Country { Name = "Alpha", No = 1 }, new Country { Name = "Beta", No = 2 }]);
        var repo = new Repository<Country>(DbContext);
        var spec = new CustomNullCollectionsCountrySpec();

        var list = await repo.ListAsync(spec);
        var paged = await repo.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 });

        list.Should().BeEquivalentTo(["Alpha", "Beta"]);
        paged.Items.Should().BeEquivalentTo(["Alpha", "Beta"]);
        paged.Pagination.TotalItems.Should().Be(2);
    }

    private sealed class CustomNullCollectionsCountrySpec : ISpecification<Country, string?>
    {
        public System.Linq.Expressions.Expression<Func<Country, string?>>? Selector => c => c.Name;
        public System.Linq.Expressions.Expression<Func<Country, IEnumerable<string?>>>? SelectorMany => null;
        public Func<IEnumerable<string?>, IEnumerable<string?>>? PostProcessingAction => null;
        Func<IEnumerable<Country>, IEnumerable<Country>>? ISpecification<Country>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string?>> ResultOrderExpressions => null!;
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public Dictionary<string, object> Items => null!;
        public IEnumerable<WhereExpressionInfo<Country>> WhereExpressions => null!;
        public IEnumerable<OrderExpressionInfo<Country>> OrderExpressions => null!;
        public IEnumerable<IncludeExpressionInfo<Country>> IncludeExpressions => null!;
        public IEnumerable<string> IncludeStrings => null!;
        public IEnumerable<SearchExpressionInfo<Country>> SearchCriterias => null!;
        public int Take => -1;
        public int Skip => -1;
        public IEnumerable<string> QueryTags => null!;
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => null!;
        public bool IsDistinct => false;
        public IEnumerable<string?> Evaluate(IEnumerable<Country> entities) => [];
        IEnumerable<Country> ISpecification<Country>.Evaluate(IEnumerable<Country> entities) => entities;
        public bool IsSatisfiedBy(Country entity) => true;
        public PagedResult<string?> EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter) => throw new NotImplementedException();
        public PagedResult<string?> EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
        PagedResult<Country> ISpecification<Country>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<Country> ISpecification<Country>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    private (TestDbContext Context, SqlCaptureInterceptor Sql) CreateInterceptedContext()
    {
        var sql = new SqlCaptureInterceptor();
        var options = new DbContextOptionsBuilder<TestDbContext>(_dbContextOptions)
            .AddInterceptors(sql)
            .Options;
        return (new TestDbContext(options), sql);
    }

    private static void AssertZeroCountSingleSql<T>(PagedResult<T> result, List<string> commands, int expectedPageSize)
    {
        commands.Should().ContainSingle();
        IsOuterSelectCount(commands[0]).Should().BeTrue($"expected an outer SELECT COUNT(...) query, but got: {commands[0]}");
        result.Items.Should().BeEmpty();
        Details(result.Pagination).Should().Be(new Expected(1, expectedPageSize, 0, 1, false, false));
    }

    internal static bool IsOuterSelectCount(string sql)
    {
        var span = sql.AsSpan();
        while (true)
        {
            span = span.TrimStart();
            if (span.StartsWith("--", StringComparison.Ordinal))
            {
                var newline = span.IndexOf('\n');
                if (newline < 0)
                {
                    return false;
                }

                span = span[(newline + 1)..];
                continue;
            }

            if (span.StartsWith("/*", StringComparison.Ordinal))
            {
                var end = span.IndexOf("*/", StringComparison.Ordinal);
                if (end < 0)
                {
                    return false;
                }

                span = span[(end + 2)..];
                continue;
            }

            break;
        }

        if (!span.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        span = span["SELECT".Length..];
        if (span.IsEmpty || !char.IsWhiteSpace(span[0]))
        {
            return false;
        }

        span = span.TrimStart();
        if (!span.StartsWith("COUNT", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        span = span["COUNT".Length..].TrimStart();
        return span.StartsWith("(", StringComparison.Ordinal);
    }

    private sealed record CountryNameRecord(string? Name);
    private sealed record CountryGroupRow(int No, int Count);

    private sealed class SqlCaptureInterceptor : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
        {
            Commands.Add(command.CommandText);
            return base.ScalarExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class InsertAfterCountInterceptor(DbContextOptions<TestDbContext> insertOptions, string rowName) : DbCommandInterceptor
    {
        private bool _inserted;
        public List<string> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (!_inserted && IsOuterSelectCount(command.CommandText))
            {
                _inserted = true;
                await using var other = new TestDbContext(insertOptions);
                other.Countries.Add(new Country { Name = rowName });
                await other.SaveChangesAsync(cancellationToken);
            }

            return await base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override async ValueTask<object?> ScalarExecutedAsync(DbCommand command, CommandExecutedEventData eventData, object? result, CancellationToken cancellationToken = default)
        {
            if (!_inserted && IsOuterSelectCount(command.CommandText))
            {
                _inserted = true;
                await using var other = new TestDbContext(insertOptions);
                other.Countries.Add(new Country { Name = rowName });
                await other.SaveChangesAsync(cancellationToken);
            }

            return await base.ScalarExecutedAsync(command, eventData, result, cancellationToken);
        }
    }

    private static Expected Details(Pagination p) => new(p.Page, p.PageSize, p.TotalItems, p.TotalPages, p.HasPrevious, p.HasNext);

    private static Specification<Country> Matches()
    {
        var spec = new Specification<Country>();
        spec.Query.Where(x => x.Name!.StartsWith("m")).OrderBy(x => x.Name);
        return spec;
    }

    private static List<string> Names(int from, int to) => Enumerable.Range(from, to - from + 1).Select(i => $"m{i:00}").ToList();

    // 25 countries named m01 to m25, out of name order, among three that don't match.
    private Task SeedMatchesAsync() => SeedRangeAsync(
        new[] { 7, 19, 1, 25, 13, 4, 22, 10, 16, 2, 24, 8, 14, 20, 5, 11, 23, 3, 17, 9, 21, 6, 15, 12, 18 }
            .Select(i => new Country { Name = $"m{i:00}" })
            .Concat([new Country { Name = "a" }, new Country { Name = "b" }, new Country { Name = "z" }])
            .ToArray());

    // Three companies, c1 to c3, with two stores each.
    private Task SeedCompaniesAsync()
    {
        var country = new Country { Name = "x" };
        return SeedRangeAsync(new[] { "c2", "c3", "c1" }
            .Select(name => new Company { Name = name, Country = country, Stores = [new Store { Name = $"{name}s1" }, new Store { Name = $"{name}s2" }] })
            .ToArray());
    }

    private sealed class SmallPageRepository(TestDbContext context) : RepositoryBase<Country>(context)
    {
        protected override PaginationSettings PaginationSettings { get; } = new(5, 20);
    }
}
