// #135's false-positive set: specifications that may well be valid, and calls on paths that support them. Every
// PROBE line expects no OSPEC warning, and none may appear anywhere in this file.
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;
using OpenSpecification.Testing;

public class CheapProducts : Specification<Product>
{
    public CheapProducts() => Query.Where(p => p.Price < 10).Search(p => p.Name, "%a%");
}

public class ConditionalEverything : Specification<Product, string>
{
    public ConditionalEverything(bool flag)
    {
        Query.Take(10, flag);
        Query.Take(20);
        Query.Skip(1, flag);
        Query.Skip(2);
        Query.OrderBy(p => p.Name, flag);
        Query.OrderBy(p => p.Price); // PROBE quiet-order-after-conditional: none
        Query.Select(p => p.Name).Distinct(flag);
        Query.PostProcessingAction(names => names);
    }
}

public class ConstantCondition : Specification<Product>
{
    public ConstantCondition() => Query.Take(10, condition: true);
}

public class DynamicFlags : Specification<Product, string>
{
    public DynamicFlags(bool byPrice, bool tags)
    {
        if (byPrice) Query.OrderBy(p => p.Price); else Query.OrderBy(p => p.Name);
        if (tags) Query.SelectMany(p => p.Tags); else Query.Select(p => p.Name); // PROBE quiet-either-selector: none
    }
}

public class HelperConfigured : Specification<Product, string>
{
    public HelperConfigured() => Configure(); // PROBE quiet-helper: none

    private void Configure()
    {
        Query.Select(p => p.Name);
        Query.Take(5);
    }
}

public class PostProjectionOrdered : Specification<Product, string>
{
    public PostProjectionOrdered() => Query.Select(p => p.Name).Distinct().OrderBy(n => n).ThenByDescending(n => n.Length); // PROBE quiet-post-projection: none
}

public class Grouped : Specification<Product, string>
{
    public Grouped()
    {
        Query.GroupBy(p => p.Category).Select(g => g.Key).Distinct().OrderBy(k => k); // PROBE quiet-grouped: none
    }
}

public class EarlyReturnGuard : Specification<Product>
{
    public EarlyReturnGuard(bool limited)
    {
        if (!limited) return;
        Query.Take(10);
    }
}

public class SkipZeroSpec : Specification<Product>
{
    public SkipZeroSpec() => Query.Skip(0);
}

public class QuietGroupTake : Specification<Product, string>
{
    public QuietGroupTake() => Query.GroupBy(p => p.Category).Take(2).Select(g => g.Key);
}

public class QuietProjectedTake : Specification<Product, string>
{
    public QuietProjectedTake() => Query.Select(p => p.Name).Take(3);
}

public class MixedQuietBase : Specification<Product>
{
    public MixedQuietBase() => Query.Take(10);
    public MixedQuietBase(bool _) { }
}

public class PrimarySafeDerived(bool ok) : MixedQuietBase(ok);

public class GroupedTwoArg : Specification<Product, string> // PROBE quiet-grouped-two-arg: none
{
    public GroupedTwoArg() => Query.GroupBy(p => p.Category, g => g.Key);
}

public class ComposedNames : Specification<Product, string>
{
    public ComposedNames() => Query.ApplyCriteria(new CheapProducts()).Select(p => p.Name); // PROBE quiet-apply-criteria: none
}

public class EntityDistinctOrdered : Specification<Product>
{
    public EntityDistinctOrdered() { Query.OrderBy(p => p.Name).ThenBy(p => p.Price); Query.Distinct(); } // PROBE quiet-entity-distinct: none
}

public class ProjectionReversed : Specification<Product, string>
{
    public ProjectionReversed() { Query.Select(p => p.Name); Query.PostProcessingAction(names => names.Reverse()); }
}

public static class QuietProbes
{
    public static object InlineSelect()
        => Specification.For<Product, string>(q => q.ApplyCriteria(new CheapProducts()).Select(p => p.Name).OrderBy(n => n)); // PROBE quiet-inline-select: none

    public static object InlineGroupedTwoArg()
        => Specification.For<Product, string>(q => q.GroupBy(p => p.Category, g => g.Key)); // PROBE quiet-inline-grouped-two-arg: none

    public static object InlineHelper() => Specification.For<Product, string>(q => Configure(q)); // PROBE quiet-inline-helper: none

    private static void Configure(ISpecificationBuilder<Product, string> q) => q.Select(p => p.Name);

    public static async Task Supported(ProductRepository repository, ShopContext db, InMemoryRepository<Product> memory, List<Product> products, ISpecification<Product> unknown, bool flag)
    {
        await repository.ListAsync(new ConditionalEverything(flag)); // PROBE quiet-list-post-processing: none
        await db.Products.ToListAsync(new ProjectionReversed()); // PROBE quiet-projection-post-processing: none
        await memory.ListAsync(new ProjectionReversed()); // PROBE quiet-inmemory-list: none
        await repository.PagedListAsync(new CheapProducts(), Filters.FirstPage); // PROBE quiet-paged: none
        await repository.PagedListAsync(new HelperConfigured(), Filters.FirstPage); // PROBE quiet-paged-helper: none
        await repository.PagedListAsync(unknown, Filters.FirstPage); // PROBE quiet-paged-interface: none
        await repository.PagedListAsync(Specification.For<Product>(q => q.Take(5, flag)), Filters.FirstPage); // PROBE quiet-paged-conditional: none
        await memory.CountAsync(new CheapProducts()); // PROBE quiet-count: none
        await repository.PagedListAsync(new ConstantCondition(), Filters.FirstPage); // PROBE quiet-constant-condition: none
        await repository.PagedListAsync(new EarlyReturnGuard(flag), Filters.FirstPage); // PROBE quiet-early-return: none
        await repository.PagedListAsync(new SkipZeroSpec(), Filters.FirstPage); // PROBE quiet-skip-zero: none
        await repository.PagedListAsync(new PrimarySafeDerived(flag), Filters.FirstPage); // PROBE quiet-primary-safe: none
        ISpecification<Product> upcastGroup = new QuietGroupTake();
        await repository.PagedListAsync(upcastGroup, Filters.FirstPage); // PROBE quiet-upcast-group-paged: none
        ((ISpecification<Product>)new QuietGroupTake()).EvaluatePaged(products, Filters.FirstPage); // PROBE quiet-upcast-group-eval: none
        ISpecification<Product> upcastProjected = new QuietProjectedTake();
        await repository.PagedListAsync(upcastProjected, Filters.FirstPage); // PROBE quiet-upcast-projected-paged: none
        var reassigned = Specification.For<Product>(q => q.Take(5));
        if (flag) reassigned = Specification.For<Product>(q => q.Where(p => p.Price > 0));
        await repository.PagedListAsync(reassigned, Filters.FirstPage); // PROBE quiet-reassigned-local: none
        _ = new CheapProducts().Evaluate(products);
    }
}
