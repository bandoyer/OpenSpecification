using System.Diagnostics;
using System.Reflection;

namespace Tests;

public class SpecificationDescribeTests
{
    public class Customer
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string City { get; set; } = "";
        public List<Order> Orders { get; set; } = [];
    }

    public class Order
    {
        public int Id { get; set; }
        public Customer? Customer { get; set; }
    }

    private sealed class OrdersByCustomerSpec : Specification<Customer>
    {
        public OrdersByCustomerSpec()
        {
            Query.Where(c => c.Id > 0).Where(c => c.City != "");
            Query.Search(c => c.Name, "%a%");
            Query.Include(c => c.Orders).ThenInclude(o => o.Customer);
            Query.OrderBy(c => c.Name).ThenByDescending(c => c.Id);
            Query.Skip(10).Take(20);
            Query.AsNoTracking();
            Query.TagWith("orders");
        }
    }

    private sealed class EveryFlagSpec : Specification<Customer>
    {
        public EveryFlagSpec()
        {
            Query.Include("Orders");
            Query.Distinct();
            Query.Skip(0).Take(0);
            Query.PostProcessingAction(customers => customers);
            Query.AsNoTrackingWithIdentityResolution();
            Query.AsSplitQuery();
            Query.IgnoreQueryFilters();
            Query.IgnoreQueryFilters("SoftDelete", "Tenant");
            Query.IgnoreAutoIncludes();
            Query.TagWith("a").TagWith("b");
            Items["key"] = 1;
        }
    }

    private sealed class ActiveNamesSpec : Specification<Customer, string>
    {
        public ActiveNamesSpec()
        {
            Query.Where(c => c.Id > 0);
            Query.Select(c => c.Name).Distinct().OrderBy(n => n).ThenByDescending(n => n.Length).Skip(1).Take(5).PostProcessingAction(names => names);
        }
    }

    private sealed class CityTotalsSpec : Specification<Customer, string>
    {
        public CityTotalsSpec()
        {
            Query.GroupBy(c => c.City).Having(g => g.Count() > 0).OrderBy(g => g.Key).Select(g => g.Key).Skip(1).Take(2);
            Query.AsNoTracking();
        }
    }

    [Fact]
    public void Describe_ListsEntityClausesInPipelineOrder()
    {
        var spec = new OrdersByCustomerSpec();

        spec.Describe().Should().Be(
            "OrdersByCustomerSpec: Where(2), Search(1), Include(1), ThenInclude(1), OrderBy(2), Skip(10), Take(20), AsNoTracking, TagWith(1)");
        spec.Describe().Should().Be(spec.Describe());
    }

    [Fact]
    public void Describe_ListsEveryFlagAndZeroPaging()
    {
        new EveryFlagSpec().Describe().Should().Be(
            "EveryFlagSpec: IncludeString(1), Distinct, Skip(0), Take(0), PostProcessingAction(entity), AsNoTrackingWithIdentityResolution, " +
            "AsSplitQuery, IgnoreQueryFilters, IgnoreQueryFilters(2), IgnoreAutoIncludes, TagWith(2), Items(1)");
    }

    [Fact]
    public void Describe_ListsAsTracking()
    {
        Specification.For<Customer>(q => q.AsTracking()).Describe().Should().Be("Specification<Customer>: AsTracking");
    }

    [Fact]
    public void Describe_ReadsEmpty_GivenNoClauses()
    {
        new Specification<Customer>().Describe().Should().Be("Specification<Customer>: (empty)");
        Specification.For<Customer, string>(_ => { }).Describe().Should().Be("Specification<Customer, String>: (empty)");
    }

    [Fact]
    public void Describe_OmitsClauses_GivenFalseConditions()
    {
        var spec = Specification.For<Customer>(q => q
            .Where(c => c.Id > 0, false)
            .OrderBy(c => c.Name, false)
            .Skip(1, false)
            .Take(1, false)
            .AsNoTracking(false));

        spec.Describe().Should().Be("Specification<Customer>: (empty)");
    }

    [Fact]
    public void Describe_ListsProjection()
    {
        new ActiveNamesSpec().Describe().Should().Be(
            "ActiveNamesSpec: Where(1), Select, Distinct, ResultOrderBy(2), ResultSkip(1), ResultTake(5), PostProcessingAction(result)");
        Specification.For<Customer, string>(q => q.Where(c => c.Id > 0).Skip(2).Take(5).Select(c => c.Name)).Describe().Should().Be(
            "Specification<Customer, String>: Where(1), Skip(2), Take(5), Select");
        Specification.For<Customer, Order>(q => q.SelectMany(c => c.Orders)).Describe().Should().Be(
            "Specification<Customer, Order>: SelectMany");
    }

    [Fact]
    public void Describe_ListsGroupByParts()
    {
        new CityTotalsSpec().Describe().Should().Be(
            "CityTotalsSpec: GroupBy(Having(1), OrderBy(1), Select, Skip(1), Take(2)), AsNoTracking");
        Specification.For<Customer, string>(q => q.GroupBy(c => c.City, g => g.Key)).Describe().Should().Be(
            "Specification<Customer, String>: GroupBy(Select)");
        Specification.For<Customer, string>(q => q.GroupBy(c => c.City)).Describe().Should().Be(
            "Specification<Customer, String>: GroupBy()");
    }

    [Fact]
    public void Describe_ShowsConcurrentSelectOrSelectManyOnGroupedSpec_AndExplicitIsGroupedTrue()
    {
        var groupedAndSelect = new Specification<Customer, string>();
        groupedAndSelect.Query.Select(c => c.Name);
        groupedAndSelect.Query.GroupBy(c => c.City).Select(g => g.Key);

        var groupedAndSelectMany = new Specification<Customer, Order>();
        groupedAndSelectMany.Query.SelectMany(c => c.Orders);
        groupedAndSelectMany.Query.GroupBy(c => c.City).Select(g => g.First().Orders[0]);

        var reimplGroupedAndSelect = new ReimplGroupedWithSelectSpec();
        var reimplIsGroupedOnly = new ReimplIsGroupedOnlySpec();

        groupedAndSelect.Describe().Should().Be("Specification<Customer, String>: GroupBy(Select), Select");
        groupedAndSelectMany.Describe().Should().Be("Specification<Customer, Order>: GroupBy(Select), SelectMany");
        reimplGroupedAndSelect.Describe().Should().Be("ReimplGroupedWithSelectSpec: GroupBy(Select), Select");
        reimplIsGroupedOnly.Describe().Should().Be("ReimplIsGroupedOnlySpec: GroupBy");
    }

    private sealed class ReimplGroupedWithSelectSpec : Specification<Customer, string>, ISpecification<Customer, string>
    {
        public ReimplGroupedWithSelectSpec() => Query.GroupBy(c => c.City).Select(g => g.Key);
        Expression<Func<Customer, string>>? ISpecification<Customer, string>.Selector => c => c.Name;
    }

    private sealed class ReimplIsGroupedOnlySpec : Specification<Customer, string>, ISpecification<Customer, string>
    {
        bool ISpecification<Customer, string>.IsGrouped => true;
    }

    [Fact]
    public void DebuggerDisplay_CallsDescribe_OnBothSpecificationClasses()
    {
        typeof(Specification<>).GetCustomAttribute<DebuggerDisplayAttribute>(inherit: false)!.Value.Should().Be("{Describe(),nq}");
        typeof(Specification<,>).GetCustomAttribute<DebuggerDisplayAttribute>(inherit: false)!.Value.Should().Be("{Describe(),nq}");
    }

    [Fact]
    public void ToString_StillReturnsTheTypeName()
    {
        new OrdersByCustomerSpec().ToString().Should().Be(typeof(OrdersByCustomerSpec).FullName);
    }

    [Fact]
    public void Describe_HonorsExplicitISpecificationReimplementations_EntityAndProjected()
    {
        new ReimplAllEntitySpec().Describe().Should().Be(
            "ReimplAllEntitySpec: Where(1), Search(1), Include(1), ThenInclude(1), IncludeString(1), OrderBy(1), Distinct, Skip(2), Take(3), " +
            "PostProcessingAction(entity), AsNoTracking, IgnoreQueryFilters, IgnoreQueryFilters(1), IgnoreAutoIncludes, TagWith(1), Items(1)");

        new ReimplAllProjectedSpec().Describe().Should().Be(
            "ReimplAllProjectedSpec: Select, ResultOrderBy(1), ResultSkip(1), ResultTake(2), PostProcessingAction(result)");

        // Explicit ISpecification<T>.Items re-implementations that read base.Items stay non-null during Describe().
        var merging = new ReimplMergingItemsSpec();
        merging.Describe().Should().Be("ReimplMergingItemsSpec: Items(1)");
        ((ISpecification<Customer>)merging).Describe().Should().Be("ReimplMergingItemsSpec: Items(1)");

        var seeding = new ReimplSeedingItemsSpec();
        seeding.Describe().Should().Be("ReimplSeedingItemsSpec: Items(1)");
        ((ISpecification<Customer>)seeding).Describe().Should().Be("ReimplSeedingItemsSpec: Items(1)");
    }

    [Fact]
    public void Describe_ToleratesNullExplicitCollectionReimplementations()
    {
        new ReimplNullCollectionsSpec().Describe().Should().Be("ReimplNullCollectionsSpec: (empty)");
    }

    [Fact]
    public void Describe_DoesNotInvokeSelectFactory_WhenNonEnumeratedCountIsKnown()
    {
        var spec = new ReimplSelectBackedSpec();

        spec.Describe().Should().Be("ReimplSelectBackedSpec: OrderBy(2), TagWith(2)");
        spec.Describe().Should().Be("ReimplSelectBackedSpec: OrderBy(2), TagWith(2)");
        spec.TagFactoryCalls.Should().Be(0);
        spec.OrderFactoryCalls.Should().Be(0);
        spec.PendingTags.Should().Equal("first", "second");
    }

    [Fact]
    public void DescribeExtension_ThrowsArgumentNullException_GivenNullSpecification()
    {
        ISpecification<Customer> nullSpec = null!;

        var act = () => nullSpec.Describe();

        act.Should().Throw<ArgumentNullException>().WithParameterName("specification");
    }

    [Fact]
    public void DescribeExtension_DelegatesToSpecificationDescribe_ForBuiltInAndReimplementedSpecs()
    {
        ISpecification<Customer> entity = new OrdersByCustomerSpec();
        ISpecification<Customer> projectedUpcast = new ActiveNamesSpec();
        ISpecification<Customer, string> projectedDirect = new ActiveNamesSpec();
        ISpecification<Customer> groupedUpcast = new CityTotalsSpec();
        ISpecification<Customer> reimpl = new ReimplAllEntitySpec();

        entity.Describe().Should().Be(((Specification<Customer>)entity).Describe());
        projectedUpcast.Describe().Should().Be(((Specification<Customer, string>)projectedUpcast).Describe());
        projectedDirect.Describe().Should().Be(((Specification<Customer, string>)projectedDirect).Describe());
        groupedUpcast.Describe().Should().Be(((Specification<Customer, string>)groupedUpcast).Describe());
        reimpl.Describe().Should().Be(((Specification<Customer>)reimpl).Describe());
    }

    [Fact]
    public void DescribeExtension_FormatsCustomEntityAndProjectedSpecs_DirectAndUpcast()
    {
        ISpecification<Customer> customEntity = new CustomAllEntitySpec();
        ISpecification<Customer, string> customProjDirect = new CustomAllProjectedSpec();
        ISpecification<Customer> customProjUpcast = customProjDirect;
        ISpecification<Customer> customGrouped = new CustomGroupedSpec();
        ISpecification<Customer> hybrid = new HybridEntityProjectedSpec();

        customEntity.Describe().Should().Be(
            "CustomAllEntitySpec: Where(1), Search(1), Include(1), ThenInclude(1), IncludeString(1), OrderBy(1), Distinct, Skip(2), Take(3), " +
            "PostProcessingAction(entity), AsNoTracking, AsSplitQuery, IgnoreQueryFilters, IgnoreQueryFilters(1), IgnoreAutoIncludes, TagWith(1), Items(1)");

        const string expectedProjected =
            "CustomAllProjectedSpec: Where(1), Skip(0), Take(5), Select, Distinct, ResultOrderBy(1), ResultSkip(1), ResultTake(2), PostProcessingAction(result)";
        customProjDirect.Describe().Should().Be(expectedProjected);
        customProjUpcast.Describe().Should().Be(expectedProjected);

        customGrouped.Describe().Should().Be("CustomGroupedSpec: GroupBy");
        hybrid.Describe().Should().Be("HybridEntityProjectedSpec: Where(1), Select, ResultOrderBy(1), ResultTake(3), PostProcessingAction(result)");
    }

    [Fact]
    public void DescribeExtension_ToleratesNullCollectionsAndAvoidsEnumeratingCountableSequences_OnCustomSpec()
    {
        ISpecification<Customer> customNulls = new CustomNullCollectionsSpec();
        var customSelect = new CustomSelectBackedSpec();
        var customProjectedReadOnly = new CustomProjectedReadOnlyBackedSpec();
        ISpecification<Customer, string> customProjectedDirect = customProjectedReadOnly;
        ISpecification<Customer> customProjectedUpcast = customProjectedReadOnly;
        var customProjectedValueType = new CustomProjectedValueTypeReadOnlySpec();

        customNulls.Describe().Should().Be("CustomNullCollectionsSpec: (empty)");
        ((ISpecification<Customer>)customSelect).Describe().Should().Be("CustomSelectBackedSpec: OrderBy(2), TagWith(2)");
        customSelect.TagFactoryCalls.Should().Be(0);
        customSelect.OrderFactoryCalls.Should().Be(0);

        const string expectedProjected = "CustomProjectedReadOnlyBackedSpec: Select, ResultOrderBy(2)";
        customProjectedDirect.Describe().Should().Be(expectedProjected);
        customProjectedUpcast.Describe().Should().Be(expectedProjected);
        customProjectedReadOnly.OrderSequence.GetEnumeratorCalls.Should().Be(0);

        ((ISpecification<Customer>)customProjectedValueType).Describe()
            .Should().Be("CustomProjectedValueTypeReadOnlySpec: Select, ResultOrderBy(3)");
        customProjectedValueType.OrderSequence.GetEnumeratorCalls.Should().Be(0);

        // Non-collection deferred ResultOrderExpressions on upcast custom projections count accurately via IEnumerable fallback and dispose their enumerator.
        var customProjectedSelect = new CustomProjectedSelectBackedSpec();
        ((ISpecification<Customer, string>)customProjectedSelect).Describe().Should().Be("CustomProjectedSelectBackedSpec: Select, ResultOrderBy(2)");
        ((ISpecification<Customer>)customProjectedSelect).Describe().Should().Be("CustomProjectedSelectBackedSpec: Select, ResultOrderBy(2)");

        var disposableEnumerable = new DisposableCountableEnumerable<OrderExpressionInfo<string>>(
            OrderExpressionInfo<string>.Create(s => s, OrderTypeEnum.OrderBy),
            OrderExpressionInfo<string>.Create(s => s.Length, OrderTypeEnum.ThenBy));
        ISpecification<Customer> customProjectedDisposable = new CustomProjectedDisposableSeqSpec(disposableEnumerable);
        customProjectedDisposable.Describe().Should().Be("CustomProjectedDisposableSeqSpec: Select, ResultOrderBy(2)");
        disposableEnumerable.DisposeCalls.Should().Be(1);

        // Where-backed ResultOrderExpressions has no cheap non-enumerated count and still reports exact filtered count.
        ISpecification<Customer> customProjectedWhere = new CustomProjectedWhereBackedSpec();
        customProjectedWhere.Describe().Should().Be("CustomProjectedWhereBackedSpec: Select, ResultOrderBy(1)");

        // Empty custom IncludeExpressions with a known zero non-enumerated count does not open an enumerator.
        var emptyIncludes = new ObservedEmptyIncludes();
        ISpecification<Customer> customEmptyIncludes = new CustomObservedIncludesSpec(emptyIncludes);
        customEmptyIncludes.Describe().Should().Be("CustomObservedIncludesSpec: (empty)");
        emptyIncludes.GetEnumeratorCalls.Should().Be(0);
    }

    [Fact]
    public void Describe_HybridProjection_CountsDeclaredOrderExpressionView_OverInheritedEnumerables()
    {
        var intLabelHybrid = new HybridOrdersSpec<string>(new OrdersWithIntLabels<string>(
            OrderExpressionInfo<string>.Create(s => s, OrderTypeEnum.OrderBy)));
        ((ISpecification<Customer, string>)intLabelHybrid).ResultOrderExpressions.Count().Should().Be(1);
        intLabelHybrid.Describe().Should().Be("HybridOrdersSpec<String>: Select, ResultOrderBy(1)");

        var stringLabelHybrid = new HybridOrdersSpec<string>(new OrdersWithStringLabels<string>(
            OrderExpressionInfo<string>.Create(s => s, OrderTypeEnum.OrderBy)));
        ((ISpecification<Customer, string>)stringLabelHybrid).ResultOrderExpressions.Count().Should().Be(1);
        stringLabelHybrid.Describe().Should().Be("HybridOrdersSpec<String>: Select, ResultOrderBy(1)");

        var valueResultHybrid = new HybridOrdersSpec<int>(new OrdersWithIntLabels<int>(
            OrderExpressionInfo<int>.Create(i => i, OrderTypeEnum.OrderBy)));
        ((ISpecification<Customer, int>)valueResultHybrid).ResultOrderExpressions.Count().Should().Be(1);
        valueResultHybrid.Describe().Should().Be("HybridOrdersSpec<Int32>: Select, ResultOrderBy(1)");

        var nonGenericCollection = new NonGenericCountOnlyOrders<string>(2);
        var collectionHybrid = new HybridOrdersSpec<string>(nonGenericCollection);
        collectionHybrid.Describe().Should().Be("HybridOrdersSpec<String>: Select, ResultOrderBy(2)");
        nonGenericCollection.GetEnumeratorCalls.Should().Be(0);
    }

    private sealed class CustomAllEntitySpec : ISpecification<Customer>
    {
        public Dictionary<string, object> Items { get; } = new() { ["k"] = 1 };
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [new(c => c.Id > 0)];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [new(c => c.Name, "%a%")];
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions =>
            [IncludeExpressionInfo<Customer>.Include(c => c.Orders), IncludeExpressionInfo<Customer>.ThenIncludeAfterEnumerable<Order, Customer?>(o => o.Customer)];
        public IEnumerable<string> IncludeStrings => ["Orders"];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [OrderExpressionInfo<Customer>.Create(c => c.Id, OrderTypeEnum.OrderBy)];
        public bool IsDistinct => true;
        public int Skip => 2;
        public int Take => 3;
        public Func<IEnumerable<Customer>, IEnumerable<Customer>>? PostProcessingAction => xs => xs;
        public bool AsTracking => false;
        public bool AsNoTracking => true;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool AsSplitQuery => true;
        public bool IgnoreQueryFilters => true;
        public IEnumerable<string> IgnoredQueryFilters => ["SoftDelete"];
        public bool IgnoreAutoIncludes => true;
        public IEnumerable<string> QueryTags => ["tag1"];
        public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => entities;
        public bool IsSatisfiedBy(Customer entity) => true;
        public OpenSpecification.Paging.PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public OpenSpecification.Paging.PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class CustomAllProjectedSpec : ISpecification<Customer, string>
    {
        public Expression<Func<Customer, string>>? Selector => c => c.Name;
        public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
        public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => xs => xs;
        Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [OrderExpressionInfo<string>.Create(s => s, OrderTypeEnum.OrderBy)];
        public int ResultSkip => 1;
        public int ResultTake => 2;
        public bool IsGrouped => false;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [new(c => c.Id > 0)];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
        public int Take => 5;
        public int Skip => 0;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IsDistinct => true;
        public IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => [];
        IEnumerable<Customer> ISpecification<Customer>.Evaluate(IEnumerable<Customer> entities) => entities;
        public bool IsSatisfiedBy(Customer entity) => true;
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class CustomGroupedSpec : ISpecification<Customer, string>
    {
        public Expression<Func<Customer, string>>? Selector => null;
        public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
        public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
        Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => true;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => -1;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IsDistinct => false;
        public IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => [];
        IEnumerable<Customer> ISpecification<Customer>.Evaluate(IEnumerable<Customer> entities) => entities;
        public bool IsSatisfiedBy(Customer entity) => true;
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class CustomNullCollectionsSpec : ISpecification<Customer>
    {
        public Dictionary<string, object> Items => null!;
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => null!;
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => null!;
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => null!;
        public IEnumerable<string> IncludeStrings => null!;
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => null!;
        public bool IsDistinct => false;
        public int Skip => -1;
        public int Take => -1;
        public Func<IEnumerable<Customer>, IEnumerable<Customer>>? PostProcessingAction => null;
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool AsSplitQuery => false;
        public bool IgnoreQueryFilters => false;
        public IEnumerable<string> IgnoredQueryFilters => null!;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> QueryTags => null!;
        public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => entities;
        public bool IsSatisfiedBy(Customer entity) => true;
        public OpenSpecification.Paging.PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public OpenSpecification.Paging.PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class CustomSelectBackedSpec : ISpecification<Customer>
    {
        public int TagFactoryCalls { get; private set; }
        public int OrderFactoryCalls { get; private set; }
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions =>
            new[] { OrderTypeEnum.OrderBy, OrderTypeEnum.ThenBy }.Select(t => { OrderFactoryCalls++; return OrderExpressionInfo<Customer>.Create(c => c.Id, t); });
        public bool IsDistinct => false;
        public int Skip => -1;
        public int Take => -1;
        public Func<IEnumerable<Customer>, IEnumerable<Customer>>? PostProcessingAction => null;
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool AsSplitQuery => false;
        public bool IgnoreQueryFilters => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> QueryTags =>
            new[] { "first", "second" }.Select(t => { TagFactoryCalls++; return t; });
        public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => entities;
        public bool IsSatisfiedBy(Customer entity) => true;
        public OpenSpecification.Paging.PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public OpenSpecification.Paging.PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class ReadOnlyCountOnly<TItem>(int count) : IReadOnlyCollection<TItem>
    {
        public int Count => count;
        public int GetEnumeratorCalls { get; private set; }
        public IEnumerator<TItem> GetEnumerator() { GetEnumeratorCalls++; throw new InvalidOperationException("ENUMERATED"); }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class DisposableCountableEnumerable<TItem>(params TItem[] items) : IEnumerable<TItem>
    {
        public int DisposeCalls { get; private set; }
        public IEnumerator<TItem> GetEnumerator() => new TrackingEnumerator(this, items);
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        private sealed class TrackingEnumerator(DisposableCountableEnumerable<TItem> owner, TItem[] items) : IEnumerator<TItem>
        {
            private int _index = -1;
            public TItem Current => items[_index];
            object? System.Collections.IEnumerator.Current => Current;
            public bool MoveNext() => ++_index < items.Length;
            public void Reset() => _index = -1;
            public void Dispose() => owner.DisposeCalls++;
        }
    }

    private sealed class CustomProjectedReadOnlyBackedSpec : ISpecification<Customer, string>
    {
        public ReadOnlyCountOnly<OrderExpressionInfo<string>> OrderSequence { get; } = new(2);
        public Expression<Func<Customer, string>>? Selector => c => c.Name;
        public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
        public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
        Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => OrderSequence;
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => -1;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IsDistinct => false;
        public IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => [];
        IEnumerable<Customer> ISpecification<Customer>.Evaluate(IEnumerable<Customer> entities) => entities;
        public bool IsSatisfiedBy(Customer entity) => true;
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class CustomProjectedValueTypeReadOnlySpec : ISpecification<Customer, int>
    {
        public ReadOnlyCountOnly<OrderExpressionInfo<int>> OrderSequence { get; } = new(3);
        public Expression<Func<Customer, int>>? Selector => c => c.Id;
        public Expression<Func<Customer, IEnumerable<int>>>? SelectorMany => null;
        public Func<IEnumerable<int>, IEnumerable<int>>? PostProcessingAction => null;
        Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<int>> ResultOrderExpressions => OrderSequence;
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => -1;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IsDistinct => false;
        public IEnumerable<int> Evaluate(IEnumerable<Customer> entities) => [];
        IEnumerable<Customer> ISpecification<Customer>.Evaluate(IEnumerable<Customer> entities) => entities;
        public bool IsSatisfiedBy(Customer entity) => true;
        public OpenSpecification.Paging.PagedResult<int> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public OpenSpecification.Paging.PagedResult<int> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class CustomProjectedDisposableSeqSpec(IEnumerable<OrderExpressionInfo<string>> resultOrders) : ISpecification<Customer, string>
    {
        public Expression<Func<Customer, string>>? Selector => c => c.Name;
        public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
        public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
        Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => resultOrders;
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => -1;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IsDistinct => false;
        public IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => [];
        IEnumerable<Customer> ISpecification<Customer>.Evaluate(IEnumerable<Customer> entities) => entities;
        public bool IsSatisfiedBy(Customer entity) => true;
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class CustomProjectedSelectBackedSpec : ISpecification<Customer, string>
    {
        public int ResultOrderFactoryCalls { get; private set; }
        public Expression<Func<Customer, string>>? Selector => c => c.Name;
        public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
        public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
        Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions =>
            new[] { OrderTypeEnum.OrderBy, OrderTypeEnum.ThenBy }.Select(t => { ResultOrderFactoryCalls++; return OrderExpressionInfo<string>.Create(s => s, t); });
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => -1;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IsDistinct => false;
        public IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => [];
        IEnumerable<Customer> ISpecification<Customer>.Evaluate(IEnumerable<Customer> entities) => entities;
        public bool IsSatisfiedBy(Customer entity) => true;
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class CustomProjectedWhereBackedSpec : ISpecification<Customer, string>
    {
        public Expression<Func<Customer, string>>? Selector => c => c.Name;
        public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
        public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
        Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions =>
            new[] { OrderTypeEnum.OrderBy, OrderTypeEnum.ThenBy }
                .Where(t => t == OrderTypeEnum.OrderBy)
                .Select(t => OrderExpressionInfo<string>.Create(s => s, t));
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
        public int Take => -1;
        public int Skip => -1;
        public IEnumerable<string> QueryTags => [];
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IsDistinct => false;
        public IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => [];
        IEnumerable<Customer> ISpecification<Customer>.Evaluate(IEnumerable<Customer> entities) => entities;
        public bool IsSatisfiedBy(Customer entity) => true;
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class ObservedEmptyIncludes : List<IncludeExpressionInfo<Customer>>, IEnumerable<IncludeExpressionInfo<Customer>>
    {
        public int GetEnumeratorCalls { get; private set; }
        IEnumerator<IncludeExpressionInfo<Customer>> IEnumerable<IncludeExpressionInfo<Customer>>.GetEnumerator()
        {
            GetEnumeratorCalls++;
            return base.GetEnumerator();
        }
    }

    private sealed class CustomObservedIncludesSpec(IEnumerable<IncludeExpressionInfo<Customer>> includes) : ISpecification<Customer>
    {
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => includes;
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
        public bool IsDistinct => false;
        public int Skip => -1;
        public int Take => -1;
        public Func<IEnumerable<Customer>, IEnumerable<Customer>>? PostProcessingAction => null;
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool AsSplitQuery => false;
        public bool IgnoreQueryFilters => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> QueryTags => [];
        public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => entities;
        public bool IsSatisfiedBy(Customer entity) => true;
        public OpenSpecification.Paging.PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public OpenSpecification.Paging.PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class HybridEntityProjectedSpec : Specification<Customer>, ISpecification<Customer, string>
    {
        public HybridEntityProjectedSpec() => Query.Where(c => c.Id > 0);
        public Expression<Func<Customer, string>>? Selector => c => c.Name;
        public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
        public new Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => xs => xs;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [OrderExpressionInfo<string>.Create(s => s, OrderTypeEnum.OrderBy)];
        public int ResultSkip => -1;
        public int ResultTake => 3;
        public bool IsGrouped => false;
        public new IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => [];
        public new OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public new OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class ReimplSelectBackedSpec : Specification<Customer>, ISpecification<Customer>
    {
        public int TagFactoryCalls { get; private set; }
        public int OrderFactoryCalls { get; private set; }
        public Queue<string> PendingTags { get; } = new(["first", "second"]);

        IEnumerable<string> ISpecification<Customer>.QueryTags =>
            new[] { 1, 2 }.Select(_ => { TagFactoryCalls++; return PendingTags.Dequeue(); });

        IEnumerable<OrderExpressionInfo<Customer>> ISpecification<Customer>.OrderExpressions =>
            new[] { OrderTypeEnum.OrderBy, OrderTypeEnum.ThenBy }.Select(t =>
            {
                OrderFactoryCalls++;
                return OrderExpressionInfo<Customer>.Create(c => c.Id, t);
            });
    }

    private sealed class ReimplAllEntitySpec : Specification<Customer>, ISpecification<Customer>
    {
        private readonly Dictionary<string, object> _items = new() { ["k"] = 1 };

        IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions => [new(c => c.Id > 0)];
        IEnumerable<SearchExpressionInfo<Customer>> ISpecification<Customer>.SearchCriterias => [new(c => c.Name, "%a%")];
        IEnumerable<IncludeExpressionInfo<Customer>> ISpecification<Customer>.IncludeExpressions =>
            [IncludeExpressionInfo<Customer>.Include(c => c.Orders), IncludeExpressionInfo<Customer>.ThenIncludeAfterEnumerable<Order, Customer?>(o => o.Customer)];
        IEnumerable<string> ISpecification<Customer>.IncludeStrings => ["Orders"];
        IEnumerable<OrderExpressionInfo<Customer>> ISpecification<Customer>.OrderExpressions => [OrderExpressionInfo<Customer>.Create(c => c.Id, OrderTypeEnum.OrderBy)];
        bool ISpecification<Customer>.IsDistinct => true;
        int ISpecification<Customer>.Skip => 2;
        int ISpecification<Customer>.Take => 3;
        Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => xs => xs;
        bool ISpecification<Customer>.AsNoTracking => true;
        bool ISpecification<Customer>.IgnoreQueryFilters => true;
        IEnumerable<string> ISpecification<Customer>.IgnoredQueryFilters => ["SoftDelete"];
        bool ISpecification<Customer>.IgnoreAutoIncludes => true;
        IEnumerable<string> ISpecification<Customer>.QueryTags => ["tag1"];
        Dictionary<string, object> ISpecification<Customer>.Items => _items;
    }

    private sealed class ReimplAllProjectedSpec : Specification<Customer, string>, ISpecification<Customer, string>
    {
        Expression<Func<Customer, string>>? ISpecification<Customer, string>.Selector => c => c.Name;
        IEnumerable<OrderExpressionInfo<string>> ISpecification<Customer, string>.ResultOrderExpressions => [OrderExpressionInfo<string>.Create(s => s, OrderTypeEnum.OrderBy)];
        int ISpecification<Customer, string>.ResultSkip => 1;
        int ISpecification<Customer, string>.ResultTake => 2;
        Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Customer, string>.PostProcessingAction => xs => xs;
    }

    private sealed class ReimplMergingItemsSpec : Specification<Customer>, ISpecification<Customer>
    {
        Dictionary<string, object> ISpecification<Customer>.Items => new(base.Items) { ["tenant"] = 1 };
    }

    private sealed class ReimplSeedingItemsSpec : Specification<Customer>, ISpecification<Customer>
    {
        Dictionary<string, object> ISpecification<Customer>.Items
        {
            get
            {
                var items = base.Items;
                items.TryAdd("tenant", 1);
                return items;
            }
        }
    }

    private sealed class ReimplNullCollectionsSpec : Specification<Customer>, ISpecification<Customer>
    {
        IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions => null!;
        IEnumerable<SearchExpressionInfo<Customer>> ISpecification<Customer>.SearchCriterias => null!;
        IEnumerable<IncludeExpressionInfo<Customer>> ISpecification<Customer>.IncludeExpressions => null!;
        IEnumerable<string> ISpecification<Customer>.IncludeStrings => null!;
        IEnumerable<OrderExpressionInfo<Customer>> ISpecification<Customer>.OrderExpressions => null!;
        IEnumerable<string> ISpecification<Customer>.IgnoredQueryFilters => null!;
        IEnumerable<string> ISpecification<Customer>.QueryTags => null!;
        Dictionary<string, object> ISpecification<Customer>.Items => null!;
    }

    private sealed class HybridOrdersSpec<TResult>(IEnumerable<OrderExpressionInfo<TResult>> orders)
        : Specification<Customer>, ISpecification<Customer, TResult>
    {
        public Expression<Func<Customer, TResult>>? Selector => _ => default!;
        public Expression<Func<Customer, IEnumerable<TResult>>>? SelectorMany => null;
        public IEnumerable<OrderExpressionInfo<TResult>> ResultOrderExpressions => orders;
        public bool IsGrouped => false;
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public new Func<IEnumerable<TResult>, IEnumerable<TResult>>? PostProcessingAction => null;
        public new IEnumerable<TResult> Evaluate(IEnumerable<Customer> entities) => [];
        public new OpenSpecification.Paging.PagedResult<TResult> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public new OpenSpecification.Paging.PagedResult<TResult> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    private class IntLabelsBase : IEnumerable<int>
    {
        public IEnumerator<int> GetEnumerator() => Enumerable.Range(1, 2).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class OrdersWithIntLabels<TResult>(params OrderExpressionInfo<TResult>[] orders)
        : IntLabelsBase, IEnumerable<OrderExpressionInfo<TResult>>
    {
        IEnumerator<OrderExpressionInfo<TResult>> IEnumerable<OrderExpressionInfo<TResult>>.GetEnumerator()
        {
            foreach (var order in orders)
            {
                yield return order;
            }
        }
    }

    private class StringLabelsBase : IEnumerable<string>
    {
        public IEnumerator<string> GetEnumerator() => ((IEnumerable<string>)["a", "b"]).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class OrdersWithStringLabels<TResult>(params OrderExpressionInfo<TResult>[] orders)
        : StringLabelsBase, IEnumerable<OrderExpressionInfo<TResult>>
    {
        IEnumerator<OrderExpressionInfo<TResult>> IEnumerable<OrderExpressionInfo<TResult>>.GetEnumerator()
        {
            foreach (var order in orders)
            {
                yield return order;
            }
        }
    }

    private sealed class NonGenericCountOnlyOrders<TResult>(int count)
        : System.Collections.ICollection, IEnumerable<OrderExpressionInfo<TResult>>
    {
        public int Count => count;
        public bool IsSynchronized => false;
        public object SyncRoot => this;
        public int GetEnumeratorCalls { get; private set; }
        public void CopyTo(Array array, int index) => throw new NotSupportedException();
        public IEnumerator<OrderExpressionInfo<TResult>> GetEnumerator()
        {
            GetEnumeratorCalls++;
            throw new InvalidOperationException("ENUMERATED");
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
