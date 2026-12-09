// #135's driver: the shop, repository and paging filter that the analyzer probes in ../probes/ build against. It
// doesn't query anything: what the OSPEC rules report is the build's output, which `verify build` prints.
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;

Console.WriteLine("analyzers: built");

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public decimal Price { get; set; }
    public List<string> Tags { get; set; } = [];
}

public class Order
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
}

public class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
}

public class ProductRepository(ShopContext db) : RepositoryBase<Product>(db);

public class ProductFactoryRepository(IDbContextFactory<ShopContext> factory) : ContextFactoryRepositoryBase<Product, ShopContext>(factory);

public static class Filters
{
    public static IPagingFilter FirstPage { get; } = new PagingFilter { Page = 1, PageSize = 10 };
}
