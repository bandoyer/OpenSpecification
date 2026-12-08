// The model the C# examples in readme-nuget.md and skills/openspecification/SKILL.md are written against.
// docs-example.sh copies this file into the consumer beside one file per example. It holds the consumer's only
// top-level statement, so an example block never may.
using Microsoft.EntityFrameworkCore;

Console.WriteLine("agent-docs: examples compiled");

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string City { get; set; } = "";
    public int Age { get; set; }
    public bool IsActive { get; set; }
    public List<Order> Orders { get; set; } = [];
}

public class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public decimal Total { get; set; }
    public bool IsPaid { get; set; }
    public DateTime PlacedAt { get; set; }
}

public record CustomerDto(int Id, string Name);

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
}
