using System.Data.Common;
using System.Reflection;
using System.Threading;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Tests.Repositories;

[Collection("SharedCollection")]
public class Repository_HardeningTests(TestFactory factory) : IntegrationTest(factory)
{
    private readonly TestFactory _factory = factory;

    private (TestDbContext Context, SqlCounter Interceptor) CreateInterceptedContext()
    {
        var interceptor = new SqlCounter();
        var options = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions)
            .AddInterceptors(interceptor)
            .Options;
        return (new TestDbContext(options), interceptor);
    }

    private (TrackingFactory Factory, SqlCounter Interceptor) CreateInterceptedFactory()
    {
        var interceptor = new SqlCounter();
        var options = new DbContextOptionsBuilder<TestDbContext>(_factory.DbContextOptions)
            .AddInterceptors(interceptor)
            .Options;
        return (new TrackingFactory(options), interceptor);
    }

    [Fact]
    public async Task AddAsyncAndDeleteAsync_ThrowArgumentNullWithZeroMutationsAndZeroFactoryContexts_GivenNull()
    {
        var (context, sql) = CreateInterceptedContext();
        await using (context)
        {
            var repo = new InstrumentedRepository<Country>(context);
            var (contextFactory, factorySql) = CreateInterceptedFactory();
            var factoryRepo = new InstrumentedFactoryRepository<Country>(contextFactory);

            (await FluentActions.Awaiting(() => repo.AddAsync(null!))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entity");
            (await FluentActions.Awaiting(() => repo.DeleteAsync(null!))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entity");
            context.ChangeTracker.Entries().Should().BeEmpty();
            repo.SaveChangesCalls.Should().Be(0);
            sql.TotalCommands.Should().Be(0);

            (await FluentActions.Awaiting(() => factoryRepo.AddAsync(null!))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entity");
            (await FluentActions.Awaiting(() => factoryRepo.DeleteAsync(null!))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entity");
            contextFactory.AsyncCalls.Should().Be(0);
            contextFactory.Made.Should().BeEmpty();
            factorySql.TotalCommands.Should().Be(0);
        }
    }

    [Fact]
    public async Task AddRangeAsync_ThrowsArgumentNullAtomicallyWithZeroMutationsAndZeroFactoryContexts_GivenNullElement()
    {
        var (context, sql) = CreateInterceptedContext();
        await using (context)
        {
            var repo = new InstrumentedRepository<Country>(context);
            var (contextFactory, factorySql) = CreateInterceptedFactory();
            var factoryRepo = new InstrumentedFactoryRepository<Country>(contextFactory);

            (await FluentActions.Awaiting(() => repo.AddRangeAsync([new Country { Name = "A" }, null!]))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            (await FluentActions.Awaiting(() => repo.AddRangeAsync(new HashSet<Country> { new() { Name = "B" }, null! }))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            (await FluentActions.Awaiting(() => repo.AddRangeAsync(DeferredWithNull(new Country { Name = "C" })))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            context.ChangeTracker.Entries().Should().BeEmpty();
            repo.SaveChangesCalls.Should().Be(0);
            sql.TotalCommands.Should().Be(0);

            (await FluentActions.Awaiting(() => factoryRepo.AddRangeAsync([new Country { Name = "FA" }, null!]))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            (await FluentActions.Awaiting(() => factoryRepo.AddRangeAsync(new HashSet<Country> { new() { Name = "FB" }, null! }))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            (await FluentActions.Awaiting(() => factoryRepo.AddRangeAsync(DeferredWithNull(new Country { Name = "FC" })))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            contextFactory.AsyncCalls.Should().Be(0);
            contextFactory.Made.Should().BeEmpty();
            factorySql.TotalCommands.Should().Be(0);
        }
    }

    [Fact]
    public async Task DeleteRangeAsync_ThrowsArgumentNullAtomicallyWithZeroMutationsAndZeroFactoryContexts_GivenNullElement()
    {
        var seeded = new Country { Name = "KeepMe" };
        await SeedAsync(seeded);

        var (context, sql) = CreateInterceptedContext();
        await using (context)
        {
            var tracked = await context.Countries.SingleAsync(c => c.Id == seeded.Id);
            sql.Reset();
            var repo = new InstrumentedRepository<Country>(context);
            var (contextFactory, factorySql) = CreateInterceptedFactory();
            var factoryRepo = new InstrumentedFactoryRepository<Country>(contextFactory);

            (await FluentActions.Awaiting(() => repo.DeleteRangeAsync([tracked, null!]))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            (await FluentActions.Awaiting(() => repo.DeleteRangeAsync(new HashSet<Country> { tracked, null! }))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            (await FluentActions.Awaiting(() => repo.DeleteRangeAsync(DeferredWithNull(tracked)))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            context.Entry(tracked).State.Should().Be(EntityState.Unchanged);
            repo.SaveChangesCalls.Should().Be(0);
            sql.TotalCommands.Should().Be(0);

            var detached = new Country { Id = seeded.Id, Name = "KeepMe" };
            (await FluentActions.Awaiting(() => factoryRepo.DeleteRangeAsync([detached, null!]))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            (await FluentActions.Awaiting(() => factoryRepo.DeleteRangeAsync(new HashSet<Country> { detached, null! }))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            (await FluentActions.Awaiting(() => factoryRepo.DeleteRangeAsync(DeferredWithNull(detached)))
                .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            contextFactory.AsyncCalls.Should().Be(0);
            contextFactory.Made.Should().BeEmpty();
            factorySql.TotalCommands.Should().Be(0);
        }
    }

    [Fact]
    public Task RepositoryBase_AllWriteMethods_CancelBeforeChangeTrackerMutationAndSql_WhenAutoSaveChangesIsTrue()
        => AssertRepositoryWritesCancelBeforeMutationAsync(autoSaveChanges: true);

    [Fact]
    public Task RepositoryBase_AllWriteMethods_CancelBeforeChangeTrackerMutationAndSql_WhenAutoSaveChangesIsFalse()
        => AssertRepositoryWritesCancelBeforeMutationAsync(autoSaveChanges: false);

    private async Task AssertRepositoryWritesCancelBeforeMutationAsync(bool autoSaveChanges)
    {
        var seeded = new Country { Name = "North" };
        await SeedAsync(seeded);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var (context, sql) = CreateInterceptedContext();
        await using (context)
        {
            var repo = new InstrumentedRepository<Country>(context, autoSaveChanges);
            var writes = new (string Name, Func<Task> Call)[]
            {
                ("AddAsync", () => repo.AddAsync(new Country { Name = "C" }, cts.Token)),
                ("AddRangeAsync", () => repo.AddRangeAsync([new Country { Name = "C" }], cts.Token)),
                ("UpdateAsync", () => repo.UpdateAsync(new Country { Id = seeded.Id, Name = "C" }, cts.Token)),
                ("UpdateRangeAsync", () => repo.UpdateRangeAsync([new Country { Id = seeded.Id, Name = "C" }], cts.Token)),
                ("DeleteAsync", () => repo.DeleteAsync(new Country { Id = seeded.Id, Name = "North" }, cts.Token)),
                ("DeleteRangeAsync(entities)", () => repo.DeleteRangeAsync([new Country { Id = seeded.Id, Name = "North" }], cts.Token)),
                ("DeleteRangeAsync(spec)", () => repo.DeleteRangeAsync(NameSpec("North"), cts.Token)),
                ("ExecuteDeleteAsync", () => repo.ExecuteDeleteAsync(NameSpec("North"), cts.Token)),
                ("ExecuteUpdateAsync", () => repo.ExecuteUpdateAsync(NameSpec("North"), s => s.SetProperty(c => c.Name, "X"), cts.Token)),
            };

            foreach (var (name, call) in writes)
            {
                context.ChangeTracker.Clear();
                sql.Reset();
                var savesBefore = repo.SaveChangesCalls;
                var applyBefore = repo.ApplyCalls;

                await FluentActions.Awaiting(call)
                    .Should().ThrowAsync<OperationCanceledException>($"{name} (AutoSaveChanges={autoSaveChanges}) must cancel eagerly");

                context.ChangeTracker.Entries().Should().BeEmpty($"{name} must not mutate ChangeTracker when canceled");
                repo.SaveChangesCalls.Should().Be(savesBefore, $"{name} must not call SaveChangesAsync when canceled");
                repo.ApplyCalls.Should().Be(applyBefore, $"{name} must not call ApplySpecification when canceled");
                sql.TotalCommands.Should().Be(0, $"{name} must send 0 SQL when canceled");
            }
        }
    }

    [Fact]
    public async Task ContextFactoryRepository_EmptyRangeWrites_ObservePreCanceledTokenWithZeroFactoryCalls()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var (contextFactory, sql) = CreateInterceptedFactory();
        var repo = new InstrumentedFactoryRepository<Country>(contextFactory);

        await FluentActions.Awaiting(() => repo.AddRangeAsync(Array.Empty<Country>(), cts.Token)).Should().ThrowAsync<OperationCanceledException>();
        await FluentActions.Awaiting(() => repo.AddRangeAsync(EmptyDeferred(), cts.Token)).Should().ThrowAsync<OperationCanceledException>();
        await FluentActions.Awaiting(() => repo.UpdateRangeAsync(Array.Empty<Country>(), cts.Token)).Should().ThrowAsync<OperationCanceledException>();
        await FluentActions.Awaiting(() => repo.UpdateRangeAsync(EmptyDeferred(), cts.Token)).Should().ThrowAsync<OperationCanceledException>();
        await FluentActions.Awaiting(() => repo.DeleteRangeAsync(Array.Empty<Country>(), cts.Token)).Should().ThrowAsync<OperationCanceledException>();
        await FluentActions.Awaiting(() => repo.DeleteRangeAsync(EmptyDeferred(), cts.Token)).Should().ThrowAsync<OperationCanceledException>();

        contextFactory.AsyncCalls.Should().Be(0);
        contextFactory.Made.Should().BeEmpty();
        sql.TotalCommands.Should().Be(0);
    }

    [Fact]
    public async Task ContextFactoryRepository_AllWriteMethods_CancelBeforeCreateDbContextAsync()
    {
        var seeded = new Country { Name = "North" };
        await SeedAsync(seeded);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var (contextFactory, sql) = CreateInterceptedFactory();
        var repo = new InstrumentedFactoryRepository<Country>(contextFactory);

        var writes = new (string Name, Func<Task> Call)[]
        {
            ("AddAsync", () => repo.AddAsync(new Country { Name = "C" }, cts.Token)),
            ("AddRangeAsync", () => repo.AddRangeAsync([new Country { Name = "C" }], cts.Token)),
            ("UpdateAsync", () => repo.UpdateAsync(new Country { Id = seeded.Id, Name = "C" }, cts.Token)),
            ("UpdateRangeAsync", () => repo.UpdateRangeAsync([new Country { Id = seeded.Id, Name = "C" }], cts.Token)),
            ("DeleteAsync", () => repo.DeleteAsync(new Country { Id = seeded.Id, Name = "North" }, cts.Token)),
            ("DeleteRangeAsync(entities)", () => repo.DeleteRangeAsync([new Country { Id = seeded.Id, Name = "North" }], cts.Token)),
            ("DeleteRangeAsync(spec)", () => repo.DeleteRangeAsync(NameSpec("North"), cts.Token)),
            ("ExecuteDeleteAsync", () => repo.ExecuteDeleteAsync(NameSpec("North"), cts.Token)),
            ("ExecuteUpdateAsync", () => repo.ExecuteUpdateAsync(NameSpec("North"), s => s.SetProperty(c => c.Name, "X"), cts.Token)),
        };

        foreach (var (name, call) in writes)
        {
            await FluentActions.Awaiting(call)
                .Should().ThrowAsync<OperationCanceledException>($"{name} must cancel before CreateDbContextAsync");
        }

        contextFactory.AsyncCalls.Should().Be(0);
        contextFactory.Made.Should().BeEmpty();
        sql.TotalCommands.Should().Be(0);
    }

    [Fact]
    public async Task BothRepositories_ArgumentAndGuardValidation_TakesPrecedenceOverCanceledToken()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var (context, _) = CreateInterceptedContext();
        await using (context)
        {
            var repo = new InstrumentedRepository<Country>(context);
            var (contextFactory, _) = CreateInterceptedFactory();
            var factoryRepo = new InstrumentedFactoryRepository<Country>(contextFactory);

            (await FluentActions.Awaiting(() => repo.AddAsync(null!, cts.Token)).Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entity");
            (await FluentActions.Awaiting(() => repo.UpdateAsync(null!, cts.Token)).Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entity");
            (await FluentActions.Awaiting(() => repo.DeleteAsync(null!, cts.Token)).Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entity");
            (await FluentActions.Awaiting(() => repo.AddRangeAsync([new Country { Name = "A" }, null!], cts.Token)).Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            (await FluentActions.Awaiting(() => repo.DeleteRangeAsync([new Country { Name = "A" }, null!], cts.Token)).Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            (await FluentActions.Awaiting(() => repo.ExecuteUpdateAsync(NameSpec("North"), null!, cts.Token)).Should().ThrowAsync<ArgumentNullException>()).WithParameterName("setPropertyCalls");

            (await FluentActions.Awaiting(() => factoryRepo.AddAsync(null!, cts.Token)).Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entity");
            (await FluentActions.Awaiting(() => factoryRepo.UpdateAsync(null!, cts.Token)).Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entity");
            (await FluentActions.Awaiting(() => factoryRepo.DeleteAsync(null!, cts.Token)).Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entity");
            (await FluentActions.Awaiting(() => factoryRepo.AddRangeAsync([new Country { Name = "A" }, null!], cts.Token)).Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            (await FluentActions.Awaiting(() => factoryRepo.DeleteRangeAsync([new Country { Name = "A" }, null!], cts.Token)).Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
            (await FluentActions.Awaiting(() => factoryRepo.ExecuteUpdateAsync(NameSpec("North"), null!, cts.Token)).Should().ThrowAsync<ArgumentNullException>()).WithParameterName("setPropertyCalls");

            contextFactory.AsyncCalls.Should().Be(0);
            context.ChangeTracker.Entries().Should().BeEmpty();
        }
    }

    [Fact]
    public async Task RepositoryBase_ConstructorsAndListAsync_ValidateNullArgumentsBeforeApplySpecification()
    {
        FluentActions.Invoking(() => new InstrumentedRepository<Country>(null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("dbContext");
        FluentActions.Invoking(() => new InstrumentedRepository<Country>(null!, SpecificationEvaluator.Default))
            .Should().Throw<ArgumentNullException>().WithParameterName("dbContext");
        FluentActions.Invoking(() => new InstrumentedRepository<Country>(DbContext, null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("specificationEvaluator");

        var repo = new InstrumentedRepository<Country>(DbContext);
        (await FluentActions.Awaiting(() => repo.ListAsync((ISpecification<Country>)null!))
            .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("specification");
        repo.ApplyCalls.Should().Be(0);
    }

    [Fact]
    public async Task ContextFactoryRepository_ProtectedSaveChangesAndApplySpecification_ThrowArgumentNullGivenNullDbContext()
    {
        var (contextFactory, _) = CreateInterceptedFactory();
        var repo = new InstrumentedFactoryRepository<Country>(contextFactory);
        var spec = NameSpec("North");
        var projSpec = new Specification<Country, string?>();
        projSpec.Query.Select(c => c.Name);

        (await FluentActions.Awaiting(() => repo.ExposeSaveChangesAsync(null!))
            .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("dbContext");
        FluentActions.Invoking(() => repo.ExposeApplySpecification(spec, null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("dbContext");
        FluentActions.Invoking(() => repo.ExposeApplySpecification(projSpec, null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("dbContext");
    }

    [Fact]
    public async Task RepositoryBase_NonBreakingV12Guardrails_PreserveProtectedSettersEmptyRangeSavesAndDetectChangesPass()
    {
        var baseType = typeof(RepositoryBase<>);
        var dbProp = baseType.GetProperty("DbContext", BindingFlags.Instance | BindingFlags.NonPublic);
        var evalProp = baseType.GetProperty("SpecificationEvaluator", BindingFlags.Instance | BindingFlags.NonPublic);
        dbProp?.SetMethod.Should().NotBeNull().And.Subject.IsFamily.Should().BeTrue();
        evalProp?.SetMethod.Should().NotBeNull().And.Subject.IsFamily.Should().BeTrue();

        await SeedRangeAsync<Country>([
            new() { Name = "First" },
            new() { Name = "Second" },
        ]);

        await using var context = new TestDbContext(_factory.DbContextOptions);
        var repo = new InstrumentedRepository<Country>(context, autoSaveChanges: true);
        _ = await repo.AddRangeAsync(Array.Empty<Country>());
        _ = await repo.UpdateRangeAsync(Array.Empty<Country>());
        _ = await repo.DeleteRangeAsync(Array.Empty<Country>());
        repo.SaveChangesCalls.Should().Be(3);

        var all = await context.Countries.OrderBy(c => c.Id).ToListAsync();
        all[0].Name = "First-Updated";
        var inspectingRepo = new PreSaveInspectingRepository(context);
        var written = await inspectingRepo.UpdateRangeAsync(all);
        written.Should().Be(1);
        inspectingRepo.SawModifiedBeforeBaseSave.Should().BeTrue();
    }

    [Fact]
    public async Task AddRangeAndFactoryDeleteRange_SnapshotNonCollectionReadOnlyListViews_BeforeAsyncAwaitAndReturn()
    {
        await using var context = new TestDbContext(_factory.DbContextOptions);
        var scopedRepo = new InstrumentedRepository<Country>(context);

        // Non-ICollection IReadOnlyList<T> view over a reusable caller buffer.
        var buffer = new List<Country> { new() { Name = "Selected" } };
        var view = new ReadOnlyListView<Country>(buffer);

        var saved = await scopedRepo.AddRangeAsync(view);
        var keep = new Country { Name = "Keep" };
        buffer[0] = keep;

        saved.Should().NotBeSameAs(view);
        saved.Should().ContainSingle().Which.Name.Should().Be("Selected");

        context.Countries.Add(keep);
        await context.SaveChangesAsync();

        var selectedRow = await context.Countries.SingleAsync(c => c.Name == "Selected");
        buffer[0] = selectedRow;

        var pausedFactory = new PausedContextFactory(_factory.DbContextOptions);
        var factoryRepo = new InstrumentedFactoryRepository<Country>(pausedFactory);
        var deleteTask = factoryRepo.DeleteRangeAsync(view);

        await pausedFactory.CreationRequested.Task;
        buffer[0] = keep;
        pausedFactory.AllowCreation.SetResult();

        var deleted = await deleteTask;
        deleted.Should().Be(1);

        await using var verifyDb = new TestDbContext(_factory.DbContextOptions);
        (await verifyDb.Countries.AsNoTracking().Select(c => c.Name).ToListAsync()).Should().Equal("Keep");

        // Null elements inside a non-ICollection IReadOnlyList<T> view still fail atomically with 0 factory calls.
        var nullView = new ReadOnlyListView<Country>([new Country { Name = "X" }, null!]);
        var (trackingFactory, _) = CreateInterceptedFactory();
        var guardedFactoryRepo = new InstrumentedFactoryRepository<Country>(trackingFactory);
        (await FluentActions.Awaiting(() => guardedFactoryRepo.AddRangeAsync(nullView))
            .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
        (await FluentActions.Awaiting(() => guardedFactoryRepo.DeleteRangeAsync(nullView))
            .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("entities");
        trackingFactory.AsyncCalls.Should().Be(0);
    }

    private sealed class ReadOnlyListView<T>(List<T> inner) : IReadOnlyList<T>
    {
        public int Count => inner.Count;
        public T this[int index] => inner[index];
        public IEnumerator<T> GetEnumerator() => inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class PausedContextFactory(DbContextOptions options) : IDbContextFactory<TestDbContext>
    {
        public TaskCompletionSource CreationRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AllowCreation { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TestDbContext CreateDbContext() => new(options);

        public async Task<TestDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            CreationRequested.SetResult();
            await AllowCreation.Task;
            cancellationToken.ThrowIfCancellationRequested();
            return new TrackedDbContext(options);
        }
    }

    private static Specification<Country> NameSpec(string name)
    {
        var spec = new Specification<Country>();
        spec.Query.Where(c => c.Name == name);
        return spec;
    }

    private static IEnumerable<Country> DeferredWithNull(Country first)
    {
        yield return first;
        yield return null!;
    }

    private static IEnumerable<Country> EmptyDeferred()
    {
        yield break;
    }

    private sealed class InstrumentedRepository<T> : RepositoryBase<T> where T : class
    {
        private readonly bool _autoSaveChanges;
        public int SaveChangesCalls { get; private set; }
        public int ApplyCalls { get; private set; }

        public InstrumentedRepository(DbContext dbContext, bool autoSaveChanges = true) : base(dbContext)
            => _autoSaveChanges = autoSaveChanges;

        public InstrumentedRepository(DbContext dbContext, ISpecificationEvaluator evaluator) : base(dbContext, evaluator)
            => _autoSaveChanges = true;

        protected override bool AutoSaveChanges => _autoSaveChanges;

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveChangesCalls++;
            return base.SaveChangesAsync(cancellationToken);
        }

        protected override IQueryable<T> ApplySpecification(ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
        {
            ApplyCalls++;
            return base.ApplySpecification(specification, stage);
        }
    }

    private sealed class PreSaveInspectingRepository(TestDbContext dbContext) : RepositoryBase<Country>(dbContext)
    {
        public bool SawModifiedBeforeBaseSave { get; private set; }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            var prev = DbContext.ChangeTracker.AutoDetectChangesEnabled;
            DbContext.ChangeTracker.AutoDetectChangesEnabled = false;
            try
            {
                SawModifiedBeforeBaseSave = DbContext.ChangeTracker.Entries<Country>().Any(e => e.State == EntityState.Modified);
            }
            finally
            {
                DbContext.ChangeTracker.AutoDetectChangesEnabled = prev;
            }
            return base.SaveChangesAsync(cancellationToken);
        }
    }

    private sealed class InstrumentedFactoryRepository<T>(IDbContextFactory<TestDbContext> factory)
        : ContextFactoryRepositoryBase<T, TestDbContext>(factory) where T : class
    {
        public Task<int> ExposeSaveChangesAsync(TestDbContext dbContext, CancellationToken ct = default)
            => SaveChangesAsync(dbContext, ct);

        public IQueryable<T> ExposeApplySpecification(ISpecification<T> spec, TestDbContext dbContext)
            => ApplySpecification(spec, dbContext);

        public IQueryable<TResult> ExposeApplySpecification<TResult>(ISpecification<T, TResult> spec, TestDbContext dbContext)
            => ApplySpecification(spec, dbContext);
    }

    private sealed class TrackingFactory(DbContextOptions options) : IDbContextFactory<TestDbContext>
    {
        public int AsyncCalls { get; private set; }
        public List<TrackedDbContext> Made { get; } = [];

        public TestDbContext CreateDbContext() => throw new InvalidOperationException("Sync factory should not be called.");

        public async Task<TestDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            AsyncCalls++;
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            var ctx = new TrackedDbContext(options);
            Made.Add(ctx);
            return ctx;
        }
    }

    private sealed class SqlCounter : DbCommandInterceptor
    {
        public int TotalCommands { get; private set; }
        public void Reset() => TotalCommands = 0;

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        { TotalCommands++; return base.ReaderExecuting(command, eventData, result); }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        { TotalCommands++; return base.ReaderExecutingAsync(command, eventData, result, cancellationToken); }
        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        { TotalCommands++; return base.NonQueryExecuting(command, eventData, result); }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        { TotalCommands++; return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken); }
    }
}
