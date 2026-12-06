// Drives #73's EF Core bulk operations (ExecuteDeleteAsync and ExecuteUpdateAsync) through RepositoryBase<T>,
// ContextFactoryRepositoryBaseOfT<TEntity, TContext>, and DbSetExtensions across net10.0 (UpdateSettersBuilder<T>)
// and net8.0/net9.0 (SetPropertyCalls<T>). Also includes a direct IRepositoryBase<T> implementation to confirm no
// breaking interface changes. Seeds its own SQL Server database, prints deterministic "label: result" lines, and drops it.
using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Query;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;

const string Catalog = "VerifySpecificationBulkOpsEFCore";

var server = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER");
if (string.IsNullOrEmpty(server))
{
    Console.Error.WriteLine("SPECIFICATION_TEST_SQL_SERVER is unset; verify run sets it.");
    return 2;
}

var sqlCapture = new SqlCaptureInterceptor();
var connectionString = new SqlConnectionStringBuilder(server) { InitialCatalog = Catalog }.ToString();
var options = new DbContextOptionsBuilder<BulkContext>()
    .UseSqlServer(connectionString)
    .AddInterceptors(sqlCapture)
    .Options;

await using (var db = new BulkContext(options))
{
    await db.Database.EnsureDeletedAsync();
    await db.Database.EnsureCreatedAsync();
}

try
{
    await BulkDriver.Run(options, sqlCapture);
}
finally
{
    SqlConnection.ClearAllPools();
    await using var db = new BulkContext(options);
    await db.Database.EnsureDeletedAsync();
}

return 0;

static class BulkDriver
{
    public static async Task Run(DbContextOptions<BulkContext> options, SqlCaptureInterceptor sqlCapture)
    {
        await RunRepositoryBaseTests(options, sqlCapture);
        await RunContextFactoryAndDbSetTests(options);
        await RunAutoSaveOverrideAndTransactionTests(options);
        await RunNullGuardsTests(options, sqlCapture);
    }

    private static async Task ResetAndSeedAsync(DbContextOptions<BulkContext> options)
    {
        await using var db = new BulkContext(options);
        db.Tags.RemoveRange(db.Tags);
        db.Items.RemoveRange(db.Items.IgnoreQueryFilters());
        await db.SaveChangesAsync();

        db.Items.AddRange(
            new BulkItem { Name = "Alpha", Category = "Books", Price = 10, IsDeleted = false, Tags = [new BulkTag { Label = "t1" }] },
            new BulkItem { Name = "Beta", Category = "Books", Price = 20, IsDeleted = false, Tags = [new BulkTag { Label = "t2" }] },
            new BulkItem { Name = "Gamma", Category = "Books", Price = 30, IsDeleted = false },
            new BulkItem { Name = "Delta", Category = "Protected", Price = 40, IsDeleted = false },
            new BulkItem { Name = "Archive", Category = "Books", Price = 5, IsDeleted = true });
        await db.SaveChangesAsync();
    }

    private static async Task<string> ReadAllAsync(DbContextOptions<BulkContext> options)
    {
        await using var db = new BulkContext(options);
        var rows = await db.Items
            .IgnoreQueryFilters()
            .OrderBy(x => x.Name)
            .Select(x => $"{x.Name}:{x.Price}:{(x.IsDeleted ? "del" : "act")}")
            .ToListAsync();
        return rows.Count == 0 ? "[<none>]" : $"[{string.Join(", ", rows)}]";
    }

    private static async Task RunRepositoryBaseTests(DbContextOptions<BulkContext> options, SqlCaptureInterceptor sqlCapture)
    {
        // Delete: Where + zero tracked + zero SaveChanges
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Where(x => x.Name == "Alpha");
            var deleted = await repo.ExecuteDeleteAsync(spec);
            Console.WriteLine($"repo-delete-where: count={deleted}; tracked={db.ChangeTracker.Entries().Count()}; saveCalls={repo.SaveCalls}; db={await ReadAllAsync(options)}");
        }

        // Delete: zero matches
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Where(x => x.Name == "NoSuchItem");
            var deleted = await repo.ExecuteDeleteAsync(spec);
            Console.WriteLine($"repo-delete-zero: count={deleted}; db={await ReadAllAsync(options)}");
        }

        // Delete: Search
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Search(x => x.Name, "%mm%");
            var deleted = await repo.ExecuteDeleteAsync(spec);
            Console.WriteLine($"repo-delete-search: count={deleted}; db={await ReadAllAsync(options)}");
        }

        // Delete: OrderBy + Skip + Take batch limit
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Where(x => x.Category == "Books").OrderBy(x => x.Price).Skip(1).Take(2);
            var deleted = await repo.ExecuteDeleteAsync(spec);
            Console.WriteLine($"repo-delete-ordered-paged: count={deleted}; db={await ReadAllAsync(options)}");
        }

        // Delete: IgnoreQueryFilters
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.IgnoreQueryFilters().Where(x => x.IsDeleted);
            var deleted = await repo.ExecuteDeleteAsync(spec);
            Console.WriteLine($"repo-delete-ignore-query-filters: count={deleted}; db={await ReadAllAsync(options)}");
        }

        // Delete: Include + TagWith + PostProcessingAction ignored
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var postCalled = false;
            var spec = new Specification<BulkItem>();
            spec.Query
                .Where(x => x.Name == "Alpha")
                .Include(x => x.Tags)
                .TagWith("bulk-del-tag")
                .PostProcessingAction(items => { postCalled = true; return items; });

            sqlCapture.Clear();
            var deleted = await repo.ExecuteDeleteAsync(spec);
            var hasTag = sqlCapture.Commands.Any(c => c.Contains("bulk-del-tag", StringComparison.Ordinal));
            Console.WriteLine($"repo-delete-include-tag-post: count={deleted}; tagInSql={hasTag}; postCalled={postCalled}; db={await ReadAllAsync(options)}");
        }

        // Update: Where + Include + TagWith + PostProcessingAction ignored + zero tracked + zero SaveChanges
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var postCalled = false;
            var spec = new Specification<BulkItem>();
            spec.Query
                .Where(x => x.Name == "Alpha")
                .Include(x => x.Tags)
                .TagWith("bulk-upd-tag")
                .PostProcessingAction(items => { postCalled = true; return items; });

            // QueryTagEvaluator attaches the tag to the specification query. EF Core 9 emits it in executed UPDATE SQL;
            // EF Core 10.0.x drops tags during UpdateExpression SQL generation (dotnet/efcore#36908), while ExecuteDelete emits them on both.
            var tagInQuery = db.Items.WithSpecification(spec).ToQueryString().Contains("bulk-upd-tag", StringComparison.Ordinal);
            sqlCapture.Clear();
            var updated = await repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, x => x.Price + 5));
#if NET10_0_OR_GREATER
            Console.WriteLine($"repo-update-where-tag-post: count={updated}; tracked={db.ChangeTracker.Entries().Count()}; saveCalls={repo.SaveCalls}; tagInQuery={tagInQuery}; postCalled={postCalled}; db={await ReadAllAsync(options)}");
#else
            var tagInSql = sqlCapture.Commands.Any(c => c.Contains("bulk-upd-tag", StringComparison.Ordinal));
            Console.WriteLine($"repo-update-where-tag-post: count={updated}; tracked={db.ChangeTracker.Entries().Count()}; saveCalls={repo.SaveCalls}; tagInQuery={tagInQuery}; tagInSql={tagInSql}; postCalled={postCalled}; db={await ReadAllAsync(options)}");
#endif
        }

        // Update: zero matches
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Where(x => x.Name == "NoSuchItem");
            var updated = await repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, 999));
            Console.WriteLine($"repo-update-zero: count={updated}; db={await ReadAllAsync(options)}");
        }

        // Update: Search
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Search(x => x.Name, "%mm%");
            var updated = await repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, 35));
            Console.WriteLine($"repo-update-search: count={updated}; db={await ReadAllAsync(options)}");
        }

        // Update: OrderBy + Skip + Take
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Where(x => x.Category == "Books").OrderBy(x => x.Price).Skip(1).Take(2);
            var updated = await repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, x => x.Price + 100));
            Console.WriteLine($"repo-update-ordered-paged: count={updated}; db={await ReadAllAsync(options)}");
        }

        // Update: IgnoreQueryFilters
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.IgnoreQueryFilters().Where(x => x.IsDeleted);
            var updated = await repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, 55));
            Console.WriteLine($"repo-update-ignore-query-filters: count={updated}; db={await ReadAllAsync(options)}");
        }

        // Update: TFM-specific signature proof (statement-block Action<UpdateSettersBuilder<T>> on net10.0+;
        // explicit Expression<Func<SetPropertyCalls<T>, SetPropertyCalls<T>>> on net8.0/net9.0).
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Where(x => x.Name == "Alpha");
#if NET10_0_OR_GREATER
            var bumpCategory = true;
            Action<UpdateSettersBuilder<BulkItem>> setters = s =>
            {
                s.SetProperty(x => x.Price, 77);
                if (bumpCategory)
                {
                    s.SetProperty(x => x.Category, "Featured");
                }
            };
            var updated = await repo.ExecuteUpdateAsync(spec, setters);
            var cat = await db.Items.Where(x => x.Name == "Alpha").Select(x => x.Category).SingleAsync();
            Console.WriteLine($"repo-update-tfm-setter: tfm=net10+; count={updated}; category={cat}; db={await ReadAllAsync(options)}");
#else
            Expression<Func<SetPropertyCalls<BulkItem>, SetPropertyCalls<BulkItem>>> setters =
                s => s.SetProperty(x => x.Price, 77).SetProperty(x => x.Category, "Featured");
            var updated = await repo.ExecuteUpdateAsync(spec, setters);
            var cat = await db.Items.Where(x => x.Name == "Alpha").Select(x => x.Category).SingleAsync();
            Console.WriteLine($"repo-update-tfm-setter: tfm=net8-9; count={updated}; category={cat}; db={await ReadAllAsync(options)}");
#endif
        }
    }

    private static async Task RunContextFactoryAndDbSetTests(DbContextOptions<BulkContext> options)
    {
        // ContextFactory: ExecuteDeleteAsync
        await ResetAndSeedAsync(options);
        var factory = new CountingContextFactory(options);
        var factoryRepo = new BulkFactoryRepository(factory);
        var delSpec = new Specification<BulkItem>();
        delSpec.Query.Where(x => x.Name == "Beta");
        var factoryDeleted = await factoryRepo.ExecuteDeleteAsync(delSpec);
        Console.WriteLine($"factory-delete: count={factoryDeleted}; created={factory.Created}; disposed={factory.Disposed}; db={await ReadAllAsync(options)}");

        // ContextFactory: ExecuteUpdateAsync
        await ResetAndSeedAsync(options);
        factory.Reset();
        var updSpec = new Specification<BulkItem>();
        updSpec.Query.Where(x => x.Name == "Beta");
        var factoryUpdated = await factoryRepo.ExecuteUpdateAsync(updSpec, s => s.SetProperty(x => x.Price, 22));
        Console.WriteLine($"factory-update: count={factoryUpdated}; created={factory.Created}; disposed={factory.Disposed}; db={await ReadAllAsync(options)}");

        // DbSetExtensions: ExecuteDeleteAsync + ExecuteUpdateAsync
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var dbSetUpdated = await db.Items.ExecuteUpdateAsync(updSpec, s => s.SetProperty(x => x.Price, 25));
            Console.WriteLine($"dbset-update: count={dbSetUpdated}; db={await ReadAllAsync(options)}");

            var dbSetDeleted = await db.Items.ExecuteDeleteAsync(delSpec);
            Console.WriteLine($"dbset-delete: count={dbSetDeleted}; db={await ReadAllAsync(options)}");
        }

        // DbSetExtensions: EF Core built-in ExecuteDeleteAsync() and ExecuteDeleteAsync(CancellationToken.None) still bind to EF Core
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var allDeleted = await db.Items.ExecuteDeleteAsync();
            Console.WriteLine($"dbset-efcore-noarg: count={allDeleted}; db={await ReadAllAsync(options)}");
        }

        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var allDeletedCt = await db.Items.ExecuteDeleteAsync(CancellationToken.None);
            Console.WriteLine($"dbset-efcore-ct: count={allDeletedCt}; db={await ReadAllAsync(options)}");
        }
    }

    private static async Task RunAutoSaveOverrideAndTransactionTests(DbContextOptions<BulkContext> options)
    {
        // AutoSaveChanges => false + ApplySpecification override
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new DeferredProtectedRepository(db);
            var allSpec = new Specification<BulkItem>();

            var updated = await repo.ExecuteUpdateAsync(allSpec, s => s.SetProperty(x => x.Price, x => x.Price + 1));
            Console.WriteLine($"deferred-override-update: count={updated}; saveCalls={repo.SaveCalls}; db={await ReadAllAsync(options)}");

            var deleted = await repo.ExecuteDeleteAsync(allSpec);
            Console.WriteLine($"deferred-override-delete: count={deleted}; saveCalls={repo.SaveCalls}; db={await ReadAllAsync(options)}");
        }

        // Ambient transaction rollback
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new DeferredProtectedRepository(db);
            var alphaSpec = new Specification<BulkItem>();
            alphaSpec.Query.Where(x => x.Name == "Alpha");
            var betaSpec = new Specification<BulkItem>();
            betaSpec.Query.Where(x => x.Name == "Beta");

            await using var tx = await db.Database.BeginTransactionAsync();
            var updCount = await repo.ExecuteUpdateAsync(alphaSpec, s => s.SetProperty(x => x.Price, 999));
            var delCount = await repo.ExecuteDeleteAsync(betaSpec);
            await tx.RollbackAsync();

            Console.WriteLine($"transaction-rollback: upd={updCount}; del={delCount}; db={await ReadAllAsync(options)}");
        }
    }

    private static async Task RunNullGuardsTests(DbContextOptions<BulkContext> options, SqlCaptureInterceptor sqlCapture)
    {
        await ResetAndSeedAsync(options);
        var before = await ReadAllAsync(options);
        var spec = new Specification<BulkItem>();
        spec.Query.Where(x => x.Name == "Alpha");

        sqlCapture.Clear();
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var r1 = await CaptureArgNullAsync(() => repo.ExecuteDeleteAsync(null!));
            var r2 = await CaptureArgNullAsync(() => repo.ExecuteUpdateAsync(null!, s => s.SetProperty(x => x.Price, 1)));
            var r3 = await CaptureArgNullAsync(() => repo.ExecuteUpdateAsync(spec, null!));
            Console.WriteLine($"null-guards-repo: delNull={r1}; updSpecNull={r2}; updSetNull={r3}; sqlCount={sqlCapture.Commands.Count}; unchanged={before == await ReadAllAsync(options)}");
        }

        var factory = new CountingContextFactory(options);
        var factoryRepo = new BulkFactoryRepository(factory);
        sqlCapture.Clear();
        var f1 = await CaptureArgNullAsync(() => factoryRepo.ExecuteDeleteAsync(null!));
        var f2 = await CaptureArgNullAsync(() => factoryRepo.ExecuteUpdateAsync(null!, s => s.SetProperty(x => x.Price, 1)));
        var f3 = await CaptureArgNullAsync(() => factoryRepo.ExecuteUpdateAsync(spec, null!));
        Console.WriteLine($"null-guards-factory: delNull={f1}; updSpecNull={f2}; updSetNull={f3}; created={factory.Created}; sqlCount={sqlCapture.Commands.Count}; unchanged={before == await ReadAllAsync(options)}");

        sqlCapture.Clear();
        await using (var db = new BulkContext(options))
        {
            var d1 = await CaptureArgNullAsync(() => db.Items.ExecuteDeleteAsync(null!));
            var d2 = await CaptureArgNullAsync(() => db.Items.ExecuteDeleteAsync(default!));
            var d3 = await CaptureArgNullAsync(() => db.Items.ExecuteUpdateAsync(null!, s => s.SetProperty(x => x.Price, 1)));
            var d4 = await CaptureArgNullAsync(() => db.Items.ExecuteUpdateAsync(spec, null!));
            Console.WriteLine($"null-guards-dbset: delNull={d1}; delDefault={d2}; updSpecNull={d3}; updSetNull={d4}; sqlCount={sqlCapture.Commands.Count}; unchanged={before == await ReadAllAsync(options)}");
        }
    }

    private static async Task<string> CaptureArgNullAsync(Func<Task> action)
    {
        try
        {
            await action();
            return "NoException";
        }
        catch (ArgumentNullException ex)
        {
            return $"ArgumentNullException({ex.ParamName})";
        }
        catch (Exception ex)
        {
            return ex.GetType().Name;
        }
    }
}

public sealed class BulkItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public int Price { get; set; }
    public bool IsDeleted { get; set; }
    public List<BulkTag> Tags { get; set; } = [];
}

public sealed class BulkTag
{
    public int Id { get; set; }
    public string Label { get; set; } = "";
    public int BulkItemId { get; set; }
    public BulkItem BulkItem { get; set; } = null!;
}

public sealed class BulkContext : DbContext
{
    public Action? OnDisposed { get; set; }

    public BulkContext(DbContextOptions<BulkContext> options) : base(options) { }

    public DbSet<BulkItem> Items => Set<BulkItem>();
    public DbSet<BulkTag> Tags => Set<BulkTag>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BulkItem>().HasQueryFilter(x => !x.IsDeleted);
    }

    public override void Dispose()
    {
        base.Dispose();
        OnDisposed?.Invoke();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        OnDisposed?.Invoke();
    }
}

sealed class SqlCaptureInterceptor : DbCommandInterceptor
{
    public List<string> Commands { get; } = [];

    public void Clear() => Commands.Clear();

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Commands.Add(command.CommandText);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }
}

sealed class TrackingBulkRepository(BulkContext context) : RepositoryBase<BulkItem>(context)
{
    public int SaveCalls { get; private set; }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveCalls++;
        return base.SaveChangesAsync(cancellationToken);
    }
}

sealed class DeferredProtectedRepository(BulkContext context) : RepositoryBase<BulkItem>(context)
{
    public int SaveCalls { get; private set; }
    protected override bool AutoSaveChanges => false;

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveCalls++;
        return base.SaveChangesAsync(cancellationToken);
    }

    protected override IQueryable<BulkItem> ApplySpecification(ISpecification<BulkItem> specification, bool evaluateCriteriaOnly = false)
    {
        return base.ApplySpecification(specification, evaluateCriteriaOnly).Where(x => x.Category != "Protected");
    }
}

sealed class CountingContextFactory(DbContextOptions<BulkContext> options) : IDbContextFactory<BulkContext>
{
    public int Created { get; private set; }
    public int Disposed { get; private set; }

    public void Reset()
    {
        Created = 0;
        Disposed = 0;
    }

    public BulkContext CreateDbContext()
    {
        Created++;
        return new BulkContext(options) { OnDisposed = () => Disposed++ };
    }
}

sealed class BulkFactoryRepository(IDbContextFactory<BulkContext> factory)
    : ContextFactoryRepositoryBaseOfT<BulkItem, BulkContext>(factory);

// Non-breaking 10.x contract check: direct IRepositoryBase<T> implementation compiles without adding bulk methods.
sealed class HandImplementedBulkRepository : IRepositoryBase<BulkItem>
{
    public Task<BulkItem> AddAsync(BulkItem entity, CancellationToken cancellationToken = default) => Task.FromResult(entity);
    public Task<IEnumerable<BulkItem>> AddRangeAsync(IEnumerable<BulkItem> entities, CancellationToken cancellationToken = default) => Task.FromResult(entities);
    public Task<int> UpdateAsync(BulkItem entity, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task<int> UpdateRangeAsync(IEnumerable<BulkItem> entities, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task<int> DeleteAsync(BulkItem entity, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task<int> DeleteRangeAsync(IEnumerable<BulkItem> entities, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task<int> DeleteRangeAsync(ISpecification<BulkItem> specification, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task<BulkItem?> GetByIdAsync<TId>(TId id, CancellationToken cancellationToken = default) where TId : notnull => Task.FromResult<BulkItem?>(null);
    public Task<BulkItem?> FirstOrDefaultAsync(ISpecification<BulkItem> specification, CancellationToken cancellationToken = default) => Task.FromResult<BulkItem?>(null);
    public Task<TResult?> FirstOrDefaultAsync<TResult>(ISpecification<BulkItem, TResult> specification, CancellationToken cancellationToken = default) => Task.FromResult<TResult?>(default);
    public Task<BulkItem?> SingleOrDefaultAsync(ISingleResultSpecification<BulkItem> specification, CancellationToken cancellationToken = default) => Task.FromResult<BulkItem?>(null);
    public Task<TResult?> SingleOrDefaultAsync<TResult>(ISingleResultSpecification<BulkItem, TResult> specification, CancellationToken cancellationToken = default) => Task.FromResult<TResult?>(default);
    public Task<List<BulkItem>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(new List<BulkItem>());
    public Task<List<BulkItem>> ListAsync(ISpecification<BulkItem> specification, CancellationToken cancellationToken = default) => Task.FromResult(new List<BulkItem>());
    public Task<List<TResult>> ListAsync<TResult>(ISpecification<BulkItem, TResult> specification, CancellationToken cancellationToken = default) => Task.FromResult(new List<TResult>());
    public Task<int> CountAsync(ISpecification<BulkItem> specification, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task<int> CountAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task<bool> AnyAsync(ISpecification<BulkItem> specification, CancellationToken cancellationToken = default) => Task.FromResult(false);
    public Task<bool> AnyAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
    public IAsyncEnumerable<BulkItem> AsAsyncEnumerable(ISpecification<BulkItem> specification) => throw new NotImplementedException();
    public IAsyncEnumerable<TResult> AsAsyncEnumerable<TResult>(ISpecification<BulkItem, TResult> specification) => throw new NotImplementedException();
}
