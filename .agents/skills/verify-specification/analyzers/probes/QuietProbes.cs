// #135's false-positive set: specifications that may well be valid, and calls on paths that support them. Every
// PROBE line expects no OSPEC warning, and none may appear anywhere in this file.
using System.Linq.Expressions;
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

public class OffsetSpec : Specification<Product>
{
    public OffsetSpec(int offset) => Query.Skip(offset);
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

public static class QuietSpecExtensions
{
    public static void ConfigureNameProjection(this Specification<Product, string> spec) => spec.Query.Select(p => p.Name);
    public static Task<int> CountAsync(this UnrelatedProductService service, ISpecification<Product> spec) => Task.FromResult(0);
}

public class ExtensionThisSelector : Specification<Product, string> // PROBE quiet-ospec001-this-extension: none
{
    public ExtensionThisSelector() => this.ConfigureNameProjection();
}

public class ExplicitInterfaceSelector : Specification<Product, string>, ISpecification<Product, string> // PROBE quiet-ospec001-explicit-interface: none
{
    Expression<Func<Product, string>>? ISpecification<Product, string>.Selector => p => p.Name;
}

public class ImplicitInterfaceSelectorMany : Specification<Product, string>, ISpecification<Product, string> // PROBE quiet-ospec001-implicit-interface: none
{
    public new Expression<Func<Product, IEnumerable<string>>>? SelectorMany => p => p.Tags;
}

public class StaticFactoryConfigured : Specification<Product, string> // PROBE quiet-ospec001-static-factory: none
{
    private StaticFactoryConfigured() => Query.Where(p => p.Price > 0);

    public static StaticFactoryConfigured Create()
    {
        var spec = new StaticFactoryConfigured();
        spec.Query.Select(p => p.Name);
        return spec;
    }
}

public class PrivateSharedInitCtor : Specification<Product, string> // PROBE quiet-ospec001-private-shared-ctor: none
{
    private PrivateSharedInitCtor() => Query.Where(p => p.Price > 0);
    public PrivateSharedInitCtor(bool _) : this() => Query.Select(p => p.Name);
}

public class QuietEntityReversedSelect : Specification<Product, string>
{
    public QuietEntityReversedSelect()
    {
        Query.Select(p => p.Name);
        ((ISpecificationBuilder<Product>)Query).PostProcessingAction(items => items.Reverse());
    }
}

public class QuietGroupedProjectionPost : Specification<Product, string>
{
    public QuietGroupedProjectionPost()
    {
        Query.GroupBy(p => p.Category).Select(g => g.Key).PostProcessingAction(keys => keys.Reverse());
    }
}

public class QuietEntityTakeProjection : Specification<Product, string>
{
    public QuietEntityTakeProjection()
    {
        Query.Take(5);
        Query.Select(p => p.Name);
    }
}

public sealed class CrossEntityProjectionSpec : Specification<Product>, ISpecification<Order, string>
{
    public CrossEntityProjectionSpec() => Query.Where(p => p.Price > 0);

    Expression<Func<Order, string>>? ISpecification<Order, string>.Selector => o => o.Code;
    Expression<Func<Order, IEnumerable<string>>>? ISpecification<Order, string>.SelectorMany => null;
    Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Order, string>.PostProcessingAction => null;
    IEnumerable<OrderExpressionInfo<string>> ISpecification<Order, string>.ResultOrderExpressions => [];
    int ISpecification<Order, string>.ResultSkip => -1;
    int ISpecification<Order, string>.ResultTake => -1;
    bool ISpecification<Order, string>.IsGrouped => false;
    Dictionary<string, object> ISpecification<Order>.Items => [];
    IEnumerable<WhereExpressionInfo<Order>> ISpecification<Order>.WhereExpressions => [];
    IEnumerable<OrderExpressionInfo<Order>> ISpecification<Order>.OrderExpressions => [];
    IEnumerable<IncludeExpressionInfo<Order>> ISpecification<Order>.IncludeExpressions => [];
    IEnumerable<string> ISpecification<Order>.IncludeStrings => [];
    IEnumerable<SearchExpressionInfo<Order>> ISpecification<Order>.SearchCriterias => [];
    int ISpecification<Order>.Take => -1;
    int ISpecification<Order>.Skip => -1;
    Func<IEnumerable<Order>, IEnumerable<Order>>? ISpecification<Order>.PostProcessingAction => null;
    IEnumerable<string> ISpecification<Order>.QueryTags => [];
    bool ISpecification<Order>.AsTracking => false;
    bool ISpecification<Order>.AsNoTracking => false;
    bool ISpecification<Order>.AsSplitQuery => false;
    bool ISpecification<Order>.AsNoTrackingWithIdentityResolution => false;
    bool ISpecification<Order>.IgnoreQueryFilters => false;
    bool ISpecification<Order>.IgnoreAutoIncludes => false;
    IEnumerable<string> ISpecification<Order>.IgnoredQueryFilters => [];
    bool ISpecification<Order>.IsDistinct => false;
    IEnumerable<string> ISpecification<Order, string>.Evaluate(IEnumerable<Order> entities) => [];
    IEnumerable<Order> ISpecification<Order>.Evaluate(IEnumerable<Order> entities) => [];
    bool ISpecification<Order>.IsSatisfiedBy(Order entity) => true;
    PagedResult<string> ISpecification<Order, string>.EvaluatePaged(IEnumerable<Order> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<string> ISpecification<Order, string>.EvaluatePaged(IEnumerable<Order> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    PagedResult<Order> ISpecification<Order>.EvaluatePaged(IEnumerable<Order> entities, IPagingFilter filter) => throw new NotImplementedException();
    PagedResult<Order> ISpecification<Order>.EvaluatePaged(IEnumerable<Order> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

public class UnrelatedProductService
{
    public Task<int> CountAsync(ISpecification<Product> spec) => Task.FromResult(0);
    public Task<Product?> FirstOrDefaultAsync(ISpecification<Product> spec) => Task.FromResult<Product?>(null);
    public Task<PagedResult<Product>> PagedListAsync(ISpecification<Product> spec, IPagingFilter filter) => throw new NotImplementedException();
    public Task<List<string>> ListAsync(ISpecification<Product, string> spec) => Task.FromResult(new List<string>());
    public IEnumerable<string> Evaluate(IEnumerable<Product> items, ISpecification<Product, string> spec) => [];
    public Task<int> DeleteRangeAsync(ISpecification<Product> spec) => Task.FromResult(0);
    public Task<int> ExecuteDeleteAsync(ISpecification<Product> spec) => Task.FromResult(0);
    public Task<int> ExecuteUpdateAsync(ISpecification<Product> spec) => Task.FromResult(0);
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
        await repository.PagedListAsync(new OffsetSpec(0), Filters.FirstPage); // PROBE quiet-parameterized-offset: none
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
        _ = new QuietEntityReversedSelect().Evaluate(products); // PROBE quiet-evaluate-nongrouped-entity-post: none
        _ = new QuietGroupedProjectionPost().Evaluate(products); // PROBE quiet-evaluate-grouped-proj-post: none
        _ = ((ISpecification<Product>)new QuietGroupedProjectionPost()).Evaluate(products); // PROBE quiet-evaluate-upcast-entity: none
        await repository.PagedListAsync(new CheapProducts().WithProjectionOf(new QuietEntityTakeProjection()), Filters.FirstPage); // PROBE quiet-with-projection-uncopied-take: none
        await repository.ListAsync(new CheapProducts().WithProjectionOf(new QuietEntityReversedSelect()), CancellationToken.None); // PROBE quiet-with-projection-uncopied-entity-post: none
        await repository.DeleteRangeAsync(new CheapProducts()); // PROBE quiet-bulk-entity-spec: none
        await repository.DeleteRangeAsync(products); // PROBE quiet-bulk-entity-collection: none
        await repository.ExecuteDeleteAsync(new CrossEntityProjectionSpec()); // PROBE quiet-bulk-cross-entity: none
        ISpecification<Product> reassignedBulk = new ProjectionReversed();
        if (flag) reassignedBulk = new CheapProducts();
        await repository.ExecuteDeleteAsync(reassignedBulk); // PROBE quiet-bulk-reassigned-local: none

        var service = new UnrelatedProductService();
        var takeSpec = Specification.For<Product>(q => q.Take(5));
        var postSpec = Specification.For<Product>(q => q.PostProcessingAction(x => x.Reverse()));
        await service.PagedListAsync(takeSpec, Filters.FirstPage); // PROBE quiet-service-paged: none
        await service.CountAsync(postSpec); // PROBE quiet-service-count: none
        await service.FirstOrDefaultAsync(postSpec); // PROBE quiet-service-first: none
        await service.ListAsync(new QuietEntityReversedSelect()); // PROBE quiet-service-list: none
        _ = service.Evaluate(products, new QuietEntityReversedSelect()); // PROBE quiet-service-evaluate: none
        await service.DeleteRangeAsync(new ProjectionReversed()); // PROBE quiet-service-delete-range: none
        await service.ExecuteDeleteAsync(new ProjectionReversed()); // PROBE quiet-service-execute-delete: none
        await service.ExecuteUpdateAsync(new ProjectionReversed()); // PROBE quiet-service-execute-update: none
        await QuietSpecExtensions.CountAsync(service, postSpec); // PROBE quiet-custom-extension-count: none
    }
}
