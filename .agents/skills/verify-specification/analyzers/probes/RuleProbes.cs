// #135's true positives: each PROBE line names the OSPEC warning the bundled analyzer reports on it. Build against a
// package consumer (`verify efcore-consumer --package`), since a project reference carries no analyzer.
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;
using OpenSpecification.Paging;
using OpenSpecification.Testing;

public class NoSelector : Specification<Product, string> // PROBE ospec001-subclass: OSPEC001
{
    public NoSelector() => Query.Where(p => p.Price > 1);
}

public class GroupByWithoutSelect : Specification<Product, string> // PROBE ospec001-groupby-subclass: OSPEC001
{
    public GroupByWithoutSelect() => Query.GroupBy(p => p.Category);
}

public class DistinctAfterEntityOrder : Specification<Product, string>
{
    public DistinctAfterEntityOrder()
    {
        Query.OrderBy(p => p.Name); // PROBE ospec002-distinct: OSPEC002
        Query.Select(p => p.Name).Distinct();
    }
}

public class FirstTen : Specification<Product>
{
    public FirstTen() => Query.Take(10);
}

public class GroupTake : Specification<Product, string>
{
    public GroupTake() => Query.GroupBy(p => p.Category).Skip(1).Select(g => g.Key);
}

public class Reversed : Specification<Product>
{
    public Reversed() => Query.PostProcessingAction(products => products.Reverse());
}

public class EntityReversedNames : Specification<Product, string>
{
    public EntityReversedNames()
    {
        Query.Select(p => p.Name);
        ((ISpecificationBuilder<Product>)Query).PostProcessingAction(products => products.Reverse());
    }
}

public class Duplicates : Specification<Product, string>
{
    public Duplicates()
    {
        Query.Take(10);
        Query.Take(20); // PROBE ospec005-take: OSPEC005
        Query.Skip(1);
        Query.Skip(2); // PROBE ospec005-skip: OSPEC005
        Query.OrderBy(p => p.Name);
        Query.OrderBy(p => p.Price); // PROBE ospec005-order: OSPEC005
        Query.Select(p => p.Name);
    }
}

public class DuplicateProjectedOrder : Specification<Product, string>
{
    public DuplicateProjectedOrder()
    {
        Query.Select(p => p.Name).OrderBy(n => n);
        Query.Select(p => p.Name).OrderByDescending(n => n.Length); // PROBE ospec005-projected-order: OSPEC005
    }
}

public class TwoGroups : Specification<Product, string>
{
    public TwoGroups()
    {
        Query.GroupBy(p => p.Category).Select(g => g.Key);
        Query.GroupBy(p => p.Name).Select(g => g.Key); // PROBE ospec005-groupby: OSPEC005
    }
}

public class BothSelectors : Specification<Product, string>
{
    public BothSelectors()
    {
        Query.Select(p => p.Name);
        Query.SelectMany(p => p.Tags); // PROBE ospec006-subclass: OSPEC006
    }
}

public static class RuleProbes
{
    public static object InlineNoSelector()
        => Specification.For<Product, string>(q => q.Where(p => p.Price > 1)); // PROBE ospec001-inline: OSPEC001

    public static object InlineGroupByWithoutSelect()
        => Specification.For<Product, string>(q => q.GroupBy(p => p.Category)); // PROBE ospec001-groupby-inline: OSPEC001

    public static object InlineEntityOrder() => Specification.For<Product, string>(q =>
    {
        q.OrderBy(p => p.Price); // PROBE ospec002-inline: OSPEC002
        q.Select(p => p.Name).OrderBy(n => n);
    });

    public static object InlineBothSelectors() => Specification.For<Product, string>(q =>
    {
        q.SelectMany(p => p.Tags);
        q.Select(p => p.Name); // PROBE ospec006-inline: OSPEC006
    });

    public static async Task Paged(ProductRepository repository, ShopContext db, InMemoryRepository<Product> memory, List<Product> products)
    {
        await repository.PagedListAsync(new FirstTen(), Filters.FirstPage); // PROBE ospec003-repository: OSPEC003
        await db.Products.ToPagedListAsync(new FirstTen(), Filters.FirstPage); // PROBE ospec003-dbset: OSPEC003
        await memory.PagedListAsync(new GroupTake(), Filters.FirstPage); // PROBE ospec003-group-inmemory: OSPEC003
        new FirstTen().EvaluatePaged(products, Filters.FirstPage); // PROBE ospec003-evaluate-paged: OSPEC003
        await repository.PagedListAsync(Specification.For<Product>(q => q.Skip(5)), Filters.FirstPage); // PROBE ospec003-inline: OSPEC003
    }

    public static async Task PostProcessing(ProductRepository repository, ShopContext db, InMemoryRepository<Product> memory, List<Product> products)
    {
        await repository.FirstOrDefaultAsync(new Reversed()); // PROBE ospec004-first: OSPEC004
        await repository.SingleOrDefaultAsync(new Reversed()); // PROBE ospec004-single: OSPEC004
        await repository.CountAsync(new Reversed()); // PROBE ospec004-count: OSPEC004
        await repository.AnyAsync(new Reversed()); // PROBE ospec004-any: OSPEC004
        _ = repository.AsAsyncEnumerable(new Reversed()); // PROBE ospec004-async-enumerable: OSPEC004
        await repository.PagedListAsync(new Reversed(), Filters.FirstPage); // PROBE ospec004-paged: OSPEC004
        await db.Products.ToPagedListAsync(new Reversed(), Filters.FirstPage); // PROBE ospec004-to-paged: OSPEC004
        new Reversed().EvaluatePaged(products, Filters.FirstPage); // PROBE ospec004-evaluate-paged: OSPEC004
        await repository.ExecuteDeleteAsync(new Reversed()); // PROBE ospec004-execute-delete: OSPEC004
        await repository.ExecuteUpdateAsync(new Reversed(), s => s.SetProperty(p => p.Price, 1m)); // PROBE ospec004-execute-update: OSPEC004
        await repository.DeleteRangeAsync(new Reversed()); // PROBE ospec004-delete-range: OSPEC004
        await memory.CountAsync(new Reversed()); // PROBE ospec004-inmemory: OSPEC004
        await db.Products.AnyAsync(new Reversed()); // PROBE ospec004-dbset: OSPEC004
        await repository.ListAsync(new EntityReversedNames()); // PROBE ospec004-projection-list: OSPEC004
        await db.Products.ToListAsync(new EntityReversedNames()); // PROBE ospec004-projection-to-list: OSPEC004
        await db.Products.ToEnumerableAsync(new EntityReversedNames()); // PROBE ospec004-projection-to-enumerable: OSPEC004
    }
}
