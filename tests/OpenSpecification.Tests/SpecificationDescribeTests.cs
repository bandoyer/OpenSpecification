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
}
