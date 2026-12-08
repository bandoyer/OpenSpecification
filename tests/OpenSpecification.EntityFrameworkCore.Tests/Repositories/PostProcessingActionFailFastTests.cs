using System.Data.Common;
using System.Linq.Expressions;
using System.Threading;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification.Paging;

namespace Tests.Repositories;

[Collection("SharedCollection")]
public class PostProcessingActionFailFastTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly TestFactory _factory = factory;

    private sealed class SqlCaptureInterceptor : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];
        public void Clear() => Commands.Clear();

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

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            Commands.Add(command.CommandText);
            return base.NonQueryExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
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

    private sealed class FactoryCountryRepository(IDbContextFactory<TestDbContext> contextFactory)
        : ContextFactoryRepositoryBaseOfT<Country, TestDbContext>(contextFactory);

    private sealed class NamedCountryPostSpec : Specification<Country>
    {
        public NamedCountryPostSpec()
        {
            Query.OrderBy(c => c.Name)
                 .PostProcessingAction(items => items.Reverse());
        }
    }

    private sealed class NamedCountryProjectionPostSpec : Specification<Country, string?>
    {
        public NamedCountryProjectionPostSpec()
        {
            Query.OrderBy(c => c.Name)
                 .Select(c => c.Name);
            Query.PostProcessingAction(items => items.Reverse());
        }
    }

    private sealed class NamedCountryEntityOnProjectionPostSpec : Specification<Country, string?>
    {
        public NamedCountryEntityOnProjectionPostSpec()
        {
            ((Specification<Country>)this).Query.PostProcessingAction(items => items.Reverse());
            Query.OrderBy(c => c.Name).Select(c => c.Name);
        }
    }

    private sealed class CustomCountryProjectionPostSpec : ISpecification<Country, string?>
    {
        public Expression<Func<Country, string?>>? Selector => c => c.Name;
        public Expression<Func<Country, IEnumerable<string?>>>? SelectorMany => null;
        public Func<IEnumerable<string?>, IEnumerable<string?>>? PostProcessingAction => items => items.Reverse();
        Func<IEnumerable<Country>, IEnumerable<Country>>? ISpecification<Country>.PostProcessingAction => null;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Country>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Country>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<Country>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Country>> SearchCriterias => [];
        public IEnumerable<string> QueryTags => [];
        public int Take => -1;
        public int Skip => -1;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public bool AsSplitQuery => false;
        public bool AsNoTracking => false;
        public bool AsTracking => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public IEnumerable<Country> Evaluate(IEnumerable<Country> entities) => entities;
        IEnumerable<string?> ISpecification<Country, string?>.Evaluate(IEnumerable<Country> entities) => entities.Select(c => c.Name);
        public bool IsSatisfiedBy(Country entity) => true;
        public bool IsDistinct => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public PagedResult<Country> EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter) => throw new NotImplementedException();
        public PagedResult<Country> EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
        public IEnumerable<OrderExpressionInfo<string?>> ResultOrderExpressions => [];
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        PagedResult<string?> ISpecification<Country, string?>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<string?> ISpecification<Country, string?>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class HybridCountryProjectionPostSpec : Specification<Country>, ISpecification<Country, string?>
    {
        public Expression<Func<Country, string?>>? Selector => c => c.Name;
        public Expression<Func<Country, IEnumerable<string?>>>? SelectorMany => null;
        Func<IEnumerable<string?>, IEnumerable<string?>>? ISpecification<Country, string?>.PostProcessingAction => items => items.Reverse();
        IEnumerable<string?> ISpecification<Country, string?>.Evaluate(IEnumerable<Country> entities) => entities.Select(c => c.Name);
        public IEnumerable<OrderExpressionInfo<string?>> ResultOrderExpressions => [];
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        PagedResult<string?> ISpecification<Country, string?>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<string?> ISpecification<Country, string?>.EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    private (TestDbContext Context, SqlCaptureInterceptor Interceptor) CreateCapturedContext()
    {
        var interceptor = new SqlCaptureInterceptor();
        var options = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions)
            .AddInterceptors(interceptor)
            .Options;
        return (new TestDbContext(options), interceptor);
    }

    [Fact]
    public async Task RepositoryBase_UnsupportedPaths_ThrowNotSupportedExceptionWithZeroSql()
    {
        await SeedRangeAsync<Country>([
            new() { Name = "Alpha", No = 1 },
            new() { Name = "Beta", No = 2 },
        ]);

        var (context, sql) = CreateCapturedContext();
        await using var contextScope = context;
        var repo = new Repository<Country>(context);

        var entitySpec = new NamedCountryPostSpec();
        var projSpec = new NamedCountryProjectionPostSpec();
        var entityOnProj = new NamedCountryEntityOnProjectionPostSpec();
        var customUpcast = new CustomCountryProjectionPostSpec();
        var hybridUpcast = new HybridCountryProjectionPostSpec();
        var filter = new PagingFilter { Page = 1, PageSize = 10 };

        var cases = new (string ExpectedSpec, Func<Task> Call)[]
        {
            (nameof(NamedCountryPostSpec), () => repo.FirstOrDefaultAsync(entitySpec)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.FirstOrDefaultAsync(projSpec)),
            (nameof(NamedCountryEntityOnProjectionPostSpec), () => repo.FirstOrDefaultAsync(entityOnProj)),
            (nameof(HybridCountryProjectionPostSpec), () => repo.FirstOrDefaultAsync((ISpecification<Country>)hybridUpcast)),
            (nameof(NamedCountryPostSpec), () => repo.SingleOrDefaultAsync(entitySpec)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.SingleOrDefaultAsync(projSpec)),
            (nameof(NamedCountryEntityOnProjectionPostSpec), () => repo.SingleOrDefaultAsync(entityOnProj)),
            (nameof(HybridCountryProjectionPostSpec), () => repo.SingleOrDefaultAsync((ISpecification<Country>)hybridUpcast)),
            (nameof(NamedCountryPostSpec), () => repo.CountAsync(entitySpec)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.CountAsync((ISpecification<Country>)projSpec)),
            (nameof(CustomCountryProjectionPostSpec), () => repo.CountAsync((ISpecification<Country>)customUpcast)),
            (nameof(HybridCountryProjectionPostSpec), () => repo.CountAsync((ISpecification<Country>)hybridUpcast)),
            (nameof(NamedCountryPostSpec), () => repo.AnyAsync(entitySpec)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.AnyAsync((ISpecification<Country>)projSpec)),
            (nameof(CustomCountryProjectionPostSpec), () => repo.AnyAsync((ISpecification<Country>)customUpcast)),
            (nameof(HybridCountryProjectionPostSpec), () => repo.AnyAsync((ISpecification<Country>)hybridUpcast)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.CountAsync(projSpec)),
            (nameof(NamedCountryEntityOnProjectionPostSpec), () => repo.CountAsync(entityOnProj)),
            (nameof(CustomCountryProjectionPostSpec), () => repo.CountAsync(customUpcast)),
            (nameof(HybridCountryProjectionPostSpec), () => repo.CountAsync(hybridUpcast)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.AnyAsync(projSpec)),
            (nameof(NamedCountryEntityOnProjectionPostSpec), () => repo.AnyAsync(entityOnProj)),
            (nameof(CustomCountryProjectionPostSpec), () => repo.AnyAsync(customUpcast)),
            (nameof(HybridCountryProjectionPostSpec), () => repo.AnyAsync(hybridUpcast)),
            (nameof(NamedCountryPostSpec), () => repo.PagedListAsync(entitySpec, filter)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.PagedListAsync(projSpec, filter)),
            (nameof(NamedCountryEntityOnProjectionPostSpec), () => repo.PagedListAsync(entityOnProj, filter)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.PagedListAsync((ISpecification<Country>)projSpec, filter)),
            (nameof(HybridCountryProjectionPostSpec), () => repo.PagedListAsync((ISpecification<Country>)hybridUpcast, filter)),
            (nameof(NamedCountryPostSpec), () => repo.ExecuteDeleteAsync(entitySpec)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.ExecuteDeleteAsync((ISpecification<Country>)projSpec)),
            (nameof(HybridCountryProjectionPostSpec), () => repo.ExecuteDeleteAsync((ISpecification<Country>)hybridUpcast)),
            (nameof(NamedCountryPostSpec), () => repo.ExecuteUpdateAsync(entitySpec, s => s.SetProperty(c => c.No, 99))),
            (nameof(NamedCountryProjectionPostSpec), () => repo.ExecuteUpdateAsync((ISpecification<Country>)projSpec, s => s.SetProperty(c => c.No, 99))),
            (nameof(HybridCountryProjectionPostSpec), () => repo.ExecuteUpdateAsync((ISpecification<Country>)hybridUpcast, s => s.SetProperty(c => c.No, 99))),
            (nameof(NamedCountryPostSpec), () => repo.DeleteRangeAsync(entitySpec)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.DeleteRangeAsync((ISpecification<Country>)projSpec)),
            (nameof(CustomCountryProjectionPostSpec), () => repo.DeleteRangeAsync((ISpecification<Country>)customUpcast)),
            (nameof(HybridCountryProjectionPostSpec), () => repo.DeleteRangeAsync((ISpecification<Country>)hybridUpcast)),
        };

        foreach (var (expectedSpec, call) in cases)
        {
            sql.Clear();
            await call.Should().ThrowAsync<NotSupportedException>()
                .WithMessage($"*{expectedSpec}*PostProcessingAction*ListAsync*");
            sql.Commands.Should().BeEmpty();
        }

        // Eager AsAsyncEnumerable checks (before enumeration)
        sql.Clear();
        Action s1 = () => _ = repo.AsAsyncEnumerable(entitySpec);
        Action s2 = () => _ = repo.AsAsyncEnumerable(projSpec);
        Action s3 = () => _ = repo.AsAsyncEnumerable(entityOnProj);
        s1.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(NamedCountryPostSpec)}*PostProcessingAction*");
        s2.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(NamedCountryProjectionPostSpec)}*PostProcessingAction*");
        s3.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(NamedCountryEntityOnProjectionPostSpec)}*PostProcessingAction*");
        sql.Commands.Should().BeEmpty();

        // DB untouched
        (await DbContext.Countries.AsNoTracking().OrderBy(c => c.Name).Select(c => c.Name).ToListAsync())
            .Should().Equal("Alpha", "Beta");
    }

    [Fact]
    public async Task ContextFactoryRepository_UnsupportedPaths_ThrowNotSupportedExceptionWithZeroContextsAndZeroSql()
    {
        await SeedAsync(new Country { Name = "Alpha", No = 1 });

        var sql = new SqlCaptureInterceptor();
        var options = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions)
            .AddInterceptors(sql)
            .Options;
        var contextFactory = new RecordingContextFactory(options);
        var repo = new FactoryCountryRepository(contextFactory);

        var entitySpec = new NamedCountryPostSpec();
        var projSpec = new NamedCountryProjectionPostSpec();
        var entityOnProj = new NamedCountryEntityOnProjectionPostSpec();
        var customUpcast = new CustomCountryProjectionPostSpec();
        var hybridUpcast = new HybridCountryProjectionPostSpec();
        var filter = new PagingFilter { Page = 1, PageSize = 10 };

        var cases = new (string ExpectedSpec, Func<Task> Call)[]
        {
            (nameof(NamedCountryPostSpec), () => repo.FirstOrDefaultAsync(entitySpec)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.FirstOrDefaultAsync(projSpec)),
            (nameof(NamedCountryEntityOnProjectionPostSpec), () => repo.FirstOrDefaultAsync(entityOnProj)),
            (nameof(NamedCountryPostSpec), () => repo.SingleOrDefaultAsync(entitySpec)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.SingleOrDefaultAsync(projSpec)),
            (nameof(NamedCountryEntityOnProjectionPostSpec), () => repo.SingleOrDefaultAsync(entityOnProj)),
            (nameof(NamedCountryPostSpec), () => repo.CountAsync(entitySpec)),
            (nameof(CustomCountryProjectionPostSpec), () => repo.CountAsync((ISpecification<Country>)customUpcast)),
            (nameof(HybridCountryProjectionPostSpec), () => repo.CountAsync((ISpecification<Country>)hybridUpcast)),
            (nameof(NamedCountryPostSpec), () => repo.AnyAsync(entitySpec)),
            (nameof(CustomCountryProjectionPostSpec), () => repo.AnyAsync((ISpecification<Country>)customUpcast)),
            (nameof(HybridCountryProjectionPostSpec), () => repo.AnyAsync((ISpecification<Country>)hybridUpcast)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.CountAsync(projSpec)),
            (nameof(NamedCountryEntityOnProjectionPostSpec), () => repo.CountAsync(entityOnProj)),
            (nameof(CustomCountryProjectionPostSpec), () => repo.CountAsync(customUpcast)),
            (nameof(HybridCountryProjectionPostSpec), () => repo.CountAsync(hybridUpcast)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.AnyAsync(projSpec)),
            (nameof(NamedCountryEntityOnProjectionPostSpec), () => repo.AnyAsync(entityOnProj)),
            (nameof(CustomCountryProjectionPostSpec), () => repo.AnyAsync(customUpcast)),
            (nameof(HybridCountryProjectionPostSpec), () => repo.AnyAsync(hybridUpcast)),
            (nameof(NamedCountryPostSpec), () => repo.PagedListAsync(entitySpec, filter)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.PagedListAsync(projSpec, filter)),
            (nameof(NamedCountryPostSpec), () => repo.ExecuteDeleteAsync(entitySpec)),
            (nameof(NamedCountryProjectionPostSpec), () => repo.ExecuteDeleteAsync((ISpecification<Country>)projSpec)),
            (nameof(NamedCountryPostSpec), () => repo.ExecuteUpdateAsync(entitySpec, s => s.SetProperty(c => c.No, 99))),
            (nameof(NamedCountryProjectionPostSpec), () => repo.ExecuteUpdateAsync((ISpecification<Country>)projSpec, s => s.SetProperty(c => c.No, 99))),
            (nameof(NamedCountryPostSpec), () => repo.DeleteRangeAsync(entitySpec)),
            (nameof(CustomCountryProjectionPostSpec), () => repo.DeleteRangeAsync((ISpecification<Country>)customUpcast)),
            (nameof(HybridCountryProjectionPostSpec), () => repo.DeleteRangeAsync((ISpecification<Country>)hybridUpcast)),
        };

        foreach (var (expectedSpec, call) in cases)
        {
            sql.Clear();
            await call.Should().ThrowAsync<NotSupportedException>()
                .WithMessage($"*{expectedSpec}*PostProcessingAction*ListAsync*");
            sql.Commands.Should().BeEmpty();
            contextFactory.Made.Should().BeEmpty();
        }

        // Eager AsAsyncEnumerable check without enumerating
        Action s1 = () => _ = repo.AsAsyncEnumerable(entitySpec);
        Action s2 = () => _ = repo.AsAsyncEnumerable(projSpec);
        Action s3 = () => _ = repo.AsAsyncEnumerable(entityOnProj);
        s1.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(NamedCountryPostSpec)}*PostProcessingAction*");
        s2.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(NamedCountryProjectionPostSpec)}*PostProcessingAction*");
        s3.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(NamedCountryEntityOnProjectionPostSpec)}*PostProcessingAction*");
        sql.Commands.Should().BeEmpty();
        contextFactory.Made.Should().BeEmpty();
    }

    [Fact]
    public async Task DbSetExtensions_UnsupportedPaths_ThrowNotSupportedExceptionWithZeroSql()
    {
        await SeedAsync(new Country { Name = "Alpha", No = 1 });

        var (context, sql) = CreateCapturedContext();
        await using var contextScope = context;

        var entitySpec = new NamedCountryPostSpec();
        var projSpec = new NamedCountryProjectionPostSpec();
        var entityOnProj = new NamedCountryEntityOnProjectionPostSpec();
        var customUpcast = new CustomCountryProjectionPostSpec();
        var hybridUpcast = new HybridCountryProjectionPostSpec();
        var filter = new PagingFilter { Page = 1, PageSize = 10 };

        var cases = new (string ExpectedSpec, Func<Task> Call)[]
        {
            (nameof(NamedCountryPostSpec), () => context.Countries.FirstOrDefaultAsync(entitySpec)),
            (nameof(NamedCountryProjectionPostSpec), () => context.Countries.FirstOrDefaultAsync(projSpec)),
            (nameof(NamedCountryEntityOnProjectionPostSpec), () => context.Countries.FirstOrDefaultAsync(entityOnProj)),
            (nameof(NamedCountryPostSpec), () => context.Countries.SingleOrDefaultAsync(entitySpec)),
            (nameof(NamedCountryProjectionPostSpec), () => context.Countries.SingleOrDefaultAsync(projSpec)),
            (nameof(NamedCountryEntityOnProjectionPostSpec), () => context.Countries.SingleOrDefaultAsync(entityOnProj)),
            (nameof(NamedCountryPostSpec), () => context.Countries.CountAsync(entitySpec)),
            (nameof(CustomCountryProjectionPostSpec), () => context.Countries.CountAsync((ISpecification<Country>)customUpcast)),
            (nameof(HybridCountryProjectionPostSpec), () => context.Countries.CountAsync((ISpecification<Country>)hybridUpcast)),
            (nameof(NamedCountryPostSpec), () => context.Countries.AnyAsync(entitySpec)),
            (nameof(CustomCountryProjectionPostSpec), () => context.Countries.AnyAsync((ISpecification<Country>)customUpcast)),
            (nameof(HybridCountryProjectionPostSpec), () => context.Countries.AnyAsync((ISpecification<Country>)hybridUpcast)),
            (nameof(NamedCountryProjectionPostSpec), () => context.Countries.CountAsync(projSpec)),
            (nameof(NamedCountryEntityOnProjectionPostSpec), () => context.Countries.CountAsync(entityOnProj)),
            (nameof(CustomCountryProjectionPostSpec), () => context.Countries.CountAsync(customUpcast)),
            (nameof(HybridCountryProjectionPostSpec), () => context.Countries.CountAsync(hybridUpcast)),
            (nameof(NamedCountryProjectionPostSpec), () => context.Countries.AnyAsync(projSpec)),
            (nameof(NamedCountryEntityOnProjectionPostSpec), () => context.Countries.AnyAsync(entityOnProj)),
            (nameof(CustomCountryProjectionPostSpec), () => context.Countries.AnyAsync(customUpcast)),
            (nameof(HybridCountryProjectionPostSpec), () => context.Countries.AnyAsync(hybridUpcast)),
            (nameof(NamedCountryPostSpec), () => context.Countries.ToPagedListAsync(entitySpec, filter)),
            (nameof(NamedCountryProjectionPostSpec), () => context.Countries.ToPagedListAsync(projSpec, filter)),
            (nameof(NamedCountryEntityOnProjectionPostSpec), () => context.Countries.ToPagedListAsync(entityOnProj, filter)),
            (nameof(HybridCountryProjectionPostSpec), () => context.Countries.ToPagedListAsync((ISpecification<Country>)hybridUpcast, filter)),
            (nameof(NamedCountryPostSpec), () => context.Countries.ExecuteDeleteAsync(entitySpec)),
            (nameof(NamedCountryProjectionPostSpec), () => context.Countries.ExecuteDeleteAsync((ISpecification<Country>)projSpec)),
            (nameof(NamedCountryPostSpec), () => context.Countries.ExecuteUpdateAsync(entitySpec, s => s.SetProperty(c => c.No, 99))),
            (nameof(NamedCountryProjectionPostSpec), () => context.Countries.ExecuteUpdateAsync((ISpecification<Country>)projSpec, s => s.SetProperty(c => c.No, 99))),
        };

        foreach (var (expectedSpec, call) in cases)
        {
            sql.Clear();
            await call.Should().ThrowAsync<NotSupportedException>()
                .WithMessage($"*{expectedSpec}*PostProcessingAction*ListAsync*");
            sql.Commands.Should().BeEmpty();
        }

        Action s1 = () => _ = context.Countries.AsAsyncEnumerable(entitySpec);
        Action s2 = () => _ = context.Countries.AsAsyncEnumerable(projSpec);
        Action s3 = () => _ = context.Countries.AsAsyncEnumerable(entityOnProj);
        s1.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(NamedCountryPostSpec)}*PostProcessingAction*");
        s2.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(NamedCountryProjectionPostSpec)}*PostProcessingAction*");
        s3.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(NamedCountryEntityOnProjectionPostSpec)}*PostProcessingAction*");
        sql.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task ProjectionListMethods_WithEntityLevelPostProcessingAction_ThrowNotSupportedExceptionWithZeroSql()
    {
        await SeedAsync(new Country { Name = "Alpha", No = 1 });

        var (context, sql) = CreateCapturedContext();
        await using var contextScope = context;
        var repo = new Repository<Country>(context);

        var factorySql = new SqlCaptureInterceptor();
        var factoryOptions = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions)
            .AddInterceptors(factorySql)
            .Options;
        var contextFactory = new RecordingContextFactory(factoryOptions);
        var factoryRepo = new FactoryCountryRepository(contextFactory);

        var entityOnProj = new NamedCountryEntityOnProjectionPostSpec();
        var baseSpec = new NamedCountryPostSpec();
        var projOnly = new Specification<Country, string?>();
        projOnly.Query.Select(c => c.Name);
        var combined = baseSpec.WithProjectionOf(projOnly);

        sql.Clear();
        await repo.Invoking(r => r.ListAsync(entityOnProj)).Should().ThrowAsync<NotSupportedException>()
            .WithMessage($"*{nameof(NamedCountryEntityOnProjectionPostSpec)}*entity-level PostProcessingAction*");
        await repo.Invoking(r => r.ListAsync(combined)).Should().ThrowAsync<NotSupportedException>()
            .WithMessage("*Specification<Country, String>*entity-level PostProcessingAction*");
        await context.Countries.Invoking(s => s.ToListAsync(entityOnProj)).Should().ThrowAsync<NotSupportedException>()
            .WithMessage($"*{nameof(NamedCountryEntityOnProjectionPostSpec)}*entity-level PostProcessingAction*");
        await context.Countries.Invoking(s => s.ToEnumerableAsync(entityOnProj)).Should().ThrowAsync<NotSupportedException>()
            .WithMessage($"*{nameof(NamedCountryEntityOnProjectionPostSpec)}*entity-level PostProcessingAction*");
        sql.Commands.Should().BeEmpty();

        await factoryRepo.Invoking(r => r.ListAsync(entityOnProj)).Should().ThrowAsync<NotSupportedException>()
            .WithMessage($"*{nameof(NamedCountryEntityOnProjectionPostSpec)}*entity-level PostProcessingAction*");
        factorySql.Commands.Should().BeEmpty();
        contextFactory.Made.Should().BeEmpty();
    }

    [Fact]
    public async Task NullArguments_TakePrecedenceOverPostProcessingAction_WithZeroContextsAndZeroSql()
    {
        var sql = new SqlCaptureInterceptor();
        var options = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions)
            .AddInterceptors(sql)
            .Options;
        var contextFactory = new RecordingContextFactory(options);
        var factoryRepo = new FactoryCountryRepository(contextFactory);
        var entitySpec = new NamedCountryPostSpec();
        var projSpec = new NamedCountryProjectionPostSpec();
        DbSet<Country> nullSet = null!;

        await factoryRepo.Invoking(r => r.FirstOrDefaultAsync((ISpecification<Country>)null!)).Should().ThrowAsync<ArgumentNullException>();
        await factoryRepo.Invoking(r => r.SingleOrDefaultAsync((ISpecification<Country, string?>)null!)).Should().ThrowAsync<ArgumentNullException>();
        await factoryRepo.Invoking(r => r.CountAsync((ISpecification<Country>)null!)).Should().ThrowAsync<ArgumentNullException>();
        await factoryRepo.Invoking(r => r.AnyAsync((ISpecification<Country>)null!)).Should().ThrowAsync<ArgumentNullException>();
        await factoryRepo.Invoking(r => r.PagedListAsync(entitySpec, null!)).Should().ThrowAsync<ArgumentNullException>();
        await factoryRepo.Invoking(r => r.DeleteRangeAsync((ISpecification<Country>)null!)).Should().ThrowAsync<ArgumentNullException>();
        await factoryRepo.Invoking(r => r.ExecuteUpdateAsync(entitySpec, null!)).Should().ThrowAsync<ArgumentNullException>();
        Func<Task> nullFirst = () => nullSet.FirstOrDefaultAsync(entitySpec);
        Func<Task> nullPaged = () => nullSet.ToPagedListAsync(projSpec, new PagingFilter { Page = 1, PageSize = 10 });
        Func<Task> nullList = () => nullSet.ToListAsync(projSpec);
        Func<Task> nullEnum = () => nullSet.ToEnumerableAsync(projSpec);
        await nullFirst.Should().ThrowAsync<ArgumentNullException>().WithParameterName("source");
        await nullPaged.Should().ThrowAsync<ArgumentNullException>().WithParameterName("source");
        await nullList.Should().ThrowAsync<ArgumentNullException>().WithParameterName("source");
        await nullEnum.Should().ThrowAsync<ArgumentNullException>().WithParameterName("source");

        Action nullStream = () => _ = factoryRepo.AsAsyncEnumerable((ISpecification<Country>)null!);
        nullStream.Should().Throw<ArgumentNullException>();

        sql.Commands.Should().BeEmpty();
        contextFactory.Made.Should().BeEmpty();
    }
}
