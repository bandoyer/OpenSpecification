namespace Tests.Repositories;

// #128: RepositoryBase<T> commits staged writes through IUnitOfWork, directly and through a composite interface.
[Collection("SharedCollection")]
public class Repository_UnitOfWorkTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly DbContextOptions _options = factory.DbContextOptions;

    [Fact]
    public async Task SaveChangesAsync_ThroughIUnitOfWork_CommitsWritesStagedThroughIRepositoryBase()
    {
        var concrete = new DeferredRepository(DbContext);
        IRepositoryBase<Country> repository = concrete;
        IUnitOfWork unitOfWork = concrete;

        await repository.AddAsync(new Country { Name = "a" });
        await repository.AddAsync(new Country { Name = "b" });
        (await CountInFreshContextAsync()).Should().Be(0);

        (await unitOfWork.SaveChangesAsync()).Should().Be(2);
        (await CountInFreshContextAsync()).Should().Be(2);
    }

    [Fact]
    public async Task SaveChangesAsync_ThroughACompositeInterface_CommitsStagedWrites()
    {
        IRepository<Country> repository = new DeferredRepository(DbContext);

        await repository.AddRangeAsync([new Country { Name = "a" }, new Country { Name = "b" }]);

        (await repository.SaveChangesAsync()).Should().Be(2);
        (await CountInFreshContextAsync()).Should().Be(2);
    }

    [Fact]
    public void RepositoryBase_IsAUnitOfWork()
    {
        typeof(IUnitOfWork).IsAssignableFrom(typeof(RepositoryBase<Country>)).Should().BeTrue();
    }

    private async Task<int> CountInFreshContextAsync()
    {
        await using var fresh = new TestDbContext(_options);
        return await fresh.Countries.CountAsync();
    }

    private interface IRepository<T> : IRepositoryBase<T>, IUnitOfWork where T : class;

    private sealed class DeferredRepository(TestDbContext context) : RepositoryBase<Country>(context), IRepository<Country>
    {
        protected override bool AutoSaveChanges => false;
    }
}
