// Self-checking EF Core driver for #132 (reflection-free, AOT-safe generic IncludeEvaluator).
// Replaces the default consumer's *.cs files. Uses its own database (VerifySpecificationAotIncludeEFCore)
// and drops it in finally. Exits 0 only when all checks pass.
using System.Collections.Concurrent;
using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification;
using OpenSpecification.Paging;
using OpenSpecification.EntityFrameworkCore;

var baseConn = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User Id=sa;Password=Your_password123;TrustServerCertificate=True;";
var connBuilder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(baseConn)
{
    InitialCatalog = "VerifySpecificationAotIncludeEFCore",
};

var sqlCounter = new SqlCommandCounter();
var options = new DbContextOptionsBuilder<AotIncludeContext>()
    .UseSqlServer(connBuilder.ConnectionString)
    .AddInterceptors(sqlCounter)
    .Options;

var failures = new List<string>();
void Check(string name, bool condition, string detail = "")
{
    Console.WriteLine($"{name}: {(condition ? "PASS" : "FAIL")}{(string.IsNullOrEmpty(detail) ? "" : " - " + detail)}");
    if (!condition)
    {
        failures.Add($"{name}: {detail}");
    }
}

await using (var setup = new AotIncludeContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();

    var norway = new IncCountry { Name = "Norway" };
    var japan = new IncCountry { Name = "Japan" };

    var acme = new IncCompany { Name = "Acme", Country = norway };
    var globex = new IncCompany { Name = "Globex", Country = japan };

    var badgeGold = new IncBadge { Label = "Gold" };

    var p1 = new IncProduct { Name = "Anvil", Price = 25m, Tags = [new IncTag { Text = "heavy" }, new IncTag { Text = "metal" }] };
    var p2 = new IncProduct { Name = "Pin", Price = 5m, Tags = [new IncTag { Text = "tiny" }] };
    var p3 = new SpecialIncProduct { Name = "Laser", Price = 200m, Badge = badgeGold, Tags = [new IncTag { Text = "pro" }] };

    var store1 = new IncStore
    {
        Name = "Oslo Hub",
        Company = acme,
        Products = [p1, p2, p3],
    };
    var store2 = new IncStore
    {
        Name = "Tokyo Hub",
        Company = globex,
        Products = [new IncProduct { Name = "Tea", Price = 15m, Tags = [new IncTag { Text = "drink" }] }],
    };

    var colRoot = new CollectionRoot
    {
        Title = "RootA",
        Outer = new OuterNode
        {
            Label = "Outer1",
            Inner = new InnerNode { Code = "In1", Leaf = new LeafNode { Value = "Leaf1" } },
            ListItems = [new InnerNode { Code = "ListIn1", Leaf = new LeafNode { Value = "ListLeaf1" } }],
            EnumerableItems = [new InnerNode { Code = "EnumIn1", Leaf = new LeafNode { Value = "EnumLeaf1" } }],
            ReadOnlyColItems = [new InnerNode { Code = "RoColIn1", Leaf = new LeafNode { Value = "RoColLeaf1" } }],
            ReadOnlyListItems = [new InnerNode { Code = "RoListIn1", Leaf = new LeafNode { Value = "RoListLeaf1" } }],
        },
        DirectList = [new InnerNode { Code = "DirList1", Leaf = new LeafNode { Value = "DirListLeaf1" } }],
        DirectCollection = [new InnerNode { Code = "DirCol1", Leaf = new LeafNode { Value = "DirColLeaf1" } }],
        DirectEnumerable = [new InnerNode { Code = "DirEnum1", Leaf = new LeafNode { Value = "DirEnumLeaf1" } }],
        DirectReadOnlyCol = [new InnerNode { Code = "DirRoCol1", Leaf = new LeafNode { Value = "DirRoColLeaf1" } }],
        DirectReadOnlyList = [new InnerNode { Code = "DirRoList1", Leaf = new LeafNode { Value = "DirRoListLeaf1" } }],
    };

    setup.Stores.AddRange(store1, store2);
    setup.CollectionRoots.Add(colRoot);
    await setup.SaveChangesAsync();
}

try
{
    // 1. Typed API surface and zero reflection fields on IncludeEvaluator
    var includeProp = typeof(ISpecification<IncStore>).GetProperty(nameof(ISpecification<IncStore>.IncludeExpressions));
    var infoType = typeof(IncludeExpressionInfo<IncStore>);
    var publicCtors = infoType.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
    var evaluatorFields = typeof(IncludeEvaluator).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance);
    var hasReflectionOrCacheField = evaluatorFields.Any(f =>
        f.FieldType == typeof(MethodInfo)
        || (f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(ConcurrentDictionary<,>)));

    var includeFactory = IncludeExpressionInfo<IncStore>.Include(x => x.Company);
    var thenRefFactory = IncludeExpressionInfo<IncStore>.ThenInclude((IncCompany c) => c.Country);
    var thenEnumFactory = IncludeExpressionInfo<IncStore>.ThenIncludeAfterEnumerable((IncProduct p) => p.Tags);

    Check("typed-api-surface",
        includeProp?.PropertyType == typeof(IEnumerable<IncludeExpressionInfo<IncStore>>)
        && infoType.IsAbstract
        && publicCtors.Length == 0
        && !hasReflectionOrCacheField
        && includeFactory.Type == IncludeTypeEnum.Include
        && includeFactory.PreviousPropertyType is null
        && includeFactory.LambdaExpression is Expression<Func<IncStore, IncCompany>>
        && thenRefFactory.Type == IncludeTypeEnum.ThenInclude
        && thenRefFactory.PreviousPropertyType == typeof(IncCompany)
        && thenRefFactory.LambdaExpression is Expression<Func<IncCompany, IncCountry>>
        && thenEnumFactory.Type == IncludeTypeEnum.ThenInclude
        && thenEnumFactory.PreviousPropertyType == typeof(IEnumerable<IncProduct>)
        && thenEnumFactory.LambdaExpression is Expression<Func<IncProduct, List<IncTag>>>,
        $"prop={includeProp?.PropertyType}, abstract={infoType.IsAbstract}, publicCtors={publicCtors.Length}, reflField={hasReflectionOrCacheField}");

    // 2. Custom ISpecification<T> using static factories (Include, ThenInclude, ThenIncludeAfterEnumerable)
    {
        await using var db = new AotIncludeContext(options);
        var customSpec = new CustomStoreIncludeSpec();
        var actualSql = IncludeEvaluator.Instance.GetQuery(db.Stores, customSpec).ToQueryString();
        var expectedSql = db.Stores
            .Include(x => x.Company)
                .ThenInclude(c => c.Country)
            .Include(x => x.Products)
                .ThenInclude(p => p.Tags)
            .ToQueryString();

        var repo = new StoreRepo(db);
        var stores = await repo.ListAsync(customSpec);
        var oslo = stores.Single(s => s.Name == "Oslo Hub");
        var hydrated = oslo.Company?.Country?.Name == "Norway"
            && oslo.Products.Count == 3
            && oslo.Products.Single(p => p.Name == "Anvil").Tags.Select(t => t.Text).OrderBy(x => x).SequenceEqual(["heavy", "metal"]);

        Check("custom-ispecification",
            actualSql == expectedSql && hydrated,
            $"sqlMatch={actualSql == expectedSql}, hydrated={hydrated}");
    }

    // 3. Single root Include, multiple root Includes, reference + collection ThenInclude, filtered Include, inheritance cast
    {
        await using var db = new AotIncludeContext(options);
        var spec = new Specification<IncStore>();
        spec.Query
            .Where(s => s.Name == "Oslo Hub")
            .Include(s => s.Company)
                .ThenInclude(c => c.Country)
            .Include(s => s.Products.Where(p => p.Price >= 20m))
                .ThenInclude(p => p.Tags)
            .Include(s => s.Products)
                .ThenInclude(p => (p as SpecialIncProduct)!.Badge);

        var actualSql = SpecificationEvaluator.Default.GetQuery(db.Stores, spec).ToQueryString();
        var expectedSql = db.Stores
            .Where(s => s.Name == "Oslo Hub")
            .Include(s => s.Company)
                .ThenInclude(c => c.Country)
            .Include(s => s.Products.Where(p => p.Price >= 20m))
                .ThenInclude(p => p.Tags)
            .Include(s => s.Products)
                .ThenInclude(p => (p as SpecialIncProduct)!.Badge)
            .ToQueryString();

        var loaded = await new StoreRepo(db).FirstOrDefaultAsync(spec);
        var special = loaded?.Products.OfType<SpecialIncProduct>().SingleOrDefault();
        var ok = loaded is not null
            && loaded.Company?.Country?.Name == "Norway"
            && special?.Badge?.Label == "Gold"
            && loaded.Products.Single(p => p.Name == "Anvil").Tags.Count == 2;

        Check("include-shapes-core",
            actualSql == expectedSql && ok,
            $"sqlMatch={actualSql == expectedSql}, ok={ok}");
    }

    // 4. Filtered include actually filters child rows in SQL Server
    {
        await using var db = new AotIncludeContext(options);
        var spec = new Specification<IncStore>();
        spec.Query
            .Where(s => s.Name == "Oslo Hub")
            .Include(s => s.Products.Where(p => p.Price >= 20m))
                .ThenInclude(p => p.Tags);

        var actualSql = SpecificationEvaluator.Default.GetQuery(db.Stores, spec).ToQueryString();
        var expectedSql = db.Stores
            .Where(s => s.Name == "Oslo Hub")
            .Include(s => s.Products.Where(p => p.Price >= 20m))
                .ThenInclude(p => p.Tags)
            .ToQueryString();

        var loaded = await new StoreRepo(db).FirstOrDefaultAsync(spec);
        var names = loaded?.Products.Select(p => p.Name).OrderBy(x => x).ToArray() ?? [];
        var ok = names.SequenceEqual(["Anvil", "Laser"])
            && loaded!.Products.Single(p => p.Name == "Anvil").Tags.Count == 2;

        Check("filtered-include-hydration",
            actualSql == expectedSql && ok,
            $"sqlMatch={actualSql == expectedSql}, names={string.Join(",", names)}");
    }

    // 5. All navigation collection interfaces (List, ICollection, IEnumerable, IReadOnlyCollection, IReadOnlyList) + multi-level ref -> col -> ref
    {
        await using var db = new AotIncludeContext(options);
        var spec = new Specification<CollectionRoot>();
        spec.Query
            .Include(x => x.Outer)
                .ThenInclude(x => x.Inner)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.Outer)
                .ThenInclude(x => x.ListItems)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.Outer)
                .ThenInclude(x => x.EnumerableItems)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.Outer)
                .ThenInclude(x => x.ReadOnlyColItems)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.Outer)
                .ThenInclude(x => x.ReadOnlyListItems)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.DirectList)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.DirectCollection)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.DirectEnumerable)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.DirectReadOnlyCol)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.DirectReadOnlyList)
                .ThenInclude(x => x.Leaf);

        var actualSql = IncludeEvaluator.Instance.GetQuery(db.CollectionRoots, spec).ToQueryString();
        var expectedSql = db.CollectionRoots
            .Include(x => x.Outer)
                .ThenInclude(x => x.Inner)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.Outer)
                .ThenInclude(x => x.ListItems)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.Outer)
                .ThenInclude(x => x.EnumerableItems)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.Outer)
                .ThenInclude(x => x.ReadOnlyColItems)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.Outer)
                .ThenInclude(x => x.ReadOnlyListItems)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.DirectList)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.DirectCollection)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.DirectEnumerable)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.DirectReadOnlyCol)
                .ThenInclude(x => x.Leaf)
            .Include(x => x.DirectReadOnlyList)
                .ThenInclude(x => x.Leaf)
            .ToQueryString();

        var root = await db.CollectionRoots.WithSpecification(spec).SingleAsync();
        var hydrated = root.Outer.Inner.Leaf.Value == "Leaf1"
            && root.Outer.ListItems.Single().Leaf.Value == "ListLeaf1"
            && root.Outer.EnumerableItems.Single().Leaf.Value == "EnumLeaf1"
            && root.Outer.ReadOnlyColItems.Single().Leaf.Value == "RoColLeaf1"
            && root.Outer.ReadOnlyListItems.Single().Leaf.Value == "RoListLeaf1"
            && root.DirectList.Single().Leaf.Value == "DirListLeaf1"
            && root.DirectCollection.Single().Leaf.Value == "DirColLeaf1"
            && root.DirectEnumerable.Single().Leaf.Value == "DirEnumLeaf1"
            && root.DirectReadOnlyCol.Single().Leaf.Value == "DirRoColLeaf1"
            && root.DirectReadOnlyList.Single().Leaf.Value == "DirRoListLeaf1";

        Check("collection-variance-parity",
            actualSql == expectedSql && hydrated,
            $"sqlMatch={actualSql == expectedSql}, hydrated={hydrated}");
    }

    // 6. Mixed Include(string) + typed Include/ThenInclude, projection identity Include, and WithProjectionOf
    {
        await using var db = new AotIncludeContext(options);
        var mixedSpec = new Specification<IncStore>();
        mixedSpec.Query
            .Where(s => s.Name == "Oslo Hub")
            .Include("Company.Country")
            .Include(s => s.Products)
                .ThenInclude(p => p.Tags);

        var mixedSql = SpecificationEvaluator.Default.GetQuery(db.Stores, mixedSpec).ToQueryString();
        var expectedMixedSql = db.Stores
            .Where(s => s.Name == "Oslo Hub")
            .Include("Company.Country")
            .Include(s => s.Products)
                .ThenInclude(p => p.Tags)
            .ToQueryString();

        var mixedStore = await new StoreRepo(db).FirstOrDefaultAsync(mixedSpec);
        var mixedOk = mixedStore?.Company?.Country?.Name == "Norway"
            && mixedStore.Products.Single(p => p.Name == "Anvil").Tags.Count == 2;

        await using var db2 = new AotIncludeContext(options);
        var projSpec = new Specification<IncStore, IncStore>();
        projSpec.Query
            .Where(s => s.Name == "Tokyo Hub")
            .Include(s => s.Company)
                .ThenInclude(c => c.Country)
            .Select(s => s);

        var projStore = await new StoreRepo(db2).FirstOrDefaultAsync(projSpec);
        var projOk = projStore?.Company?.Country?.Name == "Japan";

        await using var db3 = new AotIncludeContext(options);
        var baseSpec = new Specification<IncStore>();
        baseSpec.Query
            .Where(s => s.Name == "Oslo Hub")
            .Include(s => s.Company)
                .ThenInclude(c => c.Country);

        var projectionOnly = new Specification<IncStore, IncStore>();
        projectionOnly.Query.Select(s => s);

        var combined = baseSpec.WithProjectionOf(projectionOnly);
        var combinedStore = await new StoreRepo(db3).FirstOrDefaultAsync(combined);
        var combinedOk = combinedStore?.Company?.Country?.Name == "Norway";

        Check("mixed-string-projection-clone",
            mixedSql == expectedMixedSql && mixedOk && projOk && combinedOk,
            $"mixedSql={mixedSql == expectedMixedSql}, mixedOk={mixedOk}, projOk={projOk}, combinedOk={combinedOk}");
    }

    // 7. Conditional chains and interleaved IsChainDiscarded isolation
    {
        await using var db = new AotIncludeContext(options);
        var discardedSpec = new Specification<IncStore>();
        discardedSpec.Query
            .Where(s => s.Name == "Oslo Hub")
            .Include(s => s.Company, condition: false)
                .ThenInclude(c => c.Country, condition: true);

        var interleavedSpec = new Specification<IncStore>();
        var activeChain = interleavedSpec.Query
            .Where(s => s.Name == "Oslo Hub")
            .Include(s => s.Company, condition: true);
        _ = interleavedSpec.Query
            .Include(s => s.Products, condition: false)
                .ThenInclude(p => p.Tags, condition: true);
        activeChain.ThenInclude(c => c.Country, condition: true);

        var discardedStore = await new StoreRepo(db).FirstOrDefaultAsync(discardedSpec);

        await using var db2 = new AotIncludeContext(options);
        var interleavedStore = await new StoreRepo(db2).FirstOrDefaultAsync(interleavedSpec);

        var ok = !discardedSpec.IncludeExpressions.Any()
            && discardedStore is not null && discardedStore.Company is null
            && interleavedSpec.IncludeExpressions.Count() == 2
            && interleavedStore?.Company?.Country?.Name == "Norway"
            && interleavedStore.Products.Count == 0;

        Check("conditional-chains", ok, $"discardedCount={discardedSpec.IncludeExpressions.Count()}, interleavedCount={interleavedSpec.IncludeExpressions.Count()}");
    }

    // 8. Failure paths: null expression guards & orphan/mismatched ThenInclude (0 SQL)
    {
        var nullIncludeOk = ThrowsArgNull("expression", () => IncludeExpressionInfo<IncStore>.Include<IncCompany>(null!));
        var nullThenOk = ThrowsArgNull("expression", () => IncludeExpressionInfo<IncStore>.ThenInclude<IncCompany, IncCountry>(null!));
        var nullThenEnumOk = ThrowsArgNull("expression", () => IncludeExpressionInfo<IncStore>.ThenIncludeAfterEnumerable<IncProduct, List<IncTag>>(null!));

        await using var db = new AotIncludeContext(options);
        var repo = new StoreRepo(db);
        var beforeSql = sqlCounter.Count;

        var orphanRefSpec = new SingleOrphanThenIncludeSpec(
            IncludeExpressionInfo<IncStore>.ThenInclude((IncCompany c) => c.Country));
        var orphanRefThrew = await ThrowsInvalidCastAsync(() => repo.ListAsync(orphanRefSpec), nameof(SingleOrphanThenIncludeSpec));

        var orphanEnumSpec = new SingleOrphanThenIncludeSpec(
            IncludeExpressionInfo<IncStore>.ThenIncludeAfterEnumerable((IncProduct p) => p.Tags));
        var orphanEnumThrew = await ThrowsInvalidCastAsync(() => repo.ListAsync(orphanEnumSpec), nameof(SingleOrphanThenIncludeSpec));

        var mismatchSpec = new CustomMismatchedChainSpec();
        var mismatchThrew = await ThrowsInvalidCastAsync(() => repo.ListAsync(mismatchSpec), nameof(CustomMismatchedChainSpec));

        var sqlDelta = sqlCounter.Count - beforeSql;

        Check("failure-paths",
            nullIncludeOk && nullThenOk && nullThenEnumOk
            && orphanRefThrew && orphanEnumThrew && mismatchThrew
            && sqlDelta == 0,
            $"nulls=({nullIncludeOk},{nullThenOk},{nullThenEnumOk}), casts=({orphanRefThrew},{orphanEnumThrew},{mismatchThrew}), sqlDelta={sqlDelta}");
    }
}
finally
{
    await using var teardown = new AotIncludeContext(options);
    await teardown.Database.EnsureDeletedAsync();
}

if (failures.Count > 0)
{
    Console.Error.WriteLine($"FAILED ({failures.Count}):");
    foreach (var failure in failures)
    {
        Console.Error.WriteLine("  - " + failure);
    }
    return 1;
}

Console.WriteLine("ALL CHECKS PASSED");
return 0;

static bool ThrowsArgNull(string expectedParam, Action action)
{
    try
    {
        action();
        return false;
    }
    catch (ArgumentNullException ex)
    {
        return ex.ParamName == expectedParam;
    }
}

static async Task<bool> ThrowsInvalidCastAsync(Func<Task> action, string expectedSpecName)
{
    try
    {
        await action();
        return false;
    }
    catch (InvalidCastException ex)
    {
        return ex.GetType() == typeof(InvalidCastException)
            && ex.Message.Contains($"Specification '{expectedSpecName}'", StringComparison.Ordinal);
    }
}

public sealed class SqlCommandCounter : DbCommandInterceptor
{
    public int Count;

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Interlocked.Increment(ref Count);
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref Count);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}

public sealed class IncCountry
{
    public int Id { get; set; }
    public required string Name { get; set; }
}

public sealed class IncCompany
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public int CountryId { get; set; }
    public IncCountry Country { get; set; } = null!;
}

public sealed class IncStore
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public int CompanyId { get; set; }
    public IncCompany Company { get; set; } = null!;
    public List<IncProduct> Products { get; set; } = [];
}

public class IncProduct
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public decimal Price { get; set; }
    public int StoreId { get; set; }
    public List<IncTag> Tags { get; set; } = [];
}

public sealed class SpecialIncProduct : IncProduct
{
    public int? BadgeId { get; set; }
    public IncBadge? Badge { get; set; }
}

public sealed class IncBadge
{
    public int Id { get; set; }
    public required string Label { get; set; }
}

public sealed class IncTag
{
    public int Id { get; set; }
    public required string Text { get; set; }
    public int ProductId { get; set; }
}

public sealed class CollectionRoot
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public int OuterId { get; set; }
    public OuterNode Outer { get; set; } = null!;
    public List<InnerNode> DirectList { get; set; } = new();
    public ICollection<InnerNode> DirectCollection { get; set; } = new List<InnerNode>();
    public IEnumerable<InnerNode> DirectEnumerable { get; set; } = new List<InnerNode>();
    public IReadOnlyCollection<InnerNode> DirectReadOnlyCol { get; set; } = new List<InnerNode>();
    public IReadOnlyList<InnerNode> DirectReadOnlyList { get; set; } = new List<InnerNode>();
}

public sealed class OuterNode
{
    public int Id { get; set; }
    public required string Label { get; set; }
    public int InnerId { get; set; }
    public InnerNode Inner { get; set; } = null!;
    public List<InnerNode> ListItems { get; set; } = new();
    public IEnumerable<InnerNode> EnumerableItems { get; set; } = new List<InnerNode>();
    public IReadOnlyCollection<InnerNode> ReadOnlyColItems { get; set; } = new List<InnerNode>();
    public IReadOnlyList<InnerNode> ReadOnlyListItems { get; set; } = new List<InnerNode>();
}

public sealed class InnerNode
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public int LeafId { get; set; }
    public LeafNode Leaf { get; set; } = null!;
}

public sealed class LeafNode
{
    public int Id { get; set; }
    public required string Value { get; set; }
}

public sealed class AotIncludeContext(DbContextOptions<AotIncludeContext> options) : DbContext(options)
{
    public DbSet<IncCountry> Countries => Set<IncCountry>();
    public DbSet<IncCompany> Companies => Set<IncCompany>();
    public DbSet<IncStore> Stores => Set<IncStore>();
    public DbSet<IncProduct> Products => Set<IncProduct>();
    public DbSet<SpecialIncProduct> SpecialProducts => Set<SpecialIncProduct>();
    public DbSet<IncBadge> Badges => Set<IncBadge>();
    public DbSet<IncTag> Tags => Set<IncTag>();
    public DbSet<CollectionRoot> CollectionRoots => Set<CollectionRoot>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<IncProduct>().Property(p => p.Price).HasPrecision(18, 2);
        modelBuilder.Entity<CollectionRoot>().HasOne(x => x.Outer).WithMany().HasForeignKey(x => x.OuterId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<OuterNode>().HasOne(x => x.Inner).WithMany().HasForeignKey(x => x.InnerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<OuterNode>().HasMany(x => x.ListItems).WithOne().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<OuterNode>().HasMany(x => x.EnumerableItems).WithOne().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<OuterNode>().HasMany(x => x.ReadOnlyColItems).WithOne().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<OuterNode>().HasMany(x => x.ReadOnlyListItems).WithOne().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CollectionRoot>().HasMany(x => x.DirectList).WithOne().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CollectionRoot>().HasMany(x => x.DirectCollection).WithOne().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CollectionRoot>().HasMany(x => x.DirectEnumerable).WithOne().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CollectionRoot>().HasMany(x => x.DirectReadOnlyCol).WithOne().OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CollectionRoot>().HasMany(x => x.DirectReadOnlyList).WithOne().OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class StoreRepo(AotIncludeContext db) : RepositoryBase<IncStore>(db);

sealed class CustomStoreIncludeSpec : ISpecification<IncStore>
{
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<IncStore>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<IncStore>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<IncStore>> IncludeExpressions { get; } =
    [
        IncludeExpressionInfo<IncStore>.Include(s => s.Company),
        IncludeExpressionInfo<IncStore>.ThenInclude((IncCompany c) => c.Country),
        IncludeExpressionInfo<IncStore>.Include(s => s.Products),
        IncludeExpressionInfo<IncStore>.ThenIncludeAfterEnumerable((IncProduct p) => p.Tags),
    ];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<IncStore>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public Func<IEnumerable<IncStore>, IEnumerable<IncStore>>? PostProcessingAction => null;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<IncStore> Evaluate(IEnumerable<IncStore> entities) => entities;
    public bool IsSatisfiedBy(IncStore entity) => true;
    public bool IsDistinct => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public PagedResult<IncStore> EvaluatePaged(IEnumerable<IncStore> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<IncStore> EvaluatePaged(IEnumerable<IncStore> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

sealed class SingleOrphanThenIncludeSpec(IncludeExpressionInfo<IncStore> step) : ISpecification<IncStore>
{
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<IncStore>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<IncStore>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<IncStore>> IncludeExpressions { get; } = [step];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<IncStore>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public Func<IEnumerable<IncStore>, IEnumerable<IncStore>>? PostProcessingAction => null;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<IncStore> Evaluate(IEnumerable<IncStore> entities) => entities;
    public bool IsSatisfiedBy(IncStore entity) => true;
    public bool IsDistinct => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public PagedResult<IncStore> EvaluatePaged(IEnumerable<IncStore> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<IncStore> EvaluatePaged(IEnumerable<IncStore> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

sealed class CustomMismatchedChainSpec : ISpecification<IncStore>
{
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<IncStore>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<IncStore>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<IncStore>> IncludeExpressions { get; } =
    [
        IncludeExpressionInfo<IncStore>.Include(s => s.Company),
        IncludeExpressionInfo<IncStore>.ThenIncludeAfterEnumerable((IncProduct p) => p.Tags),
    ];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<IncStore>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    public Func<IEnumerable<IncStore>, IEnumerable<IncStore>>? PostProcessingAction => null;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<IncStore> Evaluate(IEnumerable<IncStore> entities) => entities;
    public bool IsSatisfiedBy(IncStore entity) => true;
    public bool IsDistinct => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public PagedResult<IncStore> EvaluatePaged(IEnumerable<IncStore> entities, IPagingFilter filter) => throw new NotImplementedException();
    public PagedResult<IncStore> EvaluatePaged(IEnumerable<IncStore> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}
