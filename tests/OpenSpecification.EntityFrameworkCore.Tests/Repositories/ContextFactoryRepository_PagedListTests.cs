using System.Data.Common;
using System.Threading;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification.Paging;

namespace Tests.Repositories;

[Collection("SharedCollection")]
public class ContextFactoryRepository_PagedListTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly DbContextOptions<TestDbContext> _dbContextOptions = factory.DbContextOptions;
    private readonly RecordingContextFactory _contextFactory = new(factory.DbContextOptions);

    [Fact]
    public async Task PagedListAsync_ReturnsTheAskedPageAndDisposesContext()
    {
        await SeedMatchesAsync();
        var repo = new ContextFactoryRepository(_contextFactory);

        var result = await repo.PagedListAsync(Matches(), new PagingFilter { Page = 2, PageSize = 2 });

        result.Items.Select(x => x.Name).Should().Equal("m3", "m4");
        result.Pagination.TotalItems.Should().Be(5);
        result.Pagination.TotalPages.Should().Be(3);
        _contextFactory.Made.Should().ContainSingle().Which.IsDisposed.Should().BeTrue();
    }

    [Fact]
    public async Task PagedListAsync_ReturnsTheAskedPageOfProjections_GivenSelect()
    {
        await SeedMatchesAsync();
        var repo = new ContextFactoryRepository(_contextFactory);
        var spec = new Specification<Country, string?>();
        spec.Query.Where(x => x.Name!.StartsWith("m")).OrderBy(x => x.Name);
        spec.Query.Select(x => x.Name);

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 3, PageSize = 2 });

        result.Items.Should().Equal("m5");
        result.Pagination.HasNext.Should().BeFalse();
        _contextFactory.Made.Should().ContainSingle().Which.IsDisposed.Should().BeTrue();
    }

    [Fact]
    public async Task PagedListAsync_ThrowsBeforeMakingAContext_GivenSpecWithSkip()
    {
        var repo = new ContextFactoryRepository(_contextFactory);
        var spec = new Specification<Country>();
        spec.Query.OrderBy(x => x.Name).Skip(5);

        var action = () => repo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 2 });

        await action.Should().ThrowAsync<ArgumentException>().WithParameterName("specification");
        _contextFactory.Made.Should().BeEmpty();
    }

    [Fact]
    public async Task PagedListAsync_ShortCircuitsPageQuery_WhenNoEntityMatches()
    {
        await SeedMatchesAsync();
        var (recordingFactory, sql) = CreateInterceptedFactory();
        var repo = new ContextFactoryRepository(recordingFactory);
        var spec = new Specification<Country>();
        spec.Query.Where(x => x.Name == "missing").OrderBy(x => x.Name);

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 2, PageSize = 10 });

        sql.Commands.Should().ContainSingle();
        Repository_PagedListTests.IsOuterSelectCount(sql.Commands[0]).Should().BeTrue($"expected an outer SELECT COUNT(...) query, but got: {sql.Commands[0]}");
        result.Items.Should().BeEmpty();
        result.Pagination.Page.Should().Be(1);
        result.Pagination.PageSize.Should().Be(10);
        result.Pagination.TotalItems.Should().Be(0);
        result.Pagination.TotalPages.Should().Be(1);
        result.Pagination.HasPrevious.Should().BeFalse();
        result.Pagination.HasNext.Should().BeFalse();
        recordingFactory.Made.Should().ContainSingle().Which.IsDisposed.Should().BeTrue();
    }

    [Fact]
    public async Task PagedListAsync_ShortCircuitsPageQuery_WhenNoSelectProjectionMatches()
    {
        await SeedMatchesAsync();
        var (recordingFactory, sql) = CreateInterceptedFactory();
        var repo = new ContextFactoryRepository(recordingFactory);
        var spec = new Specification<Country, string?>();
        spec.Query.Where(x => x.Name == "missing").OrderBy(x => x.Name).Select(x => x.Name);

        var result = await repo.PagedListAsync(spec, new PagingFilter { Page = 3, PageSize = 5 });

        sql.Commands.Should().ContainSingle();
        Repository_PagedListTests.IsOuterSelectCount(sql.Commands[0]).Should().BeTrue($"expected an outer SELECT COUNT(...) query, but got: {sql.Commands[0]}");
        result.Items.Should().BeEmpty();
        result.Pagination.Page.Should().Be(1);
        result.Pagination.PageSize.Should().Be(5);
        result.Pagination.TotalItems.Should().Be(0);
        result.Pagination.TotalPages.Should().Be(1);
        result.Pagination.HasPrevious.Should().BeFalse();
        result.Pagination.HasNext.Should().BeFalse();
        recordingFactory.Made.Should().ContainSingle().Which.IsDisposed.Should().BeTrue();
    }

    [Fact]
    public async Task PagedListAsync_ThrowsNotSupported_GivenPostProcessingAction_OnEmptyTable_WithZeroSql()
    {
        var (recordingFactory, sql) = CreateInterceptedFactory();
        var repo = new ContextFactoryRepository(recordingFactory);
        var spec = new Specification<Country>();
        spec.Query.OrderBy(x => x.Name).PostProcessingAction(items => items);

        await repo.Invoking(r => r.PagedListAsync(spec, new PagingFilter { Page = 1, PageSize = 10 }))
            .Should().ThrowAsync<NotSupportedException>();
        sql.Commands.Should().BeEmpty();
        recordingFactory.Made.Should().BeEmpty();
    }

    private (RecordingContextFactory Factory, SqlCaptureInterceptor Sql) CreateInterceptedFactory()
    {
        var sql = new SqlCaptureInterceptor();
        var options = new DbContextOptionsBuilder<TestDbContext>(_dbContextOptions)
            .AddInterceptors(sql)
            .Options;
        return (new RecordingContextFactory(options), sql);
    }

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

    private sealed class ContextFactoryRepository(IDbContextFactory<TestDbContext> dbContextFactory)
        : ContextFactoryRepositoryBaseOfT<Country, TestDbContext>(dbContextFactory);
}
