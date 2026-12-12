namespace Tests;

public class NamedSubclassFastPathTests
{
    public sealed class Customer
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public List<Order> Orders { get; set; } = [];
    }

    public sealed class Order
    {
        public int Id { get; set; }
        public Customer? Customer { get; set; }
    }

    private class AllSingleClausesEntitySpec : Specification<Customer>
    {
        public AllSingleClausesEntitySpec()
        {
            Query
                .Where(c => c.Id > 0)
                .Search(c => c.Name, "%a%")
                .OrderBy(c => c.Id)
                .Include(c => c.Orders)
                .Include(nameof(Customer.Orders))
                .TagWith("named-tag")
                .IgnoreQueryFilters("SoftDelete");
        }
    }

    private class AllSingleClausesProjectedSpec : Specification<Customer, string>
    {
        public AllSingleClausesProjectedSpec()
        {
            Query
                .Where(c => c.Id > 0)
                .Search(c => c.Name, "%a%")
                .Include(c => c.Orders)
                .Include(nameof(Customer.Orders))
                .TagWith("proj-tag")
                .IgnoreQueryFilters("SoftDelete")
                .Select(c => c.Name)
                .OrderBy(n => n);
        }
    }

    private sealed class SingleOrderProjectedSpec : Specification<Customer, string>
    {
        public SingleOrderProjectedSpec()
        {
            Query.OrderBy(c => c.Id).Select(c => c.Name);
        }
    }

    [Fact]
    public void NamedSubclass_KeepsSingleClausesUnboxedAndItemsUnallocated()
    {
        var entitySpec = new AllSingleClausesEntitySpec();
        var projectedSpec = new AllSingleClausesProjectedSpec();
        var entityOrderProj = new SingleOrderProjectedSpec();

        var entityDesc = entitySpec.Describe();
        var projectedDesc = projectedSpec.Describe();
        entityDesc.Should().Be(
            "AllSingleClausesEntitySpec: Where(1), Search(1), Include(1), IncludeString(1), OrderBy(1), IgnoreQueryFilters(1), TagWith(1)");
        projectedDesc.Should().Be(
            "AllSingleClausesProjectedSpec: Where(1), Search(1), Include(1), IncludeString(1), Select, ResultOrderBy(1), IgnoreQueryFilters(1), TagWith(1)");

        var sample = new[] { new Customer { Id = 1, Name = "Ada" } };
        InMemorySpecificationEvaluator.Default.Evaluate(sample, entitySpec).Should().ContainSingle();
        InMemorySpecificationEvaluator.Default.Evaluate(sample, projectedSpec).Should().Equal("Ada");
        entitySpec.IsSatisfiedBy(sample[0]).Should().BeTrue();
        Specification.For<Customer>(q => q.ApplyCriteria(entitySpec)).Evaluate(sample).Should().ContainSingle();
        ResultOrderHelper.HasOwnOrdering(entityOrderProj).Should().BeTrue();
        ResultOrderHelper.HasOwnOrdering(projectedSpec).Should().BeTrue();

        // Every single-clause OneOrMany<T> field must remain a bare T (NOT materialized to T[1]).
        entitySpec.OneOrManyWhereExpressions.RawValue.Should().BeOfType<WhereExpressionInfo<Customer>>();
        entitySpec.OneOrManySearchExpressions.RawValue.Should().BeOfType<SearchExpressionInfo<Customer>>();
        entitySpec.OneOrManyOrderExpressions.RawValue.Should().BeAssignableTo<OrderExpressionInfo<Customer>>()
            .And.NotBeOfType<OrderExpressionInfo<Customer>[]>();
        entitySpec.OneOrManyIncludeExpressions.RawValue.Should().BeAssignableTo<IncludeExpressionInfo<Customer>>()
            .And.NotBeOfType<IncludeExpressionInfo<Customer>[]>();
        entitySpec.OneOrManyIncludeStrings.RawValue.Should().BeOfType<string>();
        entitySpec.OneOrManyQueryTags.RawValue.Should().BeOfType<string>();
        entitySpec.OneOrManyIgnoredQueryFilters.RawValue.Should().BeOfType<string>();
        entitySpec.HasItems.Should().BeFalse();

        projectedSpec.OneOrManyResultOrderSteps.RawValue.Should().BeAssignableTo<OrderExpressionInfo<string>>()
            .And.NotBeOfType<OrderExpressionInfo<string>[]>();
        entityOrderProj.OneOrManyOrderExpressions.RawValue.Should().BeAssignableTo<OrderExpressionInfo<Customer>>()
            .And.NotBeOfType<OrderExpressionInfo<Customer>[]>();
        projectedSpec.HasItems.Should().BeFalse();
    }

    [Fact]
    public void NamedSubclass_FirstVsSecondDescribeCall_AllocatesZeroExtraBytes()
    {
        for (var w = 0; w < 64; w++)
        {
            var we = new AllSingleClausesEntitySpec();
            _ = we.Describe();
            _ = we.Describe();

            var wp = new AllSingleClausesProjectedSpec();
            _ = wp.Describe();
            _ = wp.Describe();
        }

        const int samples = 15;
        var entityDeltas = new long[samples];
        var projDeltas = new long[samples];
        for (var i = 0; i < samples; i++)
        {
            var e = new AllSingleClausesEntitySpec();
            var b0 = GC.GetAllocatedBytesForCurrentThread();
            _ = e.Describe();
            var b1 = GC.GetAllocatedBytesForCurrentThread();
            _ = e.Describe();
            var b2 = GC.GetAllocatedBytesForCurrentThread();
            entityDeltas[i] = (b1 - b0) - (b2 - b1);

            var p = new AllSingleClausesProjectedSpec();
            var p0 = GC.GetAllocatedBytesForCurrentThread();
            _ = p.Describe();
            var p1 = GC.GetAllocatedBytesForCurrentThread();
            _ = p.Describe();
            var p2 = GC.GetAllocatedBytesForCurrentThread();
            projDeltas[i] = (p1 - p0) - (p2 - p1);
        }

        Array.Sort(entityDeltas);
        Array.Sort(projDeltas);
        entityDeltas[samples / 2].Should().Be(0);
        projDeltas[samples / 2].Should().Be(0);
    }

    private sealed class LegacyEntity : AllSingleClausesEntitySpec, ISpecification<Customer>
    {
        IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions => throw new InvalidOperationException();
        IEnumerable<SearchExpressionInfo<Customer>> ISpecification<Customer>.SearchCriterias => throw new InvalidOperationException();
        IEnumerable<OrderExpressionInfo<Customer>> ISpecification<Customer>.OrderExpressions => throw new InvalidOperationException();
        IEnumerable<IncludeExpressionInfo<Customer>> ISpecification<Customer>.IncludeExpressions => throw new InvalidOperationException();
        IEnumerable<string> ISpecification<Customer>.IncludeStrings => throw new InvalidOperationException();
        IEnumerable<string> ISpecification<Customer>.QueryTags => throw new InvalidOperationException();
        IEnumerable<string> ISpecification<Customer>.IgnoredQueryFilters => throw new InvalidOperationException();
        Dictionary<string, object> ISpecification<Customer>.Items => throw new InvalidOperationException();
    }

    private sealed class LegacyProjection : AllSingleClausesProjectedSpec, ISpecification<Customer, string>
    {
        IEnumerable<OrderExpressionInfo<string>> ISpecification<Customer, string>.ResultOrderExpressions => throw new InvalidOperationException();
    }

    [Fact]
    public void BuilderCollectionsDriveEvaluationValidationDescriptionAndComposition()
    {
        var source = new LegacyEntity();
        var projection = new LegacyProjection();
        source.Items["test"] = 42;
        Customer[] rows = [new() { Id = 2, Name = "Ada" }, new() { Id = 1, Name = "Maya" }, new() { Id = 0, Name = "Ian" }];

        source.Evaluate(rows).Select(c => c.Id).Should().Equal(1, 2);
        source.IsSatisfiedBy(rows[2]).Should().BeFalse();
        projection.Evaluate(rows).Should().Equal("Ada", "Maya");
        source.Describe().Should().EndWith("TagWith(1), Items(1)");
        projection.Describe().Should().Contain("ResultOrderBy(1)");

        var criteria = Specification.For<Customer>(q => q.ApplyCriteria(source));
        criteria.Evaluate(rows).Select(c => c.Id).Should().Equal(2, 1);
        var clone = source.Clone();
        clone.Items["test"].Should().Be(42);
        clone.Items.Should().NotBeSameAs(source.Items);
        clone.QueryTags.Should().Equal("named-tag");
        clone.IgnoredQueryFilters.Should().Equal("SoftDelete");
        clone.IncludeExpressions.Should().ContainSingle();
        clone.IncludeStrings.Should().Equal(nameof(Customer.Orders));
        var composed = criteria.WithProjectionOf(projection);
        composed.Evaluate(rows).Should().Equal("Ada", "Maya");
    }
}
