using System.Threading.Tasks;
using OpenSpecification.Paging;
using OpenSpecification.Testing;

namespace Tests.Evaluators;

// #15: a specification composed with Query.ApplyCriteria filters like one that wrote the criteria itself.
public class ApplyCriteriaInMemoryTests
{
    public sealed record Customer(int Id, string Name, string Email, string City, int Age, bool IsActive);

    private static readonly List<Customer> Customers =
    [
        new(1, "ann", "ann@x.io", "oslo", 30, true),
        new(2, "bob", "bob@y.io", "oslo", 17, true),
        new(3, "cid", "cid@x.io", "lima", 45, true),
        new(4, "dee", "dee@x.io", "oslo", 50, false),
        new(5, "eve", "eve@z.io", "oslo", 22, true),
        new(6, "fay", "fay@x.io", "lima", 19, true),
    ];

    private sealed class ActiveAdults : Specification<Customer>
    {
        public ActiveAdults() => Query.Where(c => c.IsActive).Where(c => c.Age >= 18);
    }

    private sealed class ActiveAdultsIn : Specification<Customer>
    {
        public ActiveAdultsIn(string city) => Query.ApplyCriteria(new ActiveAdults()).Where(c => c.City == city);
    }

    private sealed class NameOrEmailLike : Specification<Customer>
    {
        public NameOrEmailLike(string term) => Query.Search(c => c.Name, term).Search(c => c.Email, term);
    }

    private static int[] Ids(IEnumerable<Customer> customers) => customers.Select(c => c.Id).Order().ToArray();

    [Fact]
    public async Task ComposedSpec_FiltersByBothSpecsCriteria_InEveryInMemoryPath()
    {
        var spec = new ActiveAdultsIn("oslo");

        Ids(spec.Evaluate(Customers)).Should().Equal(1, 5);
        Ids(Customers.Where(spec.IsSatisfiedBy)).Should().Equal(1, 5);
        Ids(await new InMemoryRepository<Customer>(Customers).ListAsync(spec)).Should().Equal(1, 5);
    }

    [Fact]
    public void ProjectedAndInlineTargets_FilterByTheAppliedCriteria()
    {
        var projected = Specification.For<Customer, string>(q => q.ApplyCriteria(new ActiveAdults()).Select(c => c.Name).OrderBy(n => n));
        var inline = Specification.For<Customer>(q => q.ApplyCriteria(new ActiveAdults()));

        projected.Evaluate(Customers).Should().Equal("ann", "cid", "eve", "fay");
        Ids(inline.Evaluate(Customers)).Should().Equal(1, 3, 5, 6);
        var page = projected.EvaluatePaged(Customers, new PagingFilter { Page = 2, PageSize = 3 });
        page.Items.Should().Equal("fay");
        page.Pagination.TotalItems.Should().Be(4);
    }

    [Fact]
    public void WithProjectionOf_KeepsTheAppliedCriteria()
    {
        var spec = Specification.For<Customer>(q => q.ApplyCriteria(new ActiveAdults()))
            .WithProjectionOf(Specification.For<Customer, string>(q => q.Select(c => c.Name)));

        spec.Evaluate(Customers).Order().Should().Equal("ann", "cid", "eve", "fay");
    }

    [Fact]
    public void AppliedSearchGroups_StayAndedWithTheTargetsDefaultGroup()
    {
        var spec = Specification.For<Customer>(q => q.ApplyCriteria(new NameOrEmailLike("%x%")).Search(c => c.City, "%o%"));

        // (Name OR Email like %x%) AND City like %o%, not (Name OR Email OR City).
        Ids(spec.Evaluate(Customers)).Should().Equal(1, 4);
        Ids(Customers.Where(spec.IsSatisfiedBy)).Should().Equal(1, 4);
    }

    [Fact]
    public void AppliedSpecsPagingAndOrdering_DoNotApply()
    {
        var other = new Specification<Customer>();
        other.Query.Where(c => c.IsActive).OrderByDescending(c => c.Age);
        other.Query.Skip(1).Take(1);
        other.Query.PostProcessingAction(x => x.Take(0));

        var spec = Specification.For<Customer>(q => q.ApplyCriteria(other));

        Ids(spec.Evaluate(Customers)).Should().Equal(1, 2, 3, 5, 6);
    }
}
