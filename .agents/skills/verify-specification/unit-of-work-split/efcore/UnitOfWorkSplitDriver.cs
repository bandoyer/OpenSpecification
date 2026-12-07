// Self-checking EF Core verification driver for #128 (v11 unit-of-work split and context-factory repository contract):
// - RepositoryBase<T> commits deferred writes through IUnitOfWork and through a composite IRepository<T>.
// - ContextFactoryRepositoryBaseOfT<TEntity, TContext> is an IRepositoryBase<T> but not an IUnitOfWork, saves each write
//   on its own context, and disposes every context it makes, on success and on failure.
// - Every public method of ContextFactoryRepositoryBaseOfT is virtual and reachable through an override, and the
//   per-call save helper SaveChangesAsync(TContext, CancellationToken) is a protected virtual hook.
// - Reflection: IRepositoryBase<T> has no SaveChangesAsync, IUnitOfWork's shape, and EFRepositoryFactory /
//   IRepositoryFactory are gone.
// - The IDbContextFactory<TContext> migration path that replaces EFRepositoryFactory.
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User ID=sa;Password=P@ssword1;TrustServerCertificate=True;Encrypt=False;";
var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString)
{
    InitialCatalog = "VerifySpecificationUnitOfWorkSplitEFCore",
};

var options = new DbContextOptionsBuilder<UowContext>()
    .UseSqlServer(builder.ConnectionString)
    .Options;

var failures = new List<string>();

await using (var setup = new UowContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
}

try
{
    await VerifyRepositoryBaseUnitOfWorkAsync();
    await VerifyFactoryRepositoryContractAsync();
    await VerifyFactoryOverridesAsync();
    VerifyFactoryReflection();
    await VerifySaveHookAsync();
    await VerifyFailurePathsAsync();
    VerifyInterfaceReflection();
    await VerifyMigrationPathAsync();
}
finally
{
    await using var teardown = new UowContext(options);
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

Console.WriteLine("unit-of-work-split: ALL PASS");
return 0;

void Check(string label, string actual, string expected)
{
    var pass = string.Equals(actual, expected, StringComparison.Ordinal);
    Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {label}: {actual}");
    if (!pass)
    {
        failures.Add($"{label}: expected '{expected}', got '{actual}'");
    }
}

async Task ResetAsync(params Country[] seed)
{
    await using var db = new UowContext(options);
    await db.Countries.ExecuteDeleteAsync();
    if (seed.Length > 0)
    {
        db.Countries.AddRange(seed);
        await db.SaveChangesAsync();
    }
}

async Task<string> NamesInDatabaseAsync()
{
    await using var db = new UowContext(options);
    var names = await db.Countries.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Name).ToListAsync();
    return names.Count == 0 ? "<none>" : string.Join(", ", names);
}

// Criterion 2: RepositoryBase<T> with AutoSaveChanges => false commits through IUnitOfWork and a composite interface.
async Task VerifyRepositoryBaseUnitOfWorkAsync()
{
    await ResetAsync();
    await using (var db = new UowContext(options))
    {
        var concrete = new DeferredCountryRepository(db);
        IRepositoryBase<Country> repository = concrete;
        IUnitOfWork unitOfWork = concrete;
        await repository.AddAsync(new Country { Id = 1, Name = "Albania" });
        await repository.AddAsync(new Country { Id = 2, Name = "Andorra" });
        Check("uow-staged-before-save", await NamesInDatabaseAsync(), "<none>");
        Check("uow-save-through-iunitofwork", (await unitOfWork.SaveChangesAsync()).ToString(), "2");
    }
    Check("uow-persisted-through-iunitofwork", await NamesInDatabaseAsync(), "Albania, Andorra");

    await using (var db = new UowContext(options))
    {
        IRepository<Country> composite = new DeferredCountryRepository(db);
        await composite.AddAsync(new Country { Id = 3, Name = "Austria" });
        await composite.AddAsync(new Country { Id = 4, Name = "Belgium" });
        Check("uow-save-through-composite", (await composite.SaveChangesAsync()).ToString(), "2");
    }
    Check("uow-persisted-through-composite", await NamesInDatabaseAsync(), "Albania, Andorra, Austria, Belgium");
}

// Criterion 3: the context-factory repository injected as IRepositoryBase<T> persists each write immediately.
async Task VerifyFactoryRepositoryContractAsync()
{
    await ResetAsync();
    var factory = new CountingFactory(options);
    IRepositoryBase<Country> repository = new FactoryCountryRepository(factory);
    Check("factory-is-iunitofwork", (repository is IUnitOfWork).ToString(), "False");
    await repository.AddAsync(new Country { Id = 10, Name = "Norway" });
    Check("factory-add-persists-immediately", await NamesInDatabaseAsync(), "Norway");
    Check("factory-add-contexts", factory.Tally, "1 context made, 1 disposed");
}

// Criterion 4: every public method of ContextFactoryRepositoryBaseOfT reaches its override and returns the base result.
async Task VerifyFactoryOverridesAsync()
{
    await ResetAsync(new Country { Id = 1, Name = "Albania" }, new Country { Id = 2, Name = "Andorra" }, new Country { Id = 3, Name = "Austria" });
    var factory = new CountingFactory(options);
    var overriding = new OverridingFactoryRepository(factory);
    var plain = new FactoryCountryRepository(new CountingFactory(options));
    IRepositoryBase<Country> repository = overriding;
    var startsWithA = new CountriesStartingWith("A");
    var names = new CountryNamesStartingWith("A");
    var one = new CountriesStartingWith("Alb");
    var oneName = new CountryNamesStartingWith("Alb");
    var filter = new PagingFilter { Page = 1, PageSize = 2 };

    Check("override-get-by-id", (await repository.GetByIdAsync(2))?.Name ?? "<null>", (await plain.GetByIdAsync(2))?.Name ?? "<null>");
    Check("override-first", (await repository.FirstOrDefaultAsync(startsWithA))?.Name ?? "<null>", (await plain.FirstOrDefaultAsync(startsWithA))?.Name ?? "<null>");
    Check("override-first-projected", await repository.FirstOrDefaultAsync(names) ?? "<null>", await plain.FirstOrDefaultAsync(names) ?? "<null>");
    Check("override-single", (await repository.SingleOrDefaultAsync(one))?.Name ?? "<null>", (await plain.SingleOrDefaultAsync(one))?.Name ?? "<null>");
    Check("override-single-projected", await repository.SingleOrDefaultAsync(oneName) ?? "<null>", await plain.SingleOrDefaultAsync(oneName) ?? "<null>");
    Check("override-list-all", string.Join(", ", (await repository.ListAsync()).OrderBy(c => c.Id).Select(c => c.Name)), string.Join(", ", (await plain.ListAsync()).OrderBy(c => c.Id).Select(c => c.Name)));
    Check("override-list", string.Join(", ", (await repository.ListAsync(startsWithA)).Select(c => c.Name)), string.Join(", ", (await plain.ListAsync(startsWithA)).Select(c => c.Name)));
    Check("override-list-projected", string.Join(", ", await repository.ListAsync(names)), string.Join(", ", await plain.ListAsync(names)));
    Check("override-count", (await repository.CountAsync(one)).ToString(), (await plain.CountAsync(one)).ToString());
    Check("override-count-all", (await repository.CountAsync()).ToString(), (await plain.CountAsync()).ToString());
    Check("override-any", (await repository.AnyAsync(one)).ToString(), (await plain.AnyAsync(one)).ToString());
    Check("override-any-all", (await repository.AnyAsync()).ToString(), (await plain.AnyAsync()).ToString());
    Check("override-count-projected", (await repository.CountAsync(names)).ToString(), (await plain.CountAsync(names)).ToString());
    Check("override-any-projected", (await repository.AnyAsync(names)).ToString(), (await plain.AnyAsync(names)).ToString());
    Check("override-paged", Page(await overriding.PagedListAsync(startsWithA, filter)), Page(await plain.PagedListAsync(startsWithA, filter)));
    Check("override-paged-projected", Page(await overriding.PagedListAsync(names, filter)), Page(await plain.PagedListAsync(names, filter)));
    Check("override-async-enumerable", await JoinAsync(repository.AsAsyncEnumerable(startsWithA), c => c.Name), await JoinAsync(plain.AsAsyncEnumerable(startsWithA), c => c.Name));
    Check("override-async-enumerable-projected", await JoinAsync(repository.AsAsyncEnumerable(names), n => n), await JoinAsync(plain.AsAsyncEnumerable(names), n => n));

    var chile = new Country { Id = 20, Name = "Chile" };
    Check("override-add", ReferenceEquals(await repository.AddAsync(chile), chile) ? "the entity passed in" : "another entity", "the entity passed in");
    Country[] range = [new Country { Id = 21, Name = "China" }, new Country { Id = 22, Name = "Cuba" }];
    Check("override-add-range", ReferenceEquals(await repository.AddRangeAsync(range), range) ? "the entities passed in" : "other entities", "the entities passed in");
    Check("override-update", (await repository.UpdateAsync(new Country { Id = 20, Name = "Chile!" })).ToString(), "1");
    Check("override-update-range", (await repository.UpdateRangeAsync([new Country { Id = 21, Name = "China!" }, new Country { Id = 22, Name = "Cuba!" }])).ToString(), "2");
    Check("override-delete", (await repository.DeleteAsync(new Country { Id = 20, Name = "Chile!" })).ToString(), "1");
    Check("override-delete-range", (await repository.DeleteRangeAsync([new Country { Id = 21, Name = "China!" }])).ToString(), "1");
    Check("override-delete-range-spec", (await repository.DeleteRangeAsync(new CountriesStartingWith("Cuba"))).ToString(), "1");
    await repository.AddAsync(new Country { Id = 23, Name = "Denmark" });
    Check("override-execute-update", (await overriding.ExecuteUpdateAsync(new CountriesStartingWith("Den"), s => s.SetProperty(c => c.Name, "Denmark!"))).ToString(), "1");
    Check("override-execute-delete", (await overriding.ExecuteDeleteAsync(new CountriesStartingWith("Den"))).ToString(), "1");
    Check("override-writes-left", await NamesInDatabaseAsync(), "Albania, Andorra, Austria");

    var declared = PublicDeclaredMethods();
    Check("override-hits", $"{overriding.Hits.Count} distinct of {declared.Count}", $"{declared.Count} distinct of {declared.Count}");
    Check("override-contexts", factory.AllDisposed ? "all disposed" : factory.Tally, "all disposed");
}

// Criterion 4 (reflection): methods declared on ContextFactoryRepositoryBaseOfT<,> only, as inherited Object members
// such as GetType are not the repository's.
void VerifyFactoryReflection()
{
    var declared = PublicDeclaredMethods();
    Check("reflection-public-methods", declared.Count.ToString(), "27");
    var nonVirtual = declared.Where(m => !m.IsVirtual || m.IsFinal).Select(Describe).ToList();
    Check("reflection-non-virtual-or-sealed", nonVirtual.Count == 0 ? "0" : $"{nonVirtual.Count}: {string.Join("; ", nonVirtual)}", "0");

    var openType = typeof(ContextFactoryRepositoryBaseOfT<,>);
    var hook = openType.GetMethods(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        .Where(m => m.Name == "SaveChangesAsync")
        .Select(m => $"{(m.IsFamily ? "protected" : m.IsPublic ? "public" : "other")}{(m.IsVirtual && !m.IsFinal ? " virtual" : "")} SaveChangesAsync({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name))})")
        .ToList();
    Check("reflection-save-helper", string.Join("; ", hook), "protected virtual SaveChangesAsync(TContext, CancellationToken)");
}

// Criterion 5: the protected per-call save hook runs once per write, on the context made for that call.
async Task VerifySaveHookAsync()
{
    await ResetAsync(new Country { Id = 1, Name = "Albania" });
    var factory = new CountingFactory(options);
    var repository = new AuditingFactoryRepository(factory);

    async Task Write(string label, Func<Task> write)
    {
        var madeBefore = factory.Made.Count;
        var hooksBefore = repository.HookContexts.Count;
        await write();
        var made = factory.Made.Skip(madeBefore).ToList();
        var hooked = repository.HookContexts.Skip(hooksBefore).ToList();
        var sameContext = made.Count == 1 && hooked.Count == 1 && ReferenceEquals(made[0], hooked[0]);
        Check($"hook-{label}", $"{hooked.Count} hook call, {(sameContext ? "on its call's context" : "on another context")}, {(made.All(c => c.Disposed) ? "disposed" : "not disposed")}", "1 hook call, on its call's context, disposed");
    }

    await Write("add", () => repository.AddAsync(new Country { Id = 30, Name = "Egypt" }));
    await Write("add-range", () => repository.AddRangeAsync([new Country { Id = 31, Name = "Estonia" }, new Country { Id = 32, Name = "Ethiopia" }]));
    await Write("update", () => repository.UpdateAsync(new Country { Id = 30, Name = "Egypt!" }));
    await Write("update-range", () => repository.UpdateRangeAsync([new Country { Id = 31, Name = "Estonia!" }]));
    await Write("delete", () => repository.DeleteAsync(new Country { Id = 30, Name = "Egypt!" }));
    await Write("delete-range", () => repository.DeleteRangeAsync([new Country { Id = 31, Name = "Estonia!" }]));
    await Write("delete-range-spec", () => repository.DeleteRangeAsync(new CountriesStartingWith("Eth")));
    Check("hook-writes-left", await NamesInDatabaseAsync(), "Albania");
    Check("hook-contexts", factory.Tally, "7 contexts made, 7 disposed");
}

// Criterion 6: a failed write disposes its context and leaves the table as it was.
async Task VerifyFailurePathsAsync()
{
    await ResetAsync(new Country { Id = 1, Name = "Albania" });
    var duplicateFactory = new CountingFactory(options);
    IRepositoryBase<Country> repository = new FactoryCountryRepository(duplicateFactory);
    Check("failure-duplicate-key", await ExceptionOf(() => repository.AddAsync(new Country { Id = 1, Name = "Albania again" })), "DbUpdateException");
    Check("failure-duplicate-key-contexts", duplicateFactory.Tally, "1 context made, 1 disposed");
    Check("failure-duplicate-key-rows", await NamesInDatabaseAsync(), "Albania");

    var throwingFactory = new CountingFactory(options);
    var throwing = new ThrowingHookFactoryRepository(throwingFactory);
    Check("failure-hook-throws", await ExceptionOf(() => throwing.AddAsync(new Country { Id = 40, Name = "Finland" })), "InvalidOperationException: audit failed");
    Check("failure-hook-throws-contexts", throwingFactory.Tally, "1 context made, 1 disposed");
    Check("failure-hook-throws-rows", await NamesInDatabaseAsync(), "Albania");
}

// Criterion 7: the interfaces' shape and the removed factory types.
void VerifyInterfaceReflection()
{
    var repositoryInterfaces = new[] { typeof(IRepositoryBase<>) }.Concat(typeof(IRepositoryBase<>).GetInterfaces()).ToList();
    var saveOnRepository = repositoryInterfaces.SelectMany(i => i.GetMethods()).Count(m => m.Name == "SaveChangesAsync");
    Check("reflection-irepositorybase-savechanges", saveOnRepository.ToString(), "0");

    var unitOfWork = typeof(IUnitOfWork);
    var members = unitOfWork.GetMembers();
    var shape = $"{(unitOfWork.IsPublic ? "public" : "non-public")} {(unitOfWork.IsInterface ? "interface" : "type")} {unitOfWork.FullName}, generic={unitOfWork.IsGenericType}, assembly={unitOfWork.Assembly.GetName().Name}, members={members.Length}";
    Check("reflection-iunitofwork-shape", shape, "public interface OpenSpecification.IUnitOfWork, generic=False, assembly=OpenSpecification, members=1");
    var save = unitOfWork.GetMethods().Single();
    Check("reflection-iunitofwork-member", $"{save.ReturnType.Name}<{string.Join(",", save.ReturnType.GetGenericArguments().Select(a => a.Name))}> {save.Name}({string.Join(", ", save.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}{(p.HasDefaultValue ? " = default" : "")}"))})", "Task`1<Int32> SaveChangesAsync(CancellationToken cancellationToken = default)");

    Check("reflection-repositorybase-is-iunitofwork", typeof(IUnitOfWork).IsAssignableFrom(typeof(RepositoryBase<Country>)).ToString(), "True");
    Check("reflection-factory-is-iunitofwork", typeof(IUnitOfWork).IsAssignableFrom(typeof(ContextFactoryRepositoryBaseOfT<Country, UowContext>)).ToString(), "False");

    var removed = new[] { typeof(IUnitOfWork).Assembly, typeof(RepositoryBase<>).Assembly }
        .SelectMany(a => a.GetTypes())
        .Where(t => t.Name.StartsWith("EFRepositoryFactory", StringComparison.Ordinal) || t.Name.StartsWith("IRepositoryFactory", StringComparison.Ordinal))
        .Select(t => t.FullName)
        .ToList();
    Check("reflection-repository-factory-types", removed.Count == 0 ? "none" : string.Join(", ", removed), "none");
}

// Criterion 8: the migration that replaces EFRepositoryFactory: the caller makes, owns, and disposes the context.
async Task VerifyMigrationPathAsync()
{
    await ResetAsync();
    var counting = new CountingFactory(options);
    IDbContextFactory<UowContext> dbContextFactory = counting;
    await using (var db = await dbContextFactory.CreateDbContextAsync())
    {
        var repo = new DeferredCountryRepository(db);
        await repo.AddAsync(new Country { Id = 50, Name = "Ghana" });
        IUnitOfWork unitOfWork = repo;
        Check("migration-save", (await unitOfWork.SaveChangesAsync()).ToString(), "1");
    }
    Check("migration-persisted", await NamesInDatabaseAsync(), "Ghana");
    Check("migration-contexts", counting.Tally, "1 context made, 1 disposed");
}

static List<MethodInfo> PublicDeclaredMethods() => typeof(ContextFactoryRepositoryBaseOfT<,>)
    .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
    .Where(m => !m.IsSpecialName)
    .ToList();

static string Describe(MethodInfo m) => $"{m.Name}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name))})";

static string Page<T>(PagedResult<T> page) => $"{string.Join(", ", page.Items)} [{page.Pagination.TotalItems} items]";

static async Task<string> JoinAsync<T>(IAsyncEnumerable<T> source, Func<T, string> text)
{
    var items = new List<string>();
    await foreach (var item in source)
    {
        items.Add(text(item));
    }
    return string.Join(", ", items);
}

static async Task<string> ExceptionOf(Func<Task> call)
{
    try
    {
        await call();
        return "no exception";
    }
    catch (InvalidOperationException ex) when (ex.GetType() == typeof(InvalidOperationException))
    {
        return $"InvalidOperationException: {ex.Message}";
    }
    catch (Exception ex)
    {
        return ex.GetType().Name;
    }
}

public sealed class Country
{
    public int Id { get; set; }
    public string Name { get; set; } = "";

    public override string ToString() => Name;
}

public class UowContext(DbContextOptions<UowContext> options) : DbContext(options)
{
    public DbSet<Country> Countries => Set<Country>();

    public bool Disposed { get; private set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Country>().Property(c => c.Id).ValueGeneratedNever();
    }

    public override void Dispose()
    {
        Disposed = true;
        base.Dispose();
    }

    public override ValueTask DisposeAsync()
    {
        Disposed = true;
        return base.DisposeAsync();
    }
}

public sealed class CountingFactory(DbContextOptions<UowContext> options) : IDbContextFactory<UowContext>
{
    public List<UowContext> Made { get; } = [];

    public bool AllDisposed => Made.All(c => c.Disposed);

    public string Tally => $"{Made.Count} context{(Made.Count == 1 ? "" : "s")} made, {Made.Count(c => c.Disposed)} disposed";

    public UowContext CreateDbContext()
    {
        var context = new UowContext(options);
        Made.Add(context);
        return context;
    }
}

public interface IRepository<T> : IRepositoryBase<T>, IUnitOfWork where T : class;

public sealed class DeferredCountryRepository(UowContext context) : RepositoryBase<Country>(context), IRepository<Country>
{
    protected override bool AutoSaveChanges => false;
}

public sealed class FactoryCountryRepository(IDbContextFactory<UowContext> factory)
    : ContextFactoryRepositoryBaseOfT<Country, UowContext>(factory);

public sealed class CountriesStartingWith : Specification<Country>
{
    public CountriesStartingWith(string prefix) => Query.Where(c => c.Name.StartsWith(prefix)).OrderBy(c => c.Name);
}

public sealed class CountryNamesStartingWith : Specification<Country, string>
{
    public CountryNamesStartingWith(string prefix)
    {
        Query.Where(c => c.Name.StartsWith(prefix)).OrderBy(c => c.Name);
        Query.Select(c => c.Name);
    }
}

public sealed class AuditingFactoryRepository(IDbContextFactory<UowContext> factory)
    : ContextFactoryRepositoryBaseOfT<Country, UowContext>(factory)
{
    public List<UowContext> HookContexts { get; } = [];

    protected override Task<int> SaveChangesAsync(UowContext dbContext, CancellationToken cancellationToken = default)
    {
        HookContexts.Add(dbContext);
        return base.SaveChangesAsync(dbContext, cancellationToken);
    }
}

public sealed class ThrowingHookFactoryRepository(IDbContextFactory<UowContext> factory)
    : ContextFactoryRepositoryBaseOfT<Country, UowContext>(factory)
{
    protected override Task<int> SaveChangesAsync(UowContext dbContext, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("audit failed");
}

// Overrides every public method of ContextFactoryRepositoryBaseOfT, recording each one it reaches before calling base.
public sealed class OverridingFactoryRepository(IDbContextFactory<UowContext> factory)
    : ContextFactoryRepositoryBaseOfT<Country, UowContext>(factory)
{
    public HashSet<string> Hits { get; } = [];

    private void Hit(string name) => Hits.Add(name);

    public override Task<Country?> GetByIdAsync<TId>(TId id, CancellationToken cancellationToken = default)
    { Hit("GetByIdAsync"); return base.GetByIdAsync(id, cancellationToken); }

    public override Task<Country?> FirstOrDefaultAsync(ISpecification<Country> specification, CancellationToken cancellationToken = default)
    { Hit("FirstOrDefaultAsync"); return base.FirstOrDefaultAsync(specification, cancellationToken); }

    public override Task<TResult?> FirstOrDefaultAsync<TResult>(ISpecification<Country, TResult> specification, CancellationToken cancellationToken = default) where TResult : default
    { Hit("FirstOrDefaultAsync<TResult>"); return base.FirstOrDefaultAsync(specification, cancellationToken); }

    public override Task<Country?> SingleOrDefaultAsync(ISpecification<Country> specification, CancellationToken cancellationToken = default)
    { Hit("SingleOrDefaultAsync"); return base.SingleOrDefaultAsync(specification, cancellationToken); }

    public override Task<TResult?> SingleOrDefaultAsync<TResult>(ISpecification<Country, TResult> specification, CancellationToken cancellationToken = default) where TResult : default
    { Hit("SingleOrDefaultAsync<TResult>"); return base.SingleOrDefaultAsync(specification, cancellationToken); }

    public override Task<List<Country>> ListAsync(CancellationToken cancellationToken = default)
    { Hit("ListAsync()"); return base.ListAsync(cancellationToken); }

    public override Task<List<Country>> ListAsync(ISpecification<Country> specification, CancellationToken cancellationToken = default)
    { Hit("ListAsync"); return base.ListAsync(specification, cancellationToken); }

    public override Task<List<TResult>> ListAsync<TResult>(ISpecification<Country, TResult> specification, CancellationToken cancellationToken = default)
    { Hit("ListAsync<TResult>"); return base.ListAsync(specification, cancellationToken); }

    public override Task<int> CountAsync(ISpecification<Country> specification, CancellationToken cancellationToken = default)
    { Hit("CountAsync"); return base.CountAsync(specification, cancellationToken); }

    public override Task<int> CountAsync(CancellationToken cancellationToken = default)
    { Hit("CountAsync()"); return base.CountAsync(cancellationToken); }

    public override Task<bool> AnyAsync(ISpecification<Country> specification, CancellationToken cancellationToken = default)
    { Hit("AnyAsync"); return base.AnyAsync(specification, cancellationToken); }

    public override Task<bool> AnyAsync(CancellationToken cancellationToken = default)
    { Hit("AnyAsync()"); return base.AnyAsync(cancellationToken); }

    public override Task<int> CountAsync<TResult>(ISpecification<Country, TResult> specification, CancellationToken cancellationToken = default)
    { Hit("CountAsync<TResult>"); return base.CountAsync(specification, cancellationToken); }

    public override Task<bool> AnyAsync<TResult>(ISpecification<Country, TResult> specification, CancellationToken cancellationToken = default)
    { Hit("AnyAsync<TResult>"); return base.AnyAsync(specification, cancellationToken); }

    public override Task<PagedResult<Country>> PagedListAsync(ISpecification<Country> specification, IPagingFilter filter, CancellationToken cancellationToken = default)
    { Hit("PagedListAsync"); return base.PagedListAsync(specification, filter, cancellationToken); }

    public override Task<PagedResult<TResult>> PagedListAsync<TResult>(ISpecification<Country, TResult> specification, IPagingFilter filter, CancellationToken cancellationToken = default)
    { Hit("PagedListAsync<TResult>"); return base.PagedListAsync(specification, filter, cancellationToken); }

    public override IAsyncEnumerable<Country> AsAsyncEnumerable(ISpecification<Country> specification)
    { Hit("AsAsyncEnumerable"); return base.AsAsyncEnumerable(specification); }

    public override IAsyncEnumerable<TResult> AsAsyncEnumerable<TResult>(ISpecification<Country, TResult> specification)
    { Hit("AsAsyncEnumerable<TResult>"); return base.AsAsyncEnumerable(specification); }

    public override Task<Country> AddAsync(Country entity, CancellationToken cancellationToken = default)
    { Hit("AddAsync"); return base.AddAsync(entity, cancellationToken); }

    public override Task<IEnumerable<Country>> AddRangeAsync(IEnumerable<Country> entities, CancellationToken cancellationToken = default)
    { Hit("AddRangeAsync"); return base.AddRangeAsync(entities, cancellationToken); }

    public override Task<int> UpdateAsync(Country entity, CancellationToken cancellationToken = default)
    { Hit("UpdateAsync"); return base.UpdateAsync(entity, cancellationToken); }

    public override Task<int> UpdateRangeAsync(IEnumerable<Country> entities, CancellationToken cancellationToken = default)
    { Hit("UpdateRangeAsync"); return base.UpdateRangeAsync(entities, cancellationToken); }

    public override Task<int> DeleteAsync(Country entity, CancellationToken cancellationToken = default)
    { Hit("DeleteAsync"); return base.DeleteAsync(entity, cancellationToken); }

    public override Task<int> DeleteRangeAsync(IEnumerable<Country> entities, CancellationToken cancellationToken = default)
    { Hit("DeleteRangeAsync(entities)"); return base.DeleteRangeAsync(entities, cancellationToken); }

    public override Task<int> DeleteRangeAsync(ISpecification<Country> specification, CancellationToken cancellationToken = default)
    { Hit("DeleteRangeAsync(spec)"); return base.DeleteRangeAsync(specification, cancellationToken); }

    public override Task<int> ExecuteDeleteAsync(ISpecification<Country> specification, CancellationToken cancellationToken = default)
    { Hit("ExecuteDeleteAsync"); return base.ExecuteDeleteAsync(specification, cancellationToken); }

    public override Task<int> ExecuteUpdateAsync(ISpecification<Country> specification, Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<Country>> setPropertyCalls, CancellationToken cancellationToken = default)
    { Hit("ExecuteUpdateAsync"); return base.ExecuteUpdateAsync(specification, setPropertyCalls, cancellationToken); }
}
