// SQL probe for #131 that compiles against trees before and after it: it uses only the fluent OrderBy/ThenBy
// builder. It prints, for each key shape, the SQL the EF Core evaluator sends and whether the evaluated
// expression holds a Convert(..., Object) node. Run it on the merge base and on the branch and diff the
// "sql" lines. It needs no database: ToQueryString only renders the SQL.
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;

var options = new DbContextOptionsBuilder<ProbeContext>()
    .UseSqlServer("Server=localhost,1433;Database=VerifySpecificationOrderSqlProbe;TrustServerCertificate=True;")
    .Options;
using var db = new ProbeContext(options);

Probe("key-int", q => q.OrderBy(x => x.Id));
Probe("key-guid", q => q.OrderBy(x => x.Code));
Probe("key-datetime", q => q.OrderByDescending(x => x.CreatedAt));
Probe("key-decimal", q => q.OrderBy(x => x.Price));
Probe("key-enum", q => q.OrderBy(x => x.Status).ThenBy(x => x.Id));
Probe("key-nullable-int", q => q.OrderBy(x => x.Rank).ThenBy(x => x.Id));
Probe("key-two-key-chain", q => q.OrderBy(x => x.Group).ThenByDescending(x => x.CreatedAt));
Probe("key-string", q => q.OrderBy(x => x.Name));
return 0;

void Probe(string name, Action<ISpecificationBuilder<ProbeItem>> build)
{
    var spec = new Specification<ProbeItem>();
    build(spec.Query);
    var query = SpecificationEvaluator.Default.GetQuery(db.Items, spec);
    var finder = new ObjectConvertFinder();
    finder.Visit(query.Expression);
    Console.WriteLine($"sql {name}: {query.ToQueryString().ReplaceLineEndings(" ")}");
    Console.WriteLine($"convert {name}: {finder.Found}");
}

sealed class ObjectConvertFinder : ExpressionVisitor
{
    public bool Found { get; private set; }

    protected override Expression VisitUnary(UnaryExpression node)
    {
        if (node.NodeType is ExpressionType.Convert or ExpressionType.ConvertChecked && node.Type == typeof(object))
        {
            Found = true;
        }

        return base.VisitUnary(node);
    }
}

public enum ProbeStatus
{
    Draft = 0,
    Active = 1,
}

public sealed class ProbeItem
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public int Group { get; set; }
    public Guid Code { get; set; }
    public DateTime CreatedAt { get; set; }
    public decimal Price { get; set; }
    public ProbeStatus Status { get; set; }
    public int? Rank { get; set; }
}

public sealed class ProbeContext(DbContextOptions<ProbeContext> options) : DbContext(options)
{
    public DbSet<ProbeItem> Items => Set<ProbeItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<ProbeItem>().Property(x => x.Price).HasPrecision(18, 2);
}
