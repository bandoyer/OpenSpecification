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

    private sealed class Depot
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public DepotLocation Primary { get; set; } = new();
        public DepotLocation? Backup { get; set; }
    }

    private sealed class DepotLocation
    {
        public string Aisle { get; set; } = string.Empty;
        public DepotCoordinates Coordinates { get; set; } = new();
    }

    private sealed class DepotCoordinates
    {
        public int Row { get; set; }
    }

    private sealed class OwnedDbContext(DbContextOptions<OwnedDbContext> options) : DbContext(options)
    {
        public DbSet<Depot> Depots => Set<Depot>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Depot>().OwnsOne(d => d.Primary, o => o.OwnsOne(l => l.Coordinates));
            modelBuilder.Entity<Depot>().OwnsOne(d => d.Backup, o => o.OwnsOne(l => l.Coordinates));
        }
    }

    private sealed class DepotRepository(OwnedDbContext context) : RepositoryBase<Depot>(context);

    private sealed class DepotFactoryRepository(IDbContextFactory<OwnedDbContext> contextFactory)
        : ContextFactoryRepositoryBaseOfT<Depot, OwnedDbContext>(contextFactory);

    private sealed class SimpleOwnedContextFactory(DbContextOptions<OwnedDbContext> options)
        : IDbContextFactory<OwnedDbContext>
    {
        public OwnedDbContext CreateDbContext() => new(options);
    }

    [Fact]
    public async Task DetachedAndTrackedUpdates_PersistOwnedOneNestedAndSharedTypeValueObjects()
    {
        var baseConn = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            DbContext.Database.GetConnectionString()!)
        {
            InitialCatalog = $"SpecOwnedUpdateTest_{Guid.NewGuid():N}",
        };

        var ownedOptions = new DbContextOptionsBuilder<OwnedDbContext>()
            .UseSqlServer(baseConn.ConnectionString)
            .Options;

        await using (var setup = new OwnedDbContext(ownedOptions))
        {
            await setup.Database.EnsureCreatedAsync();
            setup.Depots.AddRange(
                new Depot { Name = "D1", Primary = new DepotLocation { Aisle = "A1", Coordinates = new() { Row = 1 } }, Backup = new DepotLocation { Aisle = "B1", Coordinates = new() { Row = 10 } } },
                new Depot { Name = "D2", Primary = new DepotLocation { Aisle = "A2", Coordinates = new() { Row = 2 } }, Backup = null },
                new Depot { Name = "D3", Primary = new DepotLocation { Aisle = "A3", Coordinates = new() { Row = 3 } }, Backup = null });
            await setup.SaveChangesAsync();
        }

        try
        {
            List<Depot> detached;
            await using (var reader = new OwnedDbContext(ownedOptions))
            {
                detached = await reader.Depots.AsNoTracking().OrderBy(d => d.Name).ToListAsync();
            }

            // Detached RepositoryBase<T> with nested + shared-CLR-type OwnsOne
            detached[0].Name = "D1-Updated";
            detached[0].Primary.Aisle = "A9";
            detached[0].Primary.Coordinates.Row = 99;
            detached[0].Backup!.Aisle = "B9";
            detached[0].Backup!.Coordinates.Row = 90;

            await using (var ctx = new OwnedDbContext(ownedOptions))
            {
                var repo = new DepotRepository(ctx);
                (await repo.UpdateAsync(detached[0])).Should().BeGreaterThan(0);
            }

            // Detached ContextFactoryRepositoryBaseOfT with optional null OwnsOne
            detached[1].Name = "D2-Updated";
            detached[1].Primary.Aisle = "A8";
            detached[1].Primary.Coordinates.Row = 88;
            var factoryRepo = new DepotFactoryRepository(new SimpleOwnedContextFactory(ownedOptions));
            (await factoryRepo.UpdateAsync(detached[1])).Should().BeGreaterThan(0);

            // Tracked RepositoryBase<T> with AutoDetectChangesEnabled = false mutating owned property
            await using (var ctx = new OwnedDbContext(ownedOptions))
            {
                ctx.ChangeTracker.AutoDetectChangesEnabled = false;
                var repo = new DepotRepository(ctx);
                var tracked = await ctx.Depots.SingleAsync(d => d.Name == "D3");
                tracked.Primary.Aisle = "A7";
                tracked.Primary.Coordinates.Row = 77;
                (await repo.UpdateAsync(tracked)).Should().BeGreaterThan(0);
            }

            await using var verify = new OwnedDbContext(ownedOptions);
            var rows = await verify.Depots.AsNoTracking().OrderBy(d => d.Id).ToListAsync();
            rows[0].Name.Should().Be("D1-Updated");
            rows[0].Primary.Aisle.Should().Be("A9");
            rows[0].Primary.Coordinates.Row.Should().Be(99);
            rows[0].Backup!.Aisle.Should().Be("B9");
            rows[0].Backup!.Coordinates.Row.Should().Be(90);

            rows[1].Name.Should().Be("D2-Updated");
            rows[1].Primary.Aisle.Should().Be("A8");
            rows[1].Primary.Coordinates.Row.Should().Be(88);
            rows[1].Backup.Should().BeNull();

            rows[2].Primary.Aisle.Should().Be("A7");
            rows[2].Primary.Coordinates.Row.Should().Be(77);
        }
        finally
        {
            await using var teardown = new OwnedDbContext(ownedOptions);
            await teardown.Database.EnsureDeletedAsync();
        }
    }

    private sealed class BackRefDepot
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public BackRefLocation Primary { get; set; } = new();
        public BackRefLocation? SeparateBackup { get; set; }
        public JsonLocation? JsonInfo { get; set; }
    }

    private sealed class BackRefLocation
    {
        public string Aisle { get; set; } = string.Empty;
        public BackRefDepot? Owner { get; set; }
        public BackRefCoordinates Coordinates { get; set; } = new();
    }

    private sealed class BackRefCoordinates
    {
        public int Row { get; set; }
        public BackRefLocation? Location { get; set; }
    }

    private sealed class JsonLocation
    {
        public string Zone { get; set; } = string.Empty;
        public JsonNote Note { get; set; } = new();
    }

    private sealed class JsonNote
    {
        public string Text { get; set; } = string.Empty;
    }

    private sealed class ExtendedOwnedDbContext(DbContextOptions<ExtendedOwnedDbContext> options) : DbContext(options)
    {
        public DbSet<BackRefDepot> Depots => Set<BackRefDepot>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<BackRefDepot>().OwnsOne(d => d.Primary, o =>
            {
                o.WithOwner(l => l.Owner);
                o.OwnsOne(l => l.Coordinates, c => c.WithOwner(v => v.Location));
            });

            modelBuilder.Entity<BackRefDepot>().OwnsOne(d => d.SeparateBackup, o =>
            {
                o.ToTable("SeparateBackupLocations");
                o.WithOwner(l => l.Owner);
                o.OwnsOne(l => l.Coordinates, c =>
                {
                    c.ToTable("SeparateBackupLocations");
                    c.WithOwner(v => v.Location);
                });
            });

            modelBuilder.Entity<BackRefDepot>().OwnsOne(d => d.JsonInfo, o =>
            {
                o.ToJson();
                o.OwnsOne(j => j.Note);
            });
        }
    }

    private sealed class BackRefDepotRepository(ExtendedOwnedDbContext context) : RepositoryBase<BackRefDepot>(context);

    private sealed class BackRefDepotFactoryRepository(IDbContextFactory<ExtendedOwnedDbContext> contextFactory)
        : ContextFactoryRepositoryBaseOfT<BackRefDepot, ExtendedOwnedDbContext>(contextFactory);

    private sealed class SimpleExtendedOwnedFactory(DbContextOptions<ExtendedOwnedDbContext> options)
        : IDbContextFactory<ExtendedOwnedDbContext>
    {
        public ExtendedOwnedDbContext CreateDbContext() => new(options);
    }

    [Fact]
    public async Task DetachedAndTrackedUpdates_SkipSeparateTableOwned_PersistJsonOwned_AndAvoidBackReferenceLoops()
    {
        var baseConn = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            DbContext.Database.GetConnectionString()!)
        {
            InitialCatalog = $"SpecExtOwnedTest_{Guid.NewGuid():N}",
        };

        var extOptions = new DbContextOptionsBuilder<ExtendedOwnedDbContext>()
            .UseSqlServer(baseConn.ConnectionString)
            .Options;

        await using (var setup = new ExtendedOwnedDbContext(extOptions))
        {
            await setup.Database.EnsureCreatedAsync();
            setup.Depots.AddRange(
                new BackRefDepot
                {
                    Name = "D1",
                    Primary = new() { Aisle = "A1", Coordinates = new() { Row = 1 } },
                    SeparateBackup = new() { Aisle = "B1", Coordinates = new() { Row = 10 } },
                    JsonInfo = new() { Zone = "Z1", Note = new() { Text = "N1" } },
                },
                new BackRefDepot
                {
                    Name = "D2",
                    Primary = new() { Aisle = "A2", Coordinates = new() { Row = 2 } },
                    SeparateBackup = new() { Aisle = "B2", Coordinates = new() { Row = 20 } },
                    JsonInfo = new() { Zone = "Z2", Note = new() { Text = "N2" } },
                });
            await setup.SaveChangesAsync();
        }

        try
        {
            List<BackRefDepot> detached;
            await using (var reader = new ExtendedOwnedDbContext(extOptions))
            {
                detached = await reader.Depots.AsNoTracking().OrderBy(d => d.Name).ToListAsync();
            }

            // Another writer updates SeparateBackup in SeparateBackupLocations after our detached read.
            await using (var writer = new ExtendedOwnedDbContext(extOptions))
            {
                var fresh = await writer.Depots.SingleAsync(d => d.Name == "D1");
                fresh.SeparateBackup!.Aisle = "Current";
                await writer.SaveChangesAsync();
            }

            // Detached root update on RepositoryBase<T>: root + table-sharing Primary + JSON JsonInfo persist;
            // SeparateBackup in another table must NOT be overwritten by stale "B1".
            detached[0].Name = "D1-Root";
            detached[0].Primary.Aisle = "A9";
            detached[0].Primary.Coordinates.Row = 99;
            detached[0].JsonInfo!.Zone = "Z9";
            detached[0].JsonInfo!.Note.Text = "N9";

            await using (var ctx = new ExtendedOwnedDbContext(extOptions))
            {
                var repo = new BackRefDepotRepository(ctx);
                (await repo.UpdateAsync(detached[0])).Should().BeGreaterThan(0);
            }

            // Detached root update on ContextFactoryRepositoryBaseOfT: JSON owned persists, separate table untouched.
            detached[1].Name = "D2-Factory";
            detached[1].JsonInfo!.Zone = "Z8";
            detached[1].JsonInfo!.Note.Text = "N8";
            detached[1].SeparateBackup!.Aisle = "StaleFactory-MustNotSave";
            var factoryRepo = new BackRefDepotFactoryRepository(new SimpleExtendedOwnedFactory(extOptions));
            (await factoryRepo.UpdateAsync(detached[1])).Should().BeGreaterThan(0);

            // Tracked update with AutoDetectChangesEnabled = false and WithOwner back-references: no recursion loop.
            await using (var ctx = new ExtendedOwnedDbContext(extOptions))
            {
                ctx.ChangeTracker.AutoDetectChangesEnabled = false;
                var detections = 0;
                ctx.ChangeTracker.DetectingEntityChanges += (_, _) =>
                {
                    if (++detections >= 32)
                    {
                        throw new InvalidOperationException($"Too many change detections ({detections})");
                    }
                };

                var repo = new BackRefDepotRepository(ctx);
                var tracked = await ctx.Depots.SingleAsync(d => d.Name == "D2-Factory");
                tracked.Primary.Aisle = "A7";
                tracked.Primary.Coordinates.Row = 77;
                (await repo.UpdateAsync(tracked)).Should().BeGreaterThan(0);
                detections.Should().BeLessThan(32);
            }

            await using var verify = new ExtendedOwnedDbContext(extOptions);
            var rows = await verify.Depots.AsNoTracking().OrderBy(d => d.Id).ToListAsync();
            rows[0].Name.Should().Be("D1-Root");
            rows[0].Primary.Aisle.Should().Be("A9");
            rows[0].Primary.Coordinates.Row.Should().Be(99);
            rows[0].JsonInfo!.Zone.Should().Be("Z9");
            rows[0].JsonInfo!.Note.Text.Should().Be("N9");
            rows[0].SeparateBackup!.Aisle.Should().Be("Current");

            rows[1].Name.Should().Be("D2-Factory");
            rows[1].Primary.Aisle.Should().Be("A7");
            rows[1].Primary.Coordinates.Row.Should().Be(77);
            rows[1].JsonInfo!.Zone.Should().Be("Z8");
            rows[1].JsonInfo!.Note.Text.Should().Be("N8");
            rows[1].SeparateBackup!.Aisle.Should().Be("B2");
        }
        finally
        {
            await using var teardown = new ExtendedOwnedDbContext(extOptions);
            await teardown.Database.EnsureDeletedAsync();
        }
    }

    private class TptBaseDepot
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public MultiTableLocation Primary { get; set; } = new();
    }

    private sealed class TptRegionalDepot : TptBaseDepot
    {
        public int Capacity { get; set; }
        public MultiTableTag Badge { get; set; } = new();
    }

    private sealed class SplitRootDepot
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Notes { get; set; } = string.Empty;
        public MultiTableLocation DetailLocation { get; set; } = new();
    }

    private sealed class SplitOwnedDepot
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public SplitOwnedLocation Primary { get; set; } = new();
    }

    private sealed class MultiTableLocation
    {
        public string Aisle { get; set; } = string.Empty;
    }

    private sealed class MultiTableTag
    {
        public string Color { get; set; } = string.Empty;
    }

    private sealed class SplitOwnedLocation
    {
        public string Aisle { get; set; } = string.Empty;
        public string ExternalTag { get; set; } = "Old";
    }

    private sealed class MultiTableOwnedDbContext(DbContextOptions<MultiTableOwnedDbContext> options) : DbContext(options)
    {
        public DbSet<TptBaseDepot> TptDepots => Set<TptBaseDepot>();
        public DbSet<SplitRootDepot> SplitRootDepots => Set<SplitRootDepot>();
        public DbSet<SplitOwnedDepot> SplitOwnedDepots => Set<SplitOwnedDepot>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<TptBaseDepot>().UseTptMappingStrategy().ToTable("TptBaseDepots");
            modelBuilder.Entity<TptBaseDepot>().OwnsOne(d => d.Primary);
            modelBuilder.Entity<TptRegionalDepot>().ToTable("TptRegionalDepots");
            modelBuilder.Entity<TptRegionalDepot>().OwnsOne(d => d.Badge);

            modelBuilder.Entity<SplitRootDepot>(b =>
            {
                b.ToTable("SplitRootMain");
                b.SplitToTable("SplitRootDetails", sb =>
                {
                    sb.Property(d => d.Notes);
                });
                b.OwnsOne(d => d.DetailLocation, o => o.ToTable("SplitRootDetails"));
            });

            modelBuilder.Entity<SplitOwnedDepot>(b =>
            {
                b.ToTable("SplitOwnedMain");
                b.OwnsOne(d => d.Primary, o =>
                {
                    o.SplitToTable("SplitOwnedExtras", sb => sb.Property(l => l.ExternalTag));
                });
            });
        }
    }

    private sealed class TptDepotRepo(MultiTableOwnedDbContext ctx) : RepositoryBase<TptBaseDepot>(ctx);
    private sealed class TptDepotFactoryRepo(IDbContextFactory<MultiTableOwnedDbContext> f) : ContextFactoryRepositoryBaseOfT<TptBaseDepot, MultiTableOwnedDbContext>(f);
    private sealed class SplitRootRepo(MultiTableOwnedDbContext ctx) : RepositoryBase<SplitRootDepot>(ctx);
    private sealed class SplitRootFactoryRepo(IDbContextFactory<MultiTableOwnedDbContext> f) : ContextFactoryRepositoryBaseOfT<SplitRootDepot, MultiTableOwnedDbContext>(f);
    private sealed class SplitOwnedRepo(MultiTableOwnedDbContext ctx) : RepositoryBase<SplitOwnedDepot>(ctx);
    private sealed class SplitOwnedFactoryRepo(IDbContextFactory<MultiTableOwnedDbContext> f) : ContextFactoryRepositoryBaseOfT<SplitOwnedDepot, MultiTableOwnedDbContext>(f);

    private sealed class SimpleMultiTableFactory(DbContextOptions<MultiTableOwnedDbContext> options)
        : IDbContextFactory<MultiTableOwnedDbContext>
    {
        public MultiTableOwnedDbContext CreateDbContext() => new(options);
    }

    [Fact]
    public async Task DetachedUpdates_HandleTptInheritance_RootEntitySplitting_AndOwnedSplitToTable()
    {
        var baseConn = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            DbContext.Database.GetConnectionString()!)
        {
            InitialCatalog = $"SpecMultiTableOwned_{Guid.NewGuid():N}",
        };

        var multiOptions = new DbContextOptionsBuilder<MultiTableOwnedDbContext>()
            .UseSqlServer(baseConn.ConnectionString)
            .Options;

        await using (var setup = new MultiTableOwnedDbContext(multiOptions))
        {
            await setup.Database.EnsureCreatedAsync();
            setup.TptDepots.AddRange(
                new TptRegionalDepot { Name = "R1", Capacity = 10, Primary = new() { Aisle = "A1" }, Badge = new() { Color = "Red" } },
                new TptRegionalDepot { Name = "R2", Capacity = 20, Primary = new() { Aisle = "A2" }, Badge = new() { Color = "Blue" } });
            setup.SplitRootDepots.AddRange(
                new SplitRootDepot { Name = "S1", Notes = "N1", DetailLocation = new() { Aisle = "SA1" } },
                new SplitRootDepot { Name = "S2", Notes = "N2", DetailLocation = new() { Aisle = "SA2" } });
            setup.SplitOwnedDepots.AddRange(
                new SplitOwnedDepot { Name = "O1", Primary = new() { Aisle = "OA1", ExternalTag = "Old1" } },
                new SplitOwnedDepot { Name = "O2", Primary = new() { Aisle = "OA2", ExternalTag = "Old2" } });
            await setup.SaveChangesAsync();
        }

        try
        {
            var factory = new SimpleMultiTableFactory(multiOptions);

            // 1. TPT inheritance: inherited Primary (base table) and derived Badge (derived table) both persist
            List<TptRegionalDepot> detachedTpt;
            await using (var reader = new MultiTableOwnedDbContext(multiOptions))
            {
                detachedTpt = await reader.TptDepots.OfType<TptRegionalDepot>().AsNoTracking().OrderBy(d => d.Name).ToListAsync();
            }

            detachedTpt[0].Name = "R1-Upd";
            detachedTpt[0].Capacity = 11;
            detachedTpt[0].Primary.Aisle = "A9";
            detachedTpt[0].Badge.Color = "Green";
            await using (var ctx = new MultiTableOwnedDbContext(multiOptions))
            {
                await new TptDepotRepo(ctx).UpdateAsync(detachedTpt[0]);
            }

            detachedTpt[1].Name = "R2-Upd";
            detachedTpt[1].Primary.Aisle = "A8";
            detachedTpt[1].Badge.Color = "Gold";
            await new TptDepotFactoryRepo(factory).UpdateAsync(detachedTpt[1]);

            // 2. Root entity splitting: owned type mapped onto root's split table persists
            List<SplitRootDepot> detachedSplitRoot;
            await using (var reader = new MultiTableOwnedDbContext(multiOptions))
            {
                detachedSplitRoot = await reader.SplitRootDepots.AsNoTracking().OrderBy(d => d.Name).ToListAsync();
            }

            detachedSplitRoot[0].Name = "S1-Upd";
            detachedSplitRoot[0].Notes = "N1-Upd";
            detachedSplitRoot[0].DetailLocation.Aisle = "SA9";
            await using (var ctx = new MultiTableOwnedDbContext(multiOptions))
            {
                await new SplitRootRepo(ctx).UpdateAsync(detachedSplitRoot[0]);
            }

            detachedSplitRoot[1].Name = "S2-Upd";
            detachedSplitRoot[1].DetailLocation.Aisle = "SA8";
            await new SplitRootFactoryRepo(factory).UpdateAsync(detachedSplitRoot[1]);

            // 3. OwnsOne.SplitToTable: root-table column persists; separate SplitOwnedExtras column is NOT overwritten
            List<SplitOwnedDepot> detachedSplitOwned;
            await using (var reader = new MultiTableOwnedDbContext(multiOptions))
            {
                detachedSplitOwned = await reader.SplitOwnedDepots.AsNoTracking().OrderBy(d => d.Name).ToListAsync();
            }

            await using (var writer = new MultiTableOwnedDbContext(multiOptions))
            {
                var rowsToBump = await writer.SplitOwnedDepots.OrderBy(d => d.Name).ToListAsync();
                rowsToBump[0].Primary.ExternalTag = "New1";
                rowsToBump[1].Primary.ExternalTag = "New2";
                await writer.SaveChangesAsync();
            }

            detachedSplitOwned[0].Name = "O1-Upd";
            detachedSplitOwned[0].Primary.Aisle = "OA9";
            await using (var ctx = new MultiTableOwnedDbContext(multiOptions))
            {
                await new SplitOwnedRepo(ctx).UpdateAsync(detachedSplitOwned[0]);
            }

            detachedSplitOwned[1].Name = "O2-Upd";
            detachedSplitOwned[1].Primary.Aisle = "OA8";
            await new SplitOwnedFactoryRepo(factory).UpdateAsync(detachedSplitOwned[1]);

            // Verify all readbacks from fresh context
            await using var verify = new MultiTableOwnedDbContext(multiOptions);
            var tptRows = await verify.TptDepots.OfType<TptRegionalDepot>().AsNoTracking().OrderBy(d => d.Id).ToListAsync();
            tptRows.Select(r => (r.Name, r.Primary.Aisle, r.Badge.Color)).Should().Equal(
                ("R1-Upd", "A9", "Green"),
                ("R2-Upd", "A8", "Gold"));

            var splitRootRows = await verify.SplitRootDepots.AsNoTracking().OrderBy(d => d.Id).ToListAsync();
            splitRootRows.Select(r => (r.Name, r.Notes, r.DetailLocation.Aisle)).Should().Equal(
                ("S1-Upd", "N1-Upd", "SA9"),
                ("S2-Upd", "N2", "SA8"));

            var splitOwnedRows = await verify.SplitOwnedDepots.AsNoTracking().OrderBy(d => d.Id).ToListAsync();
            splitOwnedRows.Select(r => (r.Name, r.Primary.Aisle, r.Primary.ExternalTag)).Should().Equal(
                ("O1-Upd", "OA9", "New1"),
                ("O2-Upd", "OA8", "New2"));
        }
        finally
        {
            await using var teardown = new MultiTableOwnedDbContext(multiOptions);
            await teardown.Database.EnsureDeletedAsync();
        }
    }
}
