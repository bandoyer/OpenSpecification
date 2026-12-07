// Self-checking driver for #126's SpecificationEvaluationStage enum and IEvaluator / IInMemoryEvaluator stage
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
            && Enum.GetNames<SpecificationEvaluationStage>().SequenceEqual(["Full", "CriteriaOnly", "ProjectionInput"])
            && (int)SpecificationEvaluationStage.Full == 0
            && (int)SpecificationEvaluationStage.CriteriaOnly == 1
            && (int)SpecificationEvaluationStage.ProjectionInput == 2;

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
        var factoryApply = typeof(ContextFactoryRepositoryBaseOfT<Product, StageContext>)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
            .SingleOrDefault(m => m.Name == "ApplySpecification" && !m.IsGenericMethod);

        var sigsOk = HasStageParam(iSpecEvalGetQuery, 2)
            && HasStageParam(specEvalGetQuery, 2)
            && HasStageParam(repoApply, 1)
            && HasStageParam(factoryApply, 2);

        var iEvalApplies = typeof(IEvaluator).GetMethod("AppliesTo", [typeof(SpecificationEvaluationStage)])?.ReturnType == typeof(bool)
            && typeof(IEvaluator).GetProperty("IsCriteriaEvaluator") is null;
        var iMemApplies = typeof(IInMemoryEvaluator).GetMethod("AppliesTo", [typeof(SpecificationEvaluationStage)])?.ReturnType == typeof(bool);

        var iMemSpecMethods = typeof(IInMemorySpecificationEvaluator).GetMethods();
        var iMemSpecUnchanged = iMemSpecMethods.Length == 2
            && iMemSpecMethods.All(m => m.Name == "Evaluate" && m.GetParameters().Length == 2);

        var allFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        var noThreadStatic = typeof(SpecificationEvaluator).GetFields(allFlags)
            .All(f => f.GetCustomAttribute<ThreadStaticAttribute>() is null && f.Name != "_projectionInputSpecification");
        var noShims = typeof(SpecificationEvaluator).GetMethods(allFlags)
            .All(m => m.Name is not ("EvaluateProjectionInput" or "IsDeferredProjectionTailEvaluator"));

        Check(
            "contract-surface",
            $"enum={enumOk}; sigs={sigsOk}; iEval={iEvalApplies}; iMem={iMemApplies}; iMemSpecUnchanged={iMemSpecUnchanged}; noThreadStatic={noThreadStatic}; noShims={noShims}",
            "enum=True; sigs=True; iEval=True; iMem=True; iMemSpecUnchanged=True; noThreadStatic=True; noShims=True");
    }

    private static void RunBuiltInMatrixChecks()
    {
        static string Bits(bool full, bool criteria, bool projInput)
            => $"{(full ? '1' : '0')}{(criteria ? '1' : '0')}{(projInput ? '1' : '0')}";

        static string EvalBits(IEvaluator e) => Bits(
            e.AppliesTo(SpecificationEvaluationStage.Full),
            e.AppliesTo(SpecificationEvaluationStage.CriteriaOnly),
            e.AppliesTo(SpecificationEvaluationStage.ProjectionInput));

        static string MemBits(IInMemoryEvaluator e) => Bits(
            e.AppliesTo(SpecificationEvaluationStage.Full),
            e.AppliesTo(SpecificationEvaluationStage.CriteriaOnly),
            e.AppliesTo(SpecificationEvaluationStage.ProjectionInput));

        var allThreeEf = new IEvaluator[]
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

        var allThreeOk = allThreeEf.All(e => EvalBits(e) == "111")
            && MemBits(WhereEvaluator.Instance) == "111"
            && MemBits(SearchMemoryEvaluator.Instance) == "111";
        var distinctBits = $"{EvalBits(DistinctEvaluator.Instance)}/{MemBits(DistinctEvaluator.Instance)}";
        var includeBits = $"{EvalBits(IncludeEvaluator.Instance)}/{EvalBits(IncludeStringEvaluator.Instance)}";
        var orderPageBits = $"{EvalBits(OrderEvaluator.Instance)}/{MemBits(OrderEvaluator.Instance)}/{EvalBits(PaginationEvaluator.Instance)}/{MemBits(PaginationEvaluator.Instance)}";

        Check(
            "builtin-stage-matrix",
            $"all3={allThreeOk}; distinct={distinctBits}; include={includeBits}; orderPage={orderPageBits}",
            "all3=True; distinct=110/110; include=101/101; orderPage=100/100/100/100");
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

        // Identity projection with Include + OrderByResult verifies ProjectionInput keeps Include while deferring Order/Pagination.
        var identitySpec = new Specification<Product, Product>();
        identitySpec.Query
            .Where(p => p.Price >= 20)
            .Include(p => p.Company)
            .Skip(1)
            .Take(2)
            .Select(p => p);
        identitySpec.Query.OrderByResultDescending(p => p.Price);
        // Clear the change tracker so navigation fix-up from the earlier entitySpec query cannot mask a missing Include.
        db.ChangeTracker.Clear();
        var identityResult = await repo.ListAsync(identitySpec);
        var identityHasCompany = identityResult.All(p => p.Company is not null);

        var distinctSpec = new Specification<Product, string>();
        distinctSpec.Query.Distinct().Select(p => p.Category);
        distinctSpec.Query.OrderByResult(c => c);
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
            new StageRecordingEvaluator("all", static _ => true, efCalls),
            new StageRecordingEvaluator("full", static s => s == SpecificationEvaluationStage.Full, efCalls),
            new StageRecordingEvaluator("criteria", static s => s == SpecificationEvaluationStage.CriteriaOnly, efCalls),
            new StageRecordingEvaluator("projInput", static s => s == SpecificationEvaluationStage.ProjectionInput, efCalls),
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

        efCalls.Clear();
        _ = efEvaluator.GetQuery(db.Products, plainSpec, SpecificationEvaluationStage.ProjectionInput).ToQueryString();
        var efProjInput = string.Join(",", efCalls);

        var orderResultSpec = new Specification<Product, string>();
        orderResultSpec.Query.Select(p => p.Name);
        orderResultSpec.Query.OrderByResult(n => n);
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
            $"full=[{efFull}]; criteria=[{efCriteria}]; projInput=[{efProjInput}]; orderResult=[{efOrderResult}]; group=[{efGroup}]",
            "full=[all,full]; criteria=[all,criteria]; projInput=[all,projInput]; orderResult=[all,projInput]; group=[all,criteria]");

        // 2. Custom IInMemoryEvaluator stage participation across Evaluate and EvaluatePaged
        var memCalls = new List<string>();
        var memEvaluator = new InMemorySpecificationEvaluator(
        [
            WhereEvaluator.Instance,
            new StageRecordingMemoryEvaluator("all", static _ => true, memCalls),
            new StageRecordingMemoryEvaluator("full", static s => s == SpecificationEvaluationStage.Full, memCalls),
            new StageRecordingMemoryEvaluator("criteria", static s => s == SpecificationEvaluationStage.CriteriaOnly, memCalls),
            new StageRecordingMemoryEvaluator("projInput", static s => s == SpecificationEvaluationStage.ProjectionInput, memCalls),
            DistinctEvaluator.Instance,
            OrderEvaluator.Instance,
            PaginationEvaluator.Instance,
        ]);
        var memItems = await db.Products.AsNoTracking().ToListAsync();

        memCalls.Clear();
        _ = memEvaluator.Evaluate(memItems, plainSpec).ToList();
        var memFull = string.Join(",", memCalls);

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

        Check(
            "custom-inmemory-evaluators",
            $"full=[{memFull}]; orderResult=[{memOrderResult}]; group=[{memGroup}]; pagedOrderResult=[{memPagedOrderResult}]; pagedGroup=[{memPagedGroup}]",
            "full=[all,full]; orderResult=[all,projInput]; group=[all,criteria]; pagedOrderResult=[all,projInput]; pagedGroup=[all,criteria]");

        // 3. Re-entrant/nested SpecificationEvaluator.GetQuery override with zero thread-static interference
        var nestedEvaluator = new ReentrantStageEvaluator();
        var nestedSpec = new Specification<Product, string>();
        nestedSpec.Query.Skip(1).Take(2).Select(p => p.Name);
        nestedSpec.Query.OrderByResult(n => n);

        var nestedNames = await nestedEvaluator.GetQuery(db.Products, nestedSpec).ToListAsync();
        var observedOuterAndInner = string.Join(",", nestedEvaluator.ObservedStages);
        var nestedSqlHasSkipAfterProjection = nestedNames.SequenceEqual(["P02", "P03"]);

        Check(
            "reentrant-getquery-override",
            $"stages=[{observedOuterAndInner}]; names=[{string.Join(",", nestedNames)}]; skipAfterProj={nestedSqlHasSkipAfterProjection}",
            "stages=[ProjectionInput,Full,CriteriaOnly]; names=[P02,P03]; skipAfterProj=True");

        // 4. RepositoryBase<T> and ContextFactoryRepositoryBaseOfT ApplySpecification overrides observe exact stages
        var alphaRepo = new StageTrackingRepository(db);
        var pagedSpec = new Specification<Product>();
        pagedSpec.Query.OrderBy(p => p.Name);

        var repoList = await alphaRepo.ListAsync(pagedSpec);
        var repoCount = await alphaRepo.CountAsync(pagedSpec);
        var repoAny = await alphaRepo.AnyAsync(pagedSpec);
        var repoPage = await alphaRepo.PagedListAsync(pagedSpec, new PagingFilter { Page = 1, PageSize = 2 });
        _ = alphaRepo.InvokeApply(pagedSpec, SpecificationEvaluationStage.ProjectionInput).ToQueryString();

        var factoryRepo = new StageTrackingFactoryRepository(new SimpleContextFactory(options));
        var fList = await factoryRepo.ListAsync(pagedSpec);
        var fCount = await factoryRepo.CountAsync(pagedSpec);
        var fPage = await factoryRepo.PagedListAsync(pagedSpec, new PagingFilter { Page = 1, PageSize = 2 });
        var fProjCount = await factoryRepo.InvokeApplyCount(pagedSpec, SpecificationEvaluationStage.ProjectionInput);

        Check(
            "repository-apply-overrides",
            $"repoStages=[{string.Join(",", alphaRepo.Stages)}]; repoAlpha={repoList.Count}/{repoCount}/{repoAny}/{repoPage.Pagination.TotalItems}; factoryStages=[{string.Join(",", factoryRepo.Stages)}]; factoryAlpha={fList.Count}/{fCount}/{fPage.Pagination.TotalItems}/{fProjCount}",
            "repoStages=[Full,CriteriaOnly,CriteriaOnly,CriteriaOnly,Full,ProjectionInput]; repoAlpha=3/3/True/3; factoryStages=[Full,CriteriaOnly,CriteriaOnly,Full,ProjectionInput]; factoryAlpha=3/3/3/3");
    }

    private static async Task RunInvalidStageFailureChecks(DbContextOptions<StageContext> options, SqlCaptureInterceptor sqlCapture)
    {
        await using var db = new StageContext(options);
        var repo = new StageTrackingRepository(db);
        var factoryRepo = new StageTrackingFactoryRepository(new SimpleContextFactory(options));
        var spec = new Specification<Product>();
        const SpecificationEvaluationStage badStage = (SpecificationEvaluationStage)99;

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

        var evalThrew = ThrowsStageOutOfRange(() => _ = SpecificationEvaluator.Default.GetQuery(db.Products, spec, badStage));
        var repoThrew = ThrowsStageOutOfRange(() => _ = repo.InvokeApply(spec, badStage));
        var factoryThrew = false;
        try
        {
            _ = await factoryRepo.InvokeApplyCount(spec, badStage);
        }
        catch (ArgumentOutOfRangeException ex) when (ex.ParamName == "stage")
        {
            factoryThrew = true;
        }

        Check(
            "invalid-stage-failure",
            $"eval={evalThrew}; repo={repoThrew}; factory={factoryThrew}; sqlCommands={sqlCapture.Commands.Count}",
            "eval=True; repo=True; factory=True; sqlCommands=0");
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
    : ContextFactoryRepositoryBaseOfT<Product, StageContext>(factory);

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

public sealed class ReentrantStageEvaluator : SpecificationEvaluator
{
    private bool _nestedDone;
    public List<SpecificationEvaluationStage> ObservedStages { get; } = [];

    public override IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
    {
        ObservedStages.Add(stage);
        if (!_nestedDone && stage == SpecificationEvaluationStage.ProjectionInput)
        {
            _nestedDone = true;
            // Perform nested GetQuery calls for the SAME specification in other stages; outer ProjectionInput must stay intact.
            _ = GetQuery(query, specification, SpecificationEvaluationStage.Full);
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
    : ContextFactoryRepositoryBaseOfT<Product, StageContext>(factory)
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
