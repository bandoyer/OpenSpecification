// Drives #72's EF6 and In-Memory documented no-op parity:
// Specifications calling Query.IgnoreQueryFilters("SoftDelete") compile and run cleanly
// through EF6 RepositoryBase<T>, DbSetExtensions, and In-Memory Specification<T>.Evaluate.
using System.Data.Entity;
using System.Data.SqlClient;
using OpenSpecification;
using OpenSpecification.EntityFramework6;

const string Catalog = "VerifySpecificationNamedFiltersEF6";

var server = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER");
if (string.IsNullOrEmpty(server))
{
    Console.Error.WriteLine("SPECIFICATION_TEST_SQL_SERVER is unset; verify run sets it.");
    return 2;
}

var connectionString = new SqlConnectionStringBuilder(server) { InitialCatalog = Catalog }.ToString();

Database.SetInitializer<Ef6FiltersContext>(null);
using (var db = new Ef6FiltersContext(connectionString))
{
    if (db.Database.Exists()) db.Database.Delete();
    db.Database.Create();

    db.Items.AddRange([
        new Ef6Item { Code = "E1" },
        new Ef6Item { Code = "E2" },
    ]);
    await db.SaveChangesAsync();
}

try
{
    using var db = new Ef6FiltersContext(connectionString);
    var repo = new Ef6Repo(db);

    var spec = new Specification<Ef6Item>();
    spec.Query.IgnoreQueryFilters("SoftDelete").IgnoreQueryFilters(true, "MultiTenant").OrderBy(x => x.Code);

    var repoCount = (await repo.ListAsync(spec)).Count;
    var dbSetCount = (await db.Items.ToListAsync(spec)).Count;
    var memCount = spec.Evaluate([new Ef6Item { Code = "E1" }, new Ef6Item { Code = "E2" }]).Count();

    Console.WriteLine($"ef6-noop: repo={repoCount}; dbSet={dbSetCount}; mem={memCount}; keys=[{string.Join(",", spec.IgnoredQueryFilters)}]");
}
finally
{
    SqlConnection.ClearAllPools();
    using var db = new Ef6FiltersContext(connectionString);
    if (db.Database.Exists()) db.Database.Delete();
}

return 0;

sealed class Ef6FiltersContext(string connectionString) : DbContext(connectionString)
{
    public DbSet<Ef6Item> Items => Set<Ef6Item>();
}

sealed class Ef6Item
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
}

sealed class Ef6Repo(Ef6FiltersContext db) : RepositoryBase<Ef6Item>(db);
