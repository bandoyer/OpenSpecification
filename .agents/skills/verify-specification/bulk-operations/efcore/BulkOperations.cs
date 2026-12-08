// Self-checking driver for #73's EF Core bulk operations (ExecuteDeleteAsync and ExecuteUpdateAsync) through
// RepositoryBase<T>, ContextFactoryRepositoryBaseOfT<TEntity, TContext>, and DbSetExtensions across net10.0
// and net11.0 (UpdateSettersBuilder<T>). Covers entity criteria/paging/query filters/tags,
// projection rejection (ISpecification<T, TResult>), cross-entity specification acceptance, required-navigation Include
// join behavior, AutoSaveChanges bypass + transaction rollback, eager null guards, and IRepositoryBase<T> compatibility.
// Prints deterministic "label: result" lines and exits non-zero on any assertion mismatch.
using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Query;
using OpenSpecification;
using OpenSpecification.Paging;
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

var exitCode = 0;
try
{
    await BulkDriver.Run(options, sqlCapture);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"FAIL: {ex.Message}");
    exitCode = 1;
}
finally
{
    SqlConnection.ClearAllPools();
    await using var db = new BulkContext(options);
    await db.Database.EnsureDeletedAsync();
}

return exitCode;

static class BulkDriver
{
    private static void Check(string label, string actual, string expected)
    {
        Console.WriteLine($"{label}: {actual}");
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{label} mismatch.\n  Expected: {expected}\n  Actual:   {actual}");
        }
    }

    public static async Task Run(DbContextOptions<BulkContext> options, SqlCaptureInterceptor sqlCapture)
    {
        await RunRepositoryBaseTests(options, sqlCapture);
        await RunContextFactoryAndDbSetTests(options);
        await RunAutoSaveOverrideAndTransactionTests(options);
        await RunNullGuardsTests(options, sqlCapture);
        await RunProjectionGuardTests(options, sqlCapture);
        await RunCrossEntityAcceptanceTests(options);
        await RunRequiredNavigationIncludeJoinTests(options);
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
            new BulkItem { Name = "Archive", Category = "Books", Price = 5, IsDeleted = true, Tags = [new BulkTag { Label = "t3" }] });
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
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Where(x => x.Name == "Alpha");
            var deleted = await repo.ExecuteDeleteAsync(spec);
            Check("repo-delete-where",
                $"count={deleted}; tracked={db.ChangeTracker.Entries().Count()}; saveCalls={repo.SaveCalls}; db={await ReadAllAsync(options)}",
                "count=1; tracked=0; saveCalls=0; db=[Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]");
        }

        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Where(x => x.Name == "NoSuchItem");
            var deleted = await repo.ExecuteDeleteAsync(spec);
            Check("repo-delete-zero",
                $"count={deleted}; db={await ReadAllAsync(options)}",
                "count=0; db=[Alpha:10:act, Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]");
        }

        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Search(x => x.Name, "%mm%");
            var deleted = await repo.ExecuteDeleteAsync(spec);
            Check("repo-delete-search",
                $"count={deleted}; db={await ReadAllAsync(options)}",
                "count=1; db=[Alpha:10:act, Archive:5:del, Beta:20:act, Delta:40:act]");
        }

        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Where(x => x.Category == "Books").OrderBy(x => x.Price).Skip(1).Take(2);
            var deleted = await repo.ExecuteDeleteAsync(spec);
            Check("repo-delete-ordered-paged",
                $"count={deleted}; db={await ReadAllAsync(options)}",
                "count=2; db=[Alpha:10:act, Archive:5:del, Delta:40:act]");
        }

        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.IgnoreQueryFilters().Where(x => x.IsDeleted);
            var deleted = await repo.ExecuteDeleteAsync(spec);
            Check("repo-delete-ignore-query-filters",
                $"count={deleted}; db={await ReadAllAsync(options)}",
                "count=1; db=[Alpha:10:act, Beta:20:act, Delta:40:act, Gamma:30:act]");
        }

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
            Check("repo-delete-include-tag-post",
                $"count={deleted}; tagInSql={hasTag}; postCalled={postCalled}; db={await ReadAllAsync(options)}",
                "count=1; tagInSql=True; postCalled=False; db=[Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]");
        }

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

            // QueryTagEvaluator attaches the tag to the specification query. EF Core 10.0.x drops tags during
            // UpdateExpression SQL generation (dotnet/efcore#36908), while ExecuteDelete emits them.
            var tagInQuery = db.Items.WithSpecification(spec).ToQueryString().Contains("bulk-upd-tag", StringComparison.Ordinal);
            sqlCapture.Clear();
            var updated = await repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, x => x.Price + 5));
            Check("repo-update-where-tag-post",
                $"count={updated}; tracked={db.ChangeTracker.Entries().Count()}; saveCalls={repo.SaveCalls}; tagInQuery={tagInQuery}; postCalled={postCalled}; db={await ReadAllAsync(options)}",
                "count=1; tracked=0; saveCalls=0; tagInQuery=True; postCalled=False; db=[Alpha:15:act, Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]");
        }

        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Where(x => x.Name == "NoSuchItem");
            var updated = await repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, 999));
            Check("repo-update-zero",
                $"count={updated}; db={await ReadAllAsync(options)}",
                "count=0; db=[Alpha:10:act, Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]");
        }

        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Search(x => x.Name, "%mm%");
            var updated = await repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, 35));
            Check("repo-update-search",
                $"count={updated}; db={await ReadAllAsync(options)}",
                "count=1; db=[Alpha:10:act, Archive:5:del, Beta:20:act, Delta:40:act, Gamma:35:act]");
        }

        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Where(x => x.Category == "Books").OrderBy(x => x.Price).Skip(1).Take(2);
            var updated = await repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, x => x.Price + 100));
            Check("repo-update-ordered-paged",
                $"count={updated}; db={await ReadAllAsync(options)}",
                "count=2; db=[Alpha:10:act, Archive:5:del, Beta:120:act, Delta:40:act, Gamma:130:act]");
        }

        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.IgnoreQueryFilters().Where(x => x.IsDeleted);
            var updated = await repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, 55));
            Check("repo-update-ignore-query-filters",
                $"count={updated}; db={await ReadAllAsync(options)}",
                "count=1; db=[Alpha:10:act, Archive:55:del, Beta:20:act, Delta:40:act, Gamma:30:act]");
        }

        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var spec = new Specification<BulkItem>();
            spec.Query.Where(x => x.Name == "Alpha");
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
            Check("repo-update-tfm-setter",
                $"tfm=net10+; count={updated}; category={cat}; db={await ReadAllAsync(options)}",
                "tfm=net10+; count=1; category=Featured; db=[Alpha:77:act, Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]");
        }
    }

    private static async Task RunContextFactoryAndDbSetTests(DbContextOptions<BulkContext> options)
    {
        await ResetAndSeedAsync(options);
        var factory = new CountingContextFactory(options);
        var factoryRepo = new BulkFactoryRepository(factory);
        var delSpec = new Specification<BulkItem>();
        delSpec.Query.Where(x => x.Name == "Beta");
        var factoryDeleted = await factoryRepo.ExecuteDeleteAsync(delSpec);
        Check("factory-delete",
            $"count={factoryDeleted}; created={factory.Created}; disposed={factory.Disposed}; db={await ReadAllAsync(options)}",
            "count=1; created=1; disposed=1; db=[Alpha:10:act, Archive:5:del, Delta:40:act, Gamma:30:act]");

        await ResetAndSeedAsync(options);
        factory.Reset();
        var updSpec = new Specification<BulkItem>();
        updSpec.Query.Where(x => x.Name == "Beta");
        var factoryUpdated = await factoryRepo.ExecuteUpdateAsync(updSpec, s => s.SetProperty(x => x.Price, 22));
        Check("factory-update",
            $"count={factoryUpdated}; created={factory.Created}; disposed={factory.Disposed}; db={await ReadAllAsync(options)}",
            "count=1; created=1; disposed=1; db=[Alpha:10:act, Archive:5:del, Beta:22:act, Delta:40:act, Gamma:30:act]");

        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var dbSetUpdated = await db.Items.ExecuteUpdateAsync(updSpec, s => s.SetProperty(x => x.Price, 25));
            Check("dbset-update",
                $"count={dbSetUpdated}; db={await ReadAllAsync(options)}",
                "count=1; db=[Alpha:10:act, Archive:5:del, Beta:25:act, Delta:40:act, Gamma:30:act]");

            var dbSetDeleted = await db.Items.ExecuteDeleteAsync(delSpec);
            Check("dbset-delete",
                $"count={dbSetDeleted}; db={await ReadAllAsync(options)}",
                "count=1; db=[Alpha:10:act, Archive:5:del, Delta:40:act, Gamma:30:act]");
        }

        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var allDeleted = await db.Items.ExecuteDeleteAsync();
            Check("dbset-efcore-noarg",
                $"count={allDeleted}; db={await ReadAllAsync(options)}",
                "count=4; db=[Archive:5:del]");
        }

        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var allDeletedCt = await db.Items.ExecuteDeleteAsync(CancellationToken.None);
            Check("dbset-efcore-ct",
                $"count={allDeletedCt}; db={await ReadAllAsync(options)}",
                "count=4; db=[Archive:5:del]");
        }
    }

    private static async Task RunAutoSaveOverrideAndTransactionTests(DbContextOptions<BulkContext> options)
    {
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var repo = new DeferredProtectedRepository(db);
            var allSpec = new Specification<BulkItem>();

            var updated = await repo.ExecuteUpdateAsync(allSpec, s => s.SetProperty(x => x.Price, x => x.Price + 1));
            Check("deferred-override-update",
                $"count={updated}; saveCalls={repo.SaveCalls}; db={await ReadAllAsync(options)}",
                "count=3; saveCalls=0; db=[Alpha:11:act, Archive:5:del, Beta:21:act, Delta:40:act, Gamma:31:act]");

            var deleted = await repo.ExecuteDeleteAsync(allSpec);
            Check("deferred-override-delete",
                $"count={deleted}; saveCalls={repo.SaveCalls}; db={await ReadAllAsync(options)}",
                "count=3; saveCalls=0; db=[Archive:5:del, Delta:40:act]");
        }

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

            Check("transaction-rollback",
                $"upd={updCount}; del={delCount}; db={await ReadAllAsync(options)}",
                "upd=1; del=1; db=[Alpha:10:act, Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]");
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
            var r1 = await CaptureExceptionAsync(() => repo.ExecuteDeleteAsync(null!));
            var r2 = await CaptureExceptionAsync(() => repo.ExecuteUpdateAsync(null!, s => s.SetProperty(x => x.Price, 1)));
            var r3 = await CaptureExceptionAsync(() => repo.ExecuteUpdateAsync(spec, null!));
            Check("null-guards-repo",
                $"delNull={r1}; updSpecNull={r2}; updSetNull={r3}; sqlCount={sqlCapture.Commands.Count}; unchanged={before == await ReadAllAsync(options)}",
                "delNull=ArgumentNullException(specification); updSpecNull=ArgumentNullException(specification); updSetNull=ArgumentNullException(setPropertyCalls); sqlCount=0; unchanged=True");
        }

        var factory = new CountingContextFactory(options);
        var factoryRepo = new BulkFactoryRepository(factory);
        sqlCapture.Clear();
        var f1 = await CaptureExceptionAsync(() => factoryRepo.ExecuteDeleteAsync(null!));
        var f2 = await CaptureExceptionAsync(() => factoryRepo.ExecuteUpdateAsync(null!, s => s.SetProperty(x => x.Price, 1)));
        var f3 = await CaptureExceptionAsync(() => factoryRepo.ExecuteUpdateAsync(spec, null!));
        Check("null-guards-factory",
            $"delNull={f1}; updSpecNull={f2}; updSetNull={f3}; created={factory.Created}; sqlCount={sqlCapture.Commands.Count}; unchanged={before == await ReadAllAsync(options)}",
            "delNull=ArgumentNullException(specification); updSpecNull=ArgumentNullException(specification); updSetNull=ArgumentNullException(setPropertyCalls); created=0; sqlCount=0; unchanged=True");

        sqlCapture.Clear();
        await using (var db = new BulkContext(options))
        {
            var d1 = await CaptureExceptionAsync(() => db.Items.ExecuteDeleteAsync(null!));
            var d2 = await CaptureExceptionAsync(() => db.Items.ExecuteDeleteAsync(default!));
            var d3 = await CaptureExceptionAsync(() => db.Items.ExecuteUpdateAsync(null!, s => s.SetProperty(x => x.Price, 1)));
            var d4 = await CaptureExceptionAsync(() => db.Items.ExecuteUpdateAsync(spec, null!));
            Check("null-guards-dbset",
                $"delNull={d1}; delDefault={d2}; updSpecNull={d3}; updSetNull={d4}; sqlCount={sqlCapture.Commands.Count}; unchanged={before == await ReadAllAsync(options)}",
                "delNull=ArgumentNullException(specification); delDefault=ArgumentNullException(specification); updSpecNull=ArgumentNullException(specification); updSetNull=ArgumentNullException(setPropertyCalls); sqlCount=0; unchanged=True");
        }
    }

    private static async Task RunProjectionGuardTests(DbContextOptions<BulkContext> options, SqlCaptureInterceptor sqlCapture)
    {
        await ResetAndSeedAsync(options);
        var before = await ReadAllAsync(options);

        var groupedSpec = new Specification<BulkItem, BulkItem>();
        groupedSpec.Query.GroupBy(x => x.Id).Having(g => g.Count() > 1).Select(g => g.First());

        var resultOrderedSpec = new Specification<BulkItem, BulkItem>();
        resultOrderedSpec.Query.Select(x => x).OrderByDescending(x => x.Price).Take(1);

        var selectSpec = new Specification<BulkItem, string>();
        selectSpec.Query.Where(x => x.Name == "Alpha").Select(x => x.Name);

        var factory = new CountingContextFactory(options);
        var factoryRepo = new BulkFactoryRepository(factory);

        sqlCapture.Clear();
        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var outcomes = new List<string>();
            foreach (ISpecification<BulkItem> spec in new ISpecification<BulkItem>[] { groupedSpec, resultOrderedSpec, selectSpec })
            {
                outcomes.Add(await CaptureExceptionAsync(() => repo.ExecuteDeleteAsync(spec)));
                outcomes.Add(await CaptureExceptionAsync(() => repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, 999))));
                outcomes.Add(await CaptureExceptionAsync(() => factoryRepo.ExecuteDeleteAsync(spec)));
                outcomes.Add(await CaptureExceptionAsync(() => factoryRepo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, 999))));
                outcomes.Add(await CaptureExceptionAsync(() => db.Items.ExecuteDeleteAsync(spec)));
                outcomes.Add(await CaptureExceptionAsync(() => db.Items.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, 999))));
            }

            var allNotSupported = outcomes.All(o => o == "NotSupportedException");
            Check("projection-guards-all-apis",
                $"allNotSupported={allNotSupported}; count={outcomes.Count}; created={factory.Created}; sqlCount={sqlCapture.Commands.Count}; unchanged={before == await ReadAllAsync(options)}",
                "allNotSupported=True; count=18; created=0; sqlCount=0; unchanged=True");
        }
    }

    private static async Task RunCrossEntityAcceptanceTests(DbContextOptions<BulkContext> options)
    {
        await ResetAndSeedAsync(options);
        var spec = new CrossEntityBulkItemSpec();
        spec.Query.Where(x => x.Name == "Alpha");

        await using (var db = new BulkContext(options))
        {
            var repo = new TrackingBulkRepository(db);
            var repoUpd = await repo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, 111));
            var repoDel = await repo.ExecuteDeleteAsync(spec);
            Check("cross-entity-repo",
                $"upd={repoUpd}; del={repoDel}; db={await ReadAllAsync(options)}",
                "upd=1; del=1; db=[Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]");
        }

        await ResetAndSeedAsync(options);
        var factory = new CountingContextFactory(options);
        var factoryRepo = new BulkFactoryRepository(factory);
        var facUpd = await factoryRepo.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, 112));
        var facDel = await factoryRepo.ExecuteDeleteAsync(spec);
        Check("cross-entity-factory",
            $"upd={facUpd}; del={facDel}; created={factory.Created}; disposed={factory.Disposed}; db={await ReadAllAsync(options)}",
            "upd=1; del=1; created=2; disposed=2; db=[Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]");

        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var setUpd = await db.Items.ExecuteUpdateAsync(spec, s => s.SetProperty(x => x.Price, 113));
            var setDel = await db.Items.ExecuteDeleteAsync(spec);
            Check("cross-entity-dbset",
                $"upd={setUpd}; del={setDel}; db={await ReadAllAsync(options)}",
                "upd=1; del=1; db=[Archive:5:del, Beta:20:act, Delta:40:act, Gamma:30:act]");
        }
    }

    private static async Task RunRequiredNavigationIncludeJoinTests(DbContextOptions<BulkContext> options)
    {
        // BulkTag.BulkItem is a required navigation whose target BulkItem has HasQueryFilter(x => !x.IsDeleted).
        // Seed has 3 tags: t1 (Alpha, active), t2 (Beta, active), t3 (Archive, soft-deleted).
        // On EF Core 10+, ExecuteUpdateAsync emits no join (updates all 3) while ExecuteDeleteAsync emits an INNER JOIN
        // on filtered BulkItems (deletes only the 2 active tags, leaving t3!).
        await ResetAndSeedAsync(options);
        await using (var db = new BulkContext(options))
        {
            var tagRepo = new TrackingTagRepository(db);
            var includeSpec = new Specification<BulkTag>();
            includeSpec.Query.Where(x => x.Label.StartsWith("t")).Include(x => x.BulkItem);

            var updated = await tagRepo.ExecuteUpdateAsync(includeSpec, s => s.SetProperty(x => x.Label, x => x.Label + "!"));
            var deleted = await tagRepo.ExecuteDeleteAsync(includeSpec);
            var remaining = await db.Tags.OrderBy(x => x.Label).Select(x => x.Label).ToListAsync();

            Check("required-nav-include-join",
                $"upd={updated}; del={deleted}; remaining=[{string.Join(", ", remaining)}]",
                "upd=3; del=2; remaining=[t3!]");
        }
    }

    private static async Task<string> CaptureExceptionAsync(Func<Task> action)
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

sealed class TrackingTagRepository(BulkContext context) : RepositoryBase<BulkTag>(context);

sealed class DeferredProtectedRepository(BulkContext context) : RepositoryBase<BulkItem>(context)
{
    public int SaveCalls { get; private set; }
    protected override bool AutoSaveChanges => false;

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveCalls++;
        return base.SaveChangesAsync(cancellationToken);
    }

    protected override IQueryable<BulkItem> ApplySpecification(ISpecification<BulkItem> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
    {
        return base.ApplySpecification(specification, stage).Where(x => x.Category != "Protected");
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

// Valid entity specification for BulkItem that also implements a projection interface for a different entity type.
sealed class CrossEntityBulkItemSpec : Specification<BulkItem>, ISpecification<BulkTag, string?>
{
    public Expression<Func<BulkTag, string?>>? Selector => x => x.Label;
    public Expression<Func<BulkTag, IEnumerable<string?>>>? SelectorMany => null;
    Func<IEnumerable<string?>, IEnumerable<string?>>? ISpecification<BulkTag, string?>.PostProcessingAction => null;
    IEnumerable<string?> ISpecification<BulkTag, string?>.Evaluate(IEnumerable<BulkTag> entities) => entities.Select(x => x.Label);
    IEnumerable<WhereExpressionInfo<BulkTag>> ISpecification<BulkTag>.WhereExpressions => [];
    IEnumerable<OrderExpressionInfo<BulkTag>> ISpecification<BulkTag>.OrderExpressions => [];
    IEnumerable<IncludeExpressionInfo<BulkTag>> ISpecification<BulkTag>.IncludeExpressions => [];
    IEnumerable<SearchExpressionInfo<BulkTag>> ISpecification<BulkTag>.SearchCriterias => [];
    Func<IEnumerable<BulkTag>, IEnumerable<BulkTag>>? ISpecification<BulkTag>.PostProcessingAction => null;
    IEnumerable<BulkTag> ISpecification<BulkTag>.Evaluate(IEnumerable<BulkTag> entities) => entities;
    bool ISpecification<BulkTag>.IsSatisfiedBy(BulkTag entity) => true;
    PagedResult<BulkTag> ISpecification<BulkTag>.EvaluatePaged(IEnumerable<BulkTag> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<BulkTag> ISpecification<BulkTag>.EvaluatePaged(IEnumerable<BulkTag> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    public IEnumerable<OrderExpressionInfo<string?>> ResultOrderExpressions => [];
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    PagedResult<string?> ISpecification<BulkTag, string?>.EvaluatePaged(IEnumerable<BulkTag> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<string?> ISpecification<BulkTag, string?>.EvaluatePaged(IEnumerable<BulkTag> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

// A direct IRepositoryBase<T> implementation: since #84 it adds ExecuteDeleteAsync (and the new IReadRepositoryBase<T>
// members); ExecuteUpdateAsync stays off the interface.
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
    public Task<BulkItem?> SingleOrDefaultAsync(ISpecification<BulkItem> specification, CancellationToken cancellationToken = default) => Task.FromResult<BulkItem?>(null);
    public Task<TResult?> SingleOrDefaultAsync<TResult>(ISpecification<BulkItem, TResult> specification, CancellationToken cancellationToken = default) => Task.FromResult<TResult?>(default);
    public Task<List<BulkItem>> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(new List<BulkItem>());
    public Task<List<BulkItem>> ListAsync(ISpecification<BulkItem> specification, CancellationToken cancellationToken = default) => Task.FromResult(new List<BulkItem>());
    public Task<List<TResult>> ListAsync<TResult>(ISpecification<BulkItem, TResult> specification, CancellationToken cancellationToken = default) => Task.FromResult(new List<TResult>());
    public Task<int> CountAsync(ISpecification<BulkItem> specification, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task<int> CountAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task<bool> AnyAsync(ISpecification<BulkItem> specification, CancellationToken cancellationToken = default) => Task.FromResult(false);
    public Task<bool> AnyAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
    public IAsyncEnumerable<BulkItem> AsAsyncEnumerable(ISpecification<BulkItem> specification) => throw new NotImplementedException();
    public IAsyncEnumerable<TResult> AsAsyncEnumerable<TResult>(ISpecification<BulkItem, TResult> specification) => throw new NotImplementedException();
    public Task<int> CountAsync<TResult>(ISpecification<BulkItem, TResult> specification, CancellationToken cancellationToken = default) => Task.FromResult(0);
    public Task<bool> AnyAsync<TResult>(ISpecification<BulkItem, TResult> specification, CancellationToken cancellationToken = default) => Task.FromResult(false);
    public Task<PagedResult<BulkItem>> PagedListAsync(ISpecification<BulkItem> specification, IPagingFilter filter, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<PagedResult<TResult>> PagedListAsync<TResult>(ISpecification<BulkItem, TResult> specification, IPagingFilter filter, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<int> ExecuteDeleteAsync(ISpecification<BulkItem> specification, CancellationToken cancellationToken = default) => Task.FromResult(0);
}
