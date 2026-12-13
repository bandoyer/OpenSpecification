// Self-checking driver for SpecificationEvaluationStage (Full / CriteriaOnly) and IEvaluator / IInMemoryEvaluator stage
// participation across EF Core (SQL Server) and In-Memory evaluation.
// Prints deterministic "label: result" lines and exits non-zero on any assertion mismatch.
using System.Data.Common;
using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

const string Catalog = "VerifySpecificationEvaluationStagesEFCore";

var server = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER");
if (string.IsNullOrEmpty(server))
{
    Console.Error.WriteLine("SPECIFICATION_TEST_SQL_SERVER is unset; verify run sets it.");
    return 2;
}

var sqlCapture = new SqlCaptureInterceptor();
var connectionString = new SqlConnectionStringBuilder(server) { InitialCatalog = Catalog }.ToString();
var options = new DbContextOptionsBuilder<StageContext>()
    .UseSqlServer(connectionString)
    .AddInterceptors(sqlCapture)
    .Options;

await using (var db = new StageContext(options))
{
    await db.Database.EnsureDeletedAsync();
    await db.Database.EnsureCreatedAsync();

    var alpha = new Company { Name = "Alpha" };
    var beta = new Company { Name = "Beta" };
    db.Companies.AddRange(alpha, beta);
    db.Products.AddRange(
        new Product { Name = "P01", Category = "Cat-1", Price = 10, Company = alpha },
        new Product { Name = "P02", Category = "Cat-1", Price = 20, Company = alpha },
        new Product { Name = "P03", Category = "Cat-2", Price = 30, Company = alpha },
        new Product { Name = "P04", Category = "Cat-2", Price = 40, Company = beta },
        new Product { Name = "P05", Category = "Cat-3", Price = 50, Company = beta });
    await db.SaveChangesAsync();
}

var exitCode = 0;
try
{
    await StageDriver.Run(options, sqlCapture);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"FAIL: {ex}");
    exitCode = 1;
}
finally
{
    await using var cleanup = new StageContext(options);
    await cleanup.Database.EnsureDeletedAsync();
}

return exitCode;

static class StageDriver
{
    private static int _failures;

    private static void Check(string label, string actual, string expected)
    {
        Console.WriteLine($"{label}: {actual}");
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"MISMATCH [{label}]: expected '{expected}' but got '{actual}'");
            _failures++;
        }
    }

    public static async Task Run(DbContextOptions<StageContext> options, SqlCaptureInterceptor sqlCapture)
    {
        RunContractSurfaceChecks();
        RunBuiltInMatrixChecks();
        await RunEfCoreStageQueryChecks(options);
        await RunCustomEvaluatorsAndOverridesChecks(options);
        await RunInvalidStageFailureChecks(options, sqlCapture);

        if (_failures > 0)
        {
            throw new InvalidOperationException($"{_failures} check(s) failed.");
        }
    }

    private static void RunContractSurfaceChecks()
    {
        var enumType = typeof(SpecificationEvaluationStage);
        var enumOk = enumType.IsPublic
            && enumType.IsEnum
            && enumType.Namespace == "OpenSpecification"
            && enumType.GetCustomAttribute<FlagsAttribute>() is null
            && Enum.GetNames<SpecificationEvaluationStage>().SequenceEqual(["Full", "CriteriaOnly"])
            && (int)SpecificationEvaluationStage.Full == 0
            && (int)SpecificationEvaluationStage.CriteriaOnly == 1;

        static bool HasStageParam(MethodInfo? method, int index)
        {
            if (method is null) return false;
            var ps = method.GetParameters();
            return ps.Length > index
                && ps[index].ParameterType == typeof(SpecificationEvaluationStage)
                && ps[index].HasDefaultValue
                && Equals(ps[index].DefaultValue, SpecificationEvaluationStage.Full);
        }

        var iSpecEvalGetQuery = typeof(ISpecificationEvaluator)
            .GetMethods()
            .SingleOrDefault(m => m.Name == "GetQuery" && m.GetGenericArguments().Length == 1);
        var specEvalGetQuery = typeof(SpecificationEvaluator)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .SingleOrDefault(m => m.Name == "GetQuery" && m.GetGenericArguments().Length == 1);
        var repoApply = typeof(RepositoryBase<Product>)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
            .SingleOrDefault(m => m.Name == "ApplySpecification" && !m.IsGenericMethod);
        var factoryApply = typeof(ContextFactoryRepositoryBase<Product, StageContext>)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
            .SingleOrDefault(m => m.Name == "ApplySpecification" && !m.IsGenericMethod);

        var sigsOk = HasStageParam(iSpecEvalGetQuery, 2)
            && HasStageParam(specEvalGetQuery, 2)
            && HasStageParam(repoApply, 1)
            && HasStageParam(factoryApply, 2);

        var iEvalApplies = typeof(IEvaluator).GetMethod("AppliesTo", [typeof(SpecificationEvaluationStage)])?.ReturnType == typeof(bool)
            && typeof(IEvaluator).GetProperty("IsCriteriaEvaluator") is null;
        var iMemApplies = typeof(IInMemoryEvaluator).GetMethod("AppliesTo", [typeof(SpecificationEvaluationStage)])?.ReturnType == typeof(bool);

        var iMemSpecEvaluateMethods = typeof(IInMemorySpecificationEvaluator)
            .GetMethods()
            .Where(m => m.Name == "Evaluate")
            .ToArray();
        var iMemSpecUnchanged = iMemSpecEvaluateMethods.Length == 2
            && iMemSpecEvaluateMethods.All(m => m.GetParameters().Length == 2);

        Check(
            "contract-surface",
            $"enum={enumOk}; sigs={sigsOk}; iEval={iEvalApplies}; iMem={iMemApplies}; iMemSpecEvaluate={iMemSpecUnchanged}",
            "enum=True; sigs=True; iEval=True; iMem=True; iMemSpecEvaluate=True");
    }

    private static void RunBuiltInMatrixChecks()
    {
        static string Bits(bool full, bool criteria, bool former2, bool unknown99)
            => $"{(full ? '1' : '0')}{(criteria ? '1' : '0')}{(former2 ? '1' : '0')}{(unknown99 ? '1' : '0')}";

        static string EvalBits(IEvaluator e) => Bits(
            e.AppliesTo(SpecificationEvaluationStage.Full),
            e.AppliesTo(SpecificationEvaluationStage.CriteriaOnly),
            e.AppliesTo((SpecificationEvaluationStage)2),
            e.AppliesTo((SpecificationEvaluationStage)99));

        static string MemBits(IInMemoryEvaluator e) => Bits(
            e.AppliesTo(SpecificationEvaluationStage.Full),
            e.AppliesTo(SpecificationEvaluationStage.CriteriaOnly),
            e.AppliesTo((SpecificationEvaluationStage)2),
            e.AppliesTo((SpecificationEvaluationStage)99));

        var bothStagesEf = new IEvaluator[]
        {
            WhereEvaluator.Instance,
            SearchEvaluator.Instance,
            AsNoTrackingEvaluator.Instance,
            AsNoTrackingWithIdentityResolutionEvaluator.Instance,
            AsTrackingEvaluator.Instance,
            IgnoreQueryFiltersEvaluator.Instance,
            IgnoreAutoIncludesEvaluator.Instance,
            AsSplitQueryEvaluator.Instance,
            QueryTagEvaluator.Instance,
        };

        var bothStagesOk = bothStagesEf.All(e => EvalBits(e) == "1100")
            && MemBits(WhereEvaluator.Instance) == "1100"
            && MemBits(SearchMemoryEvaluator.Instance) == "1100";
        var distinctBits = $"{EvalBits(DistinctEvaluator.Instance)}/{MemBits(DistinctEvaluator.Instance)}";
        var includeBits = $"{EvalBits(IncludeEvaluator.Instance)}/{EvalBits(IncludeStringEvaluator.Instance)}";
        var orderPageBits = $"{EvalBits(OrderEvaluator.Instance)}/{MemBits(OrderEvaluator.Instance)}/{EvalBits(PaginationEvaluator.Instance)}/{MemBits(PaginationEvaluator.Instance)}";

        Check(
            "builtin-stage-matrix",
            $"both={bothStagesOk}; distinct={distinctBits}; include={includeBits}; orderPage={orderPageBits}",
            "both=True; distinct=1100/1100; include=1000/1000; orderPage=1000/1000/1000/1000");
    }

    private static async Task RunEfCoreStageQueryChecks(DbContextOptions<StageContext> options)
    {
        await using var db = new StageContext(options);
        var repo = new ProductRepository(db);
        var factoryRepo = new ProductFactoryRepository(new SimpleContextFactory(options));

        var entitySpec = new Specification<Product>();
        entitySpec.Query.Where(p => p.Price >= 20).Include(p => p.Company).OrderBy(p => p.Name).Skip(1).Take(2);
        var list = await repo.ListAsync(entitySpec);
        var count = await repo.CountAsync(entitySpec);
        var any = await repo.AnyAsync(entitySpec);
        var dbSetCount = await db.Products.CountAsync(entitySpec);

        var pageSpec = new Specification<Product>();
        pageSpec.Query.Where(p => p.Price >= 20).OrderBy(p => p.Name);
        var page = await repo.PagedListAsync(pageSpec, new PagingFilter { Page = 1, PageSize = 2 });

        var groupSpec = new Specification<Product, CategoryCount>();
        groupSpec.Query
            .Where(p => p.Price >= 10)
            .Include(p => p.Company)
            .GroupBy(p => p.Category)
            .OrderBy(g => g.Key)
            .Select(g => new CategoryCount(g.Key, g.Count()));
        var groups = await factoryRepo.ListAsync(groupSpec);

        // Identity projection with Include + post-projection OrderBy verifies Full keeps Include while applying post-projection ordering and paging after Select.
        var identitySpec = new Specification<Product, Product>();
        identitySpec.Query
            .Where(p => p.Price >= 20)
            .Include(p => p.Company)
            .Select(p => p)
            .OrderByDescending(p => p.Price)
            .Skip(1)
            .Take(2);
        // Clear the change tracker so navigation fix-up from the earlier entitySpec query cannot mask a missing Include.
        db.ChangeTracker.Clear();
        var identityResult = await repo.ListAsync(identitySpec);
        var identityHasCompany = identityResult.All(p => p.Company is not null);

        var distinctSpec = new Specification<Product, string>();
        distinctSpec.Query.Select(p => p.Category).Distinct().OrderBy(c => c);
        var categories = await db.Products.ToListAsync(distinctSpec);

        Check(
            "efcore-stage-queries",
            $"list=[{string.Join(",", list.Select(p => p.Name))}]; count={count}; any={any}; dbSetCount={dbSetCount}; page={page.Items.Count}/{page.Pagination.TotalItems}; groups=[{string.Join(",", groups.Select(g => $"{g.Category}:{g.Count}"))}]; identity=[{string.Join(",", identityResult.Select(p => p.Name))}]/{identityHasCompany}; distinct=[{string.Join(",", categories)}]",
            "list=[P03,P04]; count=4; any=True; dbSetCount=4; page=2/4; groups=[Cat-1:2,Cat-2:2,Cat-3:1]; identity=[P04,P03]/True; distinct=[Cat-1,Cat-2,Cat-3]");
    }

    private static async Task RunCustomEvaluatorsAndOverridesChecks(DbContextOptions<StageContext> options)
    {
        await using var db = new StageContext(options);

        // 1. Custom IEvaluator stage participation & registered order in EF Core
        var efCalls = new List<string>();
        var efEvaluator = new SpecificationEvaluator(
        [
            WhereEvaluator.Instance,
            new StageRecordingEvaluator("all", static s => s is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly, efCalls),
            new StageRecordingEvaluator("full", static s => s == SpecificationEvaluationStage.Full, efCalls),
            new StageRecordingEvaluator("criteria", static s => s == SpecificationEvaluationStage.CriteriaOnly, efCalls),
            IncludeEvaluator.Instance,
            OrderEvaluator.Instance,
            PaginationEvaluator.Instance,
        ]);

        var plainSpec = new Specification<Product>();
        plainSpec.Query.Where(p => p.Price > 0);

        efCalls.Clear();
        _ = efEvaluator.GetQuery(db.Products, plainSpec, SpecificationEvaluationStage.Full).ToQueryString();
        var efFull = string.Join(",", efCalls);

        efCalls.Clear();
        _ = efEvaluator.GetQuery(db.Products, plainSpec, SpecificationEvaluationStage.CriteriaOnly).ToQueryString();
        var efCriteria = string.Join(",", efCalls);

        var plainProjSpec = new Specification<Product, string>();
        plainProjSpec.Query.Select(p => p.Name);
        efCalls.Clear();
        _ = efEvaluator.GetQuery(db.Products, plainProjSpec).ToQueryString();
        var efPlainProj = string.Join(",", efCalls);

        var distinctProjSpec = new Specification<Product, string>();
        distinctProjSpec.Query.Select(p => p.Category).Distinct();
        efCalls.Clear();
        _ = efEvaluator.GetQuery(db.Products, distinctProjSpec).ToQueryString();
        var efDistinct = string.Join(",", efCalls);

        var orderResultSpec = new Specification<Product, string>();
        orderResultSpec.Query.Select(p => p.Name).OrderBy(n => n);
        efCalls.Clear();
        _ = efEvaluator.GetQuery(db.Products, orderResultSpec).ToQueryString();
        var efOrderResult = string.Join(",", efCalls);

        var groupSpec = new Specification<Product, string>();
        groupSpec.Query.GroupBy(p => p.Category).Select(g => g.Key);
        efCalls.Clear();
        _ = efEvaluator.GetQuery(db.Products, groupSpec).ToQueryString();
        var efGroup = string.Join(",", efCalls);

        Check(
            "custom-ef-evaluators",
            $"full=[{efFull}]; criteria=[{efCriteria}]; plainProj=[{efPlainProj}]; distinct=[{efDistinct}]; orderResult=[{efOrderResult}]; group=[{efGroup}]",
            "full=[all,full]; criteria=[all,criteria]; plainProj=[all,full]; distinct=[all,full]; orderResult=[all,full]; group=[all,criteria]");

        // 2. Custom IInMemoryEvaluator stage participation and virtual Evaluate<T> interception
        var memCalls = new List<string>();
        var memEvaluator = new InMemorySpecificationEvaluator(
        [
            WhereEvaluator.Instance,
            new StageRecordingMemoryEvaluator("all", static s => s is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly, memCalls),
            new StageRecordingMemoryEvaluator("full", static s => s == SpecificationEvaluationStage.Full, memCalls),
            new StageRecordingMemoryEvaluator("criteria", static s => s == SpecificationEvaluationStage.CriteriaOnly, memCalls),
            DistinctEvaluator.Instance,
            OrderEvaluator.Instance,
            PaginationEvaluator.Instance,
        ]);
        var memItems = await db.Products.AsNoTracking().ToListAsync();

        memCalls.Clear();
        _ = memEvaluator.Evaluate(memItems, plainSpec).ToList();
        var memFull = string.Join(",", memCalls);

        memCalls.Clear();
        _ = memEvaluator.Evaluate(memItems, plainProjSpec).ToList();
        var memPlainProj = string.Join(",", memCalls);

        memCalls.Clear();
        _ = memEvaluator.Evaluate(memItems, distinctProjSpec).ToList();
        var memDistinct = string.Join(",", memCalls);

        memCalls.Clear();
        _ = memEvaluator.Evaluate(memItems, orderResultSpec).ToList();
        var memOrderResult = string.Join(",", memCalls);

        memCalls.Clear();
        _ = memEvaluator.Evaluate(memItems, groupSpec).ToList();
        var memGroup = string.Join(",", memCalls);

        memCalls.Clear();
        _ = memEvaluator.EvaluatePaged(memItems, orderResultSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var memPagedOrderResult = string.Join(",", memCalls);

        memCalls.Clear();
        _ = memEvaluator.EvaluatePaged(memItems, groupSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var memPagedGroup = string.Join(",", memCalls);

        var interceptingMem = new InterceptingMemoryEvaluator();
        var interceptedPlain = interceptingMem.Evaluate(memItems, plainProjSpec).ToList();
        var interceptedDistinct = interceptingMem.Evaluate(memItems, distinctProjSpec).ToList();
        var interceptedOrdered = interceptingMem.Evaluate(memItems, orderResultSpec).ToList();

        Check(
            "custom-inmemory-evaluators",
            $"full=[{memFull}]; plainProj=[{memPlainProj}]; distinct=[{memDistinct}]; orderResult=[{memOrderResult}]; group=[{memGroup}]; pagedOrderResult=[{memPagedOrderResult}]; pagedGroup=[{memPagedGroup}]; virtualOverride={interceptingMem.EntityCalls}/{interceptedPlain.Count}/{interceptedDistinct.Count}/[{string.Join(",", interceptedOrdered)}]",
            "full=[all,full]; plainProj=[all,full]; distinct=[all,full]; orderResult=[all,full]; group=[all,criteria]; pagedOrderResult=[all,full]; pagedGroup=[all,criteria]; virtualOverride=3/4/3/[P02,P03,P04,P05]");

        // 3. Re-entrant/nested SpecificationEvaluator.GetQuery override preserves outer Full stage
        var nestedEvaluator = new ReentrantStageEvaluator();
        var nestedSpec = new Specification<Product, string>();
        nestedSpec.Query.Select(p => p.Name).OrderBy(n => n).Skip(1).Take(2);

        var nestedNames = await nestedEvaluator.GetQuery(db.Products, nestedSpec).ToListAsync();
        var observedOuterAndInner = string.Join(",", nestedEvaluator.ObservedStages);
        var nestedSqlHasSkipAfterProjection = nestedNames.SequenceEqual(["P02", "P03"]);

        Check(
            "reentrant-getquery-override",
            $"stages=[{observedOuterAndInner}]; names=[{string.Join(",", nestedNames)}]; skipAfterProj={nestedSqlHasSkipAfterProjection}",
            "stages=[Full,CriteriaOnly]; names=[P02,P03]; skipAfterProj=True");

        // 4. RepositoryBase<T> and ContextFactoryRepositoryBase ApplySpecification overrides observe exact stages
        var alphaRepo = new StageTrackingRepository(db);
        var pagedSpec = new Specification<Product>();
        pagedSpec.Query.OrderBy(p => p.Name);

        var repoList = await alphaRepo.ListAsync(pagedSpec);
        var repoCount = await alphaRepo.CountAsync(pagedSpec);
        var repoAny = await alphaRepo.AnyAsync(pagedSpec);
        var repoPage = await alphaRepo.PagedListAsync(pagedSpec, new PagingFilter { Page = 1, PageSize = 2 });

        var factoryRepo = new StageTrackingFactoryRepository(new SimpleContextFactory(options));
        var fList = await factoryRepo.ListAsync(pagedSpec);
        var fCount = await factoryRepo.CountAsync(pagedSpec);
        var fPage = await factoryRepo.PagedListAsync(pagedSpec, new PagingFilter { Page = 1, PageSize = 2 });

        Check(
            "repository-apply-overrides",
            $"repoStages=[{string.Join(",", alphaRepo.Stages)}]; repoAlpha={repoList.Count}/{repoCount}/{repoAny}/{repoPage.Pagination.TotalItems}; factoryStages=[{string.Join(",", factoryRepo.Stages)}]; factoryAlpha={fList.Count}/{fCount}/{fPage.Pagination.TotalItems}",
            "repoStages=[Full,CriteriaOnly,CriteriaOnly,CriteriaOnly,Full]; repoAlpha=3/3/True/3; factoryStages=[Full,CriteriaOnly,CriteriaOnly,Full]; factoryAlpha=3/3/3");
    }

    private static async Task RunInvalidStageFailureChecks(DbContextOptions<StageContext> options, SqlCaptureInterceptor sqlCapture)
    {
        await using var db = new StageContext(options);
        var repo = new StageTrackingRepository(db);
        var factoryRepo = new StageTrackingFactoryRepository(new SimpleContextFactory(options));
        var spec = new Specification<Product>();

        sqlCapture.Reset();

        static bool ThrowsStageOutOfRange(Action action)
        {
            try
            {
                action();
                return false;
            }
            catch (ArgumentOutOfRangeException ex) when (ex.ParamName == "stage")
            {
                return true;
            }
        }

        static async Task<bool> ThrowsStageOutOfRangeAsync(Func<Task> action)
        {
            try
            {
                await action();
                return false;
            }
            catch (ArgumentOutOfRangeException ex) when (ex.ParamName == "stage")
            {
                return true;
            }
        }

        const SpecificationEvaluationStage former2 = (SpecificationEvaluationStage)2;
        const SpecificationEvaluationStage badStage = (SpecificationEvaluationStage)99;

        var eval2 = ThrowsStageOutOfRange(() => _ = SpecificationEvaluator.Default.GetQuery(db.Products, spec, former2));
        var repo2 = ThrowsStageOutOfRange(() => _ = repo.InvokeApply(spec, former2));
        var factory2 = await ThrowsStageOutOfRangeAsync(() => factoryRepo.InvokeApplyCount(spec, former2));

        var eval99 = ThrowsStageOutOfRange(() => _ = SpecificationEvaluator.Default.GetQuery(db.Products, spec, badStage));
        var repo99 = ThrowsStageOutOfRange(() => _ = repo.InvokeApply(spec, badStage));
        var factory99 = await ThrowsStageOutOfRangeAsync(() => factoryRepo.InvokeApplyCount(spec, badStage));

        Check(
            "invalid-stage-failure",
            $"eval2={eval2}; repo2={repo2}; factory2={factory2}; eval99={eval99}; repo99={repo99}; factory99={factory99}; sqlCommands={sqlCapture.Commands.Count}",
            "eval2=True; repo2=True; factory2=True; eval99=True; repo99=True; factory99=True; sqlCommands=0");
    }
}

public sealed class Company
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public List<Product> Products { get; set; } = [];
}

public sealed class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public int Price { get; set; }
    public int CompanyId { get; set; }
    public Company? Company { get; set; }
}

public sealed record CategoryCount(string Category, int Count);

public sealed class StageContext(DbContextOptions<StageContext> options) : DbContext(options)
{
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Product> Products => Set<Product>();
}

public sealed class SimpleContextFactory(DbContextOptions<StageContext> options) : IDbContextFactory<StageContext>
{
    public StageContext CreateDbContext() => new(options);
}

public sealed class ProductRepository(StageContext context) : RepositoryBase<Product>(context);

public sealed class ProductFactoryRepository(IDbContextFactory<StageContext> factory)
    : ContextFactoryRepositoryBase<Product, StageContext>(factory);

public sealed class StageRecordingEvaluator(string name, Func<SpecificationEvaluationStage, bool> predicate, List<string> calls) : IEvaluator
{
    public bool AppliesTo(SpecificationEvaluationStage stage) => predicate(stage);

    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        calls.Add(name);
        return query;
    }
}

public sealed class StageRecordingMemoryEvaluator(string name, Func<SpecificationEvaluationStage, bool> predicate, List<string> calls) : IInMemoryEvaluator
{
    public bool AppliesTo(SpecificationEvaluationStage stage) => predicate(stage);

    public IEnumerable<T> Evaluate<T>(IEnumerable<T> query, ISpecification<T> specification)
    {
        calls.Add(name);
        return query;
    }
}

public sealed class InterceptingMemoryEvaluator : InMemorySpecificationEvaluator
{
    public int EntityCalls { get; private set; }

    public override IEnumerable<T> Evaluate<T>(IEnumerable<T> source, ISpecification<T> specification)
    {
        EntityCalls++;
        if (typeof(T) == typeof(Product))
        {
            source = ((IEnumerable<Product>)source).Where(p => p.Price >= 20).Cast<T>();
        }

        return base.Evaluate(source, specification);
    }
}

public sealed class ReentrantStageEvaluator : SpecificationEvaluator
{
    private bool _nestedDone;
    public List<SpecificationEvaluationStage> ObservedStages { get; } = [];

    public override IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
    {
        ObservedStages.Add(stage);
        if (!_nestedDone && stage == SpecificationEvaluationStage.Full)
        {
            _nestedDone = true;
            // Perform a nested GetQuery call for the SAME specification in CriteriaOnly; outer Full must stay intact.
            _ = GetQuery(query, specification, SpecificationEvaluationStage.CriteriaOnly);
        }

        return base.GetQuery(query, specification, stage);
    }
}

public sealed class StageTrackingRepository(StageContext context) : RepositoryBase<Product>(context)
{
    public List<SpecificationEvaluationStage> Stages { get; } = [];

    public IQueryable<Product> InvokeApply(ISpecification<Product> spec, SpecificationEvaluationStage stage)
        => ApplySpecification(spec, stage);

    protected override IQueryable<Product> ApplySpecification(ISpecification<Product> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
    {
        Stages.Add(stage);
        return SpecificationEvaluator.GetQuery(DbContext.Set<Product>().Where(p => p.Company!.Name == "Alpha"), specification, stage);
    }
}

public sealed class StageTrackingFactoryRepository(IDbContextFactory<StageContext> factory)
    : ContextFactoryRepositoryBase<Product, StageContext>(factory)
{
    private readonly IDbContextFactory<StageContext> _factory = factory;
    public List<SpecificationEvaluationStage> Stages { get; } = [];

    public async Task<int> InvokeApplyCount(ISpecification<Product> spec, SpecificationEvaluationStage stage)
    {
        await using var db = _factory.CreateDbContext();
        return await ApplySpecification(spec, db, stage).CountAsync();
    }

    protected override IQueryable<Product> ApplySpecification(ISpecification<Product> specification, StageContext dbContext, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
    {
        Stages.Add(stage);
        return base.ApplySpecification(specification, dbContext, stage).Where(p => p.Company!.Name == "Alpha");
    }
}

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
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Commands.Add(command.CommandText);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }
}
