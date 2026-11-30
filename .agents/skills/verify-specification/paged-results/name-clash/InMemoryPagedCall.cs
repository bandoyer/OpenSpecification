// Calls Specification<T>.EvaluatePaged and InMemorySpecificationEvaluator.Default.EvaluatePaged and reads their
// results through var, with no using directive for OpenSpecification.Paging, in a file that also names the consumer's
// own Pagination and PaginationSettings (lines marked CLASH). Needs a tree with #70.
using OpenSpecification;
using Consumer.Web;

public static class InMemoryPagedCall
{
    public static string FirstPage(IEnumerable<Country> countries, CountryRequest request)
    {
        var spec = new NamesStartingWithA();
        var fromSpec = spec.EvaluatePaged(countries, request);
        var fromEvaluator = InMemorySpecificationEvaluator.Default.EvaluatePaged(countries, spec, request);
        var settings = new PaginationSettings(10, 100); // CLASH
        Pagination own = new(fromSpec.Pagination.TotalItems, fromEvaluator.Pagination.Page); // CLASH
        return $"{fromSpec.Items.Count} of {own.TotalItems} (default {settings.DefaultPageSize})";
    }
}
