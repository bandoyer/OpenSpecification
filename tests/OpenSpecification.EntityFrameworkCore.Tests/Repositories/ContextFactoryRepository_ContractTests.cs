using System.Data.Common;
using System.Reflection;
using System.Threading;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification.Paging;

namespace Tests.Repositories;

// #128: the context-factory repository is an IRepositoryBase<T> with no unit of work, every public method is virtual,
// and each write saves through the protected SaveChangesAsync(TContext, CancellationToken) hook on its own context.
[Collection("SharedCollection")]
public class ContextFactoryRepository_ContractTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly TestFactory _factory = factory;
    private readonly RecordingContextFactory _contextFactory = new(factory.DbContextOptions);

    [Fact]
    public void IsRepositoryBaseButNotUnitOfWork()
    {
        IRepositoryBase<Country> repo = new ContextFactoryRepository(_contextFactory);

        (repo is IUnitOfWork).Should().BeFalse();
        typeof(IUnitOfWork).IsAssignableFrom(typeof(ContextFactoryRepositoryBase<,>)).Should().BeFalse();
        _contextFactory.Made.Should().BeEmpty();
    }

    [Fact]
    public void DeclaresEveryPublicMethodVirtual_AndTheSaveHookProtectedVirtual()
    {
        var type = typeof(ContextFactoryRepositoryBase<,>);
        var publicMethods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName)
            .ToList();
        var saveMethods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.Name == "SaveChangesAsync")
            .ToList();

        publicMethods.Should().HaveCount(27);
        publicMethods.Where(m => !m.IsVirtual || m.IsFinal).Select(m => m.ToString()).Should().BeEmpty();
        saveMethods.Should().ContainSingle();
        saveMethods[0].IsFamily.Should().BeTrue();
        saveMethods[0].IsVirtual.Should().BeTrue();
        saveMethods[0].GetParameters().Select(p => p.ParameterType.Name).Should().Equal("TContext", "CancellationToken");
    }

    [Fact]
    public async Task OverridesAreReached_ThroughIRepositoryBase()
    {
        await SeedRangeAsync([new Country { Name = "a" }, new Country { Name = "b" }]);
        var overriding = new OverridingRepository(_contextFactory);
        IRepositoryBase<Country> repo = overriding;

        var listed = await repo.ListAsync(new Specification<Country>());
        await repo.AddAsync(new Country { Name = "c" });

        listed.Select(x => x.Name).Should().BeEquivalentTo("a", "b");
        overriding.Calls.Should().Equal("ListAsync", "AddAsync");
        (await DbContext.Countries.CountAsync()).Should().Be(3);
    }

    [Fact]
    public async Task AddAsync_PersistsImmediately_OnOneDisposedContext()
    {
        IRepositoryBase<Country> repo = new ContextFactoryRepository(_contextFactory);

        await repo.AddAsync(new Country { Name = "a" });

        (await DbContext.Countries.Select(x => x.Name).ToListAsync()).Should().Equal("a");
        _contextFactory.Made.Should().ContainSingle().Which.IsDisposed.Should().BeTrue();
    }

    public static TheoryData<string> Writes => ["AddAsync", "AddRangeAsync", "UpdateAsync", "UpdateRangeAsync", "DeleteAsync", "DeleteRangeAsync(entities)", "DeleteRangeAsync(spec)"];

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task EachWrite_SavesOnceThroughTheHook_OnItsOwnDisposedContext(string write)
    {
        var seeded = new Country { Name = "seeded" };
        await SeedAsync(seeded);
        var repo = new AuditingRepository(_contextFactory);
        var detached = new Country { Id = seeded.Id, Name = "renamed" };

        Task call = write switch
        {
            "AddAsync" => repo.AddAsync(new Country { Name = "x" }),
            "AddRangeAsync" => repo.AddRangeAsync([new Country { Name = "x" }, new Country { Name = "y" }]),
            "UpdateAsync" => repo.UpdateAsync(detached),
            "UpdateRangeAsync" => repo.UpdateRangeAsync([detached]),
            "DeleteAsync" => repo.DeleteAsync(detached),
            "DeleteRangeAsync(entities)" => repo.DeleteRangeAsync([detached]),
            "DeleteRangeAsync(spec)" => repo.DeleteRangeAsync(NameIs("seeded")),
            _ => throw new ArgumentOutOfRangeException(nameof(write)),
        };
        await call;

        var made = _contextFactory.Made.Should().ContainSingle().Subject;
        repo.SavedOn.Should().ContainSingle().Which.Should().BeSameAs(made);
        made.IsDisposed.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateRangeAsync_GivenNoEntities_CreatesNoContext_AndSkipsTheHook()
    {
        var repo = new AuditingRepository(_contextFactory);

        (await repo.UpdateRangeAsync([])).Should().Be(0);

        _contextFactory.Made.Should().BeEmpty();
        repo.SavedOn.Should().BeEmpty();
    }

    [Fact]
    public async Task AddRangeAsync_GivenAStagingFailure_DisposesTheContext_WithoutTheHook()
    {
        var repo = new AuditingRepository(_contextFactory);

        // Two instances with one key: EF Core refuses to track the second before anything is saved.
        var sut = () => repo.AddRangeAsync([new Country { Id = 80, Name = "a" }, new Country { Id = 80, Name = "b" }]);

        await sut.Should().ThrowAsync<InvalidOperationException>();
        repo.SavedOn.Should().BeEmpty();
        _contextFactory.Made.Should().ContainSingle().Which.IsDisposed.Should().BeTrue();
        (await DbContext.Countries.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task BulkOperations_SendTheirSqlDirectly_WithoutTheHook()
    {
        await SeedAsync(new Country { Name = "seeded" });
        var repo = new AuditingRepository(_contextFactory);

        (await repo.ExecuteUpdateAsync(NameIs("seeded"), s => s.SetProperty(x => x.Name, "renamed"))).Should().Be(1);
        (await repo.ExecuteDeleteAsync(NameIs("renamed"))).Should().Be(1);

        repo.SavedOn.Should().BeEmpty();
        _contextFactory.Made.Should().HaveCount(2).And.OnlyContain(x => x.IsDisposed);
    }

    [Fact]
    public async Task AddAsync_SurfacesTheHooksException_DisposesTheContext_AndAddsNoRow()
    {
        var repo = new ThrowingHookRepository(_contextFactory);

        var sut = () => repo.AddAsync(new Country { Name = "a" });

        await sut.Should().ThrowAsync<InvalidOperationException>().WithMessage("audit failed");
        _contextFactory.Made.Should().ContainSingle().Which.IsDisposed.Should().BeTrue();
        (await DbContext.Countries.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task AddAsync_ThrowsDbUpdateException_DisposesTheContext_AndAddsNoRow_GivenTheSaveFails()
    {
        var seeded = new Country { Name = "seeded" };
        await SeedAsync(seeded);
        IRepositoryBase<Country> repo = new ContextFactoryRepository(_contextFactory);

        // An explicit value for the identity key makes SQL Server refuse the insert.
        var sut = () => repo.AddAsync(new Country { Id = seeded.Id, Name = "again" });

        await sut.Should().ThrowAsync<DbUpdateException>();
        _contextFactory.Made.Should().ContainSingle().Which.IsDisposed.Should().BeTrue();
        (await DbContext.Countries.Select(x => x.Name).ToListAsync()).Should().Equal("seeded");
    }

    [Fact]
    public void Constructors_ThrowArgumentNullException_GivenNullDependencies()
    {
        var nullFactory1 = () => new CustomProtectedAccessRepository(null!);
        nullFactory1.Should().Throw<ArgumentNullException>().WithParameterName("dbContextFactory");

        var nullFactory2 = () => new CustomProtectedAccessRepository(null!, SpecificationEvaluator.Default);
        nullFactory2.Should().Throw<ArgumentNullException>().WithParameterName("dbContextFactory");

        var nullEvaluator = () => new CustomProtectedAccessRepository(_contextFactory, null!);
        nullEvaluator.Should().Throw<ArgumentNullException>().WithParameterName("specificationEvaluator");

        _contextFactory.Made.Should().BeEmpty();
    }

    [Fact]
    public async Task ProtectedProperties_ExposeGetOnlyDbContextFactoryAndSpecificationEvaluator_ToDerivedRepositories()
    {
        await SeedRangeAsync([new Country { Name = "Alpha" }, new Country { Name = "Beta" }]);

        var baseType = typeof(ContextFactoryRepositoryBase<,>);
        var factoryProp = baseType.GetProperty("DbContextFactory", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        var evaluatorProp = baseType.GetProperty("SpecificationEvaluator", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        factoryProp.Should().NotBeNull();
        factoryProp!.GetMethod.Should().NotBeNull();
        factoryProp.GetMethod!.IsFamily.Should().BeTrue();
        factoryProp.SetMethod.Should().BeNull();

        evaluatorProp.Should().NotBeNull();
        evaluatorProp!.GetMethod.Should().NotBeNull();
        evaluatorProp.GetMethod!.IsFamily.Should().BeTrue();
        evaluatorProp.SetMethod.Should().BeNull();

        var defaultRepo = new CustomProtectedAccessRepository(_contextFactory);
        defaultRepo.ExposedFactory.Should().BeSameAs(_contextFactory);
        defaultRepo.ExposedEvaluator.Should().BeSameAs(SpecificationEvaluator.Default);

        var customEvaluator = new SpecificationEvaluator();
        var asyncFactory = new AsyncOnlyContextFactory(_factory.DbContextOptions);
        var customRepo = new CustomProtectedAccessRepository(asyncFactory, customEvaluator);
        customRepo.ExposedFactory.Should().BeSameAs(asyncFactory);
        customRepo.ExposedEvaluator.Should().BeSameAs(customEvaluator);

        using var cts = new CancellationTokenSource();
        var count = await customRepo.CountCustomAsync(NameIs("Alpha"), cts.Token);

        count.Should().Be(1);
        asyncFactory.SyncCallCount.Should().Be(0);
        asyncFactory.AsyncCallCount.Should().Be(1);
        asyncFactory.Tokens.Should().ContainSingle().Which.Should().Be(cts.Token);
        asyncFactory.Made.Should().ContainSingle().Which.IsDisposed.Should().BeTrue();
    }

    public static TheoryData<string> AllPublicFactoryMethods =>
    [
        "GetByIdAsync",
        "FirstOrDefaultAsync(entity)",
        "FirstOrDefaultAsync(projection)",
        "SingleOrDefaultAsync(entity)",
        "SingleOrDefaultAsync(projection)",
        "ListAsync()",
        "ListAsync(entity)",
        "ListAsync(projection)",
        "CountAsync(entity)",
        "CountAsync()",
        "AnyAsync(entity)",
        "AnyAsync()",
        "CountAsync(projection)",
        "AnyAsync(projection)",
        "PagedListAsync(entity)",
        "PagedListAsync(projection)",
        "AsAsyncEnumerable(entity)",
        "AsAsyncEnumerable(projection)",
        "AddAsync",
        "AddRangeAsync",
        "UpdateAsync",
        "UpdateRangeAsync",
        "DeleteAsync",
        "DeleteRangeAsync(entities)",
        "DeleteRangeAsync(spec)",
        "ExecuteUpdateAsync",
        "ExecuteDeleteAsync",
    ];

    [Theory]
    [MemberData(nameof(AllPublicFactoryMethods))]
    public async Task EveryPublicMethod_UsesCreateDbContextAsyncWithCallerToken_AndZeroSyncFactoryCalls(string method)
    {
        var seeded = new Country { Name = "seeded" };
        await SeedAsync(seeded);
        var asyncFactory = new AsyncOnlyContextFactory(_factory.DbContextOptions);
        var repo = new ContextFactoryRepository(asyncFactory);
        using var cts = new CancellationTokenSource();

        await InvokeMethodAsync(repo, method, seeded.Id, cts.Token);

        asyncFactory.SyncCallCount.Should().Be(0);
        asyncFactory.AsyncCallCount.Should().Be(1);
        asyncFactory.Tokens.Should().ContainSingle().Which.Should().Be(cts.Token);
        asyncFactory.Made.Should().ContainSingle().Which.IsDisposed.Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(AllPublicFactoryMethods))]
    public async Task EveryPublicMethod_CancelsBeforeDbWork_WithZeroSqlAndZeroLeakedContexts_GivenPreCanceledToken(string method)
    {
        var seeded = new Country { Name = "seeded" };
        await SeedAsync(seeded);
        var sqlCounter = new SqlCountingInterceptor();
        var options = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions)
            .AddInterceptors(sqlCounter)
            .Options;
        var asyncFactory = new AsyncOnlyContextFactory(options);
        var repo = new ContextFactoryRepository(asyncFactory);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => InvokeMethodAsync(repo, method, seeded.Id, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        asyncFactory.SyncCallCount.Should().Be(0);
        var isWriteMethod = method is "AddAsync"
            or "AddRangeAsync"
            or "UpdateAsync"
            or "UpdateRangeAsync"
            or "DeleteAsync"
            or "DeleteRangeAsync(entities)"
            or "DeleteRangeAsync(spec)"
            or "ExecuteUpdateAsync"
            or "ExecuteDeleteAsync";
        if (isWriteMethod)
        {
            asyncFactory.AsyncCallCount.Should().Be(0);
        }
        else
        {
            asyncFactory.AsyncCallCount.Should().Be(1);
            asyncFactory.Tokens.Should().ContainSingle().Which.Should().Be(cts.Token);
        }
        asyncFactory.Made.Should().BeEmpty();
        sqlCounter.TotalCommands.Should().Be(0);
    }

    [Fact]
    public async Task DeleteRangeAsync_Spec_CancelsInsideCreateDbContextAsync_WithZeroSqlAndZeroLeakedContexts_WhenCanceledMidCreation()
    {
        await SeedAsync(new Country { Name = "seeded" });
        var sqlCounter = new SqlCountingInterceptor();
        var options = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions)
            .AddInterceptors(sqlCounter)
            .Options;
        using var cts = new CancellationTokenSource();
        var asyncFactory = new AsyncOnlyContextFactory(options, onCreateAsync: () => cts.Cancel());
        var repo = new ContextFactoryRepository(asyncFactory);

        var act = () => repo.DeleteRangeAsync(NameIs("seeded"), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        asyncFactory.SyncCallCount.Should().Be(0);
        asyncFactory.AsyncCallCount.Should().Be(1);
        asyncFactory.Tokens.Should().ContainSingle().Which.Should().Be(cts.Token);
        asyncFactory.Made.Should().BeEmpty();
        sqlCounter.TotalCommands.Should().Be(0);
        (await DbContext.Countries.CountAsync()).Should().Be(1);
    }

    private static async Task InvokeMethodAsync(ContextFactoryRepository repo, string method, int seededId, CancellationToken ct)
    {
        var detached = new Country { Id = seededId, Name = "updated" };
        switch (method)
        {
            case "GetByIdAsync":
                _ = await repo.GetByIdAsync(seededId, ct);
                break;
            case "FirstOrDefaultAsync(entity)":
                _ = await repo.FirstOrDefaultAsync(NameIs("seeded"), ct);
                break;
            case "FirstOrDefaultAsync(projection)":
                _ = await repo.FirstOrDefaultAsync(NameProjection("seeded"), ct);
                break;
            case "SingleOrDefaultAsync(entity)":
                _ = await repo.SingleOrDefaultAsync(NameIs("seeded"), ct);
                break;
            case "SingleOrDefaultAsync(projection)":
                _ = await repo.SingleOrDefaultAsync(NameProjection("seeded"), ct);
                break;
            case "ListAsync()":
                _ = await repo.ListAsync(ct);
                break;
            case "ListAsync(entity)":
                _ = await repo.ListAsync(NameIs("seeded"), ct);
                break;
            case "ListAsync(projection)":
                _ = await repo.ListAsync(NameProjection("seeded"), ct);
                break;
            case "CountAsync(entity)":
                _ = await repo.CountAsync(NameIs("seeded"), ct);
                break;
            case "CountAsync()":
                _ = await repo.CountAsync(ct);
                break;
            case "AnyAsync(entity)":
                _ = await repo.AnyAsync(NameIs("seeded"), ct);
                break;
            case "AnyAsync()":
                _ = await repo.AnyAsync(ct);
                break;
            case "CountAsync(projection)":
                _ = await repo.CountAsync(NameProjection("seeded"), ct);
                break;
            case "AnyAsync(projection)":
                _ = await repo.AnyAsync(NameProjection("seeded"), ct);
                break;
            case "PagedListAsync(entity)":
                _ = await repo.PagedListAsync(NameIs("seeded"), new PagingFilter { Page = 1, PageSize = 10 }, ct);
                break;
            case "PagedListAsync(projection)":
                _ = await repo.PagedListAsync(NameProjection("seeded"), new PagingFilter { Page = 1, PageSize = 10 }, ct);
                break;
            case "AsAsyncEnumerable(entity)":
                await foreach (var _ in repo.AsAsyncEnumerable(NameIs("seeded")).WithCancellation(ct)) { }
                break;
            case "AsAsyncEnumerable(projection)":
                await foreach (var _ in repo.AsAsyncEnumerable(NameProjection("seeded")).WithCancellation(ct)) { }
                break;
            case "AddAsync":
                _ = await repo.AddAsync(new Country { Name = "added" }, ct);
                break;
            case "AddRangeAsync":
                _ = await repo.AddRangeAsync([new Country { Name = "added-1" }], ct);
                break;
            case "UpdateAsync":
                _ = await repo.UpdateAsync(detached, ct);
                break;
            case "UpdateRangeAsync":
                _ = await repo.UpdateRangeAsync([detached], ct);
                break;
            case "DeleteAsync":
                _ = await repo.DeleteAsync(detached, ct);
                break;
            case "DeleteRangeAsync(entities)":
                _ = await repo.DeleteRangeAsync([detached], ct);
                break;
            case "DeleteRangeAsync(spec)":
                _ = await repo.DeleteRangeAsync(NameIs("seeded"), ct);
                break;
            case "ExecuteUpdateAsync":
                _ = await repo.ExecuteUpdateAsync(NameIs("seeded"), s => s.SetProperty(x => x.Name, "bulk"), ct);
                break;
            case "ExecuteDeleteAsync":
                _ = await repo.ExecuteDeleteAsync(NameIs("seeded"), ct);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(method), method, null);
        }
    }

    private static Specification<Country, string?> NameProjection(string name)
    {
        var spec = new Specification<Country, string?>();
        spec.Query.Where(x => x.Name == name).Select(x => x.Name);
        return spec;
    }

    private static Specification<Country> NameIs(string name)
    {
        var spec = new Specification<Country>();
        spec.Query.Where(x => x.Name == name);
        return spec;
    }

    private sealed class ContextFactoryRepository(IDbContextFactory<TestDbContext> dbContextFactory)
        : ContextFactoryRepositoryBase<Country, TestDbContext>(dbContextFactory);

    private sealed class OverridingRepository(IDbContextFactory<TestDbContext> dbContextFactory)
        : ContextFactoryRepositoryBase<Country, TestDbContext>(dbContextFactory)
    {
        public List<string> Calls { get; } = [];

        public override Task<List<Country>> ListAsync(ISpecification<Country> specification, CancellationToken cancellationToken = default)
        {
            Calls.Add(nameof(ListAsync));
            return base.ListAsync(specification, cancellationToken);
        }

        public override Task<Country> AddAsync(Country entity, CancellationToken cancellationToken = default)
        {
            Calls.Add(nameof(AddAsync));
            return base.AddAsync(entity, cancellationToken);
        }
    }

    private sealed class AuditingRepository(IDbContextFactory<TestDbContext> dbContextFactory)
        : ContextFactoryRepositoryBase<Country, TestDbContext>(dbContextFactory)
    {
        public List<TestDbContext> SavedOn { get; } = [];

        protected override Task<int> SaveChangesAsync(TestDbContext dbContext, CancellationToken cancellationToken = default)
        {
            SavedOn.Add(dbContext);
            return base.SaveChangesAsync(dbContext, cancellationToken);
        }
    }

    private sealed class ThrowingHookRepository(IDbContextFactory<TestDbContext> dbContextFactory)
        : ContextFactoryRepositoryBase<Country, TestDbContext>(dbContextFactory)
    {
        protected override Task<int> SaveChangesAsync(TestDbContext dbContext, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("audit failed");
    }

    private sealed class CustomProtectedAccessRepository : ContextFactoryRepositoryBase<Country, TestDbContext>
    {
        public CustomProtectedAccessRepository(IDbContextFactory<TestDbContext> dbContextFactory)
            : base(dbContextFactory)
        {
        }

        public CustomProtectedAccessRepository(IDbContextFactory<TestDbContext> dbContextFactory, ISpecificationEvaluator specificationEvaluator)
            : base(dbContextFactory, specificationEvaluator)
        {
        }

        public IDbContextFactory<TestDbContext> ExposedFactory => DbContextFactory;
        public ISpecificationEvaluator ExposedEvaluator => SpecificationEvaluator;

        public async Task<int> CountCustomAsync(ISpecification<Country> spec, CancellationToken cancellationToken = default)
        {
            await using var db = await DbContextFactory.CreateDbContextAsync(cancellationToken);
            return await SpecificationEvaluator.GetQuery(db.Countries.AsQueryable(), spec).CountAsync(cancellationToken);
        }
    }

    private sealed class AsyncOnlyContextFactory(DbContextOptions options, Action? onCreateAsync = null) : IDbContextFactory<TestDbContext>
    {
        public int SyncCallCount { get; private set; }
        public int AsyncCallCount { get; private set; }
        public List<CancellationToken> Tokens { get; } = [];
        public List<TrackedDbContext> Made { get; } = [];

        public TestDbContext CreateDbContext()
        {
            SyncCallCount++;
            throw new InvalidOperationException("Synchronous CreateDbContext() must not be called.");
        }

        public async Task<TestDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            AsyncCallCount++;
            Tokens.Add(cancellationToken);
            await Task.Yield();
            onCreateAsync?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            var context = new TrackedDbContext(options);
            Made.Add(context);
            return context;
        }
    }

    private sealed class SqlCountingInterceptor : DbCommandInterceptor
    {
        public int TotalCommands { get; private set; }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            TotalCommands++;
            return base.ReaderExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            TotalCommands++;
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            TotalCommands++;
            return base.NonQueryExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            TotalCommands++;
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
        {
            TotalCommands++;
            return base.ScalarExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            TotalCommands++;
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
