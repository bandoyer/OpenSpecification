// Comparison driver for #84 that builds on both the merge base (c265f31) and the branch. It prints, without judging:
// - what repo.CountAsync(selectManySpec) returns for a Specification<Country, string> with SelectMany, and the same
//   call with the specification cast to ISpecification<Country> (criterion 5);
// - what Specification<T>.EvaluatePaged does when the specification's Evaluator is a custom
//   IInMemorySpecificationEvaluator that doesn't derive from InMemorySpecificationEvaluator (criterion 7).
// Diff the two runs' output: the merge base prints 7 / 7 / NotSupportedException, the branch 9 / 7 / the page.
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User ID=sa;Password=P@ssword1;TrustServerCertificate=True;Encrypt=False;";
var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString)
{
    InitialCatalog = "VerifySpecificationInterfaceConsolidationBaseline",
};
var options = new DbContextOptionsBuilder<AtlasContext>().UseSqlServer(builder.ConnectionString).Options;

await using (var setup = new AtlasContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
    setup.Countries.AddRange(Countries());
    await setup.SaveChangesAsync();
}

try
{
    await using var db = new AtlasContext(options);
    var repo = new CountryRepository(db);
    var selectManySpec = new Specification<Country, string>();
    selectManySpec.Query.SelectMany(c => c.Cities.Select(city => city.Name));
    Console.WriteLine($"count-selectmany: {await repo.CountAsync(selectManySpec)}");
    Console.WriteLine($"count-selectmany-cast-to-entity-spec: {await repo.CountAsync((ISpecification<Country>)selectManySpec)}");

    var marker = new MarkerEvaluator();
    var marked = new MarkedSpecification(marker);
    marked.Query.OrderBy(c => c.Name);
    try
    {
        var page = marked.EvaluatePaged(Countries(), new PagingFilter { Page = 2, PageSize = 3 });
        Console.WriteLine($"evaluatepaged-custom-evaluator: [{string.Join(", ", page.Items.Select(c => c.Name))}] page {page.Pagination.Page} of {page.Pagination.TotalPages}, marker {marker.Calls}");
    }
    catch (NotSupportedException ex)
    {
        Console.WriteLine($"evaluatepaged-custom-evaluator: NotSupportedException: {ex.Message}");
    }
}
finally
{
    await using var teardown = new AtlasContext(options);
    await teardown.Database.EnsureDeletedAsync();
}

return 0;

static List<Country> Countries() =>
[
    new() { Id = 1, Name = "Albania", Cities = [new() { Id = 1, Name = "Tirana" }, new() { Id = 2, Name = "Durres" }] },
    new() { Id = 2, Name = "Andorra", Cities = [new() { Id = 3, Name = "Andorra la Vella" }] },
    new() { Id = 3, Name = "Brazil", Cities = [new() { Id = 4, Name = "Rio de Janeiro" }, new() { Id = 5, Name = "Sao Paulo" }, new() { Id = 6, Name = "Brasilia" }] },
    new() { Id = 4, Name = "Chile", Cities = [new() { Id = 7, Name = "Santiago" }] },
    new() { Id = 5, Name = "Egypt", Cities = [] },
    new() { Id = 6, Name = "Kenya", Cities = [new() { Id = 8, Name = "Nairobi" }] },
    new() { Id = 7, Name = "Fiji", Cities = [new() { Id = 9, Name = "Suva" }] },
];

public sealed class Country
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public List<City> Cities { get; set; } = [];
}

public sealed class City
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int CountryId { get; set; }
}

public sealed class AtlasContext(DbContextOptions<AtlasContext> options) : DbContext(options)
{
    public DbSet<Country> Countries => Set<Country>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Country>().Property(c => c.Id).ValueGeneratedNever();
        modelBuilder.Entity<City>().Property(c => c.Id).ValueGeneratedNever();
    }
}

public sealed class CountryRepository(AtlasContext context) : RepositoryBase<Country>(context);

// Implements the merge base's two Evaluate members; its EvaluatePaged methods are plain public methods there and
// IInMemorySpecificationEvaluator members on the branch.
public sealed class MarkerEvaluator : IInMemorySpecificationEvaluator
{
    public int Calls { get; private set; }

    public IEnumerable<TResult> Evaluate<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification)
        => InMemorySpecificationEvaluator.Default.Evaluate(source, specification);

    public IEnumerable<T> Evaluate<T>(IEnumerable<T> source, ISpecification<T> specification)
        => InMemorySpecificationEvaluator.Default.Evaluate(source, specification);

    public PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter)
    { Calls++; return InMemorySpecificationEvaluator.Default.EvaluatePaged(source, specification, filter); }

    public PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter, PaginationSettings settings)
    { Calls++; return InMemorySpecificationEvaluator.Default.EvaluatePaged(source, specification, filter, settings); }

    public PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter)
    { Calls++; return InMemorySpecificationEvaluator.Default.EvaluatePaged(source, specification, filter); }

    public PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter, PaginationSettings settings)
    { Calls++; return InMemorySpecificationEvaluator.Default.EvaluatePaged(source, specification, filter, settings); }
}

public sealed class MarkedSpecification(IInMemorySpecificationEvaluator evaluator) : Specification<Country>
{
    protected override IInMemorySpecificationEvaluator Evaluator => evaluator;
}
