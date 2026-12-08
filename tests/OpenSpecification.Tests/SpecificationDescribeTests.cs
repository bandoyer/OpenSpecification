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
}
