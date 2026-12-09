using System.Threading;
using System.Threading.Tasks;

namespace Tests.Internals;

public class OneOrManyTests
{
    [Fact]
    public void IsEmpty_ReturnTrue_GivenEmptyStruct()
    {
        var oneOrMany = new OneOrMany<string>();

        oneOrMany.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void IsEmpty_ReturnFalse_GivenItems()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = "foo";

        oneOrMany.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public void HasSingleItem_ReturnFalse_GivenEmptyStruct()
    {
        var oneOrMany = new OneOrMany<string>();

        oneOrMany.HasSingleItem.Should().BeFalse();
    }

    [Fact]
    public void HasSingleItem_ReturnTrue_GivenSingleItem()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = "foo";

        oneOrMany.HasSingleItem.Should().BeTrue();
    }

    [Fact]
    public void HasSingleItem_ReturnFalse_GivenMultipleItems()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = new List<string> { "foo", "bar" };

        oneOrMany.HasSingleItem.Should().BeFalse();
    }

    [Fact]
    public void Add_CreatesSingleItem_GivenEmptyStruct()
    {
        var oneOrMany = new OneOrMany<string>();
        oneOrMany.Add("foo");

        var value = Accessors.ValueOf(ref oneOrMany);
        value.Should().BeOfType<string>();
        value.Should().Be("foo");
    }

    [Fact]
    public void Add_CreatesListWithTwoItems_GivenSingleItem()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = "foo";

        oneOrMany.Add("bar");

        var value = Accessors.ValueOf(ref oneOrMany);
        value.Should().BeOfType<List<string>>();
        value.Should().BeEquivalentTo(new List<string> { "foo", "bar" });
    }

    [Fact]
    public void Add_AddsToTheList_GivenTwoItems()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = new List<string> { "foo", "bar" };

        oneOrMany.Add("baz");

        var value = Accessors.ValueOf(ref oneOrMany);
        value.Should().BeOfType<List<string>>();
        value.Should().BeEquivalentTo(new List<string> { "foo", "bar", "baz" });
    }

    [Fact]
    public void Add_DoesNothing_GivenInvalidState()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = new string[] { "foo", "bar" };

        oneOrMany.Add("baz");

        var value = Accessors.ValueOf(ref oneOrMany);
        value.Should().BeOfType<string[]>();
        value.Should().BeEquivalentTo(new string[] { "foo", "bar" });
    }

    [Fact]
    public void AddSorted_CreatesSingleItem_GivenEmptyStruct()
    {
        var oneOrMany = new OneOrMany<string>();
        oneOrMany.AddSorted("foo", Comparer<string>.Default);

        var value = Accessors.ValueOf(ref oneOrMany);
        value.Should().BeOfType<string>();
        value.Should().Be("foo");
    }

    [Fact]
    public void AddSorted_InsertsInPosition_GivenSingleItem()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = "foo";

        oneOrMany.AddSorted("bar", Comparer<string>.Default);

        var value = Accessors.ValueOf(ref oneOrMany);
        value.Should().BeOfType<List<string>>();
        value.Should().BeEquivalentTo(new List<string> { "bar", "foo" });
    }

    [Fact]
    public void AddSorted_AddsToTheEnd_GivenSingleItem()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = "bar";

        oneOrMany.AddSorted("foo", Comparer<string>.Default);

        var value = Accessors.ValueOf(ref oneOrMany);
        value.Should().BeOfType<List<string>>();
        value.Should().BeEquivalentTo(new List<string> { "bar", "foo" });
    }

    [Fact]
    public void AddSorted_InsertsInPosition_GivenTwoItems()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = new List<string> { "bar", "foo" };

        oneOrMany.AddSorted("baz", Comparer<string>.Default);

        var value = Accessors.ValueOf(ref oneOrMany);
        value.Should().BeOfType<List<string>>();
        value.Should().BeEquivalentTo(new List<string> { "bar", "baz", "foo" });
    }

    [Fact]
    public void AddSorted_AddsToTheEnd_GivenTwoItems()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = new List<string> { "bar", "baz" };

        oneOrMany.AddSorted("foo", Comparer<string>.Default);

        var value = Accessors.ValueOf(ref oneOrMany);
        value.Should().BeOfType<List<string>>();
        value.Should().BeEquivalentTo(new List<string> { "bar", "baz", "foo" });
    }

    [Fact]
    public void AddSorted_ThrowsArgumentNullException_GivenNullComparer()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = new List<string> { "bar", "baz" };

        var action = () => oneOrMany.AddSorted("foo", null!);

        action.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void AddSorted_DoesNothing_GivenInvalidState()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = new string[] { "foo", "bar" };

        oneOrMany.AddSorted("baz", Comparer<string>.Default);

        var value = Accessors.ValueOf(ref oneOrMany);
        value.Should().BeOfType<string[]>();
        value.Should().BeEquivalentTo(new string[] { "foo", "bar" });
    }

    [Fact]
    public void List_ReturnsList_GivenMultipleItems()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = new List<string> { "foo", "bar" };

        oneOrMany.List.Should().BeOfType<List<string>>();
        oneOrMany.List.Should().Equal(new List<string> { "foo", "bar" });
    }

    [Fact]
    public void List_Throws_GivenEmptyStruct()
    {
        var oneOrMany = new OneOrMany<string>();

        var action = () => oneOrMany.List;
        action.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void List_Throws_GivenSingleItem()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = "foo";

        var action = () => _ = oneOrMany.List;
        action.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Single_ReturnsSingleItem_GivenSingleItem()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = "foo";

        oneOrMany.Single.Should().Be("foo");
    }

    [Fact]
    public void Single_Throws_GivenEmptyStruct()
    {
        var oneOrMany = new OneOrMany<string>();

        var action = () => oneOrMany.Single;
        action.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Single_Throws_GivenMultipleItems()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = new string[] { "foo", "bar" };

        var action = () => _ = oneOrMany.Single;
        action.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void SingleOrDefault_ReturnsSingleItem_GivenSingleItem()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = "foo";

        oneOrMany.SingleOrDefault.Should().Be("foo");
    }

    [Fact]
    public void SingleOrDefault_ReturnsDefault_GivenEmptyStruct()
    {
        var oneOrMany = new OneOrMany<string>();

        oneOrMany.SingleOrDefault.Should().BeNull();
    }

    [Fact]
    public void SingleOrDefault_ReturnsDefault_GivenMultipleItems()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = new string[] { "foo", "bar" };

        oneOrMany.SingleOrDefault.Should().BeNull();
    }

    [Fact]
    public void Values_ReturnsEmpty_GivenEmptyStruct()
    {
        var oneOrMany = new OneOrMany<string>();

        oneOrMany.Values.Should().BeEmpty();
        oneOrMany.Values.Should().BeSameAs(Enumerable.Empty<string>());
    }

    [Fact]
    public void Values_ReturnsSingleItemEnumerable_GivenSingleItem()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = "foo";

        oneOrMany.Values.Should().ContainSingle();
        oneOrMany.Values.Should().BeEquivalentTo(new List<string> { "foo" });
    }

    [Fact]
    public void Values_ReturnsEnumerable_GivenMultipleItems()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = new List<string> { "foo", "bar" };

        oneOrMany.Values.Should().BeEquivalentTo(new List<string> { "foo", "bar" });
    }

    [Fact]
    public void Values_Throws_GivenInvalidState()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = new string[] { "foo", "bar" };

        var action = () => _ = oneOrMany.Values;
        action.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Clone_ReturnEqualStruct_GivenSingleItem()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = "foo";

        var clone = oneOrMany.Clone();

        clone.Values.Should().BeEquivalentTo(oneOrMany.Values);
    }

    [Fact]
    public void Clone_ReturnEqualStruct_GivenMultipleItems()
    {
        var oneOrMany = new OneOrMany<string>();
        Accessors.ValueOf(ref oneOrMany) = new List<string> { "foo", "bar" };

        var clone = oneOrMany.Clone();

        clone.Values.Should().BeEquivalentTo(oneOrMany.Values);
    }

    [Fact]
    public void Clone_ReturnsNewEmptyStruct_GivenEmptyStruct()
    {
        var oneOrMany = new OneOrMany<string>();

        var clone = oneOrMany.Clone();

        clone.Values.Should().BeEquivalentTo(oneOrMany.Values);
    }

    [Fact]
    public void Values_ReturnsSameCachedReference_GivenSingleItem()
    {
        var oneOrMany = new OneOrMany<string>();
        oneOrMany.Add("foo");

        var first = oneOrMany.Values;
        var second = oneOrMany.Values;

        ReferenceEquals(first, second).Should().BeTrue();
        first.Should().Equal("foo");
        oneOrMany.IsEmpty.Should().BeFalse();
        oneOrMany.HasSingleItem.Should().BeTrue();
        oneOrMany.Count.Should().Be(1);
        oneOrMany.Single.Should().Be("foo");
        oneOrMany.SingleOrDefault.Should().Be("foo");
    }

    [Fact]
    public async Task Values_ReturnsSameCachedReference_GivenConcurrentReadsOnSingleItem()
    {
        var box = new OneOrManyBox();
        box.Items.Add("foo");

        const int threads = 8;
        using var barrier = new Barrier(threads);
        var results = new IEnumerable<string>[threads];

        var tasks = Enumerable.Range(0, threads).Select(i => Task.Run(() =>
        {
            barrier.SignalAndWait();
            results[i] = box.Items.Values;
        })).ToArray();

        await Task.WhenAll(tasks);

        var first = results[0];
        results.Should().AllSatisfy(r => ReferenceEquals(r, first).Should().BeTrue());
        first.Should().Equal("foo");
    }

    [Fact]
    public void Add_TransitionsCachedSingleItemToList()
    {
        var oneOrMany = new OneOrMany<string>();
        oneOrMany.Add("foo");
        var singleRef = oneOrMany.Values;

        oneOrMany.Add("bar");

        oneOrMany.HasSingleItem.Should().BeFalse();
        oneOrMany.Count.Should().Be(2);
        oneOrMany.List.Should().Equal("foo", "bar");
        ReferenceEquals(oneOrMany.Values, oneOrMany.List).Should().BeTrue();
        singleRef.Should().Equal("foo");
    }

    [Fact]
    public void AddSorted_TransitionsCachedSingleItemToList()
    {
        var before = new OneOrMany<string>();
        before.Add("foo");
        _ = before.Values;
        before.AddSorted("bar", Comparer<string>.Default);

        before.List.Should().Equal("bar", "foo");

        var after = new OneOrMany<string>();
        after.Add("bar");
        _ = after.Values;
        after.AddSorted("foo", Comparer<string>.Default);

        after.List.Should().Equal("bar", "foo");
    }

    [Fact]
    public void Clone_PreservesSingleItemAndIsolates_AfterValuesCached()
    {
        var oneOrMany = new OneOrMany<string>();
        oneOrMany.Add("foo");
        var originalSingleRef = oneOrMany.Values;

        var clone = oneOrMany.Clone();
        oneOrMany.Add("bar");

        clone.HasSingleItem.Should().BeTrue();
        clone.Single.Should().Be("foo");
        clone.Values.Should().Equal("foo");
        ReferenceEquals(clone.Values, originalSingleRef).Should().BeFalse();
        oneOrMany.Values.Should().Equal("foo", "bar");
    }

    [Fact]
    public void Specification_SingleItemCollections_ReturnSameCachedReference_AndTransitionCleanly()
    {
        var spec = new Specification<SampleEntity, string>();
        spec.Query
            .Where(x => x.Id > 0)
            .Search(x => x.Name, "%a%")
            .OrderBy(x => x.Id)
            .Include(x => x.Child)
            .Include("Child")
            .TagWith("tag1")
            .IgnoreQueryFilters("SoftDelete")
            .Select(x => x.Name)
            .OrderBy(n => n);

        ReferenceEquals(spec.WhereExpressions, spec.WhereExpressions).Should().BeTrue();
        ReferenceEquals(spec.SearchCriterias, spec.SearchCriterias).Should().BeTrue();
        ReferenceEquals(spec.OrderExpressions, spec.OrderExpressions).Should().BeTrue();
        ReferenceEquals(spec.IncludeExpressions, spec.IncludeExpressions).Should().BeTrue();
        ReferenceEquals(spec.IncludeStrings, spec.IncludeStrings).Should().BeTrue();
        ReferenceEquals(spec.QueryTags, spec.QueryTags).Should().BeTrue();
        ReferenceEquals(spec.IgnoredQueryFilters, spec.IgnoredQueryFilters).Should().BeTrue();
        ReferenceEquals(spec.ResultOrderExpressions, spec.ResultOrderExpressions).Should().BeTrue();

        // Direct QueryTags storage (without IgnoredQueryFilters / QueryMetadata box)
        var tagOnly = new Specification<SampleEntity>();
        tagOnly.Query.TagWith("solo");
        var soloTagRef = tagOnly.QueryTags;
        ReferenceEquals(soloTagRef, tagOnly.QueryTags).Should().BeTrue();

        // Adding IgnoredQueryFilters upgrades _queryMetadata to QueryMetadata while preserving the cached tag ref
        tagOnly.Query.IgnoreQueryFilters("SoftDelete");
        ReferenceEquals(soloTagRef, tagOnly.QueryTags).Should().BeTrue();

        // Adding a second tag transitions cleanly to 2 items
        tagOnly.Query.TagWith("second");
        tagOnly.QueryTags.Should().Equal("solo", "second");
        ReferenceEquals(tagOnly.QueryTags, tagOnly.QueryTags).Should().BeTrue();

        // Transitioning direct QueryTags from cached single item to 2 items (no QueryMetadata box)
        var twoTagsDirect = new Specification<SampleEntity>();
        twoTagsDirect.Query.TagWith("t1");
        _ = twoTagsDirect.QueryTags;
        twoTagsDirect.Query.TagWith("t2");
        twoTagsDirect.QueryTags.Should().Equal("t1", "t2");
    }

    private sealed class OneOrManyBox
    {
        public OneOrMany<string> Items;
    }

    private sealed class SampleEntity
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public SampleChild? Child { get; set; }
    }

    private sealed class SampleChild
    {
        public int Id { get; set; }
    }

    private class Accessors
    {
        [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "_value")]
        public static extern ref object? ValueOf(ref OneOrMany<string> @this);
    }
}
