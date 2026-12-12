// Pitfall specifications and execution calls for #137/#221's consumer skill (skills/openspecification/SKILL.md, "Pitfalls").
// Kept in *Probes.cs so a --package consumer build reports all eight OSPEC001-OSPEC008 warnings here while
// PitfallDriver.cs stays warning-free and feature-compatibility.sh can run this driver in both project and --package modes.
using OpenSpecification;
using OpenSpecification.Paging;

public static class Pitfalls
{
    public static async Task RunAsync(
        Repository<Customer> repository,
        IPagingFilter filter,
        Func<string, Func<Task>, string, Task> pitfall)
    {
        // OSPEC004 at FirstOrDefaultAsync
        await pitfall("pitfall-postprocessing-first", () => repository.FirstOrDefaultAsync(new ActiveSortedInMemory()), "NotSupportedException");
        // OSPEC003 at PagedListAsync
        await pitfall("pitfall-paged-skip-take", () => repository.PagedListAsync(new FirstTenCustomers(), filter), "ArgumentException");
        await pitfall("pitfall-entity-orderby-distinct", () => repository.ListAsync(new CityNamesOrderedByCustomer()), "NotSupportedException");
        await pitfall("pitfall-no-selector", () => repository.ListAsync(new CustomerNamesWithoutSelect()), "SelectorNotFoundException");
        await pitfall("pitfall-second-orderby", () => repository.ListAsync(new ByNameThenCity()), "DuplicateOrderChainException");
        await pitfall("pitfall-select-and-selectmany", () => repository.ListAsync(new NamesAndOrderTotals()), "ConcurrentSelectorsException");
        // OSPEC007 at ExecuteDeleteAsync
        await pitfall("pitfall-bulk-projection", () => repository.ExecuteDeleteAsync(new CustomerNamesProjection()), "NotSupportedException");
    }
}

// OSPEC004 (reported at FirstOrDefaultAsync call)
public sealed class ActiveSortedInMemory : Specification<Customer>
{
    public ActiveSortedInMemory()
    {
        Query.Where(c => c.IsActive);
        Query.PostProcessingAction(customers => customers.OrderBy(c => c.Name));
    }
}

// OSPEC003 (reported at PagedListAsync call)
public sealed class FirstTenCustomers : Specification<Customer>
{
    public FirstTenCustomers() => Query.OrderBy(c => c.Name).Take(10);
}

// OSPEC002
public sealed class CityNamesOrderedByCustomer : Specification<Customer, string>
{
    public CityNamesOrderedByCustomer()
    {
        Query.OrderBy(c => c.Name);
        Query.Select(c => c.City).Distinct();
    }
}

// OSPEC001
public sealed class CustomerNamesWithoutSelect : Specification<Customer, string>
{
    public CustomerNamesWithoutSelect() => Query.Where(c => c.IsActive);
}

// OSPEC005
public sealed class ByNameThenCity : Specification<Customer>
{
    public ByNameThenCity()
    {
        Query.OrderBy(c => c.Name);
        Query.OrderBy(c => c.City);
    }
}

// OSPEC006
public sealed class NamesAndOrderTotals : Specification<Customer, string>
{
    public NamesAndOrderTotals()
    {
        Query.Select(c => c.Name);
        Query.SelectMany(c => c.Orders.Select(o => o.Total.ToString()));
    }
}

// OSPEC007 (reported at ExecuteDeleteAsync call)
public sealed class CustomerNamesProjection : Specification<Customer, string>
{
    public CustomerNamesProjection() => Query.Select(c => c.Name);
}

// OSPEC008 flags this legacy filter. Built-in evaluators read the builder collection.
public sealed class HybridCustomerFilter : Specification<Customer>, ISpecification<Customer>
{
    IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions => [new(c => c.IsActive)];
}
