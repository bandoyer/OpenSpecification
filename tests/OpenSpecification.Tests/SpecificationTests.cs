namespace Tests;

public class SpecificationTests
{
    public record Customer(int Id, string Name, Address Address);
    public record Address(int Id, City City);
    public record City(int Id, string Name);

    [Fact]
    public void CollectionsProperties_ReturnEmptyEnumerable_GivenEmptySpec()
    {
        var spec = new Specification<Customer>();

        spec.WhereExpressions.Should().BeSameAs(Enumerable.Empty<WhereExpressionInfo<Customer>>());
        spec.SearchCriterias.Should().BeSameAs(Enumerable.Empty<SearchExpressionInfo<Customer>>());
        spec.OrderExpressions.Should().BeSameAs(Enumerable.Empty<OrderExpressionInfo<Customer>>());
        spec.IncludeExpressions.Should().BeSameAs(Enumerable.Empty<IncludeExpressionInfo<Customer>>());
        spec.IncludeStrings.Should().BeSameAs(Enumerable.Empty<string>());
        spec.IgnoredQueryFilters.Should().BeSameAs(Enumerable.Empty<string>());
    }

    [Fact]
    public void Clone_ReturnsCopy()
    {
        var spec = new Specification<Customer>();
        spec.Items.Add("test", "test");
        spec.Query
            .Where(x => x.Name == "test")
            .Include(x => x.Address)
            .Include("Address")
            .OrderBy(x => x.Id)
            .Search(x => x.Name, "test")
            .Take(2)
            .Skip(3)
            .IgnoreQueryFilters()
            .IgnoreQueryFilters("SoftDelete", "MultiTenant")
            .AsSplitQuery()
            .AsNoTracking()
            .Distinct()
            .TagWith("testQuery1")
            .PostProcessingAction(x => x.Where(x => x.Id > 0));

        var newSpec = spec.Clone();

        newSpec.Should().BeOfType<Specification<Customer>>();

        newSpec.Items.Should().NotBeSameAs(spec.Items);
        newSpec.Items.Should().BeEquivalentTo(spec.Items);

        newSpec.WhereExpressions.Should().NotBeSameAs(spec.WhereExpressions);
        newSpec.WhereExpressions.Should().Equal(spec.WhereExpressions);

        newSpec.IncludeExpressions.Should().NotBeSameAs(spec.IncludeExpressions);
        newSpec.IncludeExpressions.Should().Equal(spec.IncludeExpressions);

        newSpec.IncludeStrings.Should().NotBeSameAs(spec.IncludeStrings);
        newSpec.IncludeStrings.Should().Equal(spec.IncludeStrings);

        newSpec.OrderExpressions.Should().NotBeSameAs(spec.OrderExpressions);
        newSpec.OrderExpressions.Should().Equal(spec.OrderExpressions);

        newSpec.SearchCriterias.Should().NotBeSameAs(spec.SearchCriterias);
        newSpec.SearchCriterias.Should().Equal(spec.SearchCriterias);

        newSpec.QueryTags.Should().NotBeSameAs(spec.QueryTags);
        newSpec.QueryTags.Should().Equal(spec.QueryTags);

        newSpec.Take.Should().Be(spec.Take);
        newSpec.Skip.Should().Be(spec.Skip);
        newSpec.IgnoreQueryFilters.Should().Be(spec.IgnoreQueryFilters);
        newSpec.IgnoredQueryFilters.Should().NotBeSameAs(spec.IgnoredQueryFilters);
        newSpec.IgnoredQueryFilters.Should().Equal(spec.IgnoredQueryFilters);
        newSpec.IgnoreAutoIncludes.Should().Be(spec.IgnoreAutoIncludes);
        newSpec.AsSplitQuery.Should().Be(spec.AsSplitQuery);
        newSpec.AsNoTracking.Should().Be(spec.AsNoTracking);
        newSpec.AsNoTrackingWithIdentityResolution.Should().Be(spec.AsNoTrackingWithIdentityResolution);
        newSpec.AsTracking.Should().Be(spec.AsTracking);
        newSpec.IsDistinct.Should().Be(spec.IsDistinct);
    }

    [Fact]
    public void Clone_ReturnsCopyWithProjectionType()
    {
        var spec = new Specification<Customer>();
        spec.Items.Add("test", "test");
        spec.Query
            .Where(x => x.Name == "test")
            .Include(x => x.Address)
            .Include("Address")
            .OrderBy(x => x.Id)
            .Search(x => x.Name, "test")
            .Take(2)
            .Skip(3)
            .IgnoreQueryFilters()
            .IgnoreQueryFilters("SoftDelete", "MultiTenant")
            .AsSplitQuery()
            .AsNoTracking()
            .Distinct()
            .TagWith("testQuery1")
            .PostProcessingAction(x => x.Where(x => x.Id > 0));

        var newSpec = spec.Clone<string>();

        newSpec.Should().BeOfType<Specification<Customer, string>>();

        newSpec.Items.Should().NotBeSameAs(spec.Items);
        newSpec.Items.Should().BeEquivalentTo(spec.Items);

        newSpec.WhereExpressions.Should().NotBeSameAs(spec.WhereExpressions);
        newSpec.WhereExpressions.Should().Equal(spec.WhereExpressions);

        newSpec.IncludeExpressions.Should().NotBeSameAs(spec.IncludeExpressions);
        newSpec.IncludeExpressions.Should().Equal(spec.IncludeExpressions);

        newSpec.IncludeStrings.Should().NotBeSameAs(spec.IncludeStrings);
        newSpec.IncludeStrings.Should().Equal(spec.IncludeStrings);

        newSpec.OrderExpressions.Should().NotBeSameAs(spec.OrderExpressions);
        newSpec.OrderExpressions.Should().Equal(spec.OrderExpressions);

        newSpec.SearchCriterias.Should().NotBeSameAs(spec.SearchCriterias);
        newSpec.SearchCriterias.Should().Equal(spec.SearchCriterias);

        newSpec.QueryTags.Should().NotBeSameAs(spec.QueryTags);
        newSpec.QueryTags.Should().Equal(spec.QueryTags);

        newSpec.Take.Should().Be(spec.Take);
        newSpec.Skip.Should().Be(spec.Skip);
        newSpec.IgnoreQueryFilters.Should().Be(spec.IgnoreQueryFilters);
        newSpec.IgnoredQueryFilters.Should().NotBeSameAs(spec.IgnoredQueryFilters);
        newSpec.IgnoredQueryFilters.Should().Equal(spec.IgnoredQueryFilters);
        newSpec.IgnoreAutoIncludes.Should().Be(spec.IgnoreAutoIncludes);
        newSpec.AsSplitQuery.Should().Be(spec.AsSplitQuery);
        newSpec.AsNoTracking.Should().Be(spec.AsNoTracking);
        newSpec.AsNoTrackingWithIdentityResolution.Should().Be(spec.AsNoTrackingWithIdentityResolution);
        newSpec.AsTracking.Should().Be(spec.AsTracking);
        newSpec.IsDistinct.Should().Be(spec.IsDistinct);
    }

    [Fact]
    public void Interfaces_DoNotDeclareQuery()
    {
        typeof(ISpecification<Customer>).GetProperty(nameof(Specification<Customer>.Query)).Should().BeNull();
        typeof(ISpecification<Customer, string>).GetProperty(nameof(Specification<Customer, string>.Query)).Should().BeNull();
    }

    [Fact]
    public void ISpecification_DeclaresIsDistinct_AndTheProjectionInterfaceInheritsIt()
    {
        typeof(ISpecification<Customer>).GetProperty(nameof(ISpecification<Customer>.IsDistinct))!.PropertyType.Should().Be<bool>();
        typeof(ISpecification<Customer, string>).GetProperty(nameof(ISpecification<Customer>.IsDistinct)).Should().BeNull();
    }

    [Fact]
    public void ISpecification_DeclaresIgnoredQueryFilters_AndTheProjectionInterfaceInheritsIt()
    {
        typeof(ISpecification<Customer>).GetProperty(nameof(ISpecification<Customer>.IgnoredQueryFilters))!.PropertyType.Should().Be<IEnumerable<string>>();
        typeof(ISpecification<Customer, string>).GetProperty(nameof(ISpecification<Customer>.IgnoredQueryFilters)).Should().BeNull();
    }

    [Fact]
    public void RemovedV11TypesAndMembers_DoNotExist()
    {
        var assembly = typeof(Specification<>).Assembly;

        assembly.GetType("OpenSpecification.SingleResultSpecification`1").Should().BeNull();
        assembly.GetType("OpenSpecification.SingleResultSpecification`2").Should().BeNull();
        assembly.GetType("OpenSpecification.ISingleResultSpecification").Should().BeNull();
        assembly.GetType("OpenSpecification.ISingleResultSpecification`1").Should().BeNull();
        assembly.GetType("OpenSpecification.ISingleResultSpecification`2").Should().BeNull();
        assembly.GetType("OpenSpecification.ICacheSpecificationBuilder`1").Should().BeNull();
        assembly.GetType("OpenSpecification.ICacheSpecificationBuilder`2").Should().BeNull();

        typeof(ISpecification<Customer>).GetProperty("CacheKey").Should().BeNull();
        typeof(ISpecification<Customer>).GetProperty("CacheEnabled").Should().BeNull();
        typeof(Specification<Customer>).GetProperty("CacheKey").Should().BeNull();
        typeof(Specification<Customer>).GetProperty("CacheEnabled").Should().BeNull();

        var builderMethods = typeof(SpecificationBuilderExtensions)
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        builderMethods.Where(m => m.Name is "EnableCache" or "WithCacheKey").Should().BeEmpty();

        var singleMethods = typeof(IReadRepositoryBase<Customer>)
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Where(m => m.Name == nameof(IReadRepositoryBase<Customer>.SingleOrDefaultAsync))
            .ToList();
        singleMethods.Should().HaveCount(2);
        singleMethods.Single(m => !m.IsGenericMethod).GetParameters()[0].ParameterType.Should().Be(typeof(ISpecification<Customer>));
        singleMethods.Single(m => m.IsGenericMethod).GetParameters()[0].ParameterType.GetGenericTypeDefinition().Should().Be(typeof(ISpecification<,>));
    }

    [Fact]
    public void Clone_IsolatesIgnoredQueryFiltersMutations()
    {
        var spec = new Specification<Customer>();
        spec.Query.IgnoreQueryFilters("SoftDelete");

        var clone = spec.Clone();
        clone.Query.IgnoreQueryFilters("MultiTenant");

        spec.IgnoredQueryFilters.Should().Equal("SoftDelete");
        clone.IgnoredQueryFilters.Should().Equal("SoftDelete", "MultiTenant");
    }

    [Fact]
    public void QueryTagsAndIgnoredQueryFilters_CoexistAndCloneIndependentlyInEitherOrder()
    {
        var tagFirst = new Specification<Customer>();
        tagFirst.Query.TagWith("t1").IgnoreQueryFilters("SoftDelete").TagWith("t2");

        var filterFirst = new Specification<Customer>();
        filterFirst.Query.IgnoreQueryFilters("SoftDelete").TagWith("t1").IgnoreQueryFilters("MultiTenant");

        tagFirst.QueryTags.Should().Equal("t1", "t2");
        tagFirst.IgnoredQueryFilters.Should().Equal("SoftDelete");
        filterFirst.QueryTags.Should().Equal("t1");
        filterFirst.IgnoredQueryFilters.Should().Equal("SoftDelete", "MultiTenant");

        var cloned = tagFirst.Clone();
        cloned.Query.TagWith("t3").IgnoreQueryFilters("MultiTenant");

        tagFirst.QueryTags.Should().Equal("t1", "t2");
        tagFirst.IgnoredQueryFilters.Should().Equal("SoftDelete");
        cloned.QueryTags.Should().Equal("t1", "t2", "t3");
        cloned.IgnoredQueryFilters.Should().Equal("SoftDelete", "MultiTenant");
    }

    [Fact]
    public void Items_InitializesOnFirstAccess()
    {
        var spec = new Specification<Customer>();

        Accessors<Customer>.ItemsFieldOf(spec).Should().BeNull();
        _ = spec.Items.Count;
        Accessors<Customer>.ItemsFieldOf(spec).Should().NotBeNull();
    }

    [Fact]
    public void HasItemsAndTryGetItem_DoNotAllocateOrMutate_GivenEmptySpec()
    {
        var spec = new Specification<Customer>();
        var sub = new EmptyCustomerSpec();

        // Warm up before allocation check.
        _ = spec.HasItems;
        _ = spec.TryGetItem("missing", out _);
        _ = sub.HasItems;
        _ = sub.TryGetItem("missing", out _);

        var fresh = new Specification<Customer>();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var hasItems = fresh.HasItems;
        var found = fresh.TryGetItem("missing", out var value);
        var after = GC.GetAllocatedBytesForCurrentThread();

        hasItems.Should().BeFalse();
        found.Should().BeFalse();
        value.Should().BeNull();
        after.Should().Be(before);
        Accessors<Customer>.ItemsFieldOf(fresh).Should().BeNull();
    }

    [Fact]
    public void HasItemsAndTryGetItem_ReturnFalse_GivenInitializedEmptyItems()
    {
        var spec = new Specification<Customer>();
        _ = spec.Items;

        spec.HasItems.Should().BeFalse();
        spec.TryGetItem("missing", out var value).Should().BeFalse();
        value.Should().BeNull();
    }

    [Fact]
    public void HasItemsAndTryGetItem_ReturnStoredValues_GivenPopulatedItems()
    {
        var spec = new Specification<Customer>();
        spec.Items["tenant"] = 42;
        spec.Items["region"] = "eu";

        spec.HasItems.Should().BeTrue();
        spec.TryGetItem("tenant", out var tenant).Should().BeTrue();
        tenant.Should().Be(42);
        spec.TryGetItem("region", out var region).Should().BeTrue();
        region.Should().Be("eu");
        spec.TryGetItem("missing", out var missing).Should().BeFalse();
        missing.Should().BeNull();
    }

    [Fact]
    public void TryGetItem_ReturnsFalseWithNullOut_WhenStoredValueIsNull()
    {
        var spec = new Specification<Customer>();
        spec.Items["nullValue"] = null!;

        spec.HasItems.Should().BeTrue();
        spec.TryGetItem("nullValue", out var value).Should().BeFalse();
        value.Should().BeNull();
    }

    [Fact]
    public void TryGetItem_ThrowsArgumentNullException_GivenNullKey()
    {
        var empty = new Specification<Customer>();
        var populated = new Specification<Customer>();
        populated.Items["k"] = 1;

        var emptyAct = () => empty.TryGetItem(null!, out _);
        var populatedAct = () => populated.TryGetItem(null!, out _);

        emptyAct.Should().Throw<ArgumentNullException>().WithParameterName("key");
        populatedAct.Should().Throw<ArgumentNullException>().WithParameterName("key");
        Accessors<Customer>.ItemsFieldOf(empty).Should().BeNull();
    }

    [Fact]
    public void HasItemsAndTryGetItem_AreThreadSafeOnSharedEmptySpec()
    {
        var shared = new Specification<Customer>();

        System.Threading.Tasks.Parallel.For(0, 64, _ =>
        {
            shared.HasItems.Should().BeFalse();
            shared.TryGetItem("k", out var v).Should().BeFalse();
            v.Should().BeNull();
        });

        Accessors<Customer>.ItemsFieldOf(shared).Should().BeNull();
    }

    [Fact]
    public void Describe_DoesNotAllocateItems_OnSpecificationSubclass()
    {
        var sub = new EmptyCustomerSpec();

        sub.Describe().Should().Be("EmptyCustomerSpec: Where(1)");
        Accessors<Customer>.ItemsFieldOf(sub).Should().BeNull();
        sub.HasItems.Should().BeFalse();
    }

    private sealed class EmptyCustomerSpec : Specification<Customer>
    {
        public EmptyCustomerSpec() => Query.Where(c => c.Id > 0);
    }

    private class Accessors<T>
    {
        [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "_items")]
        public static extern ref Dictionary<string, object>? ItemsFieldOf(Specification<Customer> @this);
    }
}
