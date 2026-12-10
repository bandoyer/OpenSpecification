// Self-checking verification driver for #134 & #217 (InMemoryRepository<T>):
// - parity-*: the same specifications through EF Core's RepositoryBase<T> on SQL Server and through
//   InMemoryRepository<T> seeded with the rows the database holds, printed side by side as `ef=` and `mem=`.
// - uow-*: AutoSaveChanges = false stages writes until SaveChangesAsync; the default saves at once; ExecuteDeleteAsync
//   deletes at once either way; EF Core SQL Server vs InMemoryRepository<T> staging/deduplication/count parity (#217).
// - key-*: GetByIdAsync by an Id property, a <TypeName>Id property (including generic entities), null keys, a keySelector, and a type with no key.
// - failure-*: the calls InMemoryRepository<T> refuses, async Task fault/cancel contracts, AsAsyncEnumerable cancellation, and seed ParamName (#217).
// Names are lower case, so SQL Server's case-insensitive collation and in-memory ordinal comparison order them alike.
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;
using OpenSpecification.Testing;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User ID=sa;Password=P@ssword1;TrustServerCertificate=True;Encrypt=False;";
var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString)
{
    InitialCatalog = "VerifySpecificationInMemoryRepositoryEFCore",
};
var options = new DbContextOptionsBuilder<AtlasContext>().UseSqlServer(builder.ConnectionString).Options;

var failures = new List<string>();
var parityTotal = 0;
var parityEqual = 0;

await using (var setup = new AtlasContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
}

try
{
    await SeedAsync();
    await VerifyParityAsync();
    await VerifyUnitOfWorkAsync();
    await VerifyStagingParityAsync();
    await VerifyAsyncEnumerableCancellationAndTaskContractsAsync();
    await VerifyKeysAsync();
    await VerifyFailuresAsync();
}
finally
{
    await using var teardown = new AtlasContext(options);
    await teardown.Database.EnsureDeletedAsync();
}

Console.WriteLine($"parity: {parityEqual}/{parityTotal} equal");
if (parityEqual != parityTotal) failures.Add($"parity: {parityEqual}/{parityTotal} equal");

if (failures.Count > 0)
{
    Console.Error.WriteLine($"FAILURES ({failures.Count}):");
    foreach (var f in failures) Console.Error.WriteLine($"  - {f}");
    return 1;
}

Console.WriteLine("inmemory-repository: ALL PASS");
return 0;

void Check(string label, string actual, string expected)
{
    var pass = string.Equals(actual, expected, StringComparison.Ordinal);
    Console.WriteLine($"{(pass ? "PASS" : "FAIL")} {label}: {actual}");
    if (!pass) failures.Add($"{label}: expected '{expected}', got '{actual}'");
}

void Parity(string label, string ef, string mem)
{
    parityTotal++;
    var equal = ef == mem && ef.Length > 0;
    if (equal) parityEqual++;
    Console.WriteLine($"{label}: ef={ef} mem={mem}{(equal ? "" : "  <-- DIFFERENT")}");
}

static string Rows(IEnumerable<Country> countries) => "[" + string.Join(", ", countries.Select(c => c.Name)) + "]";
static string Items<T>(IEnumerable<T> items) => "[" + string.Join(", ", items) + "]";
static string Page<T>(PagedResult<T> page, Func<T, string> show) =>
    $"{Items(page.Items.Select(show))} page {page.Pagination.Page}/{page.Pagination.TotalPages} total {page.Pagination.TotalItems}";

static async Task<string> Outcome(Func<Task> call)
{
    try
    {
        await call();
        return "no exception";
    }
    catch (Exception ex)
    {
        return $"{ex.GetType().Name}: {ex.Message}";
    }
}

async Task SeedAsync()
{
    await using var db = new AtlasContext(options);
    db.Countries.AddRange(
        new Country { Name = "norway", Continent = "europe", Population = 5, Cities = [new() { Name = "oslo" }, new() { Name = "bergen" }] },
        new Country { Name = "albania", Continent = "europe", Population = 3, Cities = [new() { Name = "tirana" }, new() { Name = "durres" }] },
        new Country { Name = "peru", Continent = "americas", Population = 33, Cities = [new() { Name = "lima" }] },
        new Country { Name = "chile", Continent = "americas", Population = 19, Cities = [new() { Name = "santiago" }, new() { Name = "lima" }] },
        new Country { Name = "kenya", Continent = "africa", Population = 54, Cities = [new() { Name = "nairobi" }] },
        new Country { Name = "iceland", Continent = "europe", Population = 1 },
        new Country { Name = "ghana", Continent = "africa", Population = 33, Cities = [new() { Name = "accra" }] });
    await db.SaveChangesAsync();
}

async Task<(CountryRepository Ef, InMemoryRepository<Country> Mem, AtlasContext Db)> RepositoriesAsync()
{
    var db = new AtlasContext(options);
    var rows = await db.Countries.AsNoTracking().Include(c => c.Cities).ToListAsync();
    return (new CountryRepository(db), new InMemoryRepository<Country>(rows), db);
}

async Task VerifyParityAsync()
{
    var (ef, mem, db) = await RepositoriesAsync();
    await using var _ = db;

    var europe = new Specification<Country>();
    europe.Query.Where(c => c.Continent == "europe").OrderBy(c => c.Name);
    var paged = new Specification<Country>();
    paged.Query.Where(c => c.Population > 2).Search(c => c.Name, "%a%").OrderByDescending(c => c.Population).ThenBy(c => c.Name).Skip(1).Take(3);
    var names = new Specification<Country, string>();
    names.Query.Where(c => c.Population > 10).Select(c => c.Name).OrderBy(n => n);
    var cities = new Specification<Country, string>();
    cities.Query.SelectMany(c => c.Cities.Select(city => city.Name)).OrderBy(n => n);
    var continents = new Specification<Country, string>();
    continents.Query.Select(c => c.Continent).Distinct().OrderBy(n => n);
    var grouped = new Specification<Country, string>();
    grouped.Query.GroupBy(c => c.Continent).Having(g => g.Count() > 2).Select(g => g.Key + ":" + g.Count()).OrderBy(s => s);
    var groupedDistinct = new Specification<Country, int>();
    groupedDistinct.Query.GroupBy(c => c.Population).Select(g => g.Count()).Distinct().OrderBy(n => n);
    var staged = new Specification<Country, string>();
    staged.Query.Select(c => c.Name).OrderBy(n => n.Length).ThenByDescending(n => n);
    var one = new Specification<Country>();
    one.Query.Where(c => c.Name == "kenya");
    var oneName = new Specification<Country, string>();
    oneName.Query.Where(c => c.Name == "kenya").Select(c => c.Continent);
    var countedPaged = new Specification<Country>();
    countedPaged.Query.Where(c => c.Continent == "europe").Skip(1).Take(1);
    var countedProjection = new Specification<Country, string>();
    countedProjection.Query.Where(c => c.Continent == "europe").Skip(1).Take(1).SelectMany(c => c.Cities.Select(city => city.Name));
    var pageable = new Specification<Country>();
    pageable.Query.OrderBy(c => c.Name);
    var pageableNames = new Specification<Country, string>();
    pageableNames.Query.SelectMany(c => c.Cities.Select(city => city.Name)).Distinct().OrderBy(n => n);
    var postProcessed = new Specification<Country, string>();
    postProcessed.Query.Select(c => c.Name).OrderBy(n => n).PostProcessingAction(n => n.Reverse());

    Parity("parity-list-where-orderby", Rows(await ef.ListAsync(europe)), Rows(await mem.ListAsync(europe)));
    Parity("parity-list-search-skip-take", Rows(await ef.ListAsync(paged)), Rows(await mem.ListAsync(paged)));
    Parity("parity-list-select", Items(await ef.ListAsync(names)), Items(await mem.ListAsync(names)));
    Parity("parity-list-selectmany", Items(await ef.ListAsync(cities)), Items(await mem.ListAsync(cities)));
    Parity("parity-list-select-distinct", Items(await ef.ListAsync(continents)), Items(await mem.ListAsync(continents)));
    Parity("parity-list-groupby-having", Items(await ef.ListAsync(grouped)), Items(await mem.ListAsync(grouped)));
    Parity("parity-list-groupby-distinct", Items(await ef.ListAsync(groupedDistinct)), Items(await mem.ListAsync(groupedDistinct)));
    Parity("parity-list-select-orderby-thenbydescending", Items(await ef.ListAsync(staged)), Items(await mem.ListAsync(staged)));
    Parity("parity-list-postprocessing", Items(await ef.ListAsync(postProcessed)), Items(await mem.ListAsync(postProcessed)));
    Parity("parity-first", (await ef.FirstOrDefaultAsync(europe))!.Name, (await mem.FirstOrDefaultAsync(europe))!.Name);
    Parity("parity-first-projected", (await ef.FirstOrDefaultAsync(names))!, (await mem.FirstOrDefaultAsync(names))!);
    Parity("parity-single", (await ef.SingleOrDefaultAsync(one))!.Name, (await mem.SingleOrDefaultAsync(one))!.Name);
    Parity("parity-single-projected", (await ef.SingleOrDefaultAsync(oneName))!, (await mem.SingleOrDefaultAsync(oneName))!);
    Parity("parity-count-ignores-skip-take", (await ef.CountAsync(countedPaged)).ToString(), (await mem.CountAsync(countedPaged)).ToString());
    Parity("parity-any-ignores-skip-take", (await ef.AnyAsync(countedPaged)).ToString(), (await mem.AnyAsync(countedPaged)).ToString());
    Parity("parity-count-projection-ignores-skip-take", (await ef.CountAsync(countedProjection)).ToString(), (await mem.CountAsync(countedProjection)).ToString());
    Parity("parity-any-projection", (await ef.AnyAsync(countedProjection)).ToString(), (await mem.AnyAsync(countedProjection)).ToString());
    Parity("parity-count-groupby-having", (await ef.CountAsync(grouped)).ToString(), (await mem.CountAsync(grouped)).ToString());
    Parity("parity-count-select-distinct", (await ef.CountAsync(continents)).ToString(), (await mem.CountAsync(continents)).ToString());

    foreach (var filter in new[] { new PagingFilter { Page = 1, PageSize = 3 }, new PagingFilter { Page = 99, PageSize = 3 } })
    {
        var which = filter.Page == 1 ? "first" : "last";
        Parity($"parity-paged-entity-{which}", Page(await ef.PagedListAsync(pageable, filter), c => c.Name), Page(await mem.PagedListAsync(pageable, filter), c => c.Name));
        Parity($"parity-paged-projection-{which}", Page(await ef.PagedListAsync(pageableNames, filter), n => n), Page(await mem.PagedListAsync(pageableNames, filter), n => n));
    }

    Parity("parity-async-enumerable", Rows(await ef.AsAsyncEnumerable(europe).ToListAsync()), Rows(await mem.AsAsyncEnumerable(europe).ToListAsync()));
    Parity("parity-async-enumerable-projected", Items(await ef.AsAsyncEnumerable(names).ToListAsync()), Items(await mem.AsAsyncEnumerable(names).ToListAsync()));
}

async Task VerifyUnitOfWorkAsync()
{
    var (_, seeded, db) = await RepositoriesAsync();
    await db.DisposeAsync();
    var rows = await seeded.ListAsync();

    var staged = new InMemoryRepository<Country>(rows) { AutoSaveChanges = false };
    var peru = (await staged.GetByIdAsync(rows.Single(c => c.Name == "peru").Id))!;
    var renamedPeru = new Country { Id = peru.Id, Name = "peru2", Continent = peru.Continent, Population = peru.Population };
    var iceland = rows.Single(c => c.Name == "iceland");
    var writes = $"add {(await staged.AddAsync(new Country { Id = 100, Name = "fiji", Continent = "oceania" })).Name}, update {await staged.UpdateAsync(renamedPeru)}, delete {await staged.DeleteAsync(iceland)}";
    Check("uow-staged-add-returns-entity-update-delete-return-0", writes, "add fiji, update 0, delete 0");
    Check("uow-staged-invisible", $"list {Rows(await staged.ListAsync())}, count {await staged.CountAsync()}, fiji {(await staged.GetByIdAsync(100))?.Name ?? "<null>"}, peru {(await staged.GetByIdAsync(peru.Id))!.Name}, iceland {(await staged.GetByIdAsync(iceland.Id))?.Name ?? "<null>"}", "list [norway, albania, peru, chile, kenya, iceland, ghana], count 7, fiji <null>, peru peru, iceland iceland");
    Check("uow-save-returns-staged-count", (await staged.SaveChangesAsync()).ToString(), "3");
    Check("uow-saved-visible", $"list {Rows(await staged.ListAsync())}, count {await staged.CountAsync()}, fiji {(await staged.GetByIdAsync(100))?.Name ?? "<null>"}, peru {(await staged.GetByIdAsync(peru.Id))!.Name}, iceland {(await staged.GetByIdAsync(iceland.Id))?.Name ?? "<null>"}", "list [norway, albania, peru2, chile, kenya, ghana, fiji], count 7, fiji fiji, peru peru2, iceland <null>");

    var auto = new InMemoryRepository<Country>(rows);
    var fiji = new Country { Id = 100, Name = "fiji", Continent = "oceania" };
    var autoWrites = $"add {(await auto.AddAsync(fiji)).Name}, update {await auto.UpdateAsync(renamedPeru)}, delete {await auto.DeleteAsync(iceland)}, list {Rows(await auto.ListAsync())}, fiji {(await auto.GetByIdAsync(100))?.Name ?? "<null>"}";
    Check("uow-default-saves-at-once", autoWrites, "add fiji, update 1, delete 1, list [norway, albania, peru2, chile, kenya, ghana, fiji], fiji fiji");

    var bulk = new InMemoryRepository<Country>(rows) { AutoSaveChanges = false };
    var europe = new Specification<Country>();
    europe.Query.Where(c => c.Continent == "europe");
    Check("uow-execute-delete-at-once", $"deleted {await bulk.ExecuteDeleteAsync(europe)}, count {await bulk.CountAsync()}", "deleted 3, count 4");
}

async Task VerifyStagingParityAsync()
{
    async Task RunStagingCase(
        string label,
        Func<DeferredStagingItemRepository, AutoStagingItemRepository, Task<string>> efRun,
        Func<InMemoryRepository<StagingItem>, InMemoryRepository<StagingItem>, Task<string>> memRun)
    {
        await using (var reset = new AtlasContext(options))
        {
            await reset.StagingItems.ExecuteDeleteAsync();
            reset.StagingItems.AddRange(
                new StagingItem { Id = 1, Name = "one" },
                new StagingItem { Id = 2, Name = "two" },
                new StagingItem { Id = 3, Name = "three" });
            await reset.SaveChangesAsync();
        }

        string efResult;
        await using (var db = new AtlasContext(options))
        {
            var efDeferred = new DeferredStagingItemRepository(db);
            var efAuto = new AutoStagingItemRepository(db);
            var outcome = await efRun(efDeferred, efAuto);
            await using var verifyDb = new AtlasContext(options);
            var rows = string.Join(",", await verifyDb.StagingItems.OrderBy(x => x.Id).Select(x => $"{x.Id}:{x.Name}").ToListAsync());
            efResult = $"{outcome}|[{rows}]";
        }

        List<StagingItem> memSeed =
        [
            new() { Id = 1, Name = "one" },
            new() { Id = 2, Name = "two" },
            new() { Id = 3, Name = "three" },
        ];
        var memDeferred = new InMemoryRepository<StagingItem>(memSeed) { AutoSaveChanges = false };
        var memAuto = new InMemoryRepository<StagingItem>(memSeed.Select(x => new StagingItem { Id = x.Id, Name = x.Name }).ToList());
        var memOutcome = await memRun(memDeferred, memAuto);
        var activeMem = label.Contains("autosave") ? memAuto : memDeferred;
        var memRows = string.Join(",", (await activeMem.ListAsync()).OrderBy(x => x.Id).Select(x => $"{x.Id}:{x.Name}"));
        var memResult = $"{memOutcome}|[{memRows}]";

        Parity(label, efResult, memResult);
    }

    await RunStagingCase(
        "parity-uow-add-update",
        async (deferred, _) =>
        {
            var e = new StagingItem { Id = 10, Name = "ten" };
            await deferred.AddAsync(e);
            e.Name = "ten-v2";
            var u = await deferred.UpdateAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"u={u},save={s}";
        },
        async (deferred, _) =>
        {
            var e = new StagingItem { Id = 10, Name = "ten" };
            await deferred.AddAsync(e);
            e.Name = "ten-v2";
            var u = await deferred.UpdateAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"u={u},save={s}";
        });

    await RunStagingCase(
        "parity-uow-add-delete",
        async (deferred, _) =>
        {
            var e = new StagingItem { Id = 10, Name = "ten" };
            await deferred.AddAsync(e);
            var d = await deferred.DeleteAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"d={d},save={s}";
        },
        async (deferred, _) =>
        {
            var e = new StagingItem { Id = 10, Name = "ten" };
            await deferred.AddAsync(e);
            var d = await deferred.DeleteAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"d={d},save={s}";
        });

    await RunStagingCase(
        "parity-uow-add-update-delete",
        async (deferred, _) =>
        {
            var e = new StagingItem { Id = 10, Name = "ten" };
            await deferred.AddAsync(e);
            e.Name = "ten-v2";
            await deferred.UpdateAsync(e);
            await deferred.DeleteAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"save={s}";
        },
        async (deferred, _) =>
        {
            var e = new StagingItem { Id = 10, Name = "ten" };
            await deferred.AddAsync(e);
            e.Name = "ten-v2";
            await deferred.UpdateAsync(e);
            await deferred.DeleteAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"save={s}";
        });

    await RunStagingCase(
        "parity-uow-add-add-same-ref",
        async (deferred, _) =>
        {
            var e = new StagingItem { Id = 10, Name = "ten" };
            await deferred.AddAsync(e);
            await deferred.AddAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"save={s}";
        },
        async (deferred, _) =>
        {
            var e = new StagingItem { Id = 10, Name = "ten" };
            await deferred.AddAsync(e);
            await deferred.AddAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"save={s}";
        });

    await RunStagingCase(
        "parity-uow-delete-twice",
        async (deferred, _) =>
        {
            var e = (await deferred.GetByIdAsync(1))!;
            await deferred.DeleteAsync(e);
            await deferred.DeleteAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"save={s}";
        },
        async (deferred, _) =>
        {
            var e = (await deferred.GetByIdAsync(1))!;
            await deferred.DeleteAsync(e);
            await deferred.DeleteAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"save={s}";
        });

    await RunStagingCase(
        "parity-uow-delete-range-dup-autosave",
        async (_, auto) =>
        {
            var e = (await auto.GetByIdAsync(1))!;
            var s = await auto.DeleteRangeAsync([e, e]);
            return $"ret={s}";
        },
        async (_, auto) =>
        {
            var e = (await auto.GetByIdAsync(1))!;
            var s = await auto.DeleteRangeAsync([e, e]);
            return $"ret={s}";
        });

    await RunStagingCase(
        "parity-uow-delete-overlap-spec",
        async (deferred, _) =>
        {
            var e = (await deferred.GetByIdAsync(1))!;
            await deferred.DeleteAsync(e);
            await deferred.DeleteRangeAsync(Specification.For<StagingItem>(q => q.Where(x => x.Id <= 2)));
            var s = await deferred.SaveChangesAsync();
            return $"save={s}";
        },
        async (deferred, _) =>
        {
            var e = (await deferred.GetByIdAsync(1))!;
            await deferred.DeleteAsync(e);
            await deferred.DeleteRangeAsync(Specification.For<StagingItem>(q => q.Where(x => x.Id <= 2)));
            var s = await deferred.SaveChangesAsync();
            return $"save={s}";
        });

    await RunStagingCase(
        "parity-uow-update-twice",
        async (deferred, _) =>
        {
            var e = (await deferred.GetByIdAsync(1))!;
            e.Name = "one-a";
            await deferred.UpdateAsync(e);
            e.Name = "one-b";
            await deferred.UpdateAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"save={s}";
        },
        async (deferred, _) =>
        {
            var e = (await deferred.GetByIdAsync(1))!;
            e.Name = "one-a";
            await deferred.UpdateAsync(e);
            e.Name = "one-b";
            await deferred.UpdateAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"save={s}";
        });

    await RunStagingCase(
        "parity-uow-update-delete",
        async (deferred, _) =>
        {
            var e = (await deferred.GetByIdAsync(1))!;
            e.Name = "one-upd";
            await deferred.UpdateAsync(e);
            await deferred.DeleteAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"save={s}";
        },
        async (deferred, _) =>
        {
            var e = (await deferred.GetByIdAsync(1))!;
            e.Name = "one-upd";
            await deferred.UpdateAsync(e);
            await deferred.DeleteAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"save={s}";
        });

    await RunStagingCase(
        "parity-uow-delete-update",
        async (deferred, _) =>
        {
            var e = (await deferred.GetByIdAsync(1))!;
            await deferred.DeleteAsync(e);
            e.Name = "one-after-del";
            await deferred.UpdateAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"save={s}";
        },
        async (deferred, _) =>
        {
            var e = (await deferred.GetByIdAsync(1))!;
            await deferred.DeleteAsync(e);
            e.Name = "one-after-del";
            await deferred.UpdateAsync(e);
            var s = await deferred.SaveChangesAsync();
            return $"save={s}";
        });

    await RunStagingCase(
        "parity-uow-add-delete-delete-throws",
        async (deferred, _) =>
        {
            var e = new StagingItem { Id = 10, Name = "ten" };
            await deferred.AddAsync(e);
            await deferred.DeleteAsync(e);
            await deferred.DeleteAsync(e);
            try { await deferred.SaveChangesAsync(); return "no-throw"; }
            catch (DbUpdateConcurrencyException) { return "threw"; }
        },
        async (deferred, _) =>
        {
            var e = new StagingItem { Id = 10, Name = "ten" };
            await deferred.AddAsync(e);
            await deferred.DeleteAsync(e);
            await deferred.DeleteAsync(e);
            try { await deferred.SaveChangesAsync(); return "no-throw"; }
            catch (InvalidOperationException) { return "threw"; }
        });

    await RunStagingCase(
        "parity-uow-delete-executed-delete-throws",
        async (deferred, _) =>
        {
            var e = (await deferred.GetByIdAsync(1))!;
            await deferred.DeleteAsync(e);
            var exDel = await deferred.ExecuteDeleteAsync(Specification.For<StagingItem>(q => q.Where(x => x.Id == 1)));
            try { await deferred.SaveChangesAsync(); return $"exDel={exDel},no-throw"; }
            catch (DbUpdateConcurrencyException) { return $"exDel={exDel},threw"; }
        },
        async (deferred, _) =>
        {
            var e = (await deferred.GetByIdAsync(1))!;
            await deferred.DeleteAsync(e);
            var exDel = await deferred.ExecuteDeleteAsync(Specification.For<StagingItem>(q => q.Where(x => x.Id == 1)));
            try { await deferred.SaveChangesAsync(); return $"exDel={exDel},no-throw"; }
            catch (InvalidOperationException) { return $"exDel={exDel},threw"; }
        });

    // Distinct default-Id==0 instances stay distinct in InMemoryRepository<T>.
    var zeroIdRepo = new InMemoryRepository<StagingItem>() { AutoSaveChanges = false };
    await zeroIdRepo.AddAsync(new StagingItem { Name = "z1" });
    await zeroIdRepo.AddAsync(new StagingItem { Name = "z2" });
    var zeroSaved = await zeroIdRepo.SaveChangesAsync();
    Check("uow-distinct-default-id-adds", $"save={zeroSaved},count={await zeroIdRepo.CountAsync()}", "save=2,count=2");
}

async Task VerifyAsyncEnumerableCancellationAndTaskContractsAsync()
{
    var (ef, mem, db) = await RepositoriesAsync();
    await using var _ = db;

    var europe = Specification.For<Country>(q => q.Where(c => c.Continent == "europe").OrderBy(c => c.Name));
    var names = Specification.For<Country, string>(q => q.Where(c => c.Population > 10).Select(c => c.Name).OrderBy(n => n));
    var canceled = new CancellationToken(true);

    static async Task<string> StreamOutcome<TItem>(IAsyncEnumerable<TItem> stream, CancellationToken ct, bool cancelAfterFirst)
    {
        using var cts = cancelAfterFirst ? new CancellationTokenSource() : null;
        var token = cancelAfterFirst ? cts!.Token : ct;
        var count = 0;
        try
        {
            await foreach (var _ in stream.WithCancellation(token))
            {
                count++;
                if (cancelAfterFirst) cts!.Cancel();
            }
            return $"completed:{count}";
        }
        catch (OperationCanceledException)
        {
            return $"canceled:{count}";
        }
    }

    Parity("parity-async-enum-entity-precanceled", await StreamOutcome(ef.AsAsyncEnumerable(europe), canceled, false), await StreamOutcome(mem.AsAsyncEnumerable(europe), canceled, false));
    Parity("parity-async-enum-projected-precanceled", await StreamOutcome(ef.AsAsyncEnumerable(names), canceled, false), await StreamOutcome(mem.AsAsyncEnumerable(names), canceled, false));
    Parity("parity-async-enum-entity-midstream", await StreamOutcome(ef.AsAsyncEnumerable(europe), default, true), await StreamOutcome(mem.AsAsyncEnumerable(europe), default, true));
    Parity("parity-async-enum-projected-midstream", await StreamOutcome(ef.AsAsyncEnumerable(names), default, true), await StreamOutcome(mem.AsAsyncEnumerable(names), default, true));

    // Verify 0 predicate evaluations on pre-canceled AsAsyncEnumerable + call-time snapshot isolation.
    var evals = 0;
    Func<bool> mark = () => { evals++; return true; };
    var countingSpec = Specification.For<Country>(q => q.Where(c => mark() && c.Continent == "europe"));
    var preCanceledRes = await StreamOutcome(mem.AsAsyncEnumerable(countingSpec), canceled, false);
    Check("async-enum-precanceled-zero-evals", $"{preCanceledRes},evals={evals}", "canceled:0,evals=0");

    var snapshotRepo = new InMemoryRepository<Country>(await mem.ListAsync());
    var snapshotStream = snapshotRepo.AsAsyncEnumerable(europe);
    await snapshotRepo.AddAsync(new Country { Id = 999, Name = "late", Continent = "europe", Population = 1 });
    var snapshotCount = 0;
    await foreach (var item in snapshotStream) snapshotCount++;
    Check("async-enum-call-time-snapshot", snapshotCount.ToString(), "3");

    // Verify all 25 Task-returning methods return canceled/faulted Tasks without synchronous throws.
    static async Task<bool> IsCanceledTaskWithoutSyncThrow(Func<Task> call)
    {
        Task t;
        try { t = call(); }
        catch { return false; }
        if (!t.IsCanceled || t.IsFaulted) return false;
        try { await t; return false; }
        catch (OperationCanceledException) { return true; }
    }

    static async Task<bool> IsFaultedTaskWithoutSyncThrow<TEx>(Func<Task> call) where TEx : Exception
    {
        Task t;
        try { t = call(); }
        catch { return false; }
        if (!t.IsFaulted) return false;
        try { await t; return false; }
        catch (TEx) { return true; }
        catch { return false; }
    }

    var filter = new PagingFilter { Page = 1, PageSize = 5 };
    var first = (await snapshotRepo.ListAsync())[0];
    var taskRepo = new InMemoryRepository<Country>(await mem.ListAsync());
    var cancelCalls = new Func<Task>[]
    {
        () => taskRepo.GetByIdAsync(first.Id, canceled),
        () => taskRepo.FirstOrDefaultAsync(europe, canceled),
        () => taskRepo.FirstOrDefaultAsync(names, canceled),
        () => taskRepo.SingleOrDefaultAsync(europe, canceled),
        () => taskRepo.SingleOrDefaultAsync(names, canceled),
        () => taskRepo.ListAsync(canceled),
        () => taskRepo.ListAsync(europe, canceled),
        () => taskRepo.ListAsync(names, canceled),
        () => taskRepo.CountAsync(canceled),
        () => taskRepo.CountAsync(europe, canceled),
        () => taskRepo.CountAsync(names, canceled),
        () => taskRepo.AnyAsync(canceled),
        () => taskRepo.AnyAsync(europe, canceled),
        () => taskRepo.AnyAsync(names, canceled),
        () => taskRepo.PagedListAsync(europe, filter, canceled),
        () => taskRepo.PagedListAsync(names, filter, canceled),
        () => taskRepo.AddAsync(new Country { Id = 500, Name = "x", Continent = "europe" }, canceled),
        () => taskRepo.AddRangeAsync([new Country { Id = 501, Name = "y", Continent = "europe" }], canceled),
        () => taskRepo.UpdateAsync(first, canceled),
        () => taskRepo.UpdateRangeAsync([first], canceled),
        () => taskRepo.DeleteAsync(first, canceled),
        () => taskRepo.DeleteRangeAsync([first], canceled),
        () => taskRepo.DeleteRangeAsync(europe, canceled),
        () => taskRepo.ExecuteDeleteAsync(europe, canceled),
        () => taskRepo.SaveChangesAsync(canceled),
    };
    var cancelOk = 0;
    foreach (var call in cancelCalls) if (await IsCanceledTaskWithoutSyncThrow(call)) cancelOk++;
    Check("task-contract-all-25-canceled", $"{cancelOk}/{cancelCalls.Length}", "25/25");

    var missing = new Country { Id = 9999, Name = "none", Continent = "none" };
    var faultOk = await IsFaultedTaskWithoutSyncThrow<ArgumentNullException>(() => taskRepo.UpdateAsync(null!))
        && await IsFaultedTaskWithoutSyncThrow<InvalidOperationException>(() => taskRepo.UpdateAsync(missing))
        && await IsFaultedTaskWithoutSyncThrow<ArgumentNullException>(() => taskRepo.ListAsync((ISpecification<Country>)null!))
        && await IsFaultedTaskWithoutSyncThrow<NotSupportedException>(() => taskRepo.ExecuteDeleteAsync(names));
    Check("task-contract-faulted-no-sync-throw", faultOk.ToString(), "True");

    var whenAllTask = Task.WhenAll(taskRepo.ListAsync(canceled), taskRepo.UpdateAsync(missing));
    var whenAllCaught = false;
    try { await whenAllTask; } catch { whenAllCaught = whenAllTask.IsFaulted; }
    Check("task-contract-whenall", whenAllCaught.ToString(), "True");
}

async Task VerifyKeysAsync()
{
    var byId = new InMemoryRepository<Country>([new Country { Id = 7, Name = "peru" }]);
    var byTypeNameId = new InMemoryRepository<Currency>([new Currency { CurrencyId = "NOK", Name = "krone" }]);
    var bySelector = new InMemoryRepository<Tag>([new Tag { Code = "a1", Label = "first" }], keySelector: t => t.Code);
    var noKey = new InMemoryRepository<Tag>([new Tag { Code = "a1", Label = "first" }]);

    Check("key-id", (await byId.GetByIdAsync(7))?.Name ?? "<null>", "peru");
    Check("key-id-missing", (await byId.GetByIdAsync(8))?.Name ?? "<null>", "<null>");
    Check("key-typename-id", (await byTypeNameId.GetByIdAsync("NOK"))?.Name ?? "<null>", "krone");
    Check("key-selector", (await bySelector.GetByIdAsync("a1"))?.Label ?? "<null>", "first");
    var noKeyOutcome = await Outcome(() => noKey.GetByIdAsync("a1"));
    Console.WriteLine($"key-none: {noKeyOutcome}");
    Check("key-none-names-keyselector", noKeyOutcome.StartsWith("InvalidOperationException") && noKeyOutcome.Contains("keySelector") ? $"yes, count {await noKey.CountAsync()}" : noKeyOutcome, "yes, count 1");

    // #217: null-key GetByIdAsync parity with EF Core FindAsync, and generic entity <TypeName>Id lookup.
    await using (var keyDb = new AtlasContext(options))
    {
        await keyDb.StringKeyItems.ExecuteDeleteAsync();
        await keyDb.Boxes.ExecuteDeleteAsync();
        keyDb.StringKeyItems.Add(new StringKeyItem { Id = "k1", Name = "real" });
        keyDb.Boxes.Add(new Box<string> { BoxId = 42, Value = "boxed" });
        await keyDb.SaveChangesAsync();
    }

    await using (var keyDb = new AtlasContext(options))
    {
        var efStr = new StringKeyItemRepository(keyDb);
        var memStr = new InMemoryRepository<StringKeyItem>([
            new StringKeyItem { Id = null!, Name = "null-id" },
            new StringKeyItem { Id = "k1", Name = "real" },
        ]);
        Parity("parity-getbyid-null-key",
            (await efStr.GetByIdAsync<string>(null!))?.Name ?? "<null>",
            (await memStr.GetByIdAsync<string>(null!))?.Name ?? "<null>");

        var efBox = new BoxRepository(keyDb);
        var memBox = new InMemoryRepository<Box<string>>([new Box<string> { BoxId = 42, Value = "boxed" }]);
        Parity("parity-getbyid-generic-typename-id",
            (await efBox.GetByIdAsync(42))?.Value ?? "<null>",
            (await memBox.GetByIdAsync(42))?.Value ?? "<null>");
    }

    var pairRepo = new InMemoryRepository<Pair<int, string>>([new Pair<int, string> { PairId = "p1", Left = 1, Right = "ok" }]);
    Check("key-generic-multi-arity", (await pairRepo.GetByIdAsync("p1"))?.Right ?? "<null>", "ok");
    var keylessGeneric = new InMemoryRepository<KeylessBox<string>>([new KeylessBox<string> { Label = "x" }]);
    var keylessGenericOutcome = await Outcome(() => keylessGeneric.GetByIdAsync(1));
    Check("key-generic-keyless-message", (keylessGenericOutcome.Contains("'KeylessBoxId'") && !keylessGenericOutcome.Contains("KeylessBox`1Id")).ToString(), "True");
}

async Task VerifyFailuresAsync()
{
    var (_, seeded, db) = await RepositoriesAsync();
    await db.DisposeAsync();
    var rows = await seeded.ListAsync();
    var repo = new InMemoryRepository<Country>(rows);

    var entityPost = new PostProcessedCountries();
    var projectedPost = new Specification<Country, string>();
    projectedPost.Query.Select(c => c.Name).PostProcessingAction(n => n);
    var filter = new PagingFilter { Page = 1, PageSize = 2 };
    var europe = new Specification<Country>();
    europe.Query.Where(c => c.Continent == "europe");
    var taken = new Specification<Country>();
    taken.Query.OrderBy(c => c.Name).Take(2);
    var projectionDelete = new Specification<Country, string>();
    projectionDelete.Query.Where(c => c.Continent == "europe").Select(c => c.Name);

    var cases = new (string Label, Func<Task> Call, string Expected)[]
    {
        ("failure-postprocessing-first", () => repo.FirstOrDefaultAsync(entityPost), "NotSupportedException"),
        ("failure-postprocessing-single", () => repo.SingleOrDefaultAsync(entityPost), "NotSupportedException"),
        ("failure-postprocessing-count", () => repo.CountAsync(entityPost), "NotSupportedException"),
        ("failure-postprocessing-any", () => repo.AnyAsync(entityPost), "NotSupportedException"),
        ("failure-postprocessing-async-enumerable", () => Task.FromResult(repo.AsAsyncEnumerable(entityPost)), "NotSupportedException"),
        ("failure-postprocessing-paged", () => repo.PagedListAsync(entityPost, filter), "NotSupportedException"),
        ("failure-postprocessing-delete-range", () => repo.DeleteRangeAsync(entityPost), "NotSupportedException"),
        ("failure-postprocessing-execute-delete", () => repo.ExecuteDeleteAsync(entityPost), "NotSupportedException"),
        ("failure-postprocessing-projected-first", () => repo.FirstOrDefaultAsync(projectedPost), "NotSupportedException"),
        ("failure-postprocessing-projected-count", () => repo.CountAsync(projectedPost), "NotSupportedException"),
        ("failure-postprocessing-projected-paged", () => repo.PagedListAsync(projectedPost, filter), "NotSupportedException"),
        ("failure-postprocessing-projected-single", () => repo.SingleOrDefaultAsync(projectedPost), "NotSupportedException"),
        ("failure-postprocessing-projected-any", () => repo.AnyAsync(projectedPost), "NotSupportedException"),
        ("failure-postprocessing-projected-async-enumerable", () => Task.FromResult(repo.AsAsyncEnumerable(projectedPost)), "NotSupportedException"),
        ("failure-single-two-matches", () => repo.SingleOrDefaultAsync(europe), "InvalidOperationException"),
        ("failure-paged-with-take", () => repo.PagedListAsync(taken, filter), "ArgumentException"),
        ("failure-update-never-added", () => repo.UpdateAsync(new Country { Id = 999, Name = "atlantis" }), "InvalidOperationException"),
        ("failure-delete-never-added", () => repo.DeleteAsync(new Country { Id = 999, Name = "atlantis" }), "InvalidOperationException"),
        ("failure-null-specification", () => repo.ListAsync((ISpecification<Country>)null!), "ArgumentNullException"),
        ("failure-execute-delete-upcast-projection", () => repo.ExecuteDeleteAsync(projectionDelete), "NotSupportedException"),
    };

    foreach (var (label, call, expected) in cases)
    {
        var outcome = await Outcome(call);
        var count = await repo.CountAsync();
        Console.WriteLine($"{label}: {outcome} | count {count}");
        var namesSpec = label.Contains("postprocessing") && !label.Contains("projected") ? outcome.Contains(nameof(PostProcessedCountries)) : true;
        Check(label, $"{outcome.Split(':')[0]}, names spec {namesSpec}, count {count}", $"{expected}, names spec True, count 7");
    }

    // #217: null seed element reports ParamName == "seed", while range methods keep "entities".
    string? seedParamName = null;
    try { _ = new InMemoryRepository<Country>([rows[0], null!]); }
    catch (ArgumentNullException ex) { seedParamName = ex.ParamName; }
    string? rangeParamName = null;
    try { await repo.AddRangeAsync([rows[0], null!]); }
    catch (ArgumentNullException ex) { rangeParamName = ex.ParamName; }
    Check("failure-seed-null-element-paramname", $"seed={seedParamName},range={rangeParamName}", "seed=seed,range=entities");
}

public sealed class Country
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Continent { get; set; } = "";
    public int Population { get; set; }
    public List<City> Cities { get; set; } = [];
}

public sealed class City
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int CountryId { get; set; }
}

public sealed class Currency
{
    public required string CurrencyId { get; set; }
    public required string Name { get; set; }
}

public sealed class Tag
{
    public required string Code { get; set; }
    public required string Label { get; set; }
}

public sealed class PostProcessedCountries : Specification<Country>
{
    public PostProcessedCountries() => Query.PostProcessingAction(countries => countries);
}

public sealed class StagingItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class StringKeyItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class Box<T>
{
    public int BoxId { get; set; }
    public T? Value { get; set; }
}

public sealed class Pair<TLeft, TRight>
{
    public required string PairId { get; set; }
    public TLeft? Left { get; set; }
    public TRight? Right { get; set; }
}

public sealed class KeylessBox<T>
{
    public required string Label { get; set; }
}

public sealed class AtlasContext(DbContextOptions<AtlasContext> options) : DbContext(options)
{
    public DbSet<Country> Countries => Set<Country>();
    public DbSet<City> Cities => Set<City>();
    public DbSet<StagingItem> StagingItems => Set<StagingItem>();
    public DbSet<StringKeyItem> StringKeyItems => Set<StringKeyItem>();
    public DbSet<Box<string>> Boxes => Set<Box<string>>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StagingItem>().Property(x => x.Id).ValueGeneratedNever();
        modelBuilder.Entity<StringKeyItem>().HasKey(x => x.Id);
        modelBuilder.Entity<Box<string>>().Property(x => x.BoxId).ValueGeneratedNever();
    }
}

public sealed class CountryRepository(AtlasContext context) : RepositoryBase<Country>(context);
public sealed class DeferredStagingItemRepository(AtlasContext context) : RepositoryBase<StagingItem>(context) { protected override bool AutoSaveChanges => false; }
public sealed class AutoStagingItemRepository(AtlasContext context) : RepositoryBase<StagingItem>(context);
public sealed class StringKeyItemRepository(AtlasContext context) : RepositoryBase<StringKeyItem>(context);
public sealed class BoxRepository(AtlasContext context) : RepositoryBase<Box<string>>(context);
