// #135's true positives: each PROBE line names the OSPEC warning the bundled analyzer reports on it. Build against a
// package consumer (`verify efcore-consumer --package`), since a project reference carries no analyzer.
using System.Linq.Expressions;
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

public class MultiCtorMissingSelector : Specification<Product, string>
{
    public MultiCtorMissingSelector() => Query.Select(p => p.Name);
    public MultiCtorMissingSelector(decimal minPrice) => Query.Where(p => p.Price >= minPrice); // PROBE ospec001-multi-ctor: OSPEC001
}

public class StaticFactoryWhereOnly : Specification<Product, string> // PROBE ospec001-static-where-only: OSPEC001
{
    private StaticFactoryWhereOnly() { }

    public static StaticFactoryWhereOnly Create()
    {
        var spec = new StaticFactoryWhereOnly();
        spec.Query.Where(p => p.Price > 0);
        return spec;
    }
}

public class StaticConfiguresOtherSpec : Specification<Product, string> // PROBE ospec001-static-other-spec: OSPEC001
{
    private StaticConfiguresOtherSpec() { }

    public static Specification<Product, string> Other()
    {
        var other = new Specification<Product, string>();
        other.Query.Select(p => p.Name);
        return other;
    }
}

public class EntitySkipZeroWithDistinct : Specification<Product, string>
{
    public EntitySkipZeroWithDistinct()
    {
        Query.Skip(0); // PROBE ospec002-entity-skip-zero-distinct: OSPEC002
        Query.Select(p => p.Name).Distinct();
    }
}

public class EntityTakeWithProjectedOrder : Specification<Product, string>
{
    public EntityTakeWithProjectedOrder()
    {
        Query.Take(5); // PROBE ospec002-entity-take-projected-order: OSPEC002
        Query.Select(p => p.Name).OrderByDescending(n => n);
    }
}

public class EntitySkipWithProjectedTake : Specification<Product, string>
{
    public EntitySkipWithProjectedTake()
    {
        Query.Skip(1); // PROBE ospec002-entity-skip-projected-take: OSPEC002
        Query.Select(p => p.Name).Take(5);
    }
}

public class EntityTakeWithProjectedSkip : Specification<Product, string>
{
    public EntityTakeWithProjectedSkip()
    {
        Query.Take(5); // PROBE ospec002-entity-take-projected-skip: OSPEC002
        Query.Select(p => p.Name).Skip(0);
    }
}

public abstract class BaseEntitySkip : Specification<Product, string>
{
    protected BaseEntitySkip() => Query.Skip(2);
}

public class DerivedProjectedTakeAfterBaseSkip : BaseEntitySkip
{
    public DerivedProjectedTakeAfterBaseSkip() => Query.Select(p => p.Name).Take(5); // PROBE ospec002-chained-skip-projected-take: OSPEC002
}

public class CrossStageDuplicateSkip : Specification<Product, string>
{
    public CrossStageDuplicateSkip()
    {
        Query.Skip(1); // PROBE ospec005-cross-stage-skip-no-002: none
        Query.Select(p => p.Name).Skip(2); // PROBE ospec005-cross-stage-skip: OSPEC005
    }
}

public class CrossStageDuplicateTake : Specification<Product, string>
{
    public CrossStageDuplicateTake()
    {
        Query.Take(5); // PROBE ospec005-cross-stage-take-no-002: none
        Query.Select(p => p.Name).Take(2); // PROBE ospec005-cross-stage-take: OSPEC005
    }
}

public class DistinctAfterEntityOrder : Specification<Product, string>
{
    public DistinctAfterEntityOrder()
    {
        Query.OrderBy(p => p.Name); // PROBE ospec002-distinct: OSPEC002
        Query.Select(p => p.Name).Distinct();
    }
}

public class CoalesceThrowOrder : Specification<Product, string>
{
    public CoalesceThrowOrder(string? tag)
    {
        _ = tag ?? throw new ArgumentNullException(nameof(tag));
        Query.OrderBy(p => p.Price); // PROBE ospec002-throw-guard: OSPEC002
        Query.Select(p => p.Name).Distinct();
    }
}

public class EntityOrderBeforeGroupBy : Specification<Product, string>
{
    public EntityOrderBeforeGroupBy()
    {
        Query.OrderBy(p => p.Price); // PROBE ospec002-entity-order-groupby: OSPEC002
        Query.GroupBy(p => p.Category).Select(g => g.Key);
    }
}

public class EntitySkipBeforeGroupBy : Specification<Product, string>
{
    public EntitySkipBeforeGroupBy()
    {
        Query.Skip(0); // PROBE ospec002-entity-skip-groupby: OSPEC002
        Query.GroupBy(p => p.Category).Select(g => g.Key);
    }
}

public class GroupOrderWithDistinct : Specification<Product, string>
{
    public GroupOrderWithDistinct()
    {
        Query.GroupBy(p => p.Category).OrderBy(g => g.Key).Select(g => g.Key).Distinct(); // PROBE ospec002-group-order-distinct: OSPEC002
    }
}

public class GroupOrderWithPostSelectOrder : Specification<Product, string>
{
    public GroupOrderWithPostSelectOrder()
    {
        Query.GroupBy(p => p.Category).OrderBy(g => g.Key).Select(g => g.Key).OrderBy(k => k); // PROBE ospec002-group-order-post-select: OSPEC002
    }
}

public abstract class BaseEntityOrder : Specification<Product, string>
{
    protected BaseEntityOrder() => Query.OrderBy(p => p.Price);
}

public class DerivedDistinctAfterBaseOrder : BaseEntityOrder
{
    public DerivedDistinctAfterBaseOrder() => Query.Select(p => p.Name).Distinct(); // PROBE ospec002-chained: OSPEC002
}

public class FirstTen : Specification<Product>
{
    public FirstTen() => Query.Take(10);
}

public class ThrownGuardTake : Specification<Product>
{
    public ThrownGuardTake(decimal minPrice)
    {
        if (minPrice < 0) throw new ArgumentOutOfRangeException(nameof(minPrice));
        Query.Take(5);
    }
}

public class MixedBaseTake : Specification<Product>
{
    public MixedBaseTake() => Query.Take(10);
    public MixedBaseTake(bool _) { }
    public MixedBaseTake(int take) => Query.Take(take);
}

public class ImplicitDerivedTake : MixedBaseTake { }

public class ExplicitNoInitializerTake : MixedBaseTake
{
    public ExplicitNoInitializerTake() { }
}

public class PrimaryDerivedTake(int take) : MixedBaseTake(take);

public class PrimaryImplicitTake(int tag) : MixedBaseTake
{
    public int Tag { get; } = tag;
}

public class GroupTake : Specification<Product, string>
{
    public GroupTake() => Query.GroupBy(p => p.Category).Skip(1).Select(g => g.Key);
}

public class ProjectedTake : Specification<Product, string>
{
    public ProjectedTake() => Query.Select(p => p.Name).Take(3);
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

public class EntityReversedGrouped : Specification<Product, string>
{
    public EntityReversedGrouped()
    {
        Query.GroupBy(p => p.Category).Select(g => g.Key);
        ((ISpecificationBuilder<Product>)Query).PostProcessingAction(products => products.Reverse());
    }
}

public class ProductNamesProjection : Specification<Product, string>
{
    public ProductNamesProjection() => Query.Select(p => p.Name);
}

public class GroupedCategoriesProjection : Specification<Product, string>
{
    public GroupedCategoriesProjection() => Query.GroupBy(p => p.Category).Select(g => g.Key);
}

public class PlainEntitySpec : Specification<Product>
{
    public PlainEntitySpec() => Query.Where(p => p.Price > 0);
}

public sealed class CustomProductProjection : ISpecification<Product, string>
{
    public Expression<Func<Product, string>>? Selector => p => p.Name;
    public Expression<Func<Product, IEnumerable<string>>>? SelectorMany => null;
    public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
    public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
    public int ResultSkip => -1;
    public int ResultTake => -1;
    public bool IsGrouped => false;
    public Dictionary<string, object> Items { get; } = [];
    public IEnumerable<WhereExpressionInfo<Product>> WhereExpressions => [];
    public IEnumerable<OrderExpressionInfo<Product>> OrderExpressions => [];
    public IEnumerable<IncludeExpressionInfo<Product>> IncludeExpressions => [];
    public IEnumerable<string> IncludeStrings => [];
    public IEnumerable<SearchExpressionInfo<Product>> SearchCriterias => [];
    public int Take => -1;
    public int Skip => -1;
    Func<IEnumerable<Product>, IEnumerable<Product>>? ISpecification<Product>.PostProcessingAction => null;
    public IEnumerable<string> QueryTags => [];
    public bool AsTracking => false;
    public bool AsNoTracking => false;
    public bool AsSplitQuery => false;
    public bool AsNoTrackingWithIdentityResolution => false;
    public bool IgnoreQueryFilters => false;
    public bool IgnoreAutoIncludes => false;
    public IEnumerable<string> IgnoredQueryFilters => [];
    public bool IsDistinct => false;
    public IEnumerable<string> Evaluate(IEnumerable<Product> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, this);
    IEnumerable<Product> ISpecification<Product>.Evaluate(IEnumerable<Product> entities) => InMemorySpecificationEvaluator.Default.Evaluate(entities, (ISpecification<Product>)this);
    public bool IsSatisfiedBy(Product entity) => true;
    public PagedResult<string> EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter);
    public PagedResult<string> EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, this, filter, settings);
    PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Product>)this, filter);
    PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => InMemorySpecificationEvaluator.Default.EvaluatePaged(entities, (ISpecification<Product>)this, filter, settings);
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

public class GroupByWithSelect : Specification<Product, string>
{
    public GroupByWithSelect()
    {
        Query.GroupBy(p => p.Category).Select(g => g.Key);
        Query.Select(p => p.Name); // PROBE ospec006-groupby-select: OSPEC006
    }
}

public class BaseSelectSpec : Specification<Product, string>
{
    public BaseSelectSpec() => Query.Select(p => p.Name);
}

public class DerivedSelectManySpec : BaseSelectSpec
{
    public DerivedSelectManySpec() => Query.SelectMany(p => p.Tags); // PROBE ospec006-chained: OSPEC006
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

    public static object InlineEntitySkipProjectedTake() => Specification.For<Product, string>(q =>
    {
        q.Skip(1); // PROBE ospec002-inline-skip-projected-take: OSPEC002
        q.Select(p => p.Name).Take(5);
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
        await repository.PagedListAsync(new ProjectedTake(), Filters.FirstPage); // PROBE ospec003-projected: OSPEC003
        new FirstTen().EvaluatePaged(products, Filters.FirstPage); // PROBE ospec003-evaluate-paged: OSPEC003
        new GroupTake().EvaluatePaged(products, Filters.FirstPage); // PROBE ospec003-group-evaluate-paged: OSPEC003
        await repository.PagedListAsync(Specification.For<Product>(q => q.Skip(5)), Filters.FirstPage); // PROBE ospec003-inline: OSPEC003
        await repository.PagedListAsync(new ThrownGuardTake(1m), Filters.FirstPage); // PROBE ospec003-throw-guard: OSPEC003
        await repository.PagedListAsync(new ImplicitDerivedTake(), Filters.FirstPage); // PROBE ospec003-implicit-base: OSPEC003
        await repository.PagedListAsync(new ExplicitNoInitializerTake(), Filters.FirstPage); // PROBE ospec003-no-initializer-base: OSPEC003
        await repository.PagedListAsync(new PrimaryDerivedTake(3), Filters.FirstPage); // PROBE ospec003-primary-base: OSPEC003
        await repository.PagedListAsync(new PrimaryImplicitTake(1), Filters.FirstPage); // PROBE ospec003-primary-implicit-base: OSPEC003
        var localTake = Specification.For<Product>(q => q.Take(5));
        await repository.PagedListAsync(localTake, Filters.FirstPage); // PROBE ospec003-inline-local: OSPEC003
        var ctorTake = new MixedBaseTake(3);
        await repository.PagedListAsync(ctorTake, Filters.FirstPage); // PROBE ospec003-ctor-local: OSPEC003
        await repository.PagedListAsync(new FirstTen().WithProjectionOf(new ProductNamesProjection()), Filters.FirstPage); // PROBE ospec003-with-projection-source: OSPEC003
        await repository.PagedListAsync(new PlainEntitySpec().WithProjectionOf(new ProjectedTake()), Filters.FirstPage); // PROBE ospec003-with-projection-proj: OSPEC003
        var composedPaged = new PlainEntitySpec().WithProjectionOf(new GroupTake());
        await repository.PagedListAsync(composedPaged, Filters.FirstPage); // PROBE ospec003-with-projection-local: OSPEC003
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
        var localPost = Specification.For<Product>(q => q.PostProcessingAction(items => items));
        await repository.CountAsync(localPost); // PROBE ospec004-inline-local: OSPEC004
        await repository.ListAsync(new Reversed().WithProjectionOf(new ProductNamesProjection())); // PROBE ospec004-with-projection-list: OSPEC004
        _ = new EntityReversedGrouped().Evaluate(products); // PROBE ospec004-grouped-evaluate-instance: OSPEC004
        _ = InMemorySpecificationEvaluator.Default.Evaluate(products, new EntityReversedGrouped()); // PROBE ospec004-grouped-evaluate-evaluator: OSPEC004
        var composedGroupedPost = new Reversed().WithProjectionOf(new GroupedCategoriesProjection());
        _ = composedGroupedPost.Evaluate(products); // PROBE ospec004-with-projection-grouped-evaluate: OSPEC004
    }

    public static async Task BulkProjections(
        ProductRepository repository,
        ProductFactoryRepository factoryRepository,
        ShopContext db,
        InMemoryRepository<Product> memory,
        IRepositoryBase<Product> repoInterface,
        ISpecification<Product, string> projParam)
    {
        await repository.DeleteRangeAsync(new ProductNamesProjection()); // PROBE ospec007-repo-delete-range: OSPEC007
        await repository.ExecuteDeleteAsync(new ProductNamesProjection()); // PROBE ospec007-repo-execute-delete: OSPEC007
        await repository.ExecuteUpdateAsync(new ProductNamesProjection(), s => s.SetProperty(p => p.Price, 1m)); // PROBE ospec007-repo-execute-update: OSPEC007
        await factoryRepository.DeleteRangeAsync(new ProductNamesProjection()); // PROBE ospec007-factory-delete-range: OSPEC007
        await factoryRepository.ExecuteDeleteAsync(new ProductNamesProjection()); // PROBE ospec007-factory-execute-delete: OSPEC007
        await factoryRepository.ExecuteUpdateAsync(new ProductNamesProjection(), s => s.SetProperty(p => p.Price, 1m)); // PROBE ospec007-factory-execute-update: OSPEC007
        await memory.DeleteRangeAsync(new ProductNamesProjection()); // PROBE ospec007-inmemory-delete-range: OSPEC007
        await memory.ExecuteDeleteAsync(new ProductNamesProjection()); // PROBE ospec007-inmemory-execute-delete: OSPEC007
        await repoInterface.ExecuteDeleteAsync(projParam); // PROBE ospec007-interface-param: OSPEC007
        await db.Products.ExecuteDeleteAsync(Specification.For<Product, string>(q => q.Select(p => p.Name))); // PROBE ospec007-dbset-inline: OSPEC007
        await db.Products.ExecuteUpdateAsync(new PlainEntitySpec().WithProjectionOf(new ProductNamesProjection()), s => s.SetProperty(p => p.Price, 1m)); // PROBE ospec007-dbset-with-projection: OSPEC007
        await repository.ExecuteDeleteAsync(new CustomProductProjection()); // PROBE ospec007-custom-interface: OSPEC007
        await repository.ExecuteDeleteAsync((ISpecification<Product>)new ProductNamesProjection()); // PROBE ospec007-upcast: OSPEC007
        ISpecification<Product> localProj = new ProductNamesProjection();
        await repository.DeleteRangeAsync(localProj); // PROBE ospec007-local: OSPEC007
        await repository.ExecuteDeleteAsync(new CrossEntityProjectionSpec()); // PROBE quiet-bulk-cross-entity: none
    }
}

public class ActiveProducts : Specification<Product>, ISpecification<Product> // PROBE ospec008-where: OSPEC008
{
    public ActiveProducts() => Query.Where(p => p.Id == 1);
    IEnumerable<WhereExpressionInfo<Product>> ISpecification<Product>.WhereExpressions => [new(p => p.Id == 2)];
}

public class ExplicitInterfaceSelector : Specification<Product, string>, ISpecification<Product, string> // PROBE ospec008-explicit-selector: OSPEC008
{
    Expression<Func<Product, string>>? ISpecification<Product, string>.Selector => p => p.Name;
}

public class ImplicitInterfaceSelectorMany : Specification<Product, string>, ISpecification<Product, string> // PROBE ospec008-implicit-selector-many: OSPEC008
{
    public new Expression<Func<Product, IEnumerable<string>>>? SelectorMany => p => p.Tags;
}

public sealed class CrossEntityProjectionSpec : Specification<Product>, ISpecification<Order, string> // PROBE ospec008-additional-projection: OSPEC008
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
