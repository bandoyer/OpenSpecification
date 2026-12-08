// Self-checking EF Core + In-Memory verification driver for #129:
// - Fail-fast NotSupportedException (0 SQL, 0 factory contexts, 0 enumerations) when PostProcessingAction is used on
//   unsupported execution paths or entity-level PostProcessingAction is used on EF Core projection list methods /
//   in-memory GroupBy Evaluate.
// - Preserved PostProcessingAction on supported list paths, WithSpecification, GetQuery, and IsSatisfiedBy.
// - Eager ArgumentNullException precedence on guarded query, paging, bulk, and update methods.
// - Tracked (minimal SQL, unchanged 0-SQL, AutoDetectChangesEnabled=false, Added preservation) and detached root-only
//   UpdateAsync / UpdateRangeAsync across RepositoryBase<T> and ContextFactoryRepositoryBaseOfT<TEntity, TContext>.
using System.Collections;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User ID=sa;Password=P@ssword1;TrustServerCertificate=True;Encrypt=False;";
var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString)
{
    InitialCatalog = "VerifySpecificationPostProcessingUpdateEFCore",
};

var sqlCapture = new SqlCaptureInterceptor();
var options = new DbContextOptionsBuilder<PostUpdateContext>()
    .UseSqlServer(builder.ConnectionString)
    .AddInterceptors(sqlCapture)
    .Options;

var failures = new List<string>();

await using (var setup = new PostUpdateContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
}

try
{
    await VerifyUnsupportedPostProcessingAsync();
    await VerifyEntityPostProcessingOnProjectionsAsync();
    await VerifySupportedPostProcessingAsync();
    await VerifyNullPrecedenceAsync();
    await VerifyTrackedUpdatesAsync();
    await VerifyDetachedUpdatesAsync();
}
finally
{
    await using var teardown = new PostUpdateContext(options);
    await teardown.Database.EnsureDeletedAsync();
}

if (failures.Count > 0)
{
    Console.Error.WriteLine($"FAILURES ({failures.Count}):");
    foreach (var f in failures)
    {
        Console.Error.WriteLine($"  - {f}");
    }
    return 1;
}

Console.WriteLine("ALL CHECKS PASSED");
return 0;

void Check(string label, string actual, string expected)
{
    Console.WriteLine($"{label}: {actual}");
    if (!string.Equals(actual, expected, StringComparison.Ordinal))
    {
        failures.Add($"{label}: expected '{expected}', got '{actual}'");
    }
}

void CheckCondition(string label, bool condition, string detail)
{
    Console.WriteLine($"{label}: {(condition ? "ok" : "FAIL")} ({detail})");
    if (!condition)
    {
        failures.Add($"{label}: {detail}");
    }
}

async Task ResetAndSeedAsync()
{
    await using var db = new PostUpdateContext(options);
    db.Stores.RemoveRange(db.Stores);
    db.Companies.RemoveRange(db.Companies);
    db.Regions.RemoveRange(db.Regions);
    await db.SaveChangesAsync();

    var north = new Region { Name = "North", Code = "N1" };
    var south = new Region { Name = "South", Code = "S1" };
    db.Regions.AddRange(north, south);
    await db.SaveChangesAsync();

    var acme = new Company
    {
        Name = "Acme",
        Tagline = "Widgets",
        RegionId = north.Id,
        Stores = [new Store { Name = "Acme-1" }, new Store { Name = "Acme-2" }],
    };
    var globex = new Company
    {
        Name = "Globex",
        Tagline = "Global",
        RegionId = south.Id,
        Stores = [new Store { Name = "Globex-1" }],
    };
    db.Companies.AddRange(acme, globex);
    await db.SaveChangesAsync();
}

static bool IsActionablePostProcessingMessage(string message, string specTypeName)
{
    return message.Contains(specTypeName, StringComparison.Ordinal)
        && message.Contains("PostProcessingAction", StringComparison.Ordinal)
        && (message.Contains("ListAsync", StringComparison.Ordinal)
            || message.Contains("Evaluate", StringComparison.Ordinal));
}

async Task VerifyNotSupportedAsync(
    string label,
    string expectedSpecType,
    Func<Task> action,
    CountingContextFactory? factory = null)
{
    sqlCapture.Clear();
    var beforeFactory = factory?.CreatedCount ?? 0;
    try
    {
        await action();
        CheckCondition(label, false, "did not throw NotSupportedException");
    }
    catch (NotSupportedException ex)
    {
        var sqlCount = sqlCapture.Commands.Count;
        var factoryCreated = (factory?.CreatedCount ?? 0) - beforeFactory;
        var msgOk = IsActionablePostProcessingMessage(ex.Message, expectedSpecType);
        CheckCondition(
            label,
            msgOk && sqlCount == 0 && factoryCreated == 0,
            $"msgOk={msgOk}, sql={sqlCount}, contexts={factoryCreated}, msg={ex.Message}");
    }
    catch (Exception ex)
    {
        CheckCondition(label, false, $"threw {ex.GetType().Name}: {ex.Message}");
    }
}

void VerifySyncNotSupported(
    string label,
    string expectedSpecType,
    Action action,
    CountingContextFactory? factory = null,
    CountingEnumerable<Company>? source = null)
{
    sqlCapture.Clear();
    var beforeFactory = factory?.CreatedCount ?? 0;
    var beforeEnum = source?.EnumerationCount ?? 0;
    try
    {
        action();
        CheckCondition(label, false, "did not throw NotSupportedException");
    }
    catch (NotSupportedException ex)
    {
        var sqlCount = sqlCapture.Commands.Count;
        var factoryCreated = (factory?.CreatedCount ?? 0) - beforeFactory;
        var enumCount = (source?.EnumerationCount ?? 0) - beforeEnum;
        var msgOk = IsActionablePostProcessingMessage(ex.Message, expectedSpecType);
        CheckCondition(
            label,
            msgOk && sqlCount == 0 && factoryCreated == 0 && enumCount == 0,
            $"msgOk={msgOk}, sql={sqlCount}, contexts={factoryCreated}, enums={enumCount}, msg={ex.Message}");
    }
    catch (Exception ex)
    {
        CheckCondition(label, false, $"threw {ex.GetType().Name}: {ex.Message}");
    }
}

async Task VerifyUnsupportedPostProcessingAsync()
{
    await ResetAndSeedAsync();

    var entitySpec = new NamedEntityPostSpec();
    var projSpec = new NamedProjectionPostSpec();
    var entityOnProjSpec = new NamedEntityOnProjectionSpec();
    var customUpcastSpec = new CustomUpcastProjectionPostSpec();
    var hybridUpcastSpec = new HybridCustomProjectionPostSpec();
    var filter = new PagingFilter { Page = 1, PageSize = 10 };

    await using var db = new PostUpdateContext(options);
    var repo = new CompanyRepository(db);
    var factory = new CountingContextFactory(options);
    var factoryRepo = new FactoryCompanyRepository(factory);

    // RepositoryBase<T>
    await VerifyNotSupportedAsync("repo-first-entity", nameof(NamedEntityPostSpec), () => repo.FirstOrDefaultAsync(entitySpec));
    await VerifyNotSupportedAsync("repo-first-proj", nameof(NamedProjectionPostSpec), () => repo.FirstOrDefaultAsync(projSpec));
    await VerifyNotSupportedAsync("repo-first-entity-on-proj", nameof(NamedEntityOnProjectionSpec), () => repo.FirstOrDefaultAsync(entityOnProjSpec));
    await VerifyNotSupportedAsync("repo-single-entity", nameof(NamedEntityPostSpec), () => repo.SingleOrDefaultAsync(entitySpec));
    await VerifyNotSupportedAsync("repo-single-proj", nameof(NamedProjectionPostSpec), () => repo.SingleOrDefaultAsync(projSpec));
    await VerifyNotSupportedAsync("repo-single-entity-on-proj", nameof(NamedEntityOnProjectionSpec), () => repo.SingleOrDefaultAsync(entityOnProjSpec));
    await VerifyNotSupportedAsync("repo-count-entity", nameof(NamedEntityPostSpec), () => repo.CountAsync(entitySpec));
    await VerifyNotSupportedAsync("repo-count-upcast-proj", nameof(NamedProjectionPostSpec), () => repo.CountAsync((ISpecification<Company>)projSpec));
    await VerifyNotSupportedAsync("repo-count-custom-upcast", nameof(CustomUpcastProjectionPostSpec), () => repo.CountAsync((ISpecification<Company>)customUpcastSpec));
    await VerifyNotSupportedAsync("repo-count-hybrid-upcast", nameof(HybridCustomProjectionPostSpec), () => repo.CountAsync((ISpecification<Company>)hybridUpcastSpec));
    await VerifyNotSupportedAsync("repo-any-entity", nameof(NamedEntityPostSpec), () => repo.AnyAsync(entitySpec));
    await VerifyNotSupportedAsync("repo-any-upcast-proj", nameof(NamedProjectionPostSpec), () => repo.AnyAsync((ISpecification<Company>)projSpec));
    await VerifyNotSupportedAsync("repo-any-custom-upcast", nameof(CustomUpcastProjectionPostSpec), () => repo.AnyAsync((ISpecification<Company>)customUpcastSpec));
    await VerifyNotSupportedAsync("repo-any-hybrid-upcast", nameof(HybridCustomProjectionPostSpec), () => repo.AnyAsync((ISpecification<Company>)hybridUpcastSpec));
    VerifySyncNotSupported("repo-stream-entity", nameof(NamedEntityPostSpec), () => _ = repo.AsAsyncEnumerable(entitySpec));
    VerifySyncNotSupported("repo-stream-proj", nameof(NamedProjectionPostSpec), () => _ = repo.AsAsyncEnumerable(projSpec));
    VerifySyncNotSupported("repo-stream-entity-on-proj", nameof(NamedEntityOnProjectionSpec), () => _ = repo.AsAsyncEnumerable(entityOnProjSpec));
    await VerifyNotSupportedAsync("repo-paged-entity", nameof(NamedEntityPostSpec), () => repo.PagedListAsync(entitySpec, filter));
    await VerifyNotSupportedAsync("repo-paged-proj", nameof(NamedProjectionPostSpec), () => repo.PagedListAsync(projSpec, filter));
    await VerifyNotSupportedAsync("repo-paged-entity-on-proj", nameof(NamedEntityOnProjectionSpec), () => repo.PagedListAsync(entityOnProjSpec, filter));
    await VerifyNotSupportedAsync("repo-paged-upcast", nameof(NamedProjectionPostSpec), () => repo.PagedListAsync((ISpecification<Company>)projSpec, filter));
    await VerifyNotSupportedAsync("repo-exec-delete-entity", nameof(NamedEntityPostSpec), () => repo.ExecuteDeleteAsync(entitySpec));
    await VerifyNotSupportedAsync("repo-exec-update-entity", nameof(NamedEntityPostSpec), () => repo.ExecuteUpdateAsync(entitySpec, s => s.SetProperty(x => x.Tagline, "X")));
    await VerifyNotSupportedAsync("repo-delete-range-entity", nameof(NamedEntityPostSpec), () => repo.DeleteRangeAsync(entitySpec));
    await VerifyNotSupportedAsync("repo-delete-range-upcast", nameof(NamedProjectionPostSpec), () => repo.DeleteRangeAsync((ISpecification<Company>)projSpec));
    await VerifyNotSupportedAsync("repo-delete-range-custom", nameof(CustomUpcastProjectionPostSpec), () => repo.DeleteRangeAsync((ISpecification<Company>)customUpcastSpec));
    await VerifyNotSupportedAsync("repo-delete-range-hybrid", nameof(HybridCustomProjectionPostSpec), () => repo.DeleteRangeAsync((ISpecification<Company>)hybridUpcastSpec));

    // ContextFactoryRepositoryBaseOfT
    await VerifyNotSupportedAsync("factory-first-entity", nameof(NamedEntityPostSpec), () => factoryRepo.FirstOrDefaultAsync(entitySpec), factory);
    await VerifyNotSupportedAsync("factory-first-proj", nameof(NamedProjectionPostSpec), () => factoryRepo.FirstOrDefaultAsync(projSpec), factory);
    await VerifyNotSupportedAsync("factory-single-entity", nameof(NamedEntityPostSpec), () => factoryRepo.SingleOrDefaultAsync(entitySpec), factory);
    await VerifyNotSupportedAsync("factory-single-proj", nameof(NamedProjectionPostSpec), () => factoryRepo.SingleOrDefaultAsync(projSpec), factory);
    await VerifyNotSupportedAsync("factory-count-entity", nameof(NamedEntityPostSpec), () => factoryRepo.CountAsync(entitySpec), factory);
    await VerifyNotSupportedAsync("factory-count-custom-upcast", nameof(CustomUpcastProjectionPostSpec), () => factoryRepo.CountAsync((ISpecification<Company>)customUpcastSpec), factory);
    await VerifyNotSupportedAsync("factory-count-hybrid-upcast", nameof(HybridCustomProjectionPostSpec), () => factoryRepo.CountAsync((ISpecification<Company>)hybridUpcastSpec), factory);
    await VerifyNotSupportedAsync("factory-any-entity", nameof(NamedEntityPostSpec), () => factoryRepo.AnyAsync(entitySpec), factory);
    await VerifyNotSupportedAsync("factory-any-custom-upcast", nameof(CustomUpcastProjectionPostSpec), () => factoryRepo.AnyAsync((ISpecification<Company>)customUpcastSpec), factory);
    await VerifyNotSupportedAsync("factory-any-hybrid-upcast", nameof(HybridCustomProjectionPostSpec), () => factoryRepo.AnyAsync((ISpecification<Company>)hybridUpcastSpec), factory);
    VerifySyncNotSupported("factory-stream-entity-eager", nameof(NamedEntityPostSpec), () => _ = factoryRepo.AsAsyncEnumerable(entitySpec), factory);
    VerifySyncNotSupported("factory-stream-proj-eager", nameof(NamedProjectionPostSpec), () => _ = factoryRepo.AsAsyncEnumerable(projSpec), factory);
    VerifySyncNotSupported("factory-stream-entity-on-proj-eager", nameof(NamedEntityOnProjectionSpec), () => _ = factoryRepo.AsAsyncEnumerable(entityOnProjSpec), factory);
    await VerifyNotSupportedAsync("factory-paged-entity", nameof(NamedEntityPostSpec), () => factoryRepo.PagedListAsync(entitySpec, filter), factory);
    await VerifyNotSupportedAsync("factory-paged-proj", nameof(NamedProjectionPostSpec), () => factoryRepo.PagedListAsync(projSpec, filter), factory);
    await VerifyNotSupportedAsync("factory-exec-delete-entity", nameof(NamedEntityPostSpec), () => factoryRepo.ExecuteDeleteAsync(entitySpec), factory);
    await VerifyNotSupportedAsync("factory-exec-update-entity", nameof(NamedEntityPostSpec), () => factoryRepo.ExecuteUpdateAsync(entitySpec, s => s.SetProperty(x => x.Tagline, "X")), factory);
    await VerifyNotSupportedAsync("factory-delete-range-entity", nameof(NamedEntityPostSpec), () => factoryRepo.DeleteRangeAsync(entitySpec), factory);
    await VerifyNotSupportedAsync("factory-delete-range-custom", nameof(CustomUpcastProjectionPostSpec), () => factoryRepo.DeleteRangeAsync((ISpecification<Company>)customUpcastSpec), factory);
    await VerifyNotSupportedAsync("factory-delete-range-hybrid", nameof(HybridCustomProjectionPostSpec), () => factoryRepo.DeleteRangeAsync((ISpecification<Company>)hybridUpcastSpec), factory);

    // DbSetExtensions
    await VerifyNotSupportedAsync("dbset-first-entity", nameof(NamedEntityPostSpec), () => db.Companies.FirstOrDefaultAsync(entitySpec));
    await VerifyNotSupportedAsync("dbset-first-proj", nameof(NamedProjectionPostSpec), () => db.Companies.FirstOrDefaultAsync(projSpec));
    await VerifyNotSupportedAsync("dbset-single-entity", nameof(NamedEntityPostSpec), () => db.Companies.SingleOrDefaultAsync(entitySpec));
    await VerifyNotSupportedAsync("dbset-single-proj", nameof(NamedProjectionPostSpec), () => db.Companies.SingleOrDefaultAsync(projSpec));
    await VerifyNotSupportedAsync("dbset-count-entity", nameof(NamedEntityPostSpec), () => db.Companies.CountAsync(entitySpec));
    await VerifyNotSupportedAsync("dbset-count-custom-upcast", nameof(CustomUpcastProjectionPostSpec), () => db.Companies.CountAsync((ISpecification<Company>)customUpcastSpec));
    await VerifyNotSupportedAsync("dbset-count-hybrid-upcast", nameof(HybridCustomProjectionPostSpec), () => db.Companies.CountAsync((ISpecification<Company>)hybridUpcastSpec));
    await VerifyNotSupportedAsync("dbset-any-entity", nameof(NamedEntityPostSpec), () => db.Companies.AnyAsync(entitySpec));
    await VerifyNotSupportedAsync("dbset-any-custom-upcast", nameof(CustomUpcastProjectionPostSpec), () => db.Companies.AnyAsync((ISpecification<Company>)customUpcastSpec));
    await VerifyNotSupportedAsync("dbset-any-hybrid-upcast", nameof(HybridCustomProjectionPostSpec), () => db.Companies.AnyAsync((ISpecification<Company>)hybridUpcastSpec));
    VerifySyncNotSupported("dbset-stream-entity", nameof(NamedEntityPostSpec), () => _ = db.Companies.AsAsyncEnumerable(entitySpec));
    VerifySyncNotSupported("dbset-stream-proj", nameof(NamedProjectionPostSpec), () => _ = db.Companies.AsAsyncEnumerable(projSpec));
    await VerifyNotSupportedAsync("dbset-paged-entity", nameof(NamedEntityPostSpec), () => db.Companies.ToPagedListAsync(entitySpec, filter));
    await VerifyNotSupportedAsync("dbset-paged-proj", nameof(NamedProjectionPostSpec), () => db.Companies.ToPagedListAsync(projSpec, filter));
    await VerifyNotSupportedAsync("dbset-exec-delete-entity", nameof(NamedEntityPostSpec), () => db.Companies.ExecuteDeleteAsync(entitySpec));
    await VerifyNotSupportedAsync("dbset-exec-update-entity", nameof(NamedEntityPostSpec), () => db.Companies.ExecuteUpdateAsync(entitySpec, s => s.SetProperty(x => x.Tagline, "X")));

    // In-Memory EvaluatePaged (0 enumerations)
    var mem = new CountingEnumerable<Company>([new Company { Id = 1, Name = "Acme", Tagline = "W" }]);
    VerifySyncNotSupported("inmem-evalpaged-entity", nameof(NamedEntityPostSpec), () => _ = entitySpec.EvaluatePaged(mem, filter), source: mem);
    VerifySyncNotSupported("inmem-evalpaged-proj", nameof(NamedProjectionPostSpec), () => _ = projSpec.EvaluatePaged(mem, filter), source: mem);
    VerifySyncNotSupported("inmem-evalpaged-entity-on-proj", nameof(NamedEntityOnProjectionSpec), () => _ = entityOnProjSpec.EvaluatePaged(mem, filter), source: mem);
    VerifySyncNotSupported("inmem-evalpaged-custom-upcast", nameof(CustomUpcastProjectionPostSpec), () => _ = InMemorySpecificationEvaluator.Default.EvaluatePaged(mem, (ISpecification<Company>)customUpcastSpec, filter), source: mem);
    VerifySyncNotSupported("inmem-evalpaged-hybrid-upcast", nameof(HybridCustomProjectionPostSpec), () => _ = hybridUpcastSpec.EvaluatePaged(mem, filter), source: mem);

    // Verify 0 DB mutations occurred
    var remaining = await db.Companies.AsNoTracking().OrderBy(c => c.Name).Select(c => $"{c.Name}:{c.Tagline}").ToListAsync();
    Check("unsupported-db-unchanged", string.Join(",", remaining), "Acme:Widgets,Globex:Global");
}

async Task VerifyEntityPostProcessingOnProjectionsAsync()
{
    var baseSpec = new NamedEntityPostSpec();
    var plainProj = new Specification<Company, string>();
    plainProj.Query.Select(c => c.Name);
    var combined = baseSpec.WithProjectionOf(plainProj);
    var entityOnProj = new NamedEntityOnProjectionSpec();
    var groupByEntityPost = new NamedGroupByEntityPostSpec();

    await using var db = new PostUpdateContext(options);
    var repo = new CompanyRepository(db);
    var factory = new CountingContextFactory(options);
    var factoryRepo = new FactoryCompanyRepository(factory);

    await VerifyNotSupportedAsync("repo-list-proj-with-entity-post", nameof(NamedEntityOnProjectionSpec), () => repo.ListAsync(entityOnProj));
    await VerifyNotSupportedAsync("repo-list-withprojectionof-entity-post", "Specification", () => repo.ListAsync(combined));
    await VerifyNotSupportedAsync("factory-list-proj-with-entity-post", nameof(NamedEntityOnProjectionSpec), () => factoryRepo.ListAsync(entityOnProj), factory);
    await VerifyNotSupportedAsync("dbset-tolist-proj-with-entity-post", nameof(NamedEntityOnProjectionSpec), () => db.Companies.ToListAsync(entityOnProj));
    await VerifyNotSupportedAsync("dbset-toenum-proj-with-entity-post", nameof(NamedEntityOnProjectionSpec), () => db.Companies.ToEnumerableAsync(entityOnProj));

    var mem = new CountingEnumerable<Company>([new Company { Id = 1, Name = "Acme", Tagline = "W", RegionId = 1 }]);
    VerifySyncNotSupported("inmem-groupby-entity-post", nameof(NamedGroupByEntityPostSpec), () => _ = groupByEntityPost.Evaluate(mem), source: mem);
}

async Task VerifySupportedPostProcessingAsync()
{
    await using var db = new PostUpdateContext(options);
    var repo = new CompanyRepository(db);
    var factory = new CountingContextFactory(options);
    var factoryRepo = new FactoryCompanyRepository(factory);

    var entitySpec = new NamedEntityPostSpec();
    var projSpec = new NamedProjectionPostSpec();
    var groupProjSpec = new NamedGroupByProjectionPostSpec();

    var r1 = (await repo.ListAsync(entitySpec)).Select(c => c.Name);
    var r2 = await repo.ListAsync(projSpec);
    var r3 = await factoryRepo.ListAsync(projSpec);
    var r4 = (await db.Companies.ToListAsync(entitySpec)).Select(c => c.Name);
    var r5 = await db.Companies.ToEnumerableAsync(projSpec);
    var r6 = await repo.ListAsync(groupProjSpec);
    var r7 = await db.Companies.WithSpecification(entitySpec).OrderBy(c => c.Name).Select(c => c.Name).ToListAsync();
    var r8 = await SpecificationEvaluator.Default.GetQuery(db.Companies, entitySpec).OrderBy(c => c.Name).Select(c => c.Name).ToListAsync();

    Check("supported-repo-list-entity", string.Join(",", r1), "Globex,Acme");
    Check("supported-repo-list-proj", string.Join(",", r2), "*Globex,*Acme");
    Check("supported-factory-list-proj", string.Join(",", r3), "*Globex,*Acme");
    Check("supported-dbset-tolist-entity", string.Join(",", r4), "Globex,Acme");
    Check("supported-dbset-toenum-proj", string.Join(",", r5), "*Globex,*Acme");
    Check("supported-repo-list-groupby-proj", string.Join(",", r6), "G:1,G:1");
    Check("supported-withspec", string.Join(",", r7), "Acme,Globex");
    Check("supported-getquery", string.Join(",", r8), "Acme,Globex");

    var companies = new[]
    {
        new Company { Id = 1, Name = "Acme", Tagline = "W", RegionId = 1 },
        new Company { Id = 2, Name = "Globex", Tagline = "G", RegionId = 2 },
    };
    var dualSpec = new NamedEntityAndProjectionPostSpec();
    Check("supported-inmem-entity", string.Join(",", entitySpec.Evaluate(companies).Select(c => c.Name)), "Globex,Acme");
    Check("supported-inmem-proj", string.Join(",", projSpec.Evaluate(companies)), "*Globex,*Acme");
    Check("supported-inmem-dual", string.Join(",", dualSpec.Evaluate(companies)), "[Globex],[Acme]");
    Check("supported-inmem-groupby", string.Join(",", groupProjSpec.Evaluate(companies)), "G:1,G:1");
    Check("supported-issatisfiedby", entitySpec.IsSatisfiedBy(companies[0]).ToString(), "True");
}

async Task VerifyNullPrecedenceAsync()
{
    await ResetAndSeedAsync();
    await using var db = new PostUpdateContext(options);
    var repo = new CompanyRepository(db);
    var factory = new CountingContextFactory(options);
    var factoryRepo = new FactoryCompanyRepository(factory);
    var filter = new PagingFilter { Page = 1, PageSize = 10 };

    async Task ExpectNullAsync(string label, Func<Task> action)
    {
        sqlCapture.Clear();
        var beforeFactory = factory.CreatedCount;
        try
        {
            await action();
            CheckCondition(label, false, "did not throw ArgumentNullException");
        }
        catch (ArgumentNullException)
        {
            CheckCondition(
                label,
                sqlCapture.Commands.Count == 0 && factory.CreatedCount == beforeFactory,
                $"sql={sqlCapture.Commands.Count}, contexts={factory.CreatedCount - beforeFactory}");
        }
        catch (Exception ex)
        {
            CheckCondition(label, false, $"threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    await ExpectNullAsync("null-repo-first", () => repo.FirstOrDefaultAsync((ISpecification<Company>)null!));
    await ExpectNullAsync("null-factory-count", () => factoryRepo.CountAsync((ISpecification<Company>)null!));
    await ExpectNullAsync("null-factory-paged", () => factoryRepo.PagedListAsync((ISpecification<Company>)null!, filter));
    await ExpectNullAsync("null-factory-update", () => factoryRepo.UpdateAsync(null!));
    await ExpectNullAsync("null-factory-updaterange", () => factoryRepo.UpdateRangeAsync(null!));
    await ExpectNullAsync("null-repo-update", () => repo.UpdateAsync(null!));
    await ExpectNullAsync("null-repo-updaterange", () => repo.UpdateRangeAsync(null!));

    // Null element after a valid detached entity: must not partially write or track the valid entity
    var validDetached = await db.Companies.AsNoTracking().OrderBy(c => c.Name).FirstAsync();
    validDetached.Name = "ShouldNotPartialWrite";
    await ExpectNullAsync("null-repo-updaterange-element", () => repo.UpdateRangeAsync([validDetached, null!]));
    await ExpectNullAsync("null-factory-updaterange-element", () => factoryRepo.UpdateRangeAsync([validDetached, null!]));

    // Eager null check on factory AsAsyncEnumerable
    try
    {
        _ = factoryRepo.AsAsyncEnumerable((ISpecification<Company>)null!);
        CheckCondition("null-factory-stream-eager", false, "did not throw ArgumentNullException");
    }
    catch (ArgumentNullException)
    {
        CheckCondition("null-factory-stream-eager", factory.CreatedCount == 0, $"contexts={factory.CreatedCount}");
    }

    var trackedCount = db.ChangeTracker.Entries().Count();
    var names = await db.Companies.AsNoTracking().OrderBy(c => c.Name).Select(c => c.Name).ToListAsync();
    Check("null-precedence-state-clean", $"tracked={trackedCount}; names={string.Join(",", names)}", "tracked=0; names=Acme,Globex");
}

async Task VerifyTrackedUpdatesAsync()
{
    await ResetAndSeedAsync();

    // (a) Single tracked entity with loaded reference + collection navigations: minimal SQL UPDATE
    await using (var db = new PostUpdateContext(options))
    {
        var repo = new CompanyRepository(db);
        var acme = await db.Companies.Include(c => c.Region).Include(c => c.Stores).SingleAsync(c => c.Name == "Acme");
        acme.Name = "Acme-Tracked";

        sqlCapture.Clear();
        var written = await repo.UpdateAsync(acme);
        var updateSqls = sqlCapture.Commands.Where(c => c.Contains("UPDATE ", StringComparison.OrdinalIgnoreCase)).ToList();
        var onlyNameUpdated = updateSqls.Count == 1
            && updateSqls[0].Contains("[Companies]", StringComparison.OrdinalIgnoreCase)
            && updateSqls[0].Contains("[Name]", StringComparison.OrdinalIgnoreCase)
            && !updateSqls[0].Contains("[Tagline]", StringComparison.OrdinalIgnoreCase)
            && !updateSqls[0].Contains("[Regions]", StringComparison.OrdinalIgnoreCase)
            && !updateSqls[0].Contains("[Stores]", StringComparison.OrdinalIgnoreCase);
        CheckCondition("tracked-single-minimal-sql", written == 1 && onlyNameUpdated, $"written={written}, updates={updateSqls.Count}");

        // (b) Unchanged tracked entity sends 0 SQL and returns 0
        sqlCapture.Clear();
        var noop = await repo.UpdateAsync(acme);
        CheckCondition("tracked-unchanged-zero-sql", noop == 0 && sqlCapture.Commands.Count == 0, $"written={noop}, sql={sqlCapture.Commands.Count}");

        // (c) AutoDetectChangesEnabled = false still detects mutated property on tracked entity
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        acme.Name = "Acme-ManualDetect";
        sqlCapture.Clear();
        var manualWritten = await repo.UpdateAsync(acme);
        var manualSql = sqlCapture.Commands.Where(c => c.Contains("UPDATE ", StringComparison.OrdinalIgnoreCase)).ToList();
        var manualMinimal = manualSql.Count == 1
            && manualSql[0].Contains("[Name]", StringComparison.OrdinalIgnoreCase)
            && !manualSql[0].Contains("[Tagline]", StringComparison.OrdinalIgnoreCase);
        CheckCondition("tracked-autodetect-false", manualWritten == 1 && manualMinimal, $"written={manualWritten}, updates={manualSql.Count}");
        db.ChangeTracker.AutoDetectChangesEnabled = true;
    }

    // Tracked UpdateRangeAsync
    await using (var db = new PostUpdateContext(options))
    {
        var repo = new CompanyRepository(db);
        var companies = await db.Companies.Include(c => c.Region).Include(c => c.Stores).OrderBy(c => c.Id).ToListAsync();
        companies[0].Name = "Acme-Range";
        companies[1].Name = "Globex-Range";

        sqlCapture.Clear();
        var written = await repo.UpdateRangeAsync(companies);
        var updateSqls = sqlCapture.Commands.Where(c => c.Contains("UPDATE ", StringComparison.OrdinalIgnoreCase)).ToList();
        var minimalRange = updateSqls.Count > 0
            && updateSqls.All(s => !s.Contains("[Tagline]", StringComparison.OrdinalIgnoreCase)
                && !s.Contains("[Regions]", StringComparison.OrdinalIgnoreCase)
                && !s.Contains("[Stores]", StringComparison.OrdinalIgnoreCase));
        CheckCondition("tracked-range-minimal-sql", written == 2 && minimalRange, $"written={written}, updates={updateSqls.Count}");
    }

    // (d) Tracked Added entity under AutoSaveChanges => false keeps EntityState.Added
    await using (var db = new PostUpdateContext(options))
    {
        var regionId = await db.Regions.Select(r => r.Id).FirstAsync();
        var deferredRepo = new DeferredCompanyRepository(db);
        var added = new Company { Name = "StagedCo", Tagline = "New", RegionId = regionId };
        await deferredRepo.AddAsync(added);
        added.Tagline = "New-Edited";

        sqlCapture.Clear();
        var stagedResult = await deferredRepo.UpdateAsync(added);
        var stateBeforeSave = db.Entry(added).State;
        CheckCondition(
            "tracked-added-preserved",
            stagedResult == 0 && sqlCapture.Commands.Count == 0 && stateBeforeSave == EntityState.Added,
            $"result={stagedResult}, sql={sqlCapture.Commands.Count}, state={stateBeforeSave}");

        var saved = await deferredRepo.SaveChangesAsync();
        CheckCondition("tracked-added-inserts", saved == 1 && added.Id > 0, $"saved={saved}, id={added.Id}");
    }
}

async Task VerifyDetachedUpdatesAsync()
{
    await ResetAndSeedAsync();

    // (a) RepositoryBase detached root-only (default and AutoSaveChanges => false)
    Company detachedAcme;
    await using (var reader = new PostUpdateContext(options))
    {
        detachedAcme = await reader.Companies.AsNoTracking()
            .Include(c => c.Region)
            .Include(c => c.Stores)
            .SingleAsync(c => c.Name == "Acme");
    }

    detachedAcme.Name = "Acme-Detached";
    detachedAcme.Region!.Name = "MutatedRegion-MustNotSave";
    detachedAcme.Stores[0].Name = "MutatedStore-MustNotSave";

    await using (var db = new PostUpdateContext(options))
    {
        var repo = new CompanyRepository(db);
        sqlCapture.Clear();
        var written = await repo.UpdateAsync(detachedAcme);
        var trackedTypes = db.ChangeTracker.Entries().Select(e => e.Entity.GetType().Name).OrderBy(x => x).ToList();
        var updateSqls = sqlCapture.Commands.Where(c => c.Contains("UPDATE ", StringComparison.OrdinalIgnoreCase)).ToList();
        var rootOnlySql = updateSqls.Count == 1
            && updateSqls[0].Contains("[Companies]", StringComparison.OrdinalIgnoreCase)
            && !updateSqls[0].Contains("[Regions]", StringComparison.OrdinalIgnoreCase)
            && !updateSqls[0].Contains("[Stores]", StringComparison.OrdinalIgnoreCase);
        CheckCondition(
            "detached-repo-root-only",
            written == 1 && rootOnlySql && trackedTypes.SequenceEqual(["Company"]),
            $"written={written}, tracked=[{string.Join(",", trackedTypes)}]");
    }

    // Verify DB navigation rows untouched
    await using (var verifyDb = new PostUpdateContext(options))
    {
        var row = await verifyDb.Companies.AsNoTracking().Include(c => c.Region).Include(c => c.Stores).SingleAsync(c => c.Id == detachedAcme.Id);
        Check(
            "detached-repo-db-readback",
            $"{row.Name}|{row.Region!.Name}|{string.Join(",", row.Stores.OrderBy(s => s.Name).Select(s => s.Name))}",
            "Acme-Detached|North|Acme-1,Acme-2");
    }

    // ContextFactoryRepositoryBaseOfT detached root-only
    var factory = new CountingContextFactory(options);
    var factoryRepo = new FactoryCompanyRepository(factory);
    detachedAcme.Name = "Acme-FactoryDetached";
    detachedAcme.Region!.Name = "FactoryRegion-MustNotSave";
    detachedAcme.Stores[0].Name = "FactoryStore-MustNotSave";

    sqlCapture.Clear();
    var factoryWritten = await factoryRepo.UpdateAsync(detachedAcme);
    await using (var verifyDb = new PostUpdateContext(options))
    {
        var row = await verifyDb.Companies.AsNoTracking().Include(c => c.Region).Include(c => c.Stores).SingleAsync(c => c.Id == detachedAcme.Id);
        Check(
            "detached-factory-root-only",
            $"written={factoryWritten}|{row.Name}|{row.Region!.Name}|{string.Join(",", row.Stores.OrderBy(s => s.Name).Select(s => s.Name))}",
            "written=1|Acme-FactoryDetached|North|Acme-1,Acme-2");
    }

    // AutoSaveChanges => false + mixed tracked+detached UpdateRangeAsync
    Company detachedGlobex;
    await using (var reader = new PostUpdateContext(options))
    {
        detachedGlobex = await reader.Companies.AsNoTracking()
            .Include(c => c.Region)
            .Include(c => c.Stores)
            .SingleAsync(c => c.Name == "Globex");
    }
    detachedGlobex.Name = "Globex-MixedDetached";
    detachedGlobex.Region!.Name = "MixedRegion-MustNotSave";
    detachedGlobex.Stores[0].Name = "MixedStore-MustNotSave";

    await using (var db = new PostUpdateContext(options))
    {
        var deferredRepo = new DeferredCompanyRepository(db);
        var trackedAcme = await db.Companies.SingleAsync(c => c.Id == detachedAcme.Id);
        trackedAcme.Name = "Acme-MixedTracked";

        sqlCapture.Clear();
        var deferred = await deferredRepo.UpdateRangeAsync([trackedAcme, detachedGlobex]);
        var trackedTypes = db.ChangeTracker.Entries().Select(e => e.Entity.GetType().Name).ToList();
        CheckCondition(
            "detached-mixed-deferred-stage",
            deferred == 0 && sqlCapture.Commands.Count == 0 && trackedTypes.All(t => t == "Company") && trackedTypes.Count == 2,
            $"deferred={deferred}, sql={sqlCapture.Commands.Count}, tracked={trackedTypes.Count}");

        var saved = await deferredRepo.SaveChangesAsync();
        CheckCondition("detached-mixed-deferred-save", saved == 2, $"saved={saved}");
    }

    await using (var verifyDb = new PostUpdateContext(options))
    {
        var globexRow = await verifyDb.Companies.AsNoTracking().Include(c => c.Region).Include(c => c.Stores).SingleAsync(c => c.Id == detachedGlobex.Id);
        Check(
            "detached-mixed-readback",
            $"{globexRow.Name}|{globexRow.Region!.Name}|{globexRow.Stores[0].Name}",
            "Globex-MixedDetached|South|Globex-1");
    }

    // (b) Duplicate navigation PK already tracked on same DbContext: succeeds!
    await using (var db = new PostUpdateContext(options))
    {
        var repo = new CompanyRepository(db);
        var trackedNorth = await db.Regions.SingleAsync(r => r.Name == "North");
        var detachedWithDupNav = new Company
        {
            Id = detachedAcme.Id,
            Name = "Acme-DupNavSafe",
            Tagline = detachedAcme.Tagline,
            RegionId = trackedNorth.Id,
            Region = new Region { Id = trackedNorth.Id, Name = "StaleDuplicateRegion", Code = "BAD" },
        };

        var written = await repo.UpdateAsync(detachedWithDupNav);
        CheckCondition(
            "detached-dup-nav-pk-succeeds",
            written == 1 && db.Entry(trackedNorth).State == EntityState.Unchanged && trackedNorth.Name == "North",
            $"written={written}, navState={db.Entry(trackedNorth).State}, navName={trackedNorth.Name}");
    }

    // (c) Conflicting root PK already tracked on same DbContext: throws InvalidOperationException with 0 SQL
    await using (var db = new PostUpdateContext(options))
    {
        var repo = new CompanyRepository(db);
        var trackedAcme = await db.Companies.SingleAsync(c => c.Id == detachedAcme.Id);
        var conflictingRoot = new Company
        {
            Id = trackedAcme.Id,
            Name = "ConflictRoot",
            Tagline = "Conflict",
            RegionId = trackedAcme.RegionId,
        };

        sqlCapture.Clear();
        try
        {
            await repo.UpdateAsync(conflictingRoot);
            CheckCondition("detached-conflicting-root-pk", false, "did not throw InvalidOperationException");
        }
        catch (InvalidOperationException)
        {
            CheckCondition("detached-conflicting-root-pk", sqlCapture.Commands.Count == 0, $"sql={sqlCapture.Commands.Count}");
        }
    }
}

public sealed class PostUpdateContext(DbContextOptions<PostUpdateContext> options) : DbContext(options)
{
    public DbSet<Region> Regions => Set<Region>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Store> Stores => Set<Store>();
}

public sealed class Region
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public List<Company> Companies { get; set; } = [];
}

public sealed class Company
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Tagline { get; set; } = string.Empty;
    public int RegionId { get; set; }
    public Region? Region { get; set; }
    public List<Store> Stores { get; set; } = [];
}

public sealed class Store
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int CompanyId { get; set; }
    public Company? Company { get; set; }
}

public sealed class CompanyRepository(PostUpdateContext dbContext) : RepositoryBase<Company>(dbContext);

public sealed class DeferredCompanyRepository(PostUpdateContext dbContext) : RepositoryBase<Company>(dbContext)
{
    protected override bool AutoSaveChanges => false;
}

public sealed class FactoryCompanyRepository(IDbContextFactory<PostUpdateContext> factory)
    : ContextFactoryRepositoryBaseOfT<Company, PostUpdateContext>(factory);

public sealed class CountingContextFactory(DbContextOptions<PostUpdateContext> options) : IDbContextFactory<PostUpdateContext>
{
    public int CreatedCount { get; private set; }

    public PostUpdateContext CreateDbContext()
    {
        CreatedCount++;
        return new PostUpdateContext(options);
    }
}

public sealed class SqlCaptureInterceptor : DbCommandInterceptor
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

public sealed class CountingEnumerable<T>(IEnumerable<T> inner) : IEnumerable<T>
{
    public int EnumerationCount { get; private set; }

    public IEnumerator<T> GetEnumerator()
    {
        EnumerationCount++;
        return inner.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class NamedEntityPostSpec : Specification<Company>
{
    public NamedEntityPostSpec()
    {
        Query.OrderBy(c => c.Name)
             .PostProcessingAction(items => items.Reverse());
    }
}

public sealed class NamedProjectionPostSpec : Specification<Company, string>
{
    public NamedProjectionPostSpec()
    {
        Query.OrderBy(c => c.Name)
             .Select(c => c.Name);
        Query.PostProcessingAction(items => items.Reverse().Select(n => $"*{n}"));
    }
}

public sealed class NamedEntityOnProjectionSpec : Specification<Company, string>
{
    public NamedEntityOnProjectionSpec()
    {
        ((Specification<Company>)this).Query.PostProcessingAction(items => items.Reverse());
        Query.OrderBy(c => c.Name).Select(c => c.Name);
    }
}

public sealed class NamedEntityAndProjectionPostSpec : Specification<Company, string>
{
    public NamedEntityAndProjectionPostSpec()
    {
        ((Specification<Company>)this).Query.PostProcessingAction(items => items.Reverse());
        Query.OrderBy(c => c.Name).Select(c => c.Name);
        Query.PostProcessingAction(items => items.Select(n => $"[{n}]"));
    }
}

public sealed class NamedGroupByEntityPostSpec : Specification<Company, string>
{
    public NamedGroupByEntityPostSpec()
    {
        ((Specification<Company>)this).Query.PostProcessingAction(items => items.Reverse());
        Query.GroupBy(c => c.RegionId, g => $"G:{g.Count()}");
    }
}

public sealed class NamedGroupByProjectionPostSpec : Specification<Company, string>
{
    public NamedGroupByProjectionPostSpec()
    {
        Query.GroupBy(c => c.RegionId, g => $"{g.Count()}")
             .PostProcessingAction(items => items.Select(x => $"G:{x}"));
    }
}

public sealed class HybridCustomProjectionPostSpec : Specification<Company>, ISpecification<Company, string>
{
    public System.Linq.Expressions.Expression<Func<Company, string>>? Selector => c => c.Name;
    public System.Linq.Expressions.Expression<Func<Company, IEnumerable<string>>>? SelectorMany => null;
    Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Company, string>.PostProcessingAction => items => items.Reverse();
    IEnumerable<string> ISpecification<Company, string>.Evaluate(IEnumerable<Company> entities) => entities.Select(c => c.Name);
    public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    PagedResult<string> ISpecification<Company, string>.EvaluatePaged(IEnumerable<Company> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<string> ISpecification<Company, string>.EvaluatePaged(IEnumerable<Company> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

public sealed class CustomUpcastProjectionPostSpec : ISpecification<Company, string>
{
    public System.Linq.Expressions.Expression<Func<Company, string>>? Selector => c => c.Name;
    public System.Linq.Expressions.Expression<Func<Company, IEnumerable<string>>>? SelectorMany => null;
    public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => items => items.Reverse();
    Func<IEnumerable<Company>, IEnumerable<Company>>? ISpecification<Company>.PostProcessingAction => null;
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Company>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Company>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<Company>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Company>> SearchCriterias => [];
    public IEnumerable<string> QueryTags => [];
    public int Take => -1;
    public int Skip => -1;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public bool AsSplitQuery => false;
    public bool AsNoTracking => false;
    public bool AsTracking => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public IEnumerable<Company> Evaluate(IEnumerable<Company> entities) => entities;
    IEnumerable<string> ISpecification<Company, string>.Evaluate(IEnumerable<Company> entities) => entities.Select(c => c.Name);
    public bool IsSatisfiedBy(Company entity) => true;
    public bool IsDistinct => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public PagedResult<Company> EvaluatePaged(IEnumerable<Company> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<Company> EvaluatePaged(IEnumerable<Company> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    PagedResult<string> ISpecification<Company, string>.EvaluatePaged(IEnumerable<Company> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<string> ISpecification<Company, string>.EvaluatePaged(IEnumerable<Company> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}
