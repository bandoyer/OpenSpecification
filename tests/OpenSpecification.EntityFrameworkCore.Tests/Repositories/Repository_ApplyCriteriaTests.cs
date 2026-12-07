namespace Tests.Repositories;

// #15: a specification composed with Query.ApplyCriteria translates to the same SQL as one that wrote the criteria
// itself, and its search groups stay ANDed with the target's own.
[Collection("SharedCollection")]
public class Repository_ApplyCriteriaTests(TestFactory factory) : IntegrationTest(factory)
{
    private static readonly SpecificationEvaluator _evaluator = SpecificationEvaluator.Default;

    private sealed class ParisStores : Specification<Store>
    {
        public ParisStores() => Query.Where(s => s.City == "Paris").Where(s => s.Id > 0);
    }

    private sealed class NameLike : Specification<Store>
    {
        public NameLike(string term) => Query.Search(s => s.Name, term).Search(s => s.City, term);
    }

    // Stores: a1 Paris, a2 Lyon, b1 Paris, d1 Rome, d2 Paris, x9 Oslo.
    private async Task SeedAsync()
    {
        var country = new Country { Name = "Atlantis" };
        await SeedRangeAsync(new List<object>
        {
            new Company { Name = "Alpha", Country = country, Stores = [new() { Name = "a1", City = "Paris" }, new() { Name = "a2", City = "Lyon" }] },
            new Company { Name = "Beta", Country = country, Stores = [new() { Name = "b1", City = "Paris" }] },
            new Company { Name = "Delta", Country = country, Stores = [new() { Name = "d1", City = "Rome" }, new() { Name = "d2", City = "Paris" }, new() { Name = "x9", City = "Oslo" }] },
        });
    }

    [Fact]
    public void ComposedSpec_TranslatesLikeTheSameClausesWrittenDirectly()
    {
        var composed = new Specification<Store>();
        composed.Query.ApplyCriteria(new ParisStores()).Where(s => s.Name != "zz").OrderBy(s => s.Name);

        var direct = new Specification<Store>();
        direct.Query.Where(s => s.City == "Paris").Where(s => s.Id > 0).Where(s => s.Name != "zz").OrderBy(s => s.Name);

        _evaluator.GetQuery(DbContext.Stores, composed).ToQueryString()
            .Should().Be(_evaluator.GetQuery(DbContext.Stores, direct).ToQueryString());
    }

    [Fact]
    public void AppliedSearchGroups_TranslateAsTheirOwnAndedGroup()
    {
        var composed = new Specification<Store>();
        composed.Query.ApplyCriteria(new NameLike("%a%")).Search(s => s.Company.Name, "%b%");

        var direct = new Specification<Store>();
        direct.Query.Search(s => s.Company.Name, "%b%").Search(s => s.Name, "%a%", 2).Search(s => s.City, "%a%", 2);

        _evaluator.GetQuery(DbContext.Stores, composed).ToQueryString()
            .Should().Be(_evaluator.GetQuery(DbContext.Stores, direct).ToQueryString());
    }

    [Fact]
    public async Task ListAsync_ReturnsRowsMatchingBothSpecs_IgnoringTheAppliedSpecsPaging()
    {
        await SeedAsync();
        var other = new Specification<Store>();
        other.Query.Where(s => s.City == "Paris").OrderByDescending(s => s.Name);
        other.Query.Skip(1).Take(1);
        var spec = Specification.For<Store, string?>(q => q.ApplyCriteria(other).Where(s => s.Name != "b1").Select(s => s.Name));

        var names = await new Repository<Store>(DbContext).ListAsync(spec);

        names.Order().Should().Equal("a1", "d2");
    }

    [Fact]
    public async Task ListAsync_AndsAppliedSearchGroupWithTheTargetsDefaultGroup()
    {
        await SeedAsync();
        // (Name OR City like %a%) AND Company like %Delta%: d2 (Paris) only, not every Delta store.
        var spec = Specification.For<Store, string?>(q => q.ApplyCriteria(new NameLike("%a%")).Search(s => s.Company.Name, "%Delta%").Select(s => s.Name));

        var names = await new Repository<Store>(DbContext).ListAsync(spec);

        names.Should().Equal("d2");
    }
}
