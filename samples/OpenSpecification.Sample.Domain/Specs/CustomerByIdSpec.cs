using OpenSpecification;

namespace OpenSpecification.Sample.Domain.Specs;

public class CustomerByIdSpec : Specification<Customer>
{
    public CustomerByIdSpec(int id)
    {
        Query.Where(x => x.Id == id)
            .Include(x => x.Addresses);
    }
}
