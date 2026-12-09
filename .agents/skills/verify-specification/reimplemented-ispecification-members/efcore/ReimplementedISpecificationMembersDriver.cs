// Self-checking EF Core SQL Server + In-Memory verification driver for #171:
// 1. OrderEvaluator (SQL Server via RepositoryBase<T> & InMemorySpecificationEvaluator) with explicit
//    ISpecification<T>.OrderExpressions re-implementations across 0, 1, 2+ builder states, clear-to-empty,
//    leading ThenBy (ArgumentException, 0 SQL), and duplicate primary OrderBy (DuplicateOrderChainException, 0 SQL).
// 2. ResultOrderHelper.HasEntityOrdering conflicts (Distinct, post-projection OrderBy, GroupBy -> NotSupportedException,
//    0 SQL) and clear-to-empty allowing Distinct() on SQL Server and in memory.
// 3. WhereEvaluator / WhereValidator and SearchEvaluator / SearchMemoryEvaluator / SearchValidator with explicit
//    ISpecification<T>.WhereExpressions and SearchCriterias re-implementations across 0, 1, 2+ builder states.
// 4. IncludeEvaluator, IncludeStringEvaluator, and QueryTagEvaluator (hydrating navigations and verifying generated
//    SQL comments via DbCommandInterceptor) with explicit ISpecification<T> re-implementations.
// 5. Specification<T>.Describe() and Specification<T, TResult>.Describe() honoring explicit re-implementations
//    (and tolerating null! explicit collections without throwing).
// 6. Single-pass OrderExpressions & ResultOrderExpressions ownership per evaluation across ListAsync, PagedListAsync,
//    ContextFactoryRepositoryBaseOfT.PagedListAsync, ToPagedListAsync, Evaluate, and EvaluatePaged (custom and
//    explicitly re-implemented, including Distinct, Skip(0), post-projection ordering, and GroupBy).
using System.Collections;
using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User ID=sa;Password=P@ssword1;TrustServerCertificate=True;Encrypt=False;";
var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString)
{
    InitialCatalog = "VerifySpecificationReimplementedMembers",
};

var sqlInterceptor = new SqlCaptureInterceptor();
var options = new DbContextOptionsBuilder<ReimplDbContext>()
    .UseSqlServer(builder.ConnectionString)
    .AddInterceptors(sqlInterceptor)
    .Options;

var failures = new List<string>();

await using (var setup = new ReimplDbContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
}

try
{
    await SeedAsync();
    await VerifyOrderEvaluatorAsync();
    await VerifyHasEntityOrderingAsync();
    await VerifyWhereAndSearchAsync();
    await VerifyIncludeAndQueryTagAsync();
    VerifyDescribe();
    await VerifySinglePassOrderingOwnershipAsync();
    await VerifyNormalFastPathControlAsync();
}
finally
{
    await using var teardown = new ReimplDbContext(options);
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

Console.WriteLine("reimplemented-ispecification-members: ALL PASS");
return 0;

void Check(string label, bool condition, string detail)
{
    Console.WriteLine($"{label}: {(condition ? "ok" : "FAIL")} ({detail})");
    if (!condition)
    {
        failures.Add($"{label}: {detail}");
    }
}

async Task SeedAsync()
{
    await using var db = new ReimplDbContext(options);
    db.Rows.AddRange(
        new Row { Code = 1, Name = "alpha", Group = "A" },
        new Row { Code = 2, Name = "beta", Group = "A" },
        new Row { Code = 3, Name = "gamma", Group = "B" });
    db.Parents.Add(new Parent
    {
        Name = "P1",
        Children = [new Child { Name = "C1", Leaf = new Leaf { Label = "L1" } }],
    });
    await db.SaveChangesAsync();
}

async Task VerifyOrderEvaluatorAsync()
{
    await using var db = new ReimplDbContext(options);
    var repo = new ReimplRepository<Row>(db);
    var inMemory = await db.Rows.AsNoTracking().OrderBy(r => r.Code).ToListAsync();

    // Empty builder -> explicit OrderByDescending
    var emptySpec = new ReimplOrderEmptyBuilderSpec(OrderTypeEnum.OrderByDescending);
    var efEmpty = (await repo.ListAsync(emptySpec)).Select(r => r.Code).ToArray();
    var memEmpty = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, emptySpec).Select(r => r.Code).ToArray();
    Check("order-empty-builder", efEmpty.SequenceEqual([3, 2, 1]) && memEmpty.SequenceEqual([3, 2, 1]),
        $"ef=[{string.Join(",", efEmpty)}], mem=[{string.Join(",", memEmpty)}]");

    // Single-item builder -> replaced by explicit OrderByDescending
    var singleSpec = new ReimplOrderSingleBuilderSpec();
    var efSingle = (await repo.ListAsync(singleSpec)).Select(r => r.Code).ToArray();
    var memSingle = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, singleSpec).Select(r => r.Code).ToArray();
    Check("order-single-builder", efSingle.SequenceEqual([3, 2, 1]) && memSingle.SequenceEqual([3, 2, 1]),
        $"ef=[{string.Join(",", efSingle)}], mem=[{string.Join(",", memSingle)}]");

    // Multi-item builder -> replaced by explicit OrderByDescending
    var multiSpec = new ReimplOrderMultiBuilderSpec();
    var efMulti = (await repo.ListAsync(multiSpec)).Select(r => r.Code).ToArray();
    var memMulti = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, multiSpec).Select(r => r.Code).ToArray();
    Check("order-multi-builder", efMulti.SequenceEqual([3, 2, 1]) && memMulti.SequenceEqual([3, 2, 1]),
        $"ef=[{string.Join(",", efMulti)}], mem=[{string.Join(",", memMulti)}]");

    // Builder OrderByDescending -> cleared to []
    var clearSpec = new ReimplOrderClearBuilderSpec();
    sqlInterceptor.Reset();
    var efClear = await repo.ListAsync(clearSpec);
    var clearSql = sqlInterceptor.Commands.SingleOrDefault() ?? "";
    var memClear = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, clearSpec).Select(r => r.Code).ToArray();
    Check("order-clear-builder", efClear.Count == 3 && !clearSql.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase) && memClear.SequenceEqual([1, 2, 3]),
        $"hasOrderBySql={clearSql.Contains("ORDER BY", StringComparison.OrdinalIgnoreCase)}, mem=[{string.Join(",", memClear)}]");

    // Leading ThenBy -> ArgumentException with 0 SQL
    var thenBySpec = new ReimplOrderEmptyBuilderSpec(OrderTypeEnum.ThenBy);
    sqlInterceptor.Reset();
    var efThenBy = await ThrowsAsync<ArgumentException>(() => repo.ListAsync(thenBySpec));
    var efThenBySql = sqlInterceptor.Commands.Count;
    var memThenBy = Throws<ArgumentException>(() => InMemorySpecificationEvaluator.Default.Evaluate(inMemory, thenBySpec).ToList());
    Check("order-leading-thenby", efThenBy && efThenBySql == 0 && memThenBy,
        $"efThrew={efThenBy}, sql={efThenBySql}, memThrew={memThenBy}");

    // Duplicate primary OrderBy -> DuplicateOrderChainException with 0 SQL
    var dupSpec = new ReimplOrderEmptyBuilderSpec(OrderTypeEnum.OrderBy, OrderTypeEnum.OrderBy);
    sqlInterceptor.Reset();
    var efDup = await ThrowsAsync<DuplicateOrderChainException>(() => repo.ListAsync(dupSpec));
    var efDupSql = sqlInterceptor.Commands.Count;
    var memDup = Throws<DuplicateOrderChainException>(() => InMemorySpecificationEvaluator.Default.Evaluate(inMemory, dupSpec).ToList());
    Check("order-duplicate-chain", efDup && efDupSql == 0 && memDup,
        $"efThrew={efDup}, sql={efDupSql}, memThrew={memDup}");
}

async Task VerifyHasEntityOrderingAsync()
{
    await using var db = new ReimplDbContext(options);
    var repo = new ReimplRepository<Row>(db);
    var inMemory = await db.Rows.AsNoTracking().OrderBy(r => r.Code).ToListAsync();

    var distinctSpec = new ReimplOrderWithDistinctSpec();
    sqlInterceptor.Reset();
    var efDistinct = await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(distinctSpec));
    var efDistinctSql = sqlInterceptor.Commands.Count;
    var memDistinct = Throws<NotSupportedException>(() => InMemorySpecificationEvaluator.Default.Evaluate(inMemory, distinctSpec).ToList());
    Check("has-entity-ordering-distinct", efDistinct && efDistinctSql == 0 && memDistinct,
        $"efThrew={efDistinct}, sql={efDistinctSql}, memThrew={memDistinct}");

    var resultOrderSpec = new ReimplOrderWithResultOrderSpec();
    sqlInterceptor.Reset();
    var efResultOrder = await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(resultOrderSpec));
    var efResultOrderSql = sqlInterceptor.Commands.Count;
    var memResultOrder = Throws<NotSupportedException>(() => InMemorySpecificationEvaluator.Default.Evaluate(inMemory, resultOrderSpec).ToList());
    Check("has-entity-ordering-result-order", efResultOrder && efResultOrderSql == 0 && memResultOrder,
        $"efThrew={efResultOrder}, sql={efResultOrderSql}, memThrew={memResultOrder}");

    var groupBySpec = new ReimplOrderWithGroupBySpec();
    sqlInterceptor.Reset();
    var efGroup = await ThrowsAsync<NotSupportedException>(() => repo.ListAsync(groupBySpec));
    var efGroupSql = sqlInterceptor.Commands.Count;
    var memGroup = Throws<NotSupportedException>(() => InMemorySpecificationEvaluator.Default.Evaluate(inMemory, groupBySpec).ToList());
    Check("has-entity-ordering-groupby", efGroup && efGroupSql == 0 && memGroup,
        $"efThrew={efGroup}, sql={efGroupSql}, memThrew={memGroup}");

    var clearDistinctSpec = new ReimplOrderClearWithDistinctSpec();
    var efClearDistinct = (await repo.ListAsync(clearDistinctSpec)).OrderBy(x => x).ToArray();
    var memClearDistinct = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, clearDistinctSpec).OrderBy(x => x).ToArray();
    Check("has-entity-ordering-clear-distinct", efClearDistinct.SequenceEqual(["A", "B"]) && memClearDistinct.SequenceEqual(["A", "B"]),
        $"ef=[{string.Join(",", efClearDistinct)}], mem=[{string.Join(",", memClearDistinct)}]");
}

async Task VerifyWhereAndSearchAsync()
{
    await using var db = new ReimplDbContext(options);
    var repo = new ReimplRepository<Row>(db);
    var inMemory = await db.Rows.AsNoTracking().OrderBy(r => r.Code).ToListAsync();

    var whereEmpty = new ReimplWhereEmptyBuilderSpec();
    var whereSingle = new ReimplWhereSingleBuilderSpec();
    var whereMulti = new ReimplWhereMultiBuilderSpec();
    var whereClear = new ReimplWhereClearBuilderSpec();

    var efWE = (await repo.ListAsync(whereEmpty)).Select(r => r.Code).ToArray();
    var memWE = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, whereEmpty).Select(r => r.Code).ToArray();
    var valWE = !whereEmpty.IsSatisfiedBy(inMemory[0]) && whereEmpty.IsSatisfiedBy(inMemory[2]);

    var efWS = (await repo.ListAsync(whereSingle)).Select(r => r.Code).ToArray();
    var memWS = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, whereSingle).Select(r => r.Code).ToArray();
    var valWS = !whereSingle.IsSatisfiedBy(inMemory[0]) && whereSingle.IsSatisfiedBy(inMemory[2]);

    var efWM = (await repo.ListAsync(whereMulti)).Select(r => r.Code).ToArray();
    var memWM = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, whereMulti).Select(r => r.Code).ToArray();
    var valWM = !whereMulti.IsSatisfiedBy(inMemory[0]) && whereMulti.IsSatisfiedBy(inMemory[2]);

    var efWC = (await repo.ListAsync(whereClear)).Select(r => r.Code).OrderBy(x => x).ToArray();
    var memWC = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, whereClear).Select(r => r.Code).ToArray();
    var valWC = whereClear.IsSatisfiedBy(inMemory[0]) && whereClear.IsSatisfiedBy(inMemory[2]);

    Check("where-reimpl",
        efWE.SequenceEqual([3]) && memWE.SequenceEqual([3]) && valWE
        && efWS.SequenceEqual([3]) && memWS.SequenceEqual([3]) && valWS
        && efWM.SequenceEqual([3]) && memWM.SequenceEqual([3]) && valWM
        && efWC.SequenceEqual([1, 2, 3]) && memWC.SequenceEqual([1, 2, 3]) && valWC,
        $"empty=[{string.Join(",", efWE)}], single=[{string.Join(",", efWS)}], multi=[{string.Join(",", efWM)}], clear=[{string.Join(",", efWC)}]");

    var searchEmpty = new ReimplSearchEmptyBuilderSpec();
    var searchSingle = new ReimplSearchSingleBuilderSpec();
    var searchClear = new ReimplSearchClearBuilderSpec();

    var efSE = (await repo.ListAsync(searchEmpty)).Select(r => r.Code).ToArray();
    var memSE = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, searchEmpty).Select(r => r.Code).ToArray();
    var valSE = !searchEmpty.IsSatisfiedBy(inMemory[0]) && searchEmpty.IsSatisfiedBy(inMemory[2]);

    var efSS = (await repo.ListAsync(searchSingle)).Select(r => r.Code).ToArray();
    var memSS = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, searchSingle).Select(r => r.Code).ToArray();
    var valSS = !searchSingle.IsSatisfiedBy(inMemory[0]) && searchSingle.IsSatisfiedBy(inMemory[2]);

    var efSC = (await repo.ListAsync(searchClear)).Select(r => r.Code).OrderBy(x => x).ToArray();
    var memSC = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, searchClear).Select(r => r.Code).ToArray();
    var valSC = searchClear.IsSatisfiedBy(inMemory[0]) && searchClear.IsSatisfiedBy(inMemory[2]);

    Check("search-reimpl",
        efSE.SequenceEqual([3]) && memSE.SequenceEqual([3]) && valSE
        && efSS.SequenceEqual([3]) && memSS.SequenceEqual([3]) && valSS
        && efSC.SequenceEqual([1, 2, 3]) && memSC.SequenceEqual([1, 2, 3]) && valSC,
        $"empty=[{string.Join(",", efSE)}], single=[{string.Join(",", efSS)}], clear=[{string.Join(",", efSC)}]");
}

async Task VerifyIncludeAndQueryTagAsync()
{
    await using var db = new ReimplDbContext(options);
    var parentRepo = new ReimplRepository<Parent>(db);
    var rowRepo = new ReimplRepository<Row>(db);

    var includeSpec = new ReimplIncludeSpec();
    var parentsByExpr = await parentRepo.ListAsync(includeSpec);
    var loadedLeaf = parentsByExpr.Single().Children.Single().Leaf?.Label;
    Check("include-reimpl", loadedLeaf == "L1", $"leaf={loadedLeaf ?? "<null>"}");

    var includeStringSpec = new ReimplIncludeStringSpec();
    var parentsByStr = await parentRepo.ListAsync(includeStringSpec);
    var loadedChildren = parentsByStr.Single().Children.Count;
    Check("include-string-reimpl", loadedChildren == 1, $"children={loadedChildren}");

    sqlInterceptor.Reset();
    _ = await rowRepo.ListAsync(new ReimplQueryTagEmptyBuilderSpec());
    var tagSql1 = sqlInterceptor.Commands.SingleOrDefault() ?? "";

    sqlInterceptor.Reset();
    _ = await rowRepo.ListAsync(new ReimplQueryTagSingleBuilderSpec());
    var tagSql2 = sqlInterceptor.Commands.SingleOrDefault() ?? "";

    Check("query-tag-reimpl",
        tagSql1.Contains("-- reimpl-tag", StringComparison.Ordinal)
        && tagSql2.Contains("-- reimpl-override-tag", StringComparison.Ordinal)
        && !tagSql2.Contains("-- builder-tag", StringComparison.Ordinal),
        $"hasTag1={tagSql1.Contains("-- reimpl-tag", StringComparison.Ordinal)}, hasTag2={tagSql2.Contains("-- reimpl-override-tag", StringComparison.Ordinal)}, leakedBuilderTag={tagSql2.Contains("-- builder-tag", StringComparison.Ordinal)}");
}

void VerifyDescribe()
{
    var entityDesc = new ReimplAllDescribeEntitySpec().Describe();
    var expectedEntity = "ReimplAllDescribeEntitySpec: Where(1), Search(1), Include(1), ThenInclude(1), IncludeString(1), OrderBy(1), Distinct, Skip(2), Take(3), PostProcessingAction(entity), AsNoTracking, IgnoreQueryFilters, IgnoreQueryFilters(1), IgnoreAutoIncludes, TagWith(1), Items(1)";
    var projDesc = new ReimplAllDescribeProjectedSpec().Describe();
    var expectedProj = "ReimplAllDescribeProjectedSpec: Select, ResultOrderBy(1), ResultSkip(1), ResultTake(2), PostProcessingAction(result)";
    var nullSafeDesc = new ReimplNullCollectionDescribeSpec().Describe();
    Check("describe-reimpl", entityDesc == expectedEntity && projDesc == expectedProj && nullSafeDesc == "ReimplNullCollectionDescribeSpec: (empty)",
        $"entityOk={entityDesc == expectedEntity}, projOk={projDesc == expectedProj}, nullSafe='{nullSafeDesc}'");
}

async Task VerifySinglePassOrderingOwnershipAsync()
{
    await using var db = new ReimplDbContext(options);
    var repo = new ReimplRepository<Row>(db);
    var factoryRepo = new ReimplFactoryRepository<Row>(new SimpleDbContextFactory(options));
    var inMemory = await db.Rows.AsNoTracking().OrderBy(r => r.Code).ToListAsync();
    var filter = new PageFilter(1, 2);

    var reimplEntityEf = new SinglePassReimplOrderProjectedSpec();
    var efPagedEntity = (await repo.PagedListAsync(reimplEntityEf, filter)).Items.ToArray();

    var reimplEntityFactory = new SinglePassReimplOrderProjectedSpec();
    var factoryPagedEntity = (await factoryRepo.PagedListAsync(reimplEntityFactory, filter)).Items.ToArray();

    var reimplEntityDbSet = new SinglePassReimplOrderProjectedSpec();
    var dbSetPagedEntity = (await db.Rows.ToPagedListAsync(reimplEntityDbSet, filter)).Items.ToArray();

    var reimplEntityMem = new SinglePassReimplOrderProjectedSpec();
    var memPagedEntity = InMemorySpecificationEvaluator.Default.EvaluatePaged(inMemory, reimplEntityMem, filter).Items.ToArray();

    var reimplResultEf = new SinglePassReimplResultOrderProjectedSpec();
    var efPagedResult = (await repo.PagedListAsync(reimplResultEf, filter)).Items.ToArray();

    var reimplGroupEf = new SinglePassReimplGroupedSpec();
    var efPagedGroup = (await repo.PagedListAsync(reimplGroupEf, filter)).Items.ToArray();

    var reimplGroupMem = new SinglePassReimplGroupedSpec();
    var memPagedGroup = InMemorySpecificationEvaluator.Default.EvaluatePaged(inMemory, reimplGroupMem, filter).Items.ToArray();

    var reimplGroupOrdEf = new SinglePassReimplGroupOrderedSpec();
    var efGroupOrd = (await repo.ListAsync(reimplGroupOrdEf)).ToArray();

    var customSkipZeroEf = new CustomSinglePassProjectedSpec(skip: 0, isDistinct: false, entityOrder: true, resultOrder: false);
    var efCustomSkipZero = (await repo.PagedListAsync(customSkipZeroEf, filter)).Items.ToArray();

    var customDistinctEf = new CustomSinglePassProjectedSpec(skip: -1, isDistinct: true, entityOrder: false, resultOrder: false);
    var efCustomDistinct = (await repo.PagedListAsync(customDistinctEf, filter)).Items.ToArray();

    Check("single-pass-ordering-ownership",
        efPagedEntity.SequenceEqual([3, 2]) && reimplEntityEf.OrderEnumerations == 1
        && factoryPagedEntity.SequenceEqual([3, 2]) && reimplEntityFactory.OrderEnumerations == 1
        && dbSetPagedEntity.SequenceEqual([3, 2]) && reimplEntityDbSet.OrderEnumerations == 1
        && memPagedEntity.SequenceEqual([3, 2]) && reimplEntityMem.OrderEnumerations == 1
        && efPagedResult.SequenceEqual([3, 2]) && reimplResultEf.ResultOrderEnumerations == 1 && reimplResultEf.OrderEnumerations <= 1
        && efPagedGroup.SequenceEqual(["B", "A"]) && reimplGroupEf.OrderEnumerations <= 1 && reimplGroupEf.ResultOrderEnumerations == 1
        && memPagedGroup.SequenceEqual(["B", "A"]) && reimplGroupMem.OrderEnumerations <= 1 && reimplGroupMem.ResultOrderEnumerations == 1
        && efGroupOrd.SequenceEqual(["B", "A"]) && reimplGroupOrdEf.OrderEnumerations <= 1 && reimplGroupOrdEf.ResultOrderEnumerations <= 1
        && efCustomSkipZero.SequenceEqual([3, 2]) && customSkipZeroEf.OrderEnumerations == 1 && customSkipZeroEf.ResultOrderEnumerations <= 1
        && efCustomDistinct.Length == 2 && customDistinctEf.OrderEnumerations <= 1 && customDistinctEf.ResultOrderEnumerations <= 1,
        $"reimplEf={reimplEntityEf.OrderEnumerations}, factory={reimplEntityFactory.OrderEnumerations}, dbSet={reimplEntityDbSet.OrderEnumerations}, mem={reimplEntityMem.OrderEnumerations}, resultEf=({reimplResultEf.OrderEnumerations},{reimplResultEf.ResultOrderEnumerations}), groupEf=({reimplGroupEf.OrderEnumerations},{reimplGroupEf.ResultOrderEnumerations}), groupMem=({reimplGroupMem.OrderEnumerations},{reimplGroupMem.ResultOrderEnumerations}), groupOrdEf=({reimplGroupOrdEf.OrderEnumerations},{reimplGroupOrdEf.ResultOrderEnumerations}), skip0=({customSkipZeroEf.OrderEnumerations},{customSkipZeroEf.ResultOrderEnumerations}), distinct=({customDistinctEf.OrderEnumerations},{customDistinctEf.ResultOrderEnumerations})");
}

async Task VerifyNormalFastPathControlAsync()
{
    await using var db = new ReimplDbContext(options);
    var repo = new ReimplRepository<Row>(db);
    var inMemory = await db.Rows.AsNoTracking().OrderBy(r => r.Code).ToListAsync();

    var builtIn = Specification.For<Row>(q => q.Where(r => r.Code >= 2).OrderByDescending(r => r.Code).TagWith("ctrl"));
    var ef = (await repo.ListAsync(builtIn)).Select(r => r.Code).ToArray();
    var mem = InMemorySpecificationEvaluator.Default.Evaluate(inMemory, builtIn).Select(r => r.Code).ToArray();
    var valid = !builtIn.IsSatisfiedBy(inMemory[0]) && builtIn.IsSatisfiedBy(inMemory[1]);
    var desc = builtIn.Describe();
    Check("normal-fast-path-control",
        ef.SequenceEqual([3, 2]) && mem.SequenceEqual([3, 2]) && valid && desc == "Specification<Row>: Where(1), OrderBy(1), TagWith(1)",
        $"ef=[{string.Join(",", ef)}], mem=[{string.Join(",", mem)}], valid={valid}, desc='{desc}'");
}

static bool Throws<TException>(Action action) where TException : Exception
{
    try { action(); return false; }
    catch (TException) { return true; }
    catch { return false; }
}

static async Task<bool> ThrowsAsync<TException>(Func<Task> action) where TException : Exception
{
    try { await action(); return false; }
    catch (TException) { return true; }
    catch { return false; }
}

public sealed class Row
{
    public int Id { get; set; }
    public int Code { get; set; }
    public string Name { get; set; } = "";
    public string Group { get; set; } = "";
}

public sealed class Parent
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public List<Child> Children { get; set; } = [];
}

public sealed class Child
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int ParentId { get; set; }
    public Leaf? Leaf { get; set; }
}

public sealed class Leaf
{
    public int Id { get; set; }
    public string Label { get; set; } = "";
    public int ChildId { get; set; }
}

public sealed class ReimplDbContext(DbContextOptions<ReimplDbContext> options) : DbContext(options)
{
    public DbSet<Row> Rows => Set<Row>();
    public DbSet<Parent> Parents => Set<Parent>();
    public DbSet<Child> Children => Set<Child>();
    public DbSet<Leaf> Leaves => Set<Leaf>();
}

public sealed class SimpleDbContextFactory(DbContextOptions<ReimplDbContext> options) : IDbContextFactory<ReimplDbContext>
{
    public ReimplDbContext CreateDbContext() => new(options);
}

public sealed class ReimplRepository<T>(DbContext dbContext) : RepositoryBase<T>(dbContext) where T : class;

public sealed class ReimplFactoryRepository<T>(IDbContextFactory<ReimplDbContext> factory)
    : ContextFactoryRepositoryBaseOfT<T, ReimplDbContext>(factory) where T : class;

public sealed record PageFilter(int? Page, int? PageSize) : IPagingFilter;

public sealed class SqlCaptureInterceptor : DbCommandInterceptor
{
    public List<string> Commands { get; } = [];
    public void Reset() => Commands.Clear();

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Commands.Add(command.CommandText);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return new ValueTask<InterceptionResult<DbDataReader>>(result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Commands.Add(command.CommandText);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return new ValueTask<InterceptionResult<object>>(result);
    }
}

public sealed class SinglePassEnumerable<T>(params T[] items) : IEnumerable<T>
{
    public int Enumerations { get; private set; }

    public IEnumerator<T> GetEnumerator()
    {
        Enumerations++;
        if (Enumerations > 1)
        {
            throw new InvalidOperationException($"Sequence was enumerated {Enumerations} times (expected single-pass).");
        }

        foreach (var item in items)
        {
            yield return item;
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

sealed class ReimplOrderEmptyBuilderSpec(params OrderTypeEnum[] steps) : Specification<Row>, ISpecification<Row>
{
    IEnumerable<OrderExpressionInfo<Row>> ISpecification<Row>.OrderExpressions =>
        steps.Select(s => OrderExpressionInfo<Row>.Create(r => r.Code, s));
}

sealed class ReimplOrderSingleBuilderSpec : Specification<Row>, ISpecification<Row>
{
    public ReimplOrderSingleBuilderSpec() => Query.OrderBy(r => r.Code);
    IEnumerable<OrderExpressionInfo<Row>> ISpecification<Row>.OrderExpressions =>
        [OrderExpressionInfo<Row>.Create(r => r.Code, OrderTypeEnum.OrderByDescending)];
}

sealed class ReimplOrderMultiBuilderSpec : Specification<Row>, ISpecification<Row>
{
    public ReimplOrderMultiBuilderSpec() => Query.OrderBy(r => r.Group).ThenBy(r => r.Code);
    IEnumerable<OrderExpressionInfo<Row>> ISpecification<Row>.OrderExpressions =>
        [OrderExpressionInfo<Row>.Create(r => r.Code, OrderTypeEnum.OrderByDescending)];
}

sealed class ReimplOrderClearBuilderSpec : Specification<Row>, ISpecification<Row>
{
    public ReimplOrderClearBuilderSpec() => Query.OrderByDescending(r => r.Code);
    IEnumerable<OrderExpressionInfo<Row>> ISpecification<Row>.OrderExpressions => [];
}

sealed class ReimplOrderWithDistinctSpec : Specification<Row, int>, ISpecification<Row>
{
    public ReimplOrderWithDistinctSpec() => Query.Select(r => r.Code).Distinct();
    IEnumerable<OrderExpressionInfo<Row>> ISpecification<Row>.OrderExpressions =>
        [OrderExpressionInfo<Row>.Create(r => r.Code, OrderTypeEnum.OrderBy)];
}

sealed class ReimplOrderWithResultOrderSpec : Specification<Row, int>, ISpecification<Row>
{
    public ReimplOrderWithResultOrderSpec() => Query.Select(r => r.Code).OrderBy(x => x);
    IEnumerable<OrderExpressionInfo<Row>> ISpecification<Row>.OrderExpressions =>
        [OrderExpressionInfo<Row>.Create(r => r.Code, OrderTypeEnum.OrderBy)];
}

sealed class ReimplOrderWithGroupBySpec : Specification<Row, string>, ISpecification<Row>
{
    public ReimplOrderWithGroupBySpec() => Query.GroupBy(r => r.Group).Select(g => g.Key);
    IEnumerable<OrderExpressionInfo<Row>> ISpecification<Row>.OrderExpressions =>
        [OrderExpressionInfo<Row>.Create(r => r.Code, OrderTypeEnum.OrderBy)];
}

#pragma warning disable OSPEC002 // Deliberately clears builder OrderBy via explicit ISpecification<Row>.OrderExpressions => []
sealed class ReimplOrderClearWithDistinctSpec : Specification<Row, string>, ISpecification<Row>
{
    public ReimplOrderClearWithDistinctSpec() => Query.OrderBy(r => r.Code).Select(r => r.Group).Distinct();
    IEnumerable<OrderExpressionInfo<Row>> ISpecification<Row>.OrderExpressions => [];
}
#pragma warning restore OSPEC002

sealed class ReimplWhereEmptyBuilderSpec : Specification<Row>, ISpecification<Row>
{
    IEnumerable<WhereExpressionInfo<Row>> ISpecification<Row>.WhereExpressions => [new WhereExpressionInfo<Row>(r => r.Code == 3)];
}

sealed class ReimplWhereSingleBuilderSpec : Specification<Row>, ISpecification<Row>
{
    public ReimplWhereSingleBuilderSpec() => Query.Where(r => r.Code == 1);
    IEnumerable<WhereExpressionInfo<Row>> ISpecification<Row>.WhereExpressions => [new WhereExpressionInfo<Row>(r => r.Code == 3)];
}

sealed class ReimplWhereMultiBuilderSpec : Specification<Row>, ISpecification<Row>
{
    public ReimplWhereMultiBuilderSpec() => Query.Where(r => r.Code >= 1).Where(r => r.Code <= 2);
    IEnumerable<WhereExpressionInfo<Row>> ISpecification<Row>.WhereExpressions => [new WhereExpressionInfo<Row>(r => r.Code == 3)];
}

sealed class ReimplWhereClearBuilderSpec : Specification<Row>, ISpecification<Row>
{
    public ReimplWhereClearBuilderSpec() => Query.Where(r => r.Code == 1);
    IEnumerable<WhereExpressionInfo<Row>> ISpecification<Row>.WhereExpressions => [];
}

sealed class ReimplSearchEmptyBuilderSpec : Specification<Row>, ISpecification<Row>
{
    IEnumerable<SearchExpressionInfo<Row>> ISpecification<Row>.SearchCriterias => [new SearchExpressionInfo<Row>(r => r.Name, "%gam%")];
}

sealed class ReimplSearchSingleBuilderSpec : Specification<Row>, ISpecification<Row>
{
    public ReimplSearchSingleBuilderSpec() => Query.Search(r => r.Name, "%alp%");
    IEnumerable<SearchExpressionInfo<Row>> ISpecification<Row>.SearchCriterias => [new SearchExpressionInfo<Row>(r => r.Name, "%gam%")];
}

sealed class ReimplSearchClearBuilderSpec : Specification<Row>, ISpecification<Row>
{
    public ReimplSearchClearBuilderSpec() => Query.Search(r => r.Name, "%alp%");
    IEnumerable<SearchExpressionInfo<Row>> ISpecification<Row>.SearchCriterias => [];
}

sealed class ReimplIncludeSpec : Specification<Parent>, ISpecification<Parent>
{
    public ReimplIncludeSpec() => Query.AsNoTracking();
    IEnumerable<IncludeExpressionInfo<Parent>> ISpecification<Parent>.IncludeExpressions =>
        [IncludeExpressionInfo<Parent>.Include(p => p.Children), IncludeExpressionInfo<Parent>.ThenIncludeAfterEnumerable<Child, Leaf?>(c => c.Leaf)];
}

sealed class ReimplIncludeStringSpec : Specification<Parent>, ISpecification<Parent>
{
    public ReimplIncludeStringSpec() => Query.AsNoTracking();
    IEnumerable<string> ISpecification<Parent>.IncludeStrings => ["Children"];
}

sealed class ReimplQueryTagEmptyBuilderSpec : Specification<Row>, ISpecification<Row>
{
    IEnumerable<string> ISpecification<Row>.QueryTags => ["reimpl-tag"];
}

sealed class ReimplQueryTagSingleBuilderSpec : Specification<Row>, ISpecification<Row>
{
    public ReimplQueryTagSingleBuilderSpec() => Query.TagWith("builder-tag");
    IEnumerable<string> ISpecification<Row>.QueryTags => ["reimpl-override-tag"];
}

sealed class ReimplAllDescribeEntitySpec : Specification<Parent>, ISpecification<Parent>
{
    private readonly Dictionary<string, object> _customItems = new() { ["k"] = 1 };

    IEnumerable<WhereExpressionInfo<Parent>> ISpecification<Parent>.WhereExpressions => [new WhereExpressionInfo<Parent>(p => p.Id > 0)];
    IEnumerable<SearchExpressionInfo<Parent>> ISpecification<Parent>.SearchCriterias => [new SearchExpressionInfo<Parent>(p => p.Name, "%P%")];
    IEnumerable<IncludeExpressionInfo<Parent>> ISpecification<Parent>.IncludeExpressions =>
        [IncludeExpressionInfo<Parent>.Include(p => p.Children), IncludeExpressionInfo<Parent>.ThenIncludeAfterEnumerable<Child, Leaf?>(c => c.Leaf)];
    IEnumerable<string> ISpecification<Parent>.IncludeStrings => ["Children"];
    IEnumerable<OrderExpressionInfo<Parent>> ISpecification<Parent>.OrderExpressions => [OrderExpressionInfo<Parent>.Create(p => p.Id, OrderTypeEnum.OrderBy)];
    bool ISpecification<Parent>.IsDistinct => true;
    int ISpecification<Parent>.Skip => 2;
    int ISpecification<Parent>.Take => 3;
    Func<IEnumerable<Parent>, IEnumerable<Parent>>? ISpecification<Parent>.PostProcessingAction => xs => xs;
    bool ISpecification<Parent>.AsNoTracking => true;
    bool ISpecification<Parent>.IgnoreQueryFilters => true;
    IEnumerable<string> ISpecification<Parent>.IgnoredQueryFilters => ["SoftDelete"];
    bool ISpecification<Parent>.IgnoreAutoIncludes => true;
    IEnumerable<string> ISpecification<Parent>.QueryTags => ["tag1"];
    Dictionary<string, object> ISpecification<Parent>.Items => _customItems;
}

#pragma warning disable OSPEC001 // Deliberately supplies Selector via explicit ISpecification<Row, int>.Selector
sealed class ReimplAllDescribeProjectedSpec : Specification<Row, int>, ISpecification<Row, int>
{
    Expression<Func<Row, int>>? ISpecification<Row, int>.Selector => r => r.Code;
    IEnumerable<OrderExpressionInfo<int>> ISpecification<Row, int>.ResultOrderExpressions => [OrderExpressionInfo<int>.Create(x => x, OrderTypeEnum.OrderBy)];
    int ISpecification<Row, int>.ResultSkip => 1;
    int ISpecification<Row, int>.ResultTake => 2;
    Func<IEnumerable<int>, IEnumerable<int>>? ISpecification<Row, int>.PostProcessingAction => xs => xs;
}
#pragma warning restore OSPEC001

sealed class ReimplNullCollectionDescribeSpec : Specification<Parent>, ISpecification<Parent>
{
    IEnumerable<WhereExpressionInfo<Parent>> ISpecification<Parent>.WhereExpressions => null!;
    IEnumerable<SearchExpressionInfo<Parent>> ISpecification<Parent>.SearchCriterias => null!;
    IEnumerable<IncludeExpressionInfo<Parent>> ISpecification<Parent>.IncludeExpressions => null!;
    IEnumerable<string> ISpecification<Parent>.IncludeStrings => null!;
    IEnumerable<OrderExpressionInfo<Parent>> ISpecification<Parent>.OrderExpressions => null!;
    IEnumerable<string> ISpecification<Parent>.IgnoredQueryFilters => null!;
    IEnumerable<string> ISpecification<Parent>.QueryTags => null!;
    Dictionary<string, object> ISpecification<Parent>.Items => null!;
}

sealed class SinglePassReimplOrderProjectedSpec : Specification<Row, int>, ISpecification<Row>
{
    private readonly SinglePassEnumerable<OrderExpressionInfo<Row>> _orders =
        new(OrderExpressionInfo<Row>.Create(r => r.Code, OrderTypeEnum.OrderByDescending));

    public SinglePassReimplOrderProjectedSpec() => Query.Select(r => r.Code);
    public int OrderEnumerations => _orders.Enumerations;
    IEnumerable<OrderExpressionInfo<Row>> ISpecification<Row>.OrderExpressions => _orders;
}

sealed class SinglePassReimplResultOrderProjectedSpec : Specification<Row, int>, ISpecification<Row, int>
{
    private readonly SinglePassEnumerable<OrderExpressionInfo<Row>> _orders = new();
    private readonly SinglePassEnumerable<OrderExpressionInfo<int>> _resultOrders =
        new(OrderExpressionInfo<int>.Create(x => x, OrderTypeEnum.OrderByDescending));

    public SinglePassReimplResultOrderProjectedSpec() => Query.Select(r => r.Code);
    public int OrderEnumerations => _orders.Enumerations;
    public int ResultOrderEnumerations => _resultOrders.Enumerations;
    IEnumerable<OrderExpressionInfo<Row>> ISpecification<Row>.OrderExpressions => _orders;
    IEnumerable<OrderExpressionInfo<int>> ISpecification<Row, int>.ResultOrderExpressions => _resultOrders;
}

sealed class SinglePassReimplGroupedSpec : Specification<Row, string>, ISpecification<Row, string>
{
    private readonly SinglePassEnumerable<OrderExpressionInfo<Row>> _orders = new();
    private readonly SinglePassEnumerable<OrderExpressionInfo<string>> _resultOrders =
        new(OrderExpressionInfo<string>.Create(x => x, OrderTypeEnum.OrderByDescending));

    public SinglePassReimplGroupedSpec() => Query.GroupBy(r => r.Group).Select(g => g.Key);
    public int OrderEnumerations => _orders.Enumerations;
    public int ResultOrderEnumerations => _resultOrders.Enumerations;
    IEnumerable<OrderExpressionInfo<Row>> ISpecification<Row>.OrderExpressions => _orders;
    IEnumerable<OrderExpressionInfo<string>> ISpecification<Row, string>.ResultOrderExpressions => _resultOrders;
}

sealed class SinglePassReimplGroupOrderedSpec : Specification<Row, string>, ISpecification<Row, string>
{
    private readonly SinglePassEnumerable<OrderExpressionInfo<Row>> _orders = new();
    private readonly SinglePassEnumerable<OrderExpressionInfo<string>> _resultOrders = new();

    public SinglePassReimplGroupOrderedSpec() => Query.GroupBy(r => r.Group).OrderByDescending(g => g.Key).Select(g => g.Key);
    public int OrderEnumerations => _orders.Enumerations;
    public int ResultOrderEnumerations => _resultOrders.Enumerations;
    IEnumerable<OrderExpressionInfo<Row>> ISpecification<Row>.OrderExpressions => _orders;
    IEnumerable<OrderExpressionInfo<string>> ISpecification<Row, string>.ResultOrderExpressions => _resultOrders;
}

sealed class CustomSinglePassProjectedSpec(int skip, bool isDistinct, bool entityOrder, bool resultOrder) : ISpecification<Row, int>
{
    private readonly SinglePassEnumerable<OrderExpressionInfo<Row>> _orders = entityOrder
        ? new(OrderExpressionInfo<Row>.Create(r => r.Code, OrderTypeEnum.OrderByDescending))
        : new();
    private readonly SinglePassEnumerable<OrderExpressionInfo<int>> _resultOrders = resultOrder
        ? new(OrderExpressionInfo<int>.Create(x => x, OrderTypeEnum.OrderByDescending))
        : new();

    public int OrderEnumerations => _orders.Enumerations;
    public int ResultOrderEnumerations => _resultOrders.Enumerations;

    public Expression<Func<Row, int>>? Selector => r => r.Code;
    public Expression<Func<Row, IEnumerable<int>>>? SelectorMany => null;
    public Func<IEnumerable<int>, IEnumerable<int>>? PostProcessingAction => null;
    Func<IEnumerable<Row>, IEnumerable<Row>>? ISpecification<Row>.PostProcessingAction => null;
    public IEnumerable<OrderExpressionInfo<int>> ResultOrderExpressions => _resultOrders;
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Row>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Row>> OrderExpressions => _orders;
    public IEnumerable<IncludeExpressionInfo<Row>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Row>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => skip;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public bool IsDistinct => isDistinct;
    public IEnumerable<int> Evaluate(IEnumerable<Row> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    IEnumerable<Row> ISpecification<Row>.Evaluate(IEnumerable<Row> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, (ISpecification<Row>)this);
    public bool IsSatisfiedBy(Row entity) => true;
    public PagedResult<int> EvaluatePaged(IEnumerable<Row> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public PagedResult<int> EvaluatePaged(IEnumerable<Row> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
    PagedResult<Row> ISpecification<Row>.EvaluatePaged(IEnumerable<Row> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Row>)this, filter);
    PagedResult<Row> ISpecification<Row>.EvaluatePaged(IEnumerable<Row> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Row>)this, filter, settings);
}
