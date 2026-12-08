using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;
using OpenSpecification.Testing;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;Database=VerifySpecificationEFCoreConsumer;User Id=sa;Password=P@ssw0rd!;TrustServerCertificate=True;Encrypt=False;";

var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString)
{
    InitialCatalog = "VerifySpecificationEFCoreConsumer"
};

var commands = new SqlCommandCounter();
var options = new DbContextOptionsBuilder<PagingContext>()
    .UseSqlServer(builder.ConnectionString)
    .AddInterceptors(commands)
    .Options;

var failures = new List<string>();

await using (var db = new PagingContext(options))
{
    await db.Database.EnsureDeletedAsync();
    await db.Database.EnsureCreatedAsync();

    var c1 = new Customer
    {
        Name = "C1",
        City = "A",
        Orders = [new Order { Code = "O11" }, new Order { Code = "O12" }, new Order { Code = "O13" }]
    };
    var c2 = new Customer
    {
        Name = "C2",
        City = "B",
        Orders = [new Order { Code = "O21" }, new Order { Code = "O22" }, new Order { Code = "O23" }]
    };
    var c3 = new Customer
    {
        Name = "C3",
        City = "A",
        Orders = [new Order { Code = "O31" }, new Order { Code = "O32" }]
    };
    db.Customers.AddRange(c1, c2, c3);
    await db.SaveChangesAsync();
}

try
{
    await using var db = new PagingContext(options);
    var repo = new CustomerRepository(db);
    var factoryRepo = new CustomerFactoryRepository(new CustomerContextFactory(options));
    var memCustomers = await db.Customers.Include(c => c.Orders).AsNoTracking().OrderBy(c => c.Name).ToListAsync();
    foreach (var c in memCustomers)
    {
        c.Orders = c.Orders.OrderBy(o => o.Code, StringComparer.Ordinal).ToList();
    }

    var memRepo = new InMemoryRepository<Customer>(memCustomers);

    await VerifyStageIsolationAsync(db, repo, memCustomers);
    await VerifyConflictsAsync(db, repo, factoryRepo, memRepo, memCustomers);
    await VerifyPagedRejectionAsync(db, repo, factoryRepo, memRepo, memCustomers);
    VerifyNegativeGuards();
    await VerifyWithProjectionOfAsync(repo, memCustomers);
    VerifyDescribe();
}
finally
{
    await using var cleanup = new PagingContext(options);
    await cleanup.Database.EnsureDeletedAsync();
}

if (failures.Count > 0)
{
    Console.Error.WriteLine($"post-projection-paging-and-guards: FAILED ({failures.Count})");
    foreach (var f in failures) Console.Error.WriteLine($"  - {f}");
    return 1;
}

Console.WriteLine("post-projection-paging-and-guards: ALL PASS");
return 0;

void Check(string label, bool condition, string detail)
{
    Console.WriteLine($"{(condition ? "PASS" : "FAIL")} {label}: {detail}");
    if (!condition) failures.Add($"{label}: {detail}");
}

static Exception? Catch(Action action)
{
    try { action(); return null; }
    catch (Exception ex) { return ex; }
}

static async Task<Exception?> CatchAsync(Func<Task> action)
{
    try { await action(); return null; }
    catch (Exception ex) { return ex; }
}

async Task VerifyStageIsolationAsync(PagingContext db, CustomerRepository repo, List<Customer> memCustomers)
{
    // 1. SelectMany(...).OrderBy(..., false).Take(2) vs OrderBy(..., true).Take(2)
    var condFalse = new Specification<Customer, string>();
    condFalse.Query.SelectMany(c => c.Orders.Select(o => o.Code)).OrderBy(code => code, false).Take(2);

    var condTrue = new Specification<Customer, string>();
    condTrue.Query.SelectMany(c => c.Orders.Select(o => o.Code)).OrderBy(code => code, true).Take(2);

    var efCondFalse = await repo.ListAsync(condFalse);
    var dbSetCondFalse = await db.Customers.ToListAsync(condFalse);
    var efCondTrue = await repo.ListAsync(condTrue);
    var memCondFalse = condFalse.Evaluate(memCustomers).ToList();
    var memCondTrue = condTrue.Evaluate(memCustomers).ToList();

    Check("stage-isolation-cond-orderby",
        efCondFalse.Count == 2 && dbSetCondFalse.Count == 2 && efCondTrue.SequenceEqual(["O11", "O12"])
            && memCondFalse.Count == 2 && memCondTrue.SequenceEqual(["O11", "O12"])
            && condFalse.Skip == -1 && condFalse.Take == -1 && condFalse.ResultSkip == -1 && condFalse.ResultTake == 2
            && ((ISpecification<Customer, string>)condFalse).ResultTake == 2,
        $"efFalse={efCondFalse.Count}, dbSetFalse={dbSetCondFalse.Count}, efTrue=[{string.Join(",", efCondTrue)}], memFalse={memCondFalse.Count}, resultTake={condFalse.ResultTake}, entityTake={condFalse.Take}");

    // 2. Plain SelectMany(...).Take(2) and SelectMany(...).Skip(1).Take(2) vs Take(2).SelectMany(...)
    var postTake = new Specification<Customer, string>();
    postTake.Query.SelectMany(c => c.Orders.Select(o => o.Code)).Take(2);

    var postSkipTake = new Specification<Customer, string>();
    postSkipTake.Query.SelectMany(c => c.Orders.Select(o => o.Code)).OrderBy(code => code).Skip(1).Take(2);

    var preTake = new Specification<Customer, string>();
    preTake.Query.OrderBy(c => c.Name).Take(2).SelectMany(c => c.Orders.Select(o => o.Code));

    var efPostTake = await repo.ListAsync(postTake);
    var memPostTake = postTake.Evaluate(memCustomers).ToList();
    var efPostSkipTake = await repo.ListAsync(postSkipTake);
    var memPostSkipTake = postSkipTake.Evaluate(memCustomers).ToList();
    var efPreTake = await repo.ListAsync(preTake);
    var memPreTake = preTake.Evaluate(memCustomers).ToList();

    Check("stage-isolation-selectmany",
        efPostTake.Count == 2 && memPostTake.Count == 2
            && efPostSkipTake.SequenceEqual(["O12", "O13"]) && memPostSkipTake.SequenceEqual(["O12", "O13"])
            && efPreTake.Count == 6 && memPreTake.Count == 6
            && preTake.Take == 2 && preTake.ResultTake == -1,
        $"postTake={efPostTake.Count}/{memPostTake.Count}, postSkipTake=[{string.Join(",", efPostSkipTake)}], preTake={efPreTake.Count}/{memPreTake.Count}");

    // 3. Entity OrderBy + inactive post-projection OrderBy(..., false) + post-projection Take(2)
    var entityOrderPostTake = new Specification<Customer, string>();
    entityOrderPostTake.Query.OrderBy(c => c.Name).Select(c => c.Name).OrderBy(n => n, false).Take(2);
    var efEntityOrderPostTake = await repo.ListAsync(entityOrderPostTake);
    var memEntityOrderPostTake = entityOrderPostTake.Evaluate(memCustomers).ToList();

    Check("stage-isolation-entity-order-post-take",
        efEntityOrderPostTake.SequenceEqual(["C1", "C2"]) && memEntityOrderPostTake.SequenceEqual(["C1", "C2"]),
        $"ef=[{string.Join(",", efEntityOrderPostTake)}], mem=[{string.Join(",", memEntityOrderPostTake)}]");

    // 4. Hand-written ISpecification<T, TResult> setting ResultSkip/ResultTake (plain and with ResultOrderExpressions)
    var handWritten = new HandWrittenProjectedSpec(
        selectorMany: c => c.Orders.Select(o => o.Code),
        resultOrders: [OrderExpressionInfo<string>.Create(x => x, OrderTypeEnum.OrderBy)],
        resultSkip: 1,
        resultTake: 2);
    var efHand = await repo.ListAsync(handWritten);
    var memHand = handWritten.Evaluate(memCustomers).ToList();

    var handPlain = new HandWrittenProjectedSpec(
        selectorMany: c => c.Orders.Select(o => o.Code),
        resultOrders: [],
        resultSkip: 0,
        resultTake: 2);
    var efHandPlain = await repo.ListAsync(handPlain);
    var memHandPlain = handPlain.Evaluate(memCustomers).ToList();

    Check("stage-isolation-handwritten",
        efHand.SequenceEqual(["O12", "O13"]) && memHand.SequenceEqual(["O12", "O13"])
            && efHandPlain.Count == 2 && memHandPlain.Count == 2,
        $"ordered=[{string.Join(",", efHand)}]/[{string.Join(",", memHand)}], plain={efHandPlain.Count}/{memHandPlain.Count}");
}

async Task VerifyConflictsAsync(
    PagingContext db,
    CustomerRepository repo,
    CustomerFactoryRepository factoryRepo,
    InMemoryRepository<Customer> memRepo,
    List<Customer> memCustomers)
{
    // Same-kind cross-stage and same-stage post-projection duplicates throw at builder time
    var dupSkipFwd = Catch(() => new Specification<Customer, string>().Query.Skip(1).Select(c => c.Name).Skip(2));
    var dupSkipRev = Catch(() => { var s = new Specification<Customer, string>(); s.Query.Select(c => c.Name).Skip(2); s.Query.Skip(1); });
    var dupTakeFwd = Catch(() => new Specification<Customer, string>().Query.Take(1).Select(c => c.Name).Take(2));
    var dupTakeRev = Catch(() => { var s = new Specification<Customer, string>(); s.Query.Select(c => c.Name).Take(2); s.Query.Take(1); });
    var dupPostSkip = Catch(() => new Specification<Customer, string>().Query.Select(c => c.Name).Skip(1).Skip(2));
    var dupPostTake = Catch(() => new Specification<Customer, string>().Query.Select(c => c.Name).Take(1).Take(2));

    Check("conflicts-builder-duplicates",
        dupSkipFwd is DuplicateSkipException && dupSkipRev is DuplicateSkipException
            && dupTakeFwd is DuplicateTakeException && dupTakeRev is DuplicateTakeException
            && dupPostSkip is DuplicateSkipException && dupPostTake is DuplicateTakeException,
        $"skipFwd={dupSkipFwd?.GetType().Name}, skipRev={dupSkipRev?.GetType().Name}, takeFwd={dupTakeFwd?.GetType().Name}, takeRev={dupTakeRev?.GetType().Name}");

    var filter = new PagingFilter { Page = 1, PageSize = 2 };
    var enumerations = 0;
    IEnumerable<Customer> TrackedSource()
    {
        enumerations++;
        foreach (var c in memCustomers) yield return c;
    }

    static ISpecification<Customer, string> ComposedConflict(Action<ISpecificationBuilder<Customer, string>> configureProjection)
    {
        var pagedSource = new Specification<Customer>();
        pagedSource.Query.Take(2);
        var proj = new Specification<Customer, string>();
        configureProjection(proj.Query);
        return pagedSource.WithProjectionOf(proj);
    }

    const string genericSpecName = "Specification<Customer, String>";
    (string Name, Func<ISpecification<Customer, string>> CreateSpec, string ExpectedSpecName)[] cases =
    [
        ("mixed-skip-take", () => new NamedConflictSpec(q => q.Skip(1).Select(c => c.Name).Take(2)), nameof(NamedConflictSpec)),
        ("mixed-take-skip", () => new NamedConflictSpec(q => q.Take(1).Select(c => c.Name).Skip(2)), nameof(NamedConflictSpec)),
        ("mixed-reverse-skip-take", () => new NamedConflictSpec(q => { q.Select(c => c.Name).Take(2); q.Skip(1); }), nameof(NamedConflictSpec)),
        ("mixed-reverse-take-skip", () => new NamedConflictSpec(q => { q.Select(c => c.Name).Skip(2); q.Take(1); }), nameof(NamedConflictSpec)),
        ("entity-skip-distinct", () => new NamedConflictSpec(q => q.Skip(1).Select(c => c.City).Distinct()), nameof(NamedConflictSpec)),
        ("entity-take-distinct", () => new NamedConflictSpec(q => q.Take(1).Select(c => c.City).Distinct()), nameof(NamedConflictSpec)),
        ("entity-skip0-distinct", () => new NamedConflictSpec(q => q.Skip(0).Select(c => c.City).Distinct()), nameof(NamedConflictSpec)),
        ("entity-skip-result-order", () => new NamedConflictSpec(q => q.Skip(1).Select(c => c.Name).OrderBy(n => n)), nameof(NamedConflictSpec)),
        ("entity-take-result-order", () => new NamedConflictSpec(q => q.Take(1).Select(c => c.Name).OrderBy(n => n)), nameof(NamedConflictSpec)),
        ("entity-skip0-result-order", () => new NamedConflictSpec(q => q.Skip(0).Select(c => c.Name).OrderBy(n => n)), nameof(NamedConflictSpec)),
        ("entity-skip-group", () => new NamedConflictSpec(q => q.Skip(1).GroupBy(c => c.City, g => g.Key)), nameof(NamedConflictSpec)),
        ("entity-take-group", () => new NamedConflictSpec(q => q.Take(1).GroupBy(c => c.City, g => g.Key)), nameof(NamedConflictSpec)),
        ("entity-skip0-group", () => new NamedConflictSpec(q => q.Skip(0).GroupBy(c => c.City, g => g.Key)), nameof(NamedConflictSpec)),
        ("entity-take0-group", () => new NamedConflictSpec(q => q.Take(0).GroupBy(c => c.City, g => g.Key)), nameof(NamedConflictSpec)),
        ("with-projection-of-result-paging", () => ComposedConflict(q => q.SelectMany(c => c.Orders.Select(o => o.Code)).OrderBy(code => code).Skip(1).Take(2)), genericSpecName),
        ("with-projection-of-distinct", () => ComposedConflict(q => q.Select(c => c.City).Distinct()), genericSpecName),
        ("with-projection-of-result-order", () => ComposedConflict(q => q.Select(c => c.Name).OrderBy(n => n)), genericSpecName),
    ];

    (string Name, Func<ISpecification<Customer, string>, Task<Exception?>> Invoke)[] entryPoints =
    [
        ("repo-list", spec => CatchAsync(() => repo.ListAsync(spec))),
        ("repo-count", spec => CatchAsync(() => repo.CountAsync(spec))),
        ("repo-any", spec => CatchAsync(() => repo.AnyAsync(spec))),
        ("repo-paged", spec => CatchAsync(() => repo.PagedListAsync(spec, filter))),
        ("dbset-list", spec => CatchAsync(() => db.Customers.ToListAsync(spec))),
        ("dbset-count", spec => CatchAsync(() => db.Customers.CountAsync(spec))),
        ("dbset-any", spec => CatchAsync(() => db.Customers.AnyAsync(spec))),
        ("dbset-paged", spec => CatchAsync(() => db.Customers.ToPagedListAsync(spec, filter))),
        ("factory-list", spec => CatchAsync(() => factoryRepo.ListAsync(spec))),
        ("factory-count", spec => CatchAsync(() => factoryRepo.CountAsync(spec))),
        ("factory-any", spec => CatchAsync(() => factoryRepo.AnyAsync(spec))),
        ("factory-paged", spec => CatchAsync(() => factoryRepo.PagedListAsync(spec, filter))),
        ("mem-eval", spec => Task.FromResult(Catch(() => spec.Evaluate(TrackedSource()).ToList()))),
        ("mem-paged", spec => Task.FromResult(Catch(() => spec.EvaluatePaged(TrackedSource(), filter)))),
        ("memrepo-list", spec => CatchAsync(() => memRepo.ListAsync(spec))),
        ("memrepo-count", spec => CatchAsync(() => memRepo.CountAsync(spec))),
        ("memrepo-any", spec => CatchAsync(() => memRepo.AnyAsync(spec))),
        ("memrepo-paged", spec => CatchAsync(() => memRepo.PagedListAsync(spec, filter))),
    ];

    foreach (var conflictCase in cases)
    {
        var casePassed = 0;
        var caseSql = 0;
        var caseEnums = 0;

        foreach (var entryPoint in entryPoints)
        {
            commands.Reset();
            enumerations = 0;
            var ex = await entryPoint.Invoke(conflictCase.CreateSpec());
            var cellSql = commands.Count;
            var cellEnums = enumerations;
            caseSql += cellSql;
            caseEnums += cellEnums;

            var ok = ex is NotSupportedException
                && ex.Message.Contains($"'{conflictCase.ExpectedSpecName}'", StringComparison.Ordinal)
                && cellSql == 0
                && cellEnums == 0;

            if (ok)
            {
                casePassed++;
            }
            else
            {
                Check($"conflicts-matrix-{conflictCase.Name}-{entryPoint.Name}",
                    false,
                    $"sql={cellSql}, enum={cellEnums}, ex={ex?.GetType().Name ?? "none"}: {ex?.Message ?? "(no exception)"}");
            }
        }

        if (casePassed == entryPoints.Length)
        {
            Check($"conflicts-matrix-{conflictCase.Name}",
                true,
                $"{casePassed}/{entryPoints.Length} entry points threw NotSupportedException, sql={caseSql}, enum={caseEnums}");
        }
    }
}

async Task VerifyPagedRejectionAsync(
    PagingContext db,
    CustomerRepository repo,
    CustomerFactoryRepository factoryRepo,
    InMemoryRepository<Customer> memRepo,
    List<Customer> memCustomers)
{
    var filter = new PagingFilter { Page = 1, PageSize = 2 };
    var enumerations = 0;
    IEnumerable<Customer> TrackedSource()
    {
        enumerations++;
        foreach (var c in memCustomers) yield return c;
    }

    (string Name, Func<ISpecification<Customer, string>> CreateSpec, string ExpectedSpecName)[] rejectCases =
    [
        ("result-skip", () => new ResultSkipSpec(), nameof(ResultSkipSpec)),
        ("result-take-zero", () => new ResultTakeZeroSpec(), nameof(ResultTakeZeroSpec)),
        ("handwritten-result-take-zero", () => new HandWrittenProjectedSpec(c => c.Orders.Select(o => o.Code), [], -1, 0), nameof(HandWrittenProjectedSpec)),
    ];

    (string Name, Func<ISpecification<Customer, string>, Task<PagedResult<string>>> Execute)[] pagedEntryPoints =
    [
        ("repo-paged", spec => repo.PagedListAsync(spec, filter)),
        ("dbset-paged", spec => db.Customers.ToPagedListAsync(spec, filter)),
        ("factory-paged", spec => factoryRepo.PagedListAsync(spec, filter)),
        ("mem-paged", spec => Task.FromResult(spec.EvaluatePaged(TrackedSource(), filter))),
        ("memrepo-paged", spec => memRepo.PagedListAsync(spec, filter)),
    ];

    foreach (var rejectCase in rejectCases)
    {
        var casePassed = 0;
        var caseSql = 0;
        var caseEnums = 0;

        foreach (var entryPoint in pagedEntryPoints)
        {
            commands.Reset();
            enumerations = 0;
            var ex = await CatchAsync(() => entryPoint.Execute(rejectCase.CreateSpec()));
            var cellSql = commands.Count;
            var cellEnums = enumerations;
            caseSql += cellSql;
            caseEnums += cellEnums;

            var ok = ex is ArgumentException
                && ex.Message.Contains($"'{rejectCase.ExpectedSpecName}'", StringComparison.Ordinal)
                && cellSql == 0
                && cellEnums == 0;

            if (ok)
            {
                casePassed++;
            }
            else
            {
                Check($"paged-rejection-{rejectCase.Name}-{entryPoint.Name}",
                    false,
                    $"sql={cellSql}, enum={cellEnums}, ex={ex?.GetType().Name ?? "none"}: {ex?.Message ?? "(no exception)"}");
            }
        }

        if (casePassed == pagedEntryPoints.Length)
        {
            Check($"paged-rejection-{rejectCase.Name}",
                true,
                $"{casePassed}/{pagedEntryPoints.Length} paged entry points threw ArgumentException, sql={caseSql}, enum={caseEnums}");
        }
    }

    var skipZeroTotals = new List<string>();
    var skipZeroOk = true;
    foreach (var entryPoint in pagedEntryPoints)
    {
        var page = await entryPoint.Execute(new ResultSkipZeroSpec());
        skipZeroTotals.Add($"{entryPoint.Name}={page.Pagination.TotalItems}");
        if (page.Pagination.TotalItems != 3)
        {
            skipZeroOk = false;
        }
    }

    Check("paged-rejection-result-skip-zero-allowed",
        skipZeroOk,
        string.Join(", ", skipZeroTotals));
}

void VerifyNegativeGuards()
{
    bool CheckRange(Action act, string param)
        => Catch(act) is ArgumentOutOfRangeException ex && ex.ParamName == param;

    // Entity Specification<T>
    var e1 = new Specification<Customer>();
    var e1Ok = CheckRange(() => e1.Query.Skip(-1), "skip")
        && CheckRange(() => e1.Query.Take(-5), "take")
        && e1.Skip == -1 && e1.Take == -1;
    e1.Query.Skip(1).Take(2); // atomic: still usable after throws
    e1Ok = e1Ok && e1.Skip == 1 && e1.Take == 2;

    // Entity Specification<T, TResult>
    var e2 = new Specification<Customer, string>();
    var e2Ok = CheckRange(() => e2.Query.Skip(-2), "skip")
        && CheckRange(() => e2.Query.Take(-3), "take");
    e2.Query.Skip(-1, false).Take(-1, false).Skip(0).Take(1);
    e2Ok = e2Ok && e2.Skip == 0 && e2.Take == 1;

    // Projected IProjectedSpecificationBuilder<T, TResult>
    var p = new Specification<Customer, string>();
    var pOrdered = p.Query.Select(c => c.Name).OrderBy(n => n);
    var pOk = CheckRange(() => pOrdered.Skip(-1), "skip")
        && CheckRange(() => pOrdered.Take(-1), "take")
        && p.ResultSkip == -1 && p.ResultTake == -1;
    var pStrippedSkip = pOrdered.Skip(-1, false);
    var pStrippedTake = pOrdered.Take(-1, false);
    pStrippedSkip.Skip(1).Take(2);
    pOk = pOk && pStrippedSkip is not IOrderedProjectedSpecificationBuilder<Customer, string>
        && pStrippedTake is not IOrderedProjectedSpecificationBuilder<Customer, string>
        && p.ResultSkip == 1 && p.ResultTake == 2;

    // Grouped pre-select and post-select builders
    var g1 = new Specification<Customer, string>();
    var g1Ordered = g1.Query.GroupBy(c => c.City).OrderBy(g => g.Key);
    var g1Ok = CheckRange(() => g1Ordered.Skip(-1), "skip")
        && CheckRange(() => g1Ordered.Take(-1), "take");
    var g1Stripped = g1Ordered.Skip(-1, false);
    g1Stripped.Skip(0).Take(2).Select(g => g.Key);
    g1Ok = g1Ok && g1Stripped is not IOrderedGroupedSpecificationBuilder<Customer, string, string>;

    var g2 = new Specification<Customer, string>();
    var g2Ordered = g2.Query.GroupBy(c => c.City, g => g.Key).OrderBy(k => k);
    var g2Ok = CheckRange(() => g2Ordered.Skip(-1), "skip")
        && CheckRange(() => g2Ordered.Take(-1), "take");
    var g2Stripped = g2Ordered.Take(-1, false);
    g2Stripped.Skip(1).Take(1);
    g2Ok = g2Ok && g2Stripped is not IOrderedGroupedResultSpecificationBuilder<Customer, string>;

    Check("negative-guards-all-builders",
        e1Ok && e2Ok && pOk && g1Ok && g2Ok,
        $"entity={e1Ok}, entityProj={e2Ok}, projected={pOk}, groupPre={g1Ok}, groupPost={g2Ok}");
}

async Task VerifyWithProjectionOfAsync(CustomerRepository repo, List<Customer> memCustomers)
{
    var validSource = new Specification<Customer>();
    validSource.Query.Where(c => c.City == "A");
    var validProj = new Specification<Customer, string>();
    validProj.Query.SelectMany(c => c.Orders.Select(o => o.Code)).OrderBy(code => code).Skip(1).Take(2);

    var nullSourceEx = Catch(() => ((Specification<Customer>)null!).WithProjectionOf(validProj));
    var nullProjEx = Catch(() => validSource.WithProjectionOf((Specification<Customer, string>)null!));

    var combined = validSource.WithProjectionOf(validProj);
    var efCombined = await repo.ListAsync(combined);
    var memCombined = combined.Evaluate(memCustomers).ToList();

    // Duplicate-guard state copied & isolated
    var dupSkipCombined = Catch(() => combined.Query.Select(c => c.Name).Skip(9));
    var dupTakeCombined = Catch(() => combined.Query.Select(c => c.Name).Take(9));

    // Mutating projectionSpec after WithProjectionOf does not leak into combined
    var partialProj = new Specification<Customer, string>();
    partialProj.Query.Select(c => c.Name);
    var iso = validSource.WithProjectionOf(partialProj);
    partialProj.Query.Select(c => c.Name).Skip(1).Take(1);
    var isolatedOk = iso.ResultSkip == -1 && iso.ResultTake == -1 && partialProj.ResultSkip == 1 && partialProj.ResultTake == 1;

    Check("with-projection-of-guards-and-paging",
        nullSourceEx is ArgumentNullException { ParamName: "source" }
            && nullProjEx is ArgumentNullException { ParamName: "projectionSpec" }
            && combined.ResultSkip == 1 && combined.ResultTake == 2
            && efCombined.SequenceEqual(["O12", "O13"]) && memCombined.SequenceEqual(["O12", "O13"])
            && dupSkipCombined is DuplicateSkipException && dupTakeCombined is DuplicateTakeException
            && isolatedOk,
        $"ef=[{string.Join(",", efCombined)}], isolated={isolatedOk}");
}

void VerifyDescribe()
{
    var entitySpec = Specification.For<Customer>(q => q.Where(c => c.Id > 0).OrderBy(c => c.Name).Skip(1).Take(2));
    var prePagedSpec = Specification.For<Customer, string>(q => q.Where(c => c.Id > 0).Skip(1).Take(2).Select(c => c.Name));
    var postPagedSpec = Specification.For<Customer, string>(q => q.Where(c => c.Id > 0).Select(c => c.Name).Distinct().OrderBy(n => n).Skip(1).Take(2));
    var groupedSpec = Specification.For<Customer, string>(q => q.GroupBy(c => c.City).OrderBy(g => g.Key).Select(g => g.Key).Skip(1).Take(2));

    var dEntity = entitySpec.Describe();
    var dPre = prePagedSpec.Describe();
    var dPost = postPagedSpec.Describe();
    var dGroup = groupedSpec.Describe();

    Check("describe-paging-stages",
        dEntity == "Specification<Customer>: Where(1), OrderBy(1), Skip(1), Take(2)"
            && dPre == "Specification<Customer, String>: Where(1), Skip(1), Take(2), Select"
            && dPost == "Specification<Customer, String>: Where(1), Select, Distinct, ResultOrderBy(1), ResultSkip(1), ResultTake(2)"
            && dGroup == "Specification<Customer, String>: GroupBy(OrderBy(1), Select, Skip(1), Take(2))",
        $"entity='{dEntity}' | pre='{dPre}' | post='{dPost}' | group='{dGroup}'");
}

public sealed class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string City { get; set; } = "";
    public List<Order> Orders { get; set; } = [];
}

public sealed class Order
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
}

public sealed class PagingContext(DbContextOptions<PagingContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
}

public sealed class CustomerRepository(PagingContext db) : RepositoryBase<Customer>(db);

public sealed class CustomerContextFactory(DbContextOptions<PagingContext> options) : IDbContextFactory<PagingContext>
{
    public PagingContext CreateDbContext() => new(options);
}

public sealed class CustomerFactoryRepository(IDbContextFactory<PagingContext> factory) : ContextFactoryRepositoryBaseOfT<Customer, PagingContext>(factory);

public sealed class SqlCommandCounter : DbCommandInterceptor
{
    public int Count { get; private set; }
    public void Reset() => Count = 0;

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Count++;
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Count++;
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}

public sealed class NamedConflictSpec : Specification<Customer, string>
{
    public NamedConflictSpec(Action<ISpecificationBuilder<Customer, string>> configure) => configure(Query);
}

public sealed class ResultSkipSpec : Specification<Customer, string>
{
    public ResultSkipSpec() => Query.Select(c => c.Name).OrderBy(n => n).Skip(1);
}

public sealed class ResultTakeZeroSpec : Specification<Customer, string>
{
    public ResultTakeZeroSpec() => Query.Select(c => c.Name).Take(0);
}

public sealed class ResultSkipZeroSpec : Specification<Customer, string>
{
    public ResultSkipZeroSpec() => Query.Select(c => c.Name).OrderBy(n => n).Skip(0);
}

public sealed class HandWrittenProjectedSpec(
    Expression<Func<Customer, IEnumerable<string>>> selectorMany,
    IReadOnlyList<OrderExpressionInfo<string>> resultOrders,
    int resultSkip,
    int resultTake) : ISpecification<Customer, string>
{
    public Expression<Func<Customer, string>>? Selector => null;
    public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => selectorMany;
    public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
    public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => resultOrders;
    public int ResultSkip => resultSkip;
    public int ResultTake => resultTake;
    public bool IsGrouped => false;

    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => true;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public bool IsDistinct => false;

    public IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    IEnumerable<Customer> ISpecification<Customer>.Evaluate(IEnumerable<Customer> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, (ISpecification<Customer>)this);
    public bool IsSatisfiedBy(Customer entity) => true;
    public PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
    PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Customer>)this, filter);
    PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Customer>)this, filter, settings);
}
