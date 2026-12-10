using OpenSpecification;
using OpenSpecification.Sample.App3;
using OpenSpecification.Sample.Domain;
using OpenSpecification.Sample.Domain.Filters;
using OpenSpecification.Sample.Domain.Specs;
using Microsoft.EntityFrameworkCore;

// Sample Application 3
// The focus of this library are not the repositories. We're providing the built-in repository implementations just as a convenience.
// You can certainly have your own repository implementations and tweak them per your needs.
// In this sample we demonstrate how to do that, and some other more advanced features.
// - Defined custom RepositoryBase implementation (also added an additional evaluator)
// - Defined separate IRepository and IReadRepository interfaces. IRepository requires IAggregateRoot.
// - Paged the responses with the library's paging types, from OpenSpecification.Paging.
// - Composed explicit Select(...) projections via WithProjectionOf and PagedListAsync.

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DbConnection");
builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
builder.Services.AddScoped(typeof(IReadRepository<>), typeof(ReadRepository<>));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
var app = builder.Build();
app.UseSwagger();
app.UseSwaggerUI();
app.UseHttpsRedirection();


// Projecting directly to response DTOs via explicit Select(...). The response is paginated and wrapped in PagedResult<T>.
app.MapGet("/customers", async (IReadRepository<Customer> repo,
                                [AsParameters] CustomerFilter filter,
                                CancellationToken cancellationToken) =>
{
    var spec = new CustomerSpec(filter).WithProjectionOf(CustomerDtoProjectionSpec.Instance);
    var result = await repo.PagedListAsync(spec, filter, cancellationToken);
    return Results.Ok(result);
});

// Projecting directly to response DTOs.
app.MapGet("/customers/{id}", async (IReadRepository<Customer> repo,
                                     int id,
                                     CancellationToken cancellationToken) =>
{
    var spec = new CustomerByIdSpec(id).WithProjectionOf(CustomerDtoProjectionSpec.Instance);
    var result = await repo.FirstOrDefaultAsync(spec, cancellationToken);
    if (result is null) return Results.NotFound();
    return Results.Ok(result);
});

app.MapPost("/customers", async (IRepository<Customer> repo,
                                 CustomerCreateDto customerCreateDto,
                                 CancellationToken cancellationToken) =>
{
    var customer = new Customer
    {
        Name = customerCreateDto.Name,
        Age = customerCreateDto.Age,
        Addresses = customerCreateDto.Addresses.Select(a => new Address { Street = a.Street }).ToList()
    };
    await repo.AddAsync(customer, cancellationToken);
    return Results.Ok(CustomerDto.FromEntity(customer));
});

app.MapPut("/customers/{id}", async (IRepository<Customer> repo,
                                     int id,
                                     CustomerUpdateDto customerUpdate,
                                     CancellationToken cancellationToken) =>
{
    var spec = new CustomerByIdSpec(id);
    var customer = await repo.FirstOrDefaultAsync(spec, cancellationToken);
    if (customer is null) return Results.NotFound();
    customer.Name = customerUpdate.Name;
    customer.Age = customerUpdate.Age;
    await repo.UpdateAsync(customer, cancellationToken);
    return Results.Ok(CustomerDto.FromEntity(customer));
});

await app.InitializeDbAsync();
app.Run();

public record AddressDto(int Id, string Street, int CustomerId);
public record AddressCreateDto(string Street);
public record CustomerDto(int Id, string Name, int Age, List<AddressDto> Addresses)
{
    public static CustomerDto FromEntity(Customer customer) => new(
        customer.Id,
        customer.Name,
        customer.Age,
        customer.Addresses.Select(a => new AddressDto(a.Id, a.Street, a.CustomerId)).ToList());
}
public record CustomerCreateDto(string Name, int Age, List<AddressCreateDto> Addresses);
public record CustomerUpdateDto(string Name, int Age);

public sealed class CustomerDtoProjectionSpec : Specification<Customer, CustomerDto>
{
    public static CustomerDtoProjectionSpec Instance { get; } = new();

    private CustomerDtoProjectionSpec()
    {
        Query.Select(x => new CustomerDto(
            x.Id,
            x.Name,
            x.Age,
            x.Addresses.Select(a => new AddressDto(a.Id, a.Street, a.CustomerId)).ToList()));
    }
}

public class AppDbContext : DbContext
{
    public DbSet<Customer> Customers => Set<Customer>();
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }
}

public class Repository<T> : RepositoryBase<T>, IRepository<T> where T : class, IAggregateRoot
{
    public Repository(AppDbContext dbContext) : base(dbContext)
    {
    }
}

public class ReadRepository<T> : RepositoryBase<T>, IReadRepository<T> where T : class
{
    public ReadRepository(AppDbContext dbContext) : base(dbContext)
    {
    }
}
