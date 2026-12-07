using System.Reflection;
using System.Threading;

namespace Tests.Repositories;

// #128: the context-factory repository is an IRepositoryBase<T> with no unit of work, every public method is virtual,
// and each write saves through the protected SaveChangesAsync(TContext, CancellationToken) hook on its own context.
[Collection("SharedCollection")]
public class ContextFactoryRepository_ContractTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly RecordingContextFactory _contextFactory = new(factory.DbContextOptions);

    [Fact]
    public void IsRepositoryBaseButNotUnitOfWork()
    {
        IRepositoryBase<Country> repo = new ContextFactoryRepository(_contextFactory);

        (repo is IUnitOfWork).Should().BeFalse();
        typeof(IUnitOfWork).IsAssignableFrom(typeof(ContextFactoryRepositoryBaseOfT<,>)).Should().BeFalse();
        _contextFactory.Made.Should().BeEmpty();
    }

    [Fact]
    public void DeclaresEveryPublicMethodVirtual_AndTheSaveHookProtectedVirtual()
    {
        var type = typeof(ContextFactoryRepositoryBaseOfT<,>);
        var publicMethods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName)
            .ToList();
        var saveMethods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.Name == "SaveChangesAsync")
            .ToList();

        publicMethods.Should().HaveCount(25);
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

    private static Specification<Country> NameIs(string name)
    {
        var spec = new Specification<Country>();
        spec.Query.Where(x => x.Name == name);
        return spec;
    }

    private sealed class ContextFactoryRepository(IDbContextFactory<TestDbContext> dbContextFactory)
        : ContextFactoryRepositoryBaseOfT<Country, TestDbContext>(dbContextFactory);

    private sealed class OverridingRepository(IDbContextFactory<TestDbContext> dbContextFactory)
        : ContextFactoryRepositoryBaseOfT<Country, TestDbContext>(dbContextFactory)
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
        : ContextFactoryRepositoryBaseOfT<Country, TestDbContext>(dbContextFactory)
    {
        public List<TestDbContext> SavedOn { get; } = [];

        protected override Task<int> SaveChangesAsync(TestDbContext dbContext, CancellationToken cancellationToken = default)
        {
            SavedOn.Add(dbContext);
            return base.SaveChangesAsync(dbContext, cancellationToken);
        }
    }

    private sealed class ThrowingHookRepository(IDbContextFactory<TestDbContext> dbContextFactory)
        : ContextFactoryRepositoryBaseOfT<Country, TestDbContext>(dbContextFactory)
    {
        protected override Task<int> SaveChangesAsync(TestDbContext dbContext, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("audit failed");
    }
}
