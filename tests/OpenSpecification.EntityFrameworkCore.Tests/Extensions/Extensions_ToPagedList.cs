using System.Data.Common;
using System.Threading;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification.Paging;

namespace Tests.Extensions;

[Collection("SharedCollection")]
public class Extensions_ToPagedList(TestFactory factory) : IntegrationTest(factory)
{
    private readonly DbContextOptions<TestDbContext> _dbContextOptions = factory.DbContextOptions;
    [Fact]
    public async Task ToPagedListAsync_ReturnsTheAskedPageAndItsDetails()
    {
        await SeedMatchesAsync();

        var result = await DbContext.Countries.ToPagedListAsync(Matches(), new PagingFilter { Page = 2, PageSize = 2 });

        result.Items.Select(x => x.Name).Should().Equal("m3", "m4");
        result.Pagination.Page.Should().Be(2);
        result.Pagination.TotalItems.Should().Be(5);
        result.Pagination.TotalPages.Should().Be(3);
        result.Pagination.HasPrevious.Should().BeTrue();
        result.Pagination.HasNext.Should().BeTrue();
    }

    [Fact]
    public async Task ToPagedListAsync_UsesTheSettingsGiven()
    {
        await SeedMatchesAsync();
        var settings = new PaginationSettings(2, 3);

        var byDefault = await DbContext.Countries.ToPagedListAsync(Matches(), new PagingFilter(), settings);
        var limited = await DbContext.Countries.ToPagedListAsync(Matches(), new PagingFilter { PageSize = 50 }, settings);

        byDefault.Items.Select(x => x.Name).Should().Equal("m1", "m2");
        limited.Items.Select(x => x.Name).Should().Equal("m1", "m2", "m3");
        limited.Pagination.PageSize.Should().Be(3);
    }

    [Fact]
    public async Task ToPagedListAsync_UsesTheDefaultSettings_GivenNoSettings()
    {
        await SeedMatchesAsync();

        var result = await DbContext.Countries.ToPagedListAsync(Matches(), new PagingFilter { PageSize = 1000 });

        result.Pagination.PageSize.Should().Be(100);
        result.Items.Should().HaveCount(5);
    }

    [Fact]
    public async Task ToPagedListAsync_ReturnsTheAskedPageOfProjections_GivenSelect()
    {
        await SeedMatchesAsync();
        var spec = new Specification<Country, string?>();
        spec.Query.Where(x => x.Name!.StartsWith("m")).OrderBy(x => x.Name);
        spec.Query.Select(x => x.Name);

        var result = await DbContext.Countries.ToPagedListAsync(spec, new PagingFilter { Page = 3, PageSize = 2 }, new PaginationSettings(2, 10));

        result.Items.Should().Equal("m5");
        result.Pagination.TotalItems.Should().Be(5);
    }

    [Fact]
    public async Task ToPagedListAsync_CountsTheFlattenedResults_GivenSelectMany()
    {
        var country = new Country { Name = "x" };
        await SeedRangeAsync(new[] { "c1", "c2" }
            .Select(name => new Company { Name = name, Country = country, Stores = [new Store { Name = $"{name}s1" }, new Store { Name = $"{name}s2" }, new Store { Name = $"{name}s3" }] })
            .ToArray());
        var spec = new Specification<Company, string?>();
        spec.Query.OrderBy(x => x.Name);
        spec.Query.SelectMany(x => x.Stores.Select(s => s.Name));

        var result = await DbContext.Companies.ToPagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 4 });

        result.Items.Should().HaveCount(2);
        result.Pagination.TotalItems.Should().Be(6);
        result.Pagination.TotalPages.Should().Be(2);
    }

    [Fact]
    public async Task ToPagedListAsync_Throws_GivenSpecWithSkip()
    {
        var spec = new Specification<Country>();
        spec.Query.OrderBy(x => x.Name).Skip(1);

        var action = () => DbContext.Countries.ToPagedListAsync(spec, new PagingFilter());

        await action.Should().ThrowAsync<ArgumentException>().WithParameterName("specification");
    }

    [Fact]
    public async Task ToPagedListAsync_Throws_GivenNullSettings()
    {
        var action = () => DbContext.Countries.ToPagedListAsync(Matches(), new PagingFilter(), null!);

        await action.Should().ThrowAsync<ArgumentNullException>().WithParameterName("settings");
    }

    [Fact]
    public async Task ToPagedListAsync_ShortCircuitsPageQuery_WhenNoEntityMatches()
    {
        await SeedMatchesAsync();
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var spec = new Specification<Country>();
        spec.Query.Where(x => x.Name == "missing").OrderBy(x => x.Name);

        var result = await context.Countries.ToPagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 });

        AssertZeroCountSingleSql(result, sql.Commands, expectedPageSize: 10);
    }

    [Fact]
    public async Task ToPagedListAsync_ShortCircuitsPageQuery_WhenNoSelectProjectionMatches()
    {
        await SeedMatchesAsync();
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var spec = new Specification<Country, string?>();
        spec.Query.Where(x => x.Name == "missing").OrderBy(x => x.Name).Select(x => x.Name);

        var result = await context.Countries.ToPagedListAsync(spec, new PagingFilter { Page = 3, PageSize = 5 });

        AssertZeroCountSingleSql(result, sql.Commands, expectedPageSize: 5);
    }

    [Fact]
    public async Task ToPagedListAsync_ShortCircuitsPageQuery_WhenSelectManyProducesZeroRows()
    {
        var country = new Country { Name = "x" };
        await SeedAsync(new Company { Name = "empty-company", Country = country, Stores = [] });
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var spec = new Specification<Company, string?>();
        spec.Query.Where(x => x.Name == "empty-company").OrderBy(x => x.Name).SelectMany(x => x.Stores.Select(s => s.Name));

        var result = await context.Companies.ToPagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 });

        AssertZeroCountSingleSql(result, sql.Commands, expectedPageSize: 10);
    }

    [Fact]
    public async Task ToPagedListAsync_ShortCircuitsPageQuery_WhenDistinctProjectionMatchesNothing()
    {
        await SeedMatchesAsync();
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var spec = new Specification<Country, string?>();
        spec.Query.Where(x => x.Name == "missing").Select(x => x.Name).Distinct();

        var result = await context.Countries.ToPagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 });

        AssertZeroCountSingleSql(result, sql.Commands, expectedPageSize: 10);
    }

    [Fact]
    public async Task ToPagedListAsync_ShortCircuitsPageQuery_WhenGroupByHavingProducesZeroGroups()
    {
        await SeedMatchesAsync();
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var spec = new Specification<Country, CountryGroupRow>();
        spec.Query.GroupBy(x => x.No)
            .Having(g => g.Count() > 1000)
            .OrderBy(g => g.Key)
            .Select(g => new CountryGroupRow(g.Key, g.Count()));

        var result = await context.Countries.ToPagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 });

        AssertZeroCountSingleSql(result, sql.Commands, expectedPageSize: 10);
    }

    [Fact]
    public async Task ToPagedListAsync_ThrowsNotSupported_GivenEntityOrderByAndDistinct_OnEmptyTable_WithZeroSql()
    {
        var (context, sql) = CreateInterceptedContext();
        await using var _ = context;
        var spec = new Specification<Country, string?>();
        spec.Query.OrderBy(x => x.Name).Select(x => x.Name).Distinct();

        await FluentActions.Awaiting(() => context.Countries.ToPagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 }))
            .Should().ThrowAsync<NotSupportedException>();
        sql.Commands.Should().BeEmpty();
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
        Tests.Repositories.Repository_PagedListTests.IsOuterSelectCount(commands[0]).Should().BeTrue($"expected an outer SELECT COUNT(...) query, but got: {commands[0]}");
        result.Items.Should().BeEmpty();
        result.Pagination.Page.Should().Be(1);
        result.Pagination.PageSize.Should().Be(expectedPageSize);
        result.Pagination.TotalItems.Should().Be(0);
        result.Pagination.TotalPages.Should().Be(1);
        result.Pagination.HasPrevious.Should().BeFalse();
        result.Pagination.HasNext.Should().BeFalse();
    }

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

    private static Specification<Country> Matches()
    {
        var spec = new Specification<Country>();
        spec.Query.Where(x => x.Name!.StartsWith("m")).OrderBy(x => x.Name);
        return spec;
    }

    private Task SeedMatchesAsync() => SeedRangeAsync<Country>(
    [
        new() { Name = "m4" },
        new() { Name = "a" },
        new() { Name = "m1" },
        new() { Name = "m5" },
        new() { Name = "m2" },
        new() { Name = "m3" },
    ]);
}
