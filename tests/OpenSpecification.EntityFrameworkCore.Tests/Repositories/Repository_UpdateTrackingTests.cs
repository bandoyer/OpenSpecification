using System.Data.Common;
using System.Threading;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Tests.Repositories;

[Collection("SharedCollection")]
public class Repository_UpdateTrackingTests(TestFactory factory) : IntegrationTest(factory)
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
    }

    private sealed class DeferredRepository<T>(TestDbContext dbContext) : RepositoryBase<T>(dbContext) where T : class
    {
        protected override bool AutoSaveChanges => false;
    }

    private sealed class FactoryCompanyRepository(IDbContextFactory<TestDbContext> contextFactory)
        : ContextFactoryRepositoryBaseOfT<Company, TestDbContext>(contextFactory);

    private (TestDbContext Context, SqlCaptureInterceptor Interceptor) CreateCapturedContext()
    {
        var interceptor = new SqlCaptureInterceptor();
        var options = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions)
            .AddInterceptors(interceptor)
            .Options;
        return (new TestDbContext(options), interceptor);
    }

    private async Task<(Country Country, Company Company, Store Store)> SeedGraphAsync()
    {
        var country = new Country { Name = "North", No = 1 };
        await SeedAsync(country);

        var company = new Company { Name = "Acme", CountryId = country.Id };
        await SeedAsync(company);

        var store = new Store { Name = "Main", City = "Boston", CompanyId = company.Id };
        await SeedAsync(store);

        return (country, company, store);
    }

    [Fact]
    public async Task RepositoryBase_TrackedUpdateAsync_UpdatesOnlyModifiedRootColumn_WithoutTouchingNavigations()
    {
        var (_, _, seededStore) = await SeedGraphAsync();

        var (context, sql) = CreateCapturedContext();
        await using var contextScope = context;
        var repo = new Repository<Store>(context);

        var store = await context.Stores
            .Include(s => s.Company)
            .ThenInclude(c => c.Country)
            .SingleAsync(s => s.Id == seededStore.Id);
        store.Name = "Main-Updated";

        sql.Clear();
        var written = await repo.UpdateAsync(store);

        written.Should().Be(1);
        var updates = sql.Commands.Where(c => c.Contains("UPDATE ", StringComparison.OrdinalIgnoreCase)).ToList();
        updates.Should().ContainSingle();
        updates[0].Should().Contain("[Stores]");
        updates[0].Should().Contain("[Name]");
        updates[0].Should().NotContain("[City]");
        updates[0].Should().NotContain("[Companies]");
        updates[0].Should().NotContain("[Countries]");

        // Fresh readback
        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        var reloaded = await fresh.Stores.AsNoTracking().Include(s => s.Company).SingleAsync(s => s.Id == seededStore.Id);
        reloaded.Name.Should().Be("Main-Updated");
        reloaded.City.Should().Be("Boston");
        reloaded.Company.Name.Should().Be("Acme");
    }

    [Fact]
    public async Task RepositoryBase_TrackedUnchangedUpdateAsync_ExecutesZeroSqlAndReturnsZero()
    {
        var (_, _, seededStore) = await SeedGraphAsync();

        var (context, sql) = CreateCapturedContext();
        await using var contextScope = context;
        var repo = new Repository<Store>(context);

        var store = await context.Stores.SingleAsync(s => s.Id == seededStore.Id);

        sql.Clear();
        var written = await repo.UpdateAsync(store);

        written.Should().Be(0);
        sql.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task RepositoryBase_TrackedUpdateAsync_WithAutoDetectChangesDisabled_DetectsSingleAndSequentialMutations()
    {
        var (_, _, seededStore) = await SeedGraphAsync();

        var (context, sql) = CreateCapturedContext();
        await using var contextScope = context;
        context.ChangeTracker.AutoDetectChangesEnabled = false;
        var deferredRepo = new DeferredRepository<Store>(context);

        var store = await context.Stores.SingleAsync(s => s.Id == seededStore.Id);

        // First mutation detected when Unchanged
        store.Name = "Manual-1";
        await deferredRepo.UpdateAsync(store);
        context.Entry(store).State.Should().Be(EntityState.Modified);
        context.Entry(store).Property(s => s.Name).IsModified.Should().BeTrue();
        context.Entry(store).Property(s => s.City).IsModified.Should().BeFalse();

        // Second mutation detected when already Modified
        store.City = "Seattle";
        await deferredRepo.UpdateAsync(store);
        context.Entry(store).Property(s => s.City).IsModified.Should().BeTrue();

        sql.Clear();
        var saved = await deferredRepo.SaveChangesAsync();
        saved.Should().Be(1);
        sql.Commands.Should().ContainSingle(c => c.Contains("UPDATE ", StringComparison.OrdinalIgnoreCase));

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        var reloaded = await fresh.Stores.AsNoTracking().SingleAsync(s => s.Id == seededStore.Id);
        reloaded.Name.Should().Be("Manual-1");
        reloaded.City.Should().Be("Seattle");
    }

    [Fact]
    public async Task RepositoryBase_TrackedAddedEntity_PreservesAddedStateUnderAutoSaveChangesFalse()
    {
        var country = new Country { Name = "Host", No = 1 };
        await SeedAsync(country);

        var (context, sql) = CreateCapturedContext();
        await using var contextScope = context;
        var deferredRepo = new DeferredRepository<Company>(context);

        var added = new Company { Name = "NewCo", CountryId = country.Id };
        await deferredRepo.AddAsync(added);
        added.Name = "NewCo-Renamed";

        sql.Clear();
        var staged = await deferredRepo.UpdateAsync(added);

        staged.Should().Be(0);
        sql.Commands.Should().BeEmpty();
        context.Entry(added).State.Should().Be(EntityState.Added);

        var saved = await deferredRepo.SaveChangesAsync();
        saved.Should().Be(1);
        added.Id.Should().BeGreaterThan(0);

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        (await fresh.Companies.AsNoTracking().SingleAsync(c => c.Id == added.Id)).Name.Should().Be("NewCo-Renamed");
    }

    [Fact]
    public async Task RepositoryBase_DetachedUpdateAsync_UpdatesRootOnlyWithoutTouchingOrTrackingNavigations()
    {
        var (_, seededCompany, _) = await SeedGraphAsync();

        Company detached;
        await using (var reader = new TestDbContext(_factory.DbContextOptions))
        {
            detached = await reader.Companies.AsNoTracking()
                .Include(c => c.Country)
                .Include(c => c.Stores)
                .SingleAsync(c => c.Id == seededCompany.Id);
        }

        detached.Name = "Acme-Detached";
        detached.Country.Name = "Country-ShouldNotSave";
        detached.Stores[0].Name = "Store-ShouldNotSave";

        var (context, sql) = CreateCapturedContext();
        await using var contextScope = context;
        var repo = new Repository<Company>(context);

        sql.Clear();
        var written = await repo.UpdateAsync(detached);

        written.Should().Be(1);
        context.ChangeTracker.Entries().Select(e => e.Entity.GetType()).Should().Equal(typeof(Company));
        var updates = sql.Commands.Where(c => c.Contains("UPDATE ", StringComparison.OrdinalIgnoreCase)).ToList();
        updates.Should().ContainSingle();
        updates[0].Should().Contain("[Companies]");
        updates[0].Should().NotContain("[Countries]");
        updates[0].Should().NotContain("[Stores]");

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        var reloaded = await fresh.Companies.AsNoTracking()
            .Include(c => c.Country)
            .Include(c => c.Stores)
            .SingleAsync(c => c.Id == seededCompany.Id);
        reloaded.Name.Should().Be("Acme-Detached");
        reloaded.Country.Name.Should().Be("North");
        reloaded.Stores.Single().Name.Should().Be("Main");
    }

    [Fact]
    public async Task ContextFactoryRepository_DetachedUpdateAsyncAndUpdateRangeAsync_UpdateRootOnlyWithoutTouchingNavigations()
    {
        var (country, company1, _) = await SeedGraphAsync();
        var company2 = new Company { Name = "Globex", CountryId = country.Id };
        await SeedAsync(company2);
        await SeedAsync(new Store { Name = "Globex-Store", City = "NYC", CompanyId = company2.Id });

        List<Company> detached;
        await using (var reader = new TestDbContext(_factory.DbContextOptions))
        {
            detached = await reader.Companies.AsNoTracking()
                .Include(c => c.Country)
                .Include(c => c.Stores)
                .OrderBy(c => c.Id)
                .ToListAsync();
        }

        var sql = new SqlCaptureInterceptor();
        var options = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions)
            .AddInterceptors(sql)
            .Options;
        var contextFactory = new RecordingContextFactory(options);
        var factoryRepo = new FactoryCompanyRepository(contextFactory);

        // Single UpdateAsync
        detached[0].Name = "Acme-Factory";
        detached[0].Country.Name = "Mutated-1";
        detached[0].Stores[0].Name = "Mutated-Store-1";
        sql.Clear();
        var writtenSingle = await factoryRepo.UpdateAsync(detached[0]);
        writtenSingle.Should().Be(1);
        sql.Commands.Where(c => c.Contains("UPDATE ", StringComparison.OrdinalIgnoreCase))
            .Should().OnlyContain(c => c.Contains("[Companies]", StringComparison.OrdinalIgnoreCase)
                && !c.Contains("[Countries]", StringComparison.OrdinalIgnoreCase)
                && !c.Contains("[Stores]", StringComparison.OrdinalIgnoreCase));

        // UpdateRangeAsync
        detached[0].Name = "Acme-FactoryRange";
        detached[1].Name = "Globex-FactoryRange";
        detached[1].Country.Name = "Mutated-2";
        detached[1].Stores[0].Name = "Mutated-Store-2";
        sql.Clear();
        var writtenRange = await factoryRepo.UpdateRangeAsync(detached);
        writtenRange.Should().Be(2);
        contextFactory.Made.Should().HaveCount(2).And.OnlyContain(c => c.IsDisposed);

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        var rows = await fresh.Companies.AsNoTracking()
            .Include(c => c.Country)
            .Include(c => c.Stores)
            .OrderBy(c => c.Id)
            .ToListAsync();
        rows[0].Name.Should().Be("Acme-FactoryRange");
        rows[0].Country.Name.Should().Be("North");
        rows[0].Stores.Single().Name.Should().Be("Main");
        rows[1].Name.Should().Be("Globex-FactoryRange");
        rows[1].Country.Name.Should().Be("North");
        rows[1].Stores.Single().Name.Should().Be("Globex-Store");
    }

    [Fact]
    public async Task RepositoryBase_DetachedUpdateAsync_SucceedsWhenNavigationDuplicatesAlreadyTrackedEntity()
    {
        var (seededCountry, seededCompany, _) = await SeedGraphAsync();

        var (context, _) = CreateCapturedContext();
        await using var contextScope = context;
        var repo = new Repository<Company>(context);

        var trackedCountry = await context.Countries.SingleAsync(c => c.Id == seededCountry.Id);
        var detachedCompany = new Company
        {
            Id = seededCompany.Id,
            Name = "Acme-DupNavSafe",
            CountryId = trackedCountry.Id,
            Country = new Country { Id = trackedCountry.Id, Name = "StaleDuplicateCountry", No = 999 },
        };

        var written = await repo.UpdateAsync(detachedCompany);

        written.Should().Be(1);
        context.Entry(trackedCountry).State.Should().Be(EntityState.Unchanged);
        trackedCountry.Name.Should().Be("North");

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        (await fresh.Companies.AsNoTracking().SingleAsync(c => c.Id == seededCompany.Id)).Name.Should().Be("Acme-DupNavSafe");
        (await fresh.Countries.AsNoTracking().SingleAsync(c => c.Id == seededCountry.Id)).Name.Should().Be("North");
    }

    [Fact]
    public async Task RepositoryBase_DetachedUpdateAsync_ThrowsInvalidOperationExceptionWithZeroSql_WhenRootPkConflicts()
    {
        var (_, seededCompany, _) = await SeedGraphAsync();

        var (context, sql) = CreateCapturedContext();
        await using var contextScope = context;
        var repo = new Repository<Company>(context);

        var trackedCompany = await context.Companies.SingleAsync(c => c.Id == seededCompany.Id);
        var conflicting = new Company
        {
            Id = trackedCompany.Id,
            Name = "ConflictingName",
            CountryId = trackedCompany.CountryId,
        };

        sql.Clear();
        await repo.Invoking(r => r.UpdateAsync(conflicting)).Should().ThrowAsync<InvalidOperationException>();
        sql.Commands.Should().BeEmpty();

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        (await fresh.Companies.AsNoTracking().SingleAsync(c => c.Id == seededCompany.Id)).Name.Should().Be("Acme");
    }

    [Fact]
    public async Task RepositoryBase_MixedTrackedAndDetachedUpdateRangeAsync_UnderAutoSaveChangesFalse_StagesRootsOnlyAndCommits()
    {
        var (country, company1, _) = await SeedGraphAsync();
        var company2 = new Company { Name = "Globex", CountryId = country.Id };
        await SeedAsync(company2);
        await SeedAsync(new Store { Name = "Globex-Store", City = "NYC", CompanyId = company2.Id });

        Company detached2;
        await using (var reader = new TestDbContext(_factory.DbContextOptions))
        {
            detached2 = await reader.Companies.AsNoTracking()
                .Include(c => c.Country)
                .Include(c => c.Stores)
                .SingleAsync(c => c.Id == company2.Id);
        }
        detached2.Name = "Globex-MixedDetached";
        detached2.Country.Name = "ShouldNotSave";
        detached2.Stores[0].Name = "ShouldNotSave";

        var (context, sql) = CreateCapturedContext();
        await using var contextScope = context;
        var deferredRepo = new DeferredRepository<Company>(context);

        var tracked1 = await context.Companies.SingleAsync(c => c.Id == company1.Id);
        tracked1.Name = "Acme-MixedTracked";

        sql.Clear();
        var staged = await deferredRepo.UpdateRangeAsync([tracked1, detached2]);
        staged.Should().Be(0);
        sql.Commands.Should().BeEmpty();
        context.ChangeTracker.Entries().Select(e => e.Entity.GetType()).Should().Equal(typeof(Company), typeof(Company));

        var saved = await deferredRepo.SaveChangesAsync();
        saved.Should().Be(2);

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        var rows = await fresh.Companies.AsNoTracking().Include(c => c.Country).Include(c => c.Stores).OrderBy(c => c.Id).ToListAsync();
        rows[0].Name.Should().Be("Acme-MixedTracked");
        rows[1].Name.Should().Be("Globex-MixedDetached");
        rows[1].Country.Name.Should().Be("North");
        rows[1].Stores.Single().Name.Should().Be("Globex-Store");
    }

    [Fact]
    public async Task UpdateAsyncAndUpdateRangeAsync_NullArgumentsAndNullElement_ThrowEagerlyWithoutPartialTrackingOrContexts()
    {
        var (_, seededCompany, _) = await SeedGraphAsync();
        var detached = new Company { Id = seededCompany.Id, Name = "ShouldNotStage", CountryId = seededCompany.CountryId };

        var (context, sql) = CreateCapturedContext();
        await using var contextScope = context;
        var repo = new Repository<Company>(context);

        var factorySql = new SqlCaptureInterceptor();
        var factoryOptions = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions)
            .AddInterceptors(factorySql)
            .Options;
        var contextFactory = new RecordingContextFactory(factoryOptions);
        var factoryRepo = new FactoryCompanyRepository(contextFactory);

        sql.Clear();
        await repo.Invoking(r => r.UpdateAsync(null!)).Should().ThrowAsync<ArgumentNullException>();
        await repo.Invoking(r => r.UpdateRangeAsync(null!)).Should().ThrowAsync<ArgumentNullException>();
        await repo.Invoking(r => r.UpdateRangeAsync([detached, null!])).Should().ThrowAsync<ArgumentNullException>();
        context.ChangeTracker.Entries().Should().BeEmpty();
        sql.Commands.Should().BeEmpty();

        await factoryRepo.Invoking(r => r.UpdateAsync(null!)).Should().ThrowAsync<ArgumentNullException>();
        await factoryRepo.Invoking(r => r.UpdateRangeAsync(null!)).Should().ThrowAsync<ArgumentNullException>();
        await factoryRepo.Invoking(r => r.UpdateRangeAsync([detached, null!])).Should().ThrowAsync<ArgumentNullException>();
        (await factoryRepo.UpdateRangeAsync([])).Should().Be(0);
        contextFactory.Made.Should().BeEmpty();
        factorySql.Commands.Should().BeEmpty();

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        (await fresh.Companies.AsNoTracking().SingleAsync(c => c.Id == seededCompany.Id)).Name.Should().Be("Acme");
    }

    private sealed class InMemoryItem
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    private sealed class InMemoryUpdateDbContext(DbContextOptions<InMemoryUpdateDbContext> options) : DbContext(options)
    {
        public DbSet<InMemoryItem> Items => Set<InMemoryItem>();
    }

    private sealed class InMemoryItemRepository(InMemoryUpdateDbContext context) : RepositoryBase<InMemoryItem>(context);

    private sealed class InMemoryItemFactoryRepository(IDbContextFactory<InMemoryUpdateDbContext> contextFactory)
        : ContextFactoryRepositoryBaseOfT<InMemoryItem, InMemoryUpdateDbContext>(contextFactory);

    private sealed class InMemoryContextFactory(DbContextOptions<InMemoryUpdateDbContext> options)
        : IDbContextFactory<InMemoryUpdateDbContext>
    {
        public InMemoryUpdateDbContext CreateDbContext() => new(options);
    }

    [Fact]
    public async Task DetachedUpdates_OnNonRelationalInMemoryProvider_PersistRootWithoutError()
    {
        var dbName = $"SpecInMemoryUpdateTest_{Guid.NewGuid():N}";
        var inMemoryOptions = new DbContextOptionsBuilder<InMemoryUpdateDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;

        await using (var setup = new InMemoryUpdateDbContext(inMemoryOptions))
        {
            setup.Items.AddRange(
                new InMemoryItem { Id = 1, Name = "I1" },
                new InMemoryItem { Id = 2, Name = "I2" },
                new InMemoryItem { Id = 3, Name = "I3" },
                new InMemoryItem { Id = 4, Name = "I4" });
            await setup.SaveChangesAsync();
        }

        await using (var ctx = new InMemoryUpdateDbContext(inMemoryOptions))
        {
            var repo = new InMemoryItemRepository(ctx);
            (await repo.UpdateAsync(new InMemoryItem { Id = 1, Name = "I1-Scoped" })).Should().Be(1);
            (await repo.UpdateRangeAsync([new InMemoryItem { Id = 2, Name = "I2-ScopedRange" }])).Should().Be(1);
        }

        var factoryRepo = new InMemoryItemFactoryRepository(new InMemoryContextFactory(inMemoryOptions));
        (await factoryRepo.UpdateAsync(new InMemoryItem { Id = 3, Name = "I3-Factory" })).Should().Be(1);
        (await factoryRepo.UpdateRangeAsync([new InMemoryItem { Id = 4, Name = "I4-FactoryRange" }])).Should().Be(1);

        await using var verify = new InMemoryUpdateDbContext(inMemoryOptions);
        var items = await verify.Items.AsNoTracking().OrderBy(i => i.Id).ToListAsync();
        items.Select(i => i.Name).Should().Equal("I1-Scoped", "I2-ScopedRange", "I3-Factory", "I4-FactoryRange");
    }

    private sealed class BoundarySpot
    {
        public string Label { get; set; } = string.Empty;
    }

    private sealed class BoundaryLocation
    {
        public string Aisle { get; set; } = string.Empty;
    }

    private sealed class BoundaryDepot
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public BoundarySpot Spot { get; set; } = new();
        public BoundaryLocation Primary { get; set; } = new();
    }

    private sealed class BoundaryDbContext(DbContextOptions<BoundaryDbContext> options) : DbContext(options)
    {
        public DbSet<BoundaryDepot> Depots => Set<BoundaryDepot>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<BoundaryDepot>(b =>
            {
                b.ComplexProperty(d => d.Spot);
                b.OwnsOne(d => d.Primary);
            });
        }
    }

    private sealed class BoundaryDepotRepository(BoundaryDbContext context) : RepositoryBase<BoundaryDepot>(context);

    private sealed class BoundaryDepotFactoryRepository(IDbContextFactory<BoundaryDbContext> contextFactory)
        : ContextFactoryRepositoryBaseOfT<BoundaryDepot, BoundaryDbContext>(contextFactory);

    private sealed class BoundaryContextFactory(DbContextOptions<BoundaryDbContext> options)
        : IDbContextFactory<BoundaryDbContext>
    {
        public BoundaryDbContext CreateDbContext() => new(options);
    }

    [Fact]
    public async Task DetachedUpdates_UpdateInlineComplexProperty_WhileLeavingTableSharingOwnsOneDetachedAndUnchanged()
    {
        var baseConn = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            DbContext.Database.GetConnectionString()!)
        {
            InitialCatalog = $"SpecRootOnlyBoundary_{Guid.NewGuid():N}",
        };

        var options = new DbContextOptionsBuilder<BoundaryDbContext>()
            .UseSqlServer(baseConn.ConnectionString)
            .Options;

        await using (var setup = new BoundaryDbContext(options))
        {
            await setup.Database.EnsureCreatedAsync();
            setup.Depots.AddRange(
                new BoundaryDepot { Name = "D1", Spot = new() { Label = "L1" }, Primary = new() { Aisle = "A1" } },
                new BoundaryDepot { Name = "D2", Spot = new() { Label = "L2" }, Primary = new() { Aisle = "A2" } },
                new BoundaryDepot { Name = "D3", Spot = new() { Label = "L3" }, Primary = new() { Aisle = "A3" } },
                new BoundaryDepot { Name = "D4", Spot = new() { Label = "L4" }, Primary = new() { Aisle = "A4" } });
            await setup.SaveChangesAsync();
        }

        try
        {
            List<BoundaryDepot> detached;
            await using (var reader = new BoundaryDbContext(options))
            {
                detached = await reader.Depots.AsNoTracking().OrderBy(d => d.Name).ToListAsync();
            }

            detached[0].Name = "D1-Scoped";
            detached[0].Spot.Label = "L1-New";
            detached[0].Primary.Aisle = "A1-MustNotSave";

            detached[1].Name = "D2-ScopedRange";
            detached[1].Spot.Label = "L2-New";
            detached[1].Primary.Aisle = "A2-MustNotSave";

            detached[2].Name = "D3-Factory";
            detached[2].Spot.Label = "L3-New";
            detached[2].Primary.Aisle = "A3-MustNotSave";

            detached[3].Name = "D4-FactoryRange";
            detached[3].Spot.Label = "L4-New";
            detached[3].Primary.Aisle = "A4-MustNotSave";

            await using (var ctx = new BoundaryDbContext(options))
            {
                var repo = new BoundaryDepotRepository(ctx);
                (await repo.UpdateAsync(detached[0])).Should().Be(1);
                ctx.Entry(detached[0].Primary).State.Should().Be(EntityState.Detached);
                ctx.ChangeTracker.Entries().Should().ContainSingle(e => ReferenceEquals(e.Entity, detached[0]));
            }

            await using (var ctx = new BoundaryDbContext(options))
            {
                var repo = new BoundaryDepotRepository(ctx);
                (await repo.UpdateRangeAsync([detached[1]])).Should().Be(1);
                ctx.Entry(detached[1].Primary).State.Should().Be(EntityState.Detached);
                ctx.ChangeTracker.Entries().Should().ContainSingle(e => ReferenceEquals(e.Entity, detached[1]));
            }

            var factoryRepo = new BoundaryDepotFactoryRepository(new BoundaryContextFactory(options));
            (await factoryRepo.UpdateAsync(detached[2])).Should().Be(1);
            (await factoryRepo.UpdateRangeAsync([detached[3]])).Should().Be(1);

            await using var verify = new BoundaryDbContext(options);
            var rows = await verify.Depots.AsNoTracking().OrderBy(d => d.Id).ToListAsync();
            rows.Select(r => (r.Name, r.Spot.Label, r.Primary.Aisle)).Should().Equal(
                ("D1-Scoped", "L1-New", "A1"),
                ("D2-ScopedRange", "L2-New", "A2"),
                ("D3-Factory", "L3-New", "A3"),
                ("D4-FactoryRange", "L4-New", "A4"));
        }
        finally
        {
            await using var teardown = new BoundaryDbContext(options);
            await teardown.Database.EnsureDeletedAsync();
        }
    }

    private sealed class ObservingContextFactory(DbContextOptions<TestDbContext> options, Action<TestDbContext> onCreate)
        : IDbContextFactory<TestDbContext>
    {
        public TestDbContext CreateDbContext()
        {
            var ctx = new TestDbContext(options);
            onCreate(ctx);
            return ctx;
        }
    }

    private sealed class FactoryCountryRepository(IDbContextFactory<TestDbContext> contextFactory)
        : ContextFactoryRepositoryBaseOfT<Country, TestDbContext>(contextFactory);

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_TrackedSharedPrincipalThresholdTwo_DetectsPrincipalOnceDuringStaging()
    {
        var country = new Country { Name = "North", No = 1 };
        await SeedAsync(country);
        var company = new Company { Name = "Acme", CountryId = country.Id };
        await SeedAsync(company);
        await SeedRangeAsync([
            new Store { Name = "S1", City = "BOS", CompanyId = company.Id },
            new Store { Name = "S2", City = "NYC", CompanyId = company.Id },
        ]);

        var (context, sql) = CreateCapturedContext();
        await using var contextScope = context;
        var deferredRepo = new DeferredRepository<Store>(context);

        var loadedCompany = await context.Companies.Include(c => c.Stores).SingleAsync(c => c.Id == company.Id);
        var stores = loadedCompany.Stores.OrderBy(s => s.Id).ToList();
        var held0 = context.Entry(stores[0]);
        stores[0].Name = "S1-Mod";

        var allDetects = 0;
        var companyDetects = 0;
        var totalEntityDetects = 0;
        context.ChangeTracker.DetectingAllChanges += (_, _) => allDetects++;
        context.ChangeTracker.DetectingEntityChanges += (_, e) =>
        {
            totalEntityDetects++;
            if (e.Entry.Entity is Company)
            {
                companyDetects++;
            }
        };

        sql.Clear();
        var staged = await deferredRepo.UpdateRangeAsync(stores);
        var stagingAll = allDetects;
        var stagingCompany = companyDetects;
        var stagingEntity = totalEntityDetects;
        var heldState = held0.State;
        var autoDetectAfterStaging = context.ChangeTracker.AutoDetectChangesEnabled;

        staged.Should().Be(0);
        sql.Commands.Should().BeEmpty();
        stagingAll.Should().Be(1);
        stagingCompany.Should().Be(1);
        stagingEntity.Should().Be(3);
        heldState.Should().Be(EntityState.Modified);
        autoDetectAfterStaging.Should().BeTrue();

        var written = await deferredRepo.SaveChangesAsync();
        written.Should().Be(1);
        allDetects.Should().Be(2);
        companyDetects.Should().Be(2);
        totalEntityDetects.Should().Be(6);

        var updates = sql.Commands.Where(c => c.Contains("UPDATE ", StringComparison.OrdinalIgnoreCase)).ToList();
        updates.Should().ContainSingle();
        updates[0].Should().Contain("[Stores]").And.Contain("[Name]").And.NotContain("[City]").And.NotContain("[Companies]");
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_TrackedSharedPrincipalBatch50_DetectsPrincipalO1Times()
    {
        var country = new Country { Name = "North", No = 1 };
        await SeedAsync(country);
        var company = new Company { Name = "Acme", CountryId = country.Id };
        await SeedAsync(company);
        await SeedRangeAsync(Enumerable.Range(1, 50)
            .Select(i => new Store { Name = $"S{i}", City = $"C{i}", CompanyId = company.Id })
            .ToList());

        var (context, sql) = CreateCapturedContext();
        await using var contextScope = context;
        var repo = new Repository<Store>(context);

        var loadedCompany = await context.Companies.Include(c => c.Stores).SingleAsync(c => c.Id == company.Id);
        var stores = loadedCompany.Stores.OrderBy(s => s.Id).ToList();
        for (var i = 0; i < 25; i++)
        {
            stores[i].Name = $"S{i + 1}-Updated";
        }

        var allDetects = 0;
        var companyDetects = 0;
        var totalEntityDetects = 0;
        context.ChangeTracker.DetectingAllChanges += (_, _) => allDetects++;
        context.ChangeTracker.DetectingEntityChanges += (_, e) =>
        {
            totalEntityDetects++;
            if (e.Entry.Entity is Company)
            {
                companyDetects++;
            }
        };

        sql.Clear();
        var written = await repo.UpdateRangeAsync(stores);

        written.Should().Be(25);
        allDetects.Should().Be(2);
        companyDetects.Should().Be(2);
        totalEntityDetects.Should().Be(102);
        context.ChangeTracker.AutoDetectChangesEnabled.Should().BeTrue();

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        (await fresh.Stores.CountAsync(s => s.Name != null && s.Name.EndsWith("-Updated"))).Should().Be(25);
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_TrackedFlatBatch50_BatchesChangeDetection()
    {
        await SeedRangeAsync(Enumerable.Range(1, 50)
            .Select(i => new Country { Name = $"Country-{i}", No = i })
            .ToList());

        var (context, _) = CreateCapturedContext();
        await using var contextScope = context;
        var repo = new Repository<Country>(context);

        var countries = await context.Countries.OrderBy(c => c.Id).ToListAsync();
        for (var i = 0; i < 25; i++)
        {
            countries[i].Name = $"Country-{i + 1}-Mod";
        }

        var allDetects = 0;
        var entityDetects = 0;
        context.ChangeTracker.DetectingAllChanges += (_, _) => allDetects++;
        context.ChangeTracker.DetectingEntityChanges += (_, _) => entityDetects++;

        var written = await repo.UpdateRangeAsync(countries);

        written.Should().Be(25);
        allDetects.Should().Be(2);
        entityDetects.Should().Be(100);
        context.ChangeTracker.AutoDetectChangesEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_DetachedBatch50_DetectsOnceOnSaveAndPersistsAll()
    {
        await SeedRangeAsync(Enumerable.Range(1, 50)
            .Select(i => new Country { Name = $"DetRepo-{i}", No = i })
            .ToList());

        List<Country> detached;
        await using (var reader = new TestDbContext(_factory.DbContextOptions))
        {
            detached = await reader.Countries.AsNoTracking().OrderBy(c => c.Id).ToListAsync();
        }
        foreach (var c in detached)
        {
            c.Name += "-Updated";
        }

        var (context, _) = CreateCapturedContext();
        await using var contextScope = context;
        var repo = new Repository<Country>(context);

        var allDetects = 0;
        var entityDetects = 0;
        context.ChangeTracker.DetectingAllChanges += (_, _) => allDetects++;
        context.ChangeTracker.DetectingEntityChanges += (_, _) => entityDetects++;

        var written = await repo.UpdateRangeAsync(detached);

        written.Should().Be(50);
        allDetects.Should().Be(1);
        entityDetects.Should().Be(50);
        context.ChangeTracker.AutoDetectChangesEnabled.Should().BeTrue();

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        (await fresh.Countries.CountAsync(c => c.Name != null && c.Name.EndsWith("-Updated"))).Should().Be(50);
    }

    [Fact]
    public async Task ContextFactoryRepository_UpdateRangeAsync_DetachedBatch50_DetectsOnceOnSaveAndPersistsAll()
    {
        await SeedRangeAsync(Enumerable.Range(1, 50)
            .Select(i => new Country { Name = $"DetFac-{i}", No = i })
            .ToList());

        List<Country> detached;
        await using (var reader = new TestDbContext(_factory.DbContextOptions))
        {
            detached = await reader.Countries.AsNoTracking().OrderBy(c => c.Id).ToListAsync();
        }
        foreach (var c in detached)
        {
            c.Name += "-Factory";
        }

        var allDetects = 0;
        var entityDetects = 0;
        var factoryRepo = new FactoryCountryRepository(new ObservingContextFactory(_factory.DbContextOptions, ctx =>
        {
            ctx.ChangeTracker.DetectingAllChanges += (_, _) => allDetects++;
            ctx.ChangeTracker.DetectingEntityChanges += (_, _) => entityDetects++;
        }));

        var written = await factoryRepo.UpdateRangeAsync(detached);

        written.Should().Be(50);
        allDetects.Should().Be(1);
        entityDetects.Should().Be(50);

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        (await fresh.Countries.CountAsync(c => c.Name != null && c.Name.EndsWith("-Factory"))).Should().Be(50);
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_MixedTrackedAndDetached_PreservesPerItemSemanticsAndPersists()
    {
        await SeedRangeAsync([
            new Country { Name = "One", No = 1 },
            new Country { Name = "Two", No = 2 },
            new Country { Name = "Three", No = 3 },
        ]);

        List<Country> seeded;
        await using (var reader = new TestDbContext(_factory.DbContextOptions))
        {
            seeded = await reader.Countries.AsNoTracking().OrderBy(c => c.No).ToListAsync();
        }

        var (context, _) = CreateCapturedContext();
        await using var contextScope = context;
        var deferredRepo = new DeferredRepository<Country>(context);

        var trackedMod = await context.Countries.SingleAsync(c => c.Id == seeded[0].Id);
        var heldMod = context.Entry(trackedMod);
        var trackedUnchanged = await context.Countries.SingleAsync(c => c.Id == seeded[1].Id);
        trackedMod.Name = "One-Mod";
        var trackedAdded = new Country { Name = "Four-New", No = 4 };
        context.Countries.Add(trackedAdded);
        var detached = new Country { Id = seeded[2].Id, Name = "Three-Det", No = 3 };

        var allDetects = 0;
        var entityDetects = 0;
        context.ChangeTracker.DetectingAllChanges += (_, _) => allDetects++;
        context.ChangeTracker.DetectingEntityChanges += (_, _) => entityDetects++;

        await deferredRepo.UpdateRangeAsync([trackedMod, trackedUnchanged, trackedAdded, detached]);
        var stagingAll = allDetects;
        var stagingDetects = entityDetects;
        var heldState = heldMod.State;
        var autoDetect = context.ChangeTracker.AutoDetectChangesEnabled;

        stagingAll.Should().Be(0);
        stagingDetects.Should().Be(3);
        heldState.Should().Be(EntityState.Modified);
        autoDetect.Should().BeTrue();

        var written = await deferredRepo.SaveChangesAsync();
        written.Should().Be(3);

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        var names = await fresh.Countries.AsNoTracking().OrderBy(c => c.No).Select(c => c.Name).ToListAsync();
        names.Should().Equal("One-Mod", "Two", "Three-Det", "Four-New");
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_AutoDetectChangesDisabled_PreservesFlagAndSkipsGlobalScan()
    {
        await SeedRangeAsync([
            new Country { Name = "BatchMod", No = 1 },
            new Country { Name = "BatchSame", No = 2 },
            new Country { Name = "Unrelated", No = 3 },
        ]);

        var (context, _) = CreateCapturedContext();
        await using var contextScope = context;
        var deferredRepo = new DeferredRepository<Country>(context);

        var countries = await context.Countries.OrderBy(c => c.No).ToListAsync();
        context.ChangeTracker.AutoDetectChangesEnabled = false;
        countries[0].Name = "BatchMod-New";
        countries[2].Name = "Unrelated-OutsideBatch";

        var allDetects = 0;
        var entityDetects = 0;
        context.ChangeTracker.DetectingAllChanges += (_, _) => allDetects++;
        context.ChangeTracker.DetectingEntityChanges += (_, _) => entityDetects++;

        await deferredRepo.UpdateRangeAsync([countries[0], countries[1]]);

        allDetects.Should().Be(0);
        entityDetects.Should().Be(2);
        context.ChangeTracker.AutoDetectChangesEnabled.Should().BeFalse();
        context.Entry(countries[0]).State.Should().Be(EntityState.Modified);
        context.Entry(countries[1]).State.Should().Be(EntityState.Unchanged);
        context.Entry(countries[2]).State.Should().Be(EntityState.Unchanged);

        var written = await deferredRepo.SaveChangesAsync();
        written.Should().Be(1);

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        var names = await fresh.Countries.AsNoTracking().OrderBy(c => c.No).Select(c => c.Name).ToListAsync();
        names.Should().Equal("BatchMod-New", "BatchSame", "Unrelated");
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_DuplicateKeyException_RestoresAutoDetectChangesEnabled()
    {
        var (contextTrue, sqlTrue) = CreateCapturedContext();
        await using var scopeTrue = contextTrue;
        var repoTrue = new DeferredRepository<Country>(contextTrue);

        sqlTrue.Clear();
        await repoTrue.Invoking(r => r.UpdateRangeAsync([
            new Country { Id = 999, Name = "A", No = 1 },
            new Country { Id = 999, Name = "B", No = 2 },
        ])).Should().ThrowAsync<InvalidOperationException>();
        contextTrue.ChangeTracker.AutoDetectChangesEnabled.Should().BeTrue();
        sqlTrue.Commands.Should().BeEmpty();

        var (contextFalse, sqlFalse) = CreateCapturedContext();
        await using var scopeFalse = contextFalse;
        contextFalse.ChangeTracker.AutoDetectChangesEnabled = false;
        var repoFalse = new DeferredRepository<Country>(contextFalse);

        sqlFalse.Clear();
        await repoFalse.Invoking(r => r.UpdateRangeAsync([
            new Country { Id = 999, Name = "A", No = 1 },
            new Country { Id = 999, Name = "B", No = 2 },
        ])).Should().ThrowAsync<InvalidOperationException>();
        contextFalse.ChangeTracker.AutoDetectChangesEnabled.Should().BeFalse();
        sqlFalse.Commands.Should().BeEmpty();
    }

    private sealed class HierarchyNode
    {
        [System.ComponentModel.DataAnnotations.Schema.DatabaseGenerated(System.ComponentModel.DataAnnotations.Schema.DatabaseGeneratedOption.None)]
        public int Id { get; set; }
        public int? ParentId { get; set; }
        public HierarchyNode? Parent { get; set; }
        public List<HierarchyNode> Children { get; set; } = [];
        public string Label { get; set; } = "original";
    }

    private sealed class IdentityTreeNode
    {
        public int Id { get; set; }
        public int? ParentId { get; set; }
        public IdentityTreeNode? Parent { get; set; }
        public List<IdentityTreeNode> Children { get; set; } = [];
        public string Label { get; set; } = "original";
    }

    private sealed class HierarchyDbContext(DbContextOptions<HierarchyDbContext> options) : DbContext(options)
    {
        public DbSet<HierarchyNode> Nodes => Set<HierarchyNode>();
        public DbSet<IdentityTreeNode> IdentityNodes => Set<IdentityTreeNode>();
    }

    private sealed class HierarchyNodeRepository(HierarchyDbContext context) : RepositoryBase<HierarchyNode>(context);

    private sealed class DeferredHierarchyNodeRepository(HierarchyDbContext context) : RepositoryBase<HierarchyNode>(context)
    {
        protected override bool AutoSaveChanges => false;
    }

    private sealed class IdentityTreeNodeRepository(HierarchyDbContext context) : RepositoryBase<IdentityTreeNode>(context);

    private sealed class DeferredIdentityTreeNodeRepository(HierarchyDbContext context) : RepositoryBase<IdentityTreeNode>(context)
    {
        protected override bool AutoSaveChanges => false;
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_MixedBatchReparentedChildAndDetachedFormerParent_PreservesReparenting()
    {
        var baseConn = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            DbContext.Database.GetConnectionString()!)
        {
            InitialCatalog = $"SpecReparent179_{Guid.NewGuid():N}",
        };
        var options = new DbContextOptionsBuilder<HierarchyDbContext>()
            .UseSqlServer(baseConn.ConnectionString)
            .Options;

        await using (var setup = new HierarchyDbContext(options))
        {
            await setup.Database.EnsureCreatedAsync();
            setup.Nodes.AddRange(
                new HierarchyNode { Id = 1, Label = "P1" },
                new HierarchyNode { Id = 2, Label = "P2" },
                new HierarchyNode { Id = 3, ParentId = 1, Label = "Child" });
            await setup.SaveChangesAsync();
        }

        try
        {
            await using (var db = new HierarchyDbContext(options))
            {
                var child = await db.Nodes.SingleAsync(n => n.Id == 3);
                child.Parent = await db.Nodes.SingleAsync(n => n.Id == 2);
                var detachedFormerParent = new HierarchyNode { Id = 1, Label = "P1-Updated" };

                var repo = new HierarchyNodeRepository(db);
                await repo.UpdateRangeAsync([child, detachedFormerParent]);
            }

            await using var verify = new HierarchyDbContext(options);
            var reloadedChild = await verify.Nodes.AsNoTracking().SingleAsync(n => n.Id == 3);
            var reloadedP1 = await verify.Nodes.AsNoTracking().SingleAsync(n => n.Id == 1);
            reloadedChild.ParentId.Should().Be(2);
            reloadedP1.Label.Should().Be("P1-Updated");
        }
        finally
        {
            await using var teardown = new HierarchyDbContext(options);
            await teardown.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_DeferredThenDisableAutoDetect_PreservesHeldStateAndPersists()
    {
        await SeedRangeAsync([
            new Country { Name = "Single-Before", No = 1 },
            new Country { Name = "Multi-Before-1", No = 2 },
            new Country { Name = "Multi-Before-2", No = 3 },
        ]);

        // Single-entity deferred batch
        await using (var ctxSingle = new TestDbContext(_factory.DbContextOptions))
        {
            var deferredRepo = new DeferredRepository<Country>(ctxSingle);
            var single = await ctxSingle.Countries.SingleAsync(c => c.No == 1);
            var held = ctxSingle.Entry(single);
            single.Name = "Single-After";

            await deferredRepo.UpdateRangeAsync([single]);
            held.State.Should().Be(EntityState.Modified);

            ctxSingle.ChangeTracker.AutoDetectChangesEnabled = false;
            var written = await deferredRepo.SaveChangesAsync();
            written.Should().Be(1);
        }

        // Multi-entity deferred batch
        await using (var ctxMulti = new TestDbContext(_factory.DbContextOptions))
        {
            var deferredRepo = new DeferredRepository<Country>(ctxMulti);
            var items = await ctxMulti.Countries.Where(c => c.No >= 2).OrderBy(c => c.No).ToListAsync();
            var held = ctxMulti.Entry(items[0]);
            items[0].Name = "Multi-After-1";

            await deferredRepo.UpdateRangeAsync(items);
            held.State.Should().Be(EntityState.Modified);

            ctxMulti.ChangeTracker.AutoDetectChangesEnabled = false;
            var written = await deferredRepo.SaveChangesAsync();
            written.Should().Be(1);
        }

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        var names = await fresh.Countries.AsNoTracking().OrderBy(c => c.No).Select(c => c.Name).ToListAsync();
        names.Should().Equal("Single-After", "Multi-After-1", "Multi-Before-2");
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_TrackedNavigationToDetachedChild_PreservesAddedState()
    {
        var country = new Country { Name = "Host", No = 1 };
        await SeedAsync(country);
        var company = new Company { Name = "Acme", CountryId = country.Id };
        await SeedAsync(company);
        var existingStore = new Store { Name = "Existing", City = "BOS", CompanyId = company.Id };
        await SeedAsync(existingStore);

        var (context, _) = CreateCapturedContext();
        await using var contextScope = context;
        var deferredRepo = new DeferredRepository<Store>(context);

        var loadedCompany = await context.Companies.Include(c => c.Stores).SingleAsync(c => c.Id == company.Id);
        var trackedStore = loadedCompany.Stores.Single();
        trackedStore.Name = "Existing-Updated";
        var newChild = new Store { Name = "NewChild", City = "NYC", CompanyId = company.Id };
        loadedCompany.Stores.Add(newChild);

        await deferredRepo.UpdateRangeAsync([trackedStore, newChild]);

        context.Entry(trackedStore).State.Should().Be(EntityState.Modified);
        context.Entry(newChild).State.Should().Be(EntityState.Added);

        var written = await deferredRepo.SaveChangesAsync();
        written.Should().Be(2);

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        var names = await fresh.Stores.AsNoTracking().OrderBy(s => s.Id).Select(s => s.Name).ToListAsync();
        names.Should().Equal("Existing-Updated", "NewChild");
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_DetachedRootReachableFromTrackedParent_DoesNotOverwriteStaleGrandchild()
    {
        var baseConn = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            DbContext.Database.GetConnectionString()!)
        {
            InitialCatalog = $"SpecGrandchild179_{Guid.NewGuid():N}",
        };
        var options = new DbContextOptionsBuilder<HierarchyDbContext>()
            .UseSqlServer(baseConn.ConnectionString)
            .Options;

        int principalId, moveId, grandchildId, otherId;
        await using (var setup = new HierarchyDbContext(options))
        {
            await setup.Database.EnsureCreatedAsync();
            var principal = new IdentityTreeNode { Label = "principal" };
            var move = new IdentityTreeNode { Label = "move" };
            var grandchild = new IdentityTreeNode { Label = "protected", Parent = move };
            var other = new IdentityTreeNode { Label = "other" };
            setup.IdentityNodes.AddRange(principal, move, grandchild, other);
            await setup.SaveChangesAsync();
            principalId = principal.Id;
            moveId = move.Id;
            grandchildId = grandchild.Id;
            otherId = other.Id;
        }

        try
        {
            await using (var db = new HierarchyDbContext(options))
            {
                var parent = await db.IdentityNodes.SingleAsync(n => n.Id == principalId);
                var detached = new IdentityTreeNode { Id = moveId, Label = "updated", Parent = parent, ParentId = parent.Id };
                detached.Children.Add(new IdentityTreeNode { Id = grandchildId, ParentId = moveId, Label = "stale" });
                parent.Children.Add(detached);

                var repo = new IdentityTreeNodeRepository(db);
                var written = await repo.UpdateRangeAsync([detached, new IdentityTreeNode { Id = otherId, Label = "also updated" }]);
                written.Should().Be(2);
            }

            await using var verify = new HierarchyDbContext(options);
            var storedGrandchild = await verify.IdentityNodes.AsNoTracking().SingleAsync(n => n.Id == grandchildId);
            var storedMove = await verify.IdentityNodes.AsNoTracking().SingleAsync(n => n.Id == moveId);
            storedGrandchild.Label.Should().Be("protected");
            storedMove.Label.Should().Be("updated");
            storedMove.ParentId.Should().Be(principalId);
        }
        finally
        {
            await using var teardown = new HierarchyDbContext(options);
            await teardown.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_DetachedNewParentBeforeTrackedChild_UpdatesBothWithoutDuplicateKeyInsert()
    {
        var baseConn = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            DbContext.Database.GetConnectionString()!)
        {
            InitialCatalog = $"SpecDetParentFirst179_{Guid.NewGuid():N}",
        };
        var options = new DbContextOptionsBuilder<HierarchyDbContext>()
            .UseSqlServer(baseConn.ConnectionString)
            .Options;

        await using (var setup = new HierarchyDbContext(options))
        {
            await setup.Database.EnsureCreatedAsync();
            setup.Nodes.AddRange(
                new HierarchyNode { Id = 1, Label = "P1" },
                new HierarchyNode { Id = 2, Label = "P2" },
                new HierarchyNode { Id = 3, ParentId = 1, Label = "Child" });
            await setup.SaveChangesAsync();
        }

        try
        {
            await using (var db = new HierarchyDbContext(options))
            {
                var child = await db.Nodes.SingleAsync(n => n.Id == 3);
                var detachedNewParent = new HierarchyNode { Id = 2, Label = "P2-upd" };
                child.Parent = detachedNewParent;

                var repo = new DeferredHierarchyNodeRepository(db);
                await repo.UpdateRangeAsync([detachedNewParent, child]);
                db.Entry(detachedNewParent).State.Should().Be(EntityState.Modified);
                db.Entry(child).State.Should().Be(EntityState.Modified);

                var written = await repo.SaveChangesAsync();
                written.Should().Be(2);
            }

            await using var verify = new HierarchyDbContext(options);
            var node2 = await verify.Nodes.AsNoTracking().SingleAsync(n => n.Id == 2);
            var node3 = await verify.Nodes.AsNoTracking().SingleAsync(n => n.Id == 3);
            node2.Label.Should().Be("P2-upd");
            node3.ParentId.Should().Be(2);
        }
        finally
        {
            await using var teardown = new HierarchyDbContext(options);
            await teardown.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_DetachedBatchReachableFromExternalTrackedNavigation_DoesNotOverwriteStaleNavigation()
    {
        var country = new Country { Name = "North", No = 1 };
        await SeedAsync(country);
        var company1 = new Company { Name = "Co1", CountryId = country.Id };
        var company2 = new Company { Name = "Co2", CountryId = country.Id };
        var company3 = new Company { Name = "Co3", CountryId = country.Id };
        await SeedRangeAsync([company1, company2, company3]);
        var seededStore = new Store { Name = "PetStore", City = "BOS", CompanyId = company1.Id };
        await SeedAsync(seededStore);

        var (context, _) = CreateCapturedContext();
        await using var contextScope = context;
        var trackedStore = await context.Stores.SingleAsync(s => s.Id == seededStore.Id);
        var detachedCo2 = new Company
        {
            Id = company2.Id,
            Name = "Co2-upd",
            CountryId = country.Id,
            Country = new Country { Id = country.Id, Name = "STALE", No = 999 },
        };
        var detachedCo3 = new Company { Id = company3.Id, Name = "Co3-upd", CountryId = country.Id };
        trackedStore.Company = detachedCo2;

        var deferredRepo = new DeferredRepository<Company>(context);
        await deferredRepo.UpdateRangeAsync([detachedCo2, detachedCo3]);
        var written = await deferredRepo.SaveChangesAsync();
        written.Should().Be(3);

        await using var fresh = new TestDbContext(_factory.DbContextOptions);
        (await fresh.Countries.AsNoTracking().SingleAsync(c => c.Id == country.Id)).Name.Should().Be("North");
        (await fresh.Stores.AsNoTracking().SingleAsync(s => s.Id == seededStore.Id)).CompanyId.Should().Be(company2.Id);
        (await fresh.Companies.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Name).ToListAsync())
            .Should().Equal("Co1", "Co2-upd", "Co3-upd");
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_TrackedPrefixBeforeDetachedRoot_DoesNotOverwriteStaleGrandchild()
    {
        var baseConn = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            DbContext.Database.GetConnectionString()!)
        {
            InitialCatalog = $"SpecTrackedPrefix179_{Guid.NewGuid():N}",
        };
        var options = new DbContextOptionsBuilder<HierarchyDbContext>()
            .UseSqlServer(baseConn.ConnectionString)
            .Options;

        int principalId, moveId, grandchildId, aId, bId;
        await using (var setup = new HierarchyDbContext(options))
        {
            await setup.Database.EnsureCreatedAsync();
            var principal = new IdentityTreeNode { Label = "principal" };
            var move = new IdentityTreeNode { Label = "move" };
            var grandchild = new IdentityTreeNode { Label = "protected", Parent = move };
            var a = new IdentityTreeNode { Label = "a" };
            var b = new IdentityTreeNode { Label = "b" };
            setup.IdentityNodes.AddRange(principal, move, grandchild, a, b);
            await setup.SaveChangesAsync();
            principalId = principal.Id;
            moveId = move.Id;
            grandchildId = grandchild.Id;
            aId = a.Id;
            bId = b.Id;
        }

        try
        {
            await using (var db = new HierarchyDbContext(options))
            {
                var trackedParent = await db.IdentityNodes.SingleAsync(n => n.Id == principalId);
                var first = await db.IdentityNodes.SingleAsync(n => n.Id == aId);
                var second = await db.IdentityNodes.SingleAsync(n => n.Id == bId);
                var detached = new IdentityTreeNode { Id = moveId, Parent = trackedParent, ParentId = principalId, Label = "updated" };
                detached.Children.Add(new IdentityTreeNode { Id = grandchildId, ParentId = moveId, Label = "stale" });
                trackedParent.Children.Add(detached);

                var repo = new DeferredIdentityTreeNodeRepository(db);
                await repo.UpdateRangeAsync([first, second, detached]);
                var written = await repo.SaveChangesAsync();
                written.Should().Be(1);
            }

            await using var verify = new HierarchyDbContext(options);
            (await verify.IdentityNodes.AsNoTracking().SingleAsync(n => n.Id == grandchildId)).Label.Should().Be("protected");
            (await verify.IdentityNodes.AsNoTracking().SingleAsync(n => n.Id == moveId)).Label.Should().Be("updated");
        }
        finally
        {
            await using var teardown = new HierarchyDbContext(options);
            await teardown.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_TrackedPrefixBeforeDetachedNewParentAndTrackedChild_UpdatesWithoutDuplicateKeyInsert()
    {
        var baseConn = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            DbContext.Database.GetConnectionString()!)
        {
            InitialCatalog = $"SpecTrackedPrefixClientKey179_{Guid.NewGuid():N}",
        };
        var options = new DbContextOptionsBuilder<HierarchyDbContext>()
            .UseSqlServer(baseConn.ConnectionString)
            .Options;

        await using (var setup = new HierarchyDbContext(options))
        {
            await setup.Database.EnsureCreatedAsync();
            setup.Nodes.AddRange(
                new HierarchyNode { Id = 1, Label = "P1" },
                new HierarchyNode { Id = 2, Label = "P2" },
                new HierarchyNode { Id = 3, ParentId = 1, Label = "Child" },
                new HierarchyNode { Id = 4, Label = "N4" },
                new HierarchyNode { Id = 5, Label = "N5" });
            await setup.SaveChangesAsync();
        }

        try
        {
            await using (var db = new HierarchyDbContext(options))
            {
                var n4 = await db.Nodes.SingleAsync(n => n.Id == 4);
                var n5 = await db.Nodes.SingleAsync(n => n.Id == 5);
                var child = await db.Nodes.SingleAsync(n => n.Id == 3);
                var detachedNewParent = new HierarchyNode { Id = 2, Label = "P2-upd" };
                child.Parent = detachedNewParent;

                var repo = new DeferredHierarchyNodeRepository(db);
                await repo.UpdateRangeAsync([n4, n5, detachedNewParent, child]);
                db.Entry(detachedNewParent).State.Should().Be(EntityState.Modified);
                db.Entry(child).State.Should().Be(EntityState.Modified);

                var written = await repo.SaveChangesAsync();
                written.Should().Be(2);
            }

            await using var verify = new HierarchyDbContext(options);
            (await verify.Nodes.AsNoTracking().SingleAsync(n => n.Id == 2)).Label.Should().Be("P2-upd");
            (await verify.Nodes.AsNoTracking().SingleAsync(n => n.Id == 3)).ParentId.Should().Be(2);
        }
        finally
        {
            await using var teardown = new HierarchyDbContext(options);
            await teardown.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_AddedParentWithNewChildAndDetachedEntity_DetectsNewChildAtCallTime()
    {
        var baseConn = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            DbContext.Database.GetConnectionString()!)
        {
            InitialCatalog = $"SpecAddedParent179_{Guid.NewGuid():N}",
        };
        var options = new DbContextOptionsBuilder<HierarchyDbContext>()
            .UseSqlServer(baseConn.ConnectionString)
            .Options;

        int existingId;
        await using (var setup = new HierarchyDbContext(options))
        {
            await setup.Database.EnsureCreatedAsync();
            var existing = new IdentityTreeNode { Label = "existing" };
            setup.IdentityNodes.Add(existing);
            await setup.SaveChangesAsync();
            existingId = existing.Id;
        }

        try
        {
            // Shape A: [addedParent, newChild]
            await using (var db1 = new HierarchyDbContext(options))
            {
                var repo = new DeferredIdentityTreeNodeRepository(db1);
                var parent = new IdentityTreeNode { Label = "new-parent-a" };
                await repo.AddAsync(parent);
                var child = new IdentityTreeNode { Label = "new-child-a" };
                parent.Children.Add(child);

                await repo.UpdateRangeAsync([parent, child]);
                db1.Entry(parent).State.Should().Be(EntityState.Added);
                db1.Entry(child).State.Should().Be(EntityState.Added);

                var written = await repo.SaveChangesAsync();
                written.Should().Be(2);
            }

            // Shape B: [addedParent, detachedExisting] with AutoDetectChangesEnabled = false before save
            int parentBId;
            await using (var db2 = new HierarchyDbContext(options))
            {
                var repo = new DeferredIdentityTreeNodeRepository(db2);
                var parent = new IdentityTreeNode { Label = "new-parent-b" };
                await repo.AddAsync(parent);
                var child = new IdentityTreeNode { Label = "new-child-b" };
                var heldChild = db2.Entry(child);
                parent.Children.Add(child);
                var detached = new IdentityTreeNode { Id = existingId, Label = "existing-upd" };

                await repo.UpdateRangeAsync([parent, detached]);
                heldChild.State.Should().Be(EntityState.Added);

                db2.ChangeTracker.AutoDetectChangesEnabled = false;
                var written = await repo.SaveChangesAsync();
                written.Should().Be(3);
                parentBId = parent.Id;
            }

            await using var verify = new HierarchyDbContext(options);
            (await verify.IdentityNodes.AsNoTracking().SingleAsync(n => n.Id == existingId)).Label.Should().Be("existing-upd");
            (await verify.IdentityNodes.AsNoTracking().CountAsync(n => n.ParentId == parentBId)).Should().Be(1);
            (await verify.IdentityNodes.AsNoTracking().CountAsync()).Should().Be(5);
        }
        finally
        {
            await using var teardown = new HierarchyDbContext(options);
            await teardown.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task RepositoryBase_UpdateRangeAsync_InterleavedTrackedAndDetachedBatch_DoesNotRunQuadraticGlobalScans()
    {
        await SeedRangeAsync(Enumerable.Range(1, 150)
            .Select(i => new Country { Name = $"Interleaved-{i}", No = i })
            .ToList());

        List<Country> seeded;
        await using (var reader = new TestDbContext(_factory.DbContextOptions))
        {
            seeded = await reader.Countries.AsNoTracking().OrderBy(c => c.No).ToListAsync();
        }

        var (context, _) = CreateCapturedContext();
        await using var contextScope = context;
        var deferredRepo = new DeferredRepository<Country>(context);

        var batch = new List<Country>(150);
        for (var i = 0; i < seeded.Count; i++)
        {
            var c = new Country { Id = seeded[i].Id, Name = seeded[i].Name, No = seeded[i].No };
            if (i % 3 != 2)
            {
                context.Attach(c);
            }
            else
            {
                c.Name += "-Det";
            }

            batch.Add(c);
        }

        var allDetects = 0;
        var entityDetects = 0;
        context.ChangeTracker.DetectingAllChanges += (_, _) => allDetects++;
        context.ChangeTracker.DetectingEntityChanges += (_, _) => entityDetects++;

        await deferredRepo.UpdateRangeAsync(batch);

        allDetects.Should().Be(0);
        entityDetects.Should().Be(100);
        context.ChangeTracker.AutoDetectChangesEnabled.Should().BeTrue();
    }
}
