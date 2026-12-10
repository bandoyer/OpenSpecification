namespace Tests.Builders;

public class Builder_NullGuardsTests
{
    public record Customer(int Id, string Name, Address Address, List<Order> Orders);
    public record Address(int Id, string City);
    public record Order(int Id, string Code);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EntityBuilders_ThrowArgumentNullException_GivenNullBuilder(bool condition)
    {
        ISpecificationBuilder<Customer> b = null!;
        ISpecificationBuilder<Customer, string> pb = null!;
        IOrderedSpecificationBuilder<Customer> ob = null!;
        IOrderedSpecificationBuilder<Customer, string> opb = null!;
        IIncludableSpecificationBuilder<Customer, Address> ib = null!;
        IIncludableSpecificationBuilder<Customer, string, Address> ipb = null!;
        IIncludableSpecificationBuilder<Customer, List<Order>> eib = null!;
        IIncludableSpecificationBuilder<Customer, string, List<Order>> eipb = null!;
        var otherSpec = new Specification<Customer>();

        var actions = new Action[]
        {
            () => b.Where(c => c.Id > 0, condition),
            () => pb.Where(c => c.Id > 0, condition),
            () => b.Search(c => c.Name, "%a%", condition),
            () => pb.Search(c => c.Name, "%a%", condition),
            () => b.OrderBy(c => c.Id, condition),
            () => pb.OrderBy(c => c.Id, condition),
            () => b.OrderByDescending(c => c.Id, condition),
            () => pb.OrderByDescending(c => c.Id, condition),
            () => ob.ThenBy(c => c.Name, condition),
            () => opb.ThenBy(c => c.Name, condition),
            () => ob.ThenByDescending(c => c.Name, condition),
            () => opb.ThenByDescending(c => c.Name, condition),
            () => b.Include("Address", condition),
            () => pb.Include("Address", condition),
            () => b.Include(c => c.Address, condition),
            () => pb.Include(c => c.Address, condition),
            () => ib.ThenInclude(a => a.City, condition),
            () => ipb.ThenInclude(a => a.City, condition),
            () => eib.ThenInclude(o => o.Code, condition),
            () => eipb.ThenInclude(o => o.Code, condition),
            () => b.Distinct(condition),
            () => pb.Distinct(condition),
            () => b.Skip(1, condition),
            () => pb.Skip(1, condition),
            () => b.Take(1, condition),
            () => pb.Take(1, condition),
            () => b.PostProcessingAction(xs => xs),
            () => pb.PostProcessingAction(xs => xs),
            () => b.IgnoreQueryFilters(condition),
            () => pb.IgnoreQueryFilters(condition),
            () => b.IgnoreQueryFilters(condition, "SoftDelete"),
            () => pb.IgnoreQueryFilters(condition, "SoftDelete"),
            () => b.IgnoreAutoIncludes(condition),
            () => pb.IgnoreAutoIncludes(condition),
            () => b.AsSplitQuery(condition),
            () => pb.AsSplitQuery(condition),
            () => b.AsNoTracking(condition),
            () => pb.AsNoTracking(condition),
            () => b.AsNoTrackingWithIdentityResolution(condition),
            () => pb.AsNoTrackingWithIdentityResolution(condition),
            () => b.AsTracking(condition),
            () => pb.AsTracking(condition),
            () => b.TagWith("tag", condition),
            () => pb.TagWith("tag", condition),
            () => b.ApplyCriteria(otherSpec, condition),
            () => pb.ApplyCriteria(otherSpec, condition),
        };

        foreach (var act in actions)
        {
            act.Should().Throw<ArgumentNullException>().WithParameterName("builder");
        }
    }

    [Fact]
    public void IncludeStringAndTagWith_ValidateNullOrWhitespace_WhenConditionIsTrue_AndIgnoreWhenFalse()
    {
        var spec1 = new Specification<Customer>();
        var spec2 = new Specification<Customer, string>();

        FluentActions.Invoking(() => spec1.Query.Include((string)null!)).Should().Throw<ArgumentNullException>().WithParameterName("includeString");
        FluentActions.Invoking(() => spec1.Query.Include("")).Should().Throw<ArgumentException>().WithParameterName("includeString");
        FluentActions.Invoking(() => spec1.Query.Include("   ")).Should().Throw<ArgumentException>().WithParameterName("includeString");
        FluentActions.Invoking(() => spec2.Query.Include((string)null!)).Should().Throw<ArgumentNullException>().WithParameterName("includeString");
        FluentActions.Invoking(() => spec2.Query.Include(" ")).Should().Throw<ArgumentException>().WithParameterName("includeString");

        FluentActions.Invoking(() => spec1.Query.TagWith(null!)).Should().Throw<ArgumentNullException>().WithParameterName("tag");
        FluentActions.Invoking(() => spec1.Query.TagWith("")).Should().Throw<ArgumentException>().WithParameterName("tag");
        FluentActions.Invoking(() => spec1.Query.TagWith("   ")).Should().Throw<ArgumentException>().WithParameterName("tag");
        FluentActions.Invoking(() => spec2.Query.TagWith(null!)).Should().Throw<ArgumentNullException>().WithParameterName("tag");
        FluentActions.Invoking(() => spec2.Query.TagWith(" ")).Should().Throw<ArgumentException>().WithParameterName("tag");

        spec1.Query.Include((string)null!, false).Include("", false).Include(" ", false)
            .TagWith(null!, false).TagWith("", false).TagWith(" ", false);
        spec2.Query.Include((string)null!, false).Include("", false).Include(" ", false)
            .TagWith(null!, false).TagWith("", false).TagWith(" ", false);

        spec1.IncludeStrings.Should().BeEmpty();
        spec1.QueryTags.Should().BeEmpty();
        spec2.IncludeStrings.Should().BeEmpty();
        spec2.QueryTags.Should().BeEmpty();
    }

    [Fact]
    public void PostProcessingAction_AllFourOverloads_ThrowArgumentNullException_GivenNullFilter()
    {
        var entitySpec = new Specification<Customer>();
        var projSpec = new Specification<Customer, string>();
        var projectedSpec = new Specification<Customer, string>();
        var projectedBuilder = projectedSpec.Query.Select(c => c.Name);
        var groupedSpec = new Specification<Customer, string>();
        var groupedBuilder = groupedSpec.Query.GroupBy(c => c.Name).Select(g => g.Key);

        FluentActions.Invoking(() => entitySpec.Query.PostProcessingAction(null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("filter");
        FluentActions.Invoking(() => projSpec.Query.PostProcessingAction(null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("filter");
        FluentActions.Invoking(() => projectedBuilder.PostProcessingAction(null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("filter");
        FluentActions.Invoking(() => groupedBuilder.PostProcessingAction(null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("filter");
    }
}
