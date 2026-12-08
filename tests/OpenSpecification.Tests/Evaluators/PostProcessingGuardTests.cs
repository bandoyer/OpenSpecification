using System.Collections;
using System.Threading.Tasks;
using OpenSpecification.Paging;
using OpenSpecification.Testing;

namespace Tests.Evaluators;

public class PostProcessingGuardTests
{
    private sealed record Customer(int Id, string FirstName, string LastName);
    private sealed record Product(int Id, string Name);

    private sealed class CountingEnumerable<T>(IEnumerable<T> inner) : IEnumerable<T>
    {
        public int EnumerationCount { get; private set; }

        public IEnumerator<T> GetEnumerator()
        {
            EnumerationCount++;
            return inner.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class NamedEntityPostSpec : Specification<Customer>
    {
        public NamedEntityPostSpec()
        {
            Query.OrderBy(x => x.Id)
                 .PostProcessingAction(items => items.Reverse());
        }
    }

    private sealed class NamedProjectionPostSpec : Specification<Customer, string>
    {
        public NamedProjectionPostSpec()
        {
            Query.OrderBy(x => x.Id)
                 .Select(x => x.FirstName);
            Query.PostProcessingAction(items => items.Reverse());
        }
    }

    private sealed class NamedEntityOnProjectionSpec : Specification<Customer, string>
    {
        public NamedEntityOnProjectionSpec()
        {
            ((Specification<Customer>)this).Query.PostProcessingAction(items => items.Reverse());
            Query.OrderBy(x => x.Id).Select(x => x.FirstName);
        }
    }

    private sealed class NamedGroupByEntityPostSpec : Specification<Customer, string>
    {
        public NamedGroupByEntityPostSpec()
        {
            ((Specification<Customer>)this).Query.PostProcessingAction(items => items.Reverse());
            Query.GroupBy(x => x.LastName, g => $"{g.Key}:{g.Count()}");
        }
    }

    private sealed class CustomProjectionPostSpec : ISpecification<Customer, string>
    {
        public Expression<Func<Customer, string>>? Selector => c => c.FirstName;
        public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
        public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => items => items.Reverse();
        Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
        public IEnumerable<string> QueryTags => [];
        public int Take => -1;
        public int Skip => -1;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public bool AsSplitQuery => false;
        public bool AsNoTracking => false;
        public bool AsTracking => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => entities;
        IEnumerable<string> ISpecification<Customer, string>.Evaluate(IEnumerable<Customer> entities) => entities.Select(c => c.FirstName);
        public bool IsSatisfiedBy(Customer entity) => true;
        public bool IsDistinct => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
        public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
        PagedResult<string> ISpecification<Customer, string>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<string> ISpecification<Customer, string>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class CrossEntityCustomSpec : ISpecification<Customer>, ISpecification<Product, string>
    {
        Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
        public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => items => items.Reverse();
        Func<IEnumerable<Product>, IEnumerable<Product>>? ISpecification<Product>.PostProcessingAction => null;
        public Expression<Func<Product, string>>? Selector => p => p.Name;
        public Expression<Func<Product, IEnumerable<string>>>? SelectorMany => null;
        public Dictionary<string, object> Items { get; } = [];
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => [];
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => [];
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => [];
        public IEnumerable<string> IncludeStrings => [];
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => [];
        public IEnumerable<string> QueryTags => [];
        public int Take => -1;
        public int Skip => -1;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public bool AsSplitQuery => false;
        public bool AsNoTracking => false;
        public bool AsTracking => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        IEnumerable<WhereExpressionInfo<Product>> ISpecification<Product>.WhereExpressions => [];
        IEnumerable<OrderExpressionInfo<Product>> ISpecification<Product>.OrderExpressions => [];
        IEnumerable<IncludeExpressionInfo<Product>> ISpecification<Product>.IncludeExpressions => [];
        IEnumerable<SearchExpressionInfo<Product>> ISpecification<Product>.SearchCriterias => [];
        public IEnumerable<Customer> Evaluate(IEnumerable<Customer> entities) => entities;
        IEnumerable<Product> ISpecification<Product>.Evaluate(IEnumerable<Product> entities) => entities;
        IEnumerable<string> ISpecification<Product, string>.Evaluate(IEnumerable<Product> entities) => entities.Select(p => p.Name);
        public bool IsSatisfiedBy(Customer entity) => true;
        bool ISpecification<Product>.IsSatisfiedBy(Product entity) => true;
        public bool IsDistinct => false;
        public IEnumerable<string> IgnoredQueryFilters => [];
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
        public PagedResult<Customer> EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
        PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
        PagedResult<string> ISpecification<Product, string>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<string> ISpecification<Product, string>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class HybridProjectionPostSpec : Specification<Customer>, ISpecification<Customer, string>
    {
        public Expression<Func<Customer, string>>? Selector => c => c.FirstName;
        public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
        Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Customer, string>.PostProcessingAction => items => items.Reverse();
        IEnumerable<string> ISpecification<Customer, string>.Evaluate(IEnumerable<Customer> entities) => entities.Select(c => c.FirstName);
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        PagedResult<string> ISpecification<Customer, string>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<string> ISpecification<Customer, string>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class CrossEntityHybridSpec : Specification<Customer>, ISpecification<Product, string>
    {
        public Expression<Func<Product, string>>? Selector => p => p.Name;
        public Expression<Func<Product, IEnumerable<string>>>? SelectorMany => null;
        Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Product, string>.PostProcessingAction => items => items.Reverse();
        Func<IEnumerable<Product>, IEnumerable<Product>>? ISpecification<Product>.PostProcessingAction => null;
        IEnumerable<WhereExpressionInfo<Product>> ISpecification<Product>.WhereExpressions => [];
        IEnumerable<OrderExpressionInfo<Product>> ISpecification<Product>.OrderExpressions => [];
        IEnumerable<IncludeExpressionInfo<Product>> ISpecification<Product>.IncludeExpressions => [];
        IEnumerable<SearchExpressionInfo<Product>> ISpecification<Product>.SearchCriterias => [];
        IEnumerable<Product> ISpecification<Product>.Evaluate(IEnumerable<Product> entities) => entities;
        IEnumerable<string> ISpecification<Product, string>.Evaluate(IEnumerable<Product> entities) => entities.Select(p => p.Name);
        bool ISpecification<Product>.IsSatisfiedBy(Product entity) => true;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
        PagedResult<string> ISpecification<Product, string>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<string> ISpecification<Product, string>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    [Fact]
    public void EvaluatePaged_ThrowsNotSupportedExceptionWithZeroEnumerations_ForEntityProjectionAndUpcastPostProcessingAction()
    {
        var source = new CountingEnumerable<Customer>([new Customer(1, "Ada", "Lovelace")]);
        var filter = new PagingFilter { Page = 1, PageSize = 5 };

        var entitySpec = new NamedEntityPostSpec();
        var projSpec = new NamedProjectionPostSpec();
        var entityOnProjSpec = new NamedEntityOnProjectionSpec();
        var customSpec = new CustomProjectionPostSpec();
        var hybridSpec = new HybridProjectionPostSpec();

        Action a1 = () => entitySpec.EvaluatePaged(source, filter);
        Action a2 = () => projSpec.EvaluatePaged(source, filter);
        Action a3 = () => entityOnProjSpec.EvaluatePaged(source, filter);
        Action a4 = () => InMemorySpecificationEvaluator.Default.EvaluatePaged(source, (ISpecification<Customer>)projSpec, filter);
        Action a5 = () => InMemorySpecificationEvaluator.Default.EvaluatePaged(source, (ISpecification<Customer>)customSpec, filter);
        Action a6 = () => InMemorySpecificationEvaluator.Default.EvaluatePaged(source, customSpec, filter);
        Action a7 = () => hybridSpec.EvaluatePaged(source, filter);
        Action a8 = () => InMemorySpecificationEvaluator.Default.EvaluatePaged(source, (ISpecification<Customer>)hybridSpec, filter);

        a1.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(NamedEntityPostSpec)}*PostProcessingAction*Evaluate*");
        a2.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(NamedProjectionPostSpec)}*PostProcessingAction*Evaluate*");
        a3.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(NamedEntityOnProjectionSpec)}*PostProcessingAction*Evaluate*");
        a4.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(NamedProjectionPostSpec)}*PostProcessingAction*Evaluate*");
        a5.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(CustomProjectionPostSpec)}*PostProcessingAction*Evaluate*");
        a6.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(CustomProjectionPostSpec)}*PostProcessingAction*Evaluate*");
        a7.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(HybridProjectionPostSpec)}*PostProcessingAction*Evaluate*");
        a8.Should().Throw<NotSupportedException>().WithMessage($"*{nameof(HybridProjectionPostSpec)}*PostProcessingAction*Evaluate*");
        source.EnumerationCount.Should().Be(0);
    }

    [Fact]
    public void EvaluatePaged_AllowsCrossEntityCustomSpecWithPostProcessingOnlyOnOtherEntity()
    {
        var source = new List<Customer> { new(1, "Ada", "Lovelace") };
        var spec = new CrossEntityCustomSpec();
        var hybridCross = new CrossEntityHybridSpec();

        var page = InMemorySpecificationEvaluator.Default.EvaluatePaged(source, (ISpecification<Customer>)spec, new PagingFilter { Page = 1, PageSize = 10 });
        var hybridPage = hybridCross.EvaluatePaged(source, new PagingFilter { Page = 1, PageSize = 10 });

        page.Items.Should().ContainSingle();
        hybridPage.Items.Should().ContainSingle();
    }

    [Fact]
    public void Evaluate_GroupByWithEntityLevelPostProcessingAction_ThrowsNotSupportedExceptionWithZeroEnumerations()
    {
        var source = new CountingEnumerable<Customer>([new Customer(1, "Ada", "Lovelace")]);
        var spec = new NamedGroupByEntityPostSpec();

        Action act = () => spec.Evaluate(source);

        act.Should().Throw<NotSupportedException>()
            .WithMessage($"*{nameof(NamedGroupByEntityPostSpec)}*PostProcessingAction*");
        source.EnumerationCount.Should().Be(0);
    }

    [Fact]
    public void EvaluatePaged_NullArgumentsTakePrecedenceOverPostProcessingAction()
    {
        var spec = new NamedEntityPostSpec();
        var projSpec = new NamedProjectionPostSpec();
        var filter = new PagingFilter { Page = 1, PageSize = 10 };
        var data = new[] { new Customer(1, "Ada", "Lovelace") };

        Action nullSource = () => spec.EvaluatePaged(null!, filter);
        Action nullFilter = () => spec.EvaluatePaged(data, null!);
        Action nullSettings = () => spec.EvaluatePaged(data, filter, null!);
        Action nullProjFilter = () => projSpec.EvaluatePaged(data, null!);
        Action nullProjSettings = () => projSpec.EvaluatePaged(data, filter, null!);

        nullSource.Should().Throw<ArgumentNullException>();
        nullFilter.Should().Throw<ArgumentNullException>();
        nullSettings.Should().Throw<ArgumentNullException>();
        nullProjFilter.Should().Throw<ArgumentNullException>();
        nullProjSettings.Should().Throw<ArgumentNullException>();

        var groupEntityPost = new NamedGroupByEntityPostSpec();
        Action nullGroupSource = () => groupEntityPost.Evaluate(null!);
        Action nullEvalSpec = () => InMemorySpecificationEvaluator.Default.Evaluate<Customer, string>([], null!);
        Action nullEntitySource = () => spec.Evaluate(null!);
        Action nullEntitySpec = () => InMemorySpecificationEvaluator.Default.Evaluate<Customer>([], null!);

        nullGroupSource.Should().Throw<ArgumentNullException>().WithParameterName("source");
        nullEvalSpec.Should().Throw<ArgumentNullException>().WithParameterName("specification");
        nullEntitySource.Should().Throw<ArgumentNullException>().WithParameterName("source");
        nullEntitySpec.Should().Throw<ArgumentNullException>().WithParameterName("specification");
    }

    [Fact]
    public void Evaluate_AndIsSatisfiedBy_ContinueToWorkWithPostProcessingAction()
    {
        var data = new[]
        {
            new Customer(1, "Ada", "Lovelace"),
            new Customer(2, "Grace", "Hopper"),
        };

        var entitySpec = new NamedEntityPostSpec();
        var projSpec = new NamedProjectionPostSpec();

        entitySpec.Evaluate(data).Select(c => c.FirstName).Should().Equal("Grace", "Ada");
        projSpec.Evaluate(data).Should().Equal("Grace", "Ada");
        entitySpec.IsSatisfiedBy(data[0]).Should().BeTrue();
    }

    private sealed class NamedEntityNoPostSpec : Specification<Customer>
    {
        public NamedEntityNoPostSpec()
        {
            Query.Where(c => c.Id > 0);
        }
    }

    private sealed class NamedProjectionNoPostSpec : Specification<Customer, string>
    {
        public NamedProjectionNoPostSpec()
        {
            Query.Select(c => c.FirstName);
        }
    }

    private sealed class HybridProjectionNoPostSpec : Specification<Customer>, ISpecification<Customer, string>
    {
        public Expression<Func<Customer, string>>? Selector => c => c.FirstName;
        public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
        Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Customer, string>.PostProcessingAction => null;
        IEnumerable<string> ISpecification<Customer, string>.Evaluate(IEnumerable<Customer> entities) => entities.Select(c => c.FirstName);
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        PagedResult<string> ISpecification<Customer, string>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<string> ISpecification<Customer, string>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    [Fact]
    public async Task Guards_CacheAndHandleNamedHybridAndCrossEntitySpecsConsistentlyAcrossRepeatedCalls()
    {
        var customerRepo = new InMemoryRepository<Customer>([new Customer(1, "Ada", "Lovelace")]);
        var productRepo = new InMemoryRepository<Product>([new Product(1, "Engine")]);

        var namedEntity = new NamedEntityNoPostSpec();
        var namedProj = new NamedProjectionNoPostSpec();
        var hybridNoPost = new HybridProjectionNoPostSpec();
        var crossCustom = new CrossEntityCustomSpec();
        var crossHybrid = new CrossEntityHybridSpec();

        for (var i = 0; i < 3; i++)
        {
            (await customerRepo.AnyAsync(namedEntity)).Should().BeTrue();
            (await customerRepo.CountAsync((ISpecification<Customer>)namedProj)).Should().Be(1);
            (await customerRepo.CountAsync((ISpecification<Customer>)crossCustom)).Should().Be(1);
            (await customerRepo.AnyAsync((ISpecification<Customer>)crossHybrid)).Should().BeTrue();

            await FluentActions.Awaiting(() => customerRepo.DeleteRangeAsync((ISpecification<Customer>)namedProj))
                .Should().ThrowAsync<NotSupportedException>();
            await FluentActions.Awaiting(() => customerRepo.ExecuteDeleteAsync((ISpecification<Customer>)hybridNoPost))
                .Should().ThrowAsync<NotSupportedException>();
            await FluentActions.Awaiting(() => productRepo.CountAsync((ISpecification<Product>)crossCustom))
                .Should().ThrowAsync<NotSupportedException>()
                .WithMessage($"*{nameof(CrossEntityCustomSpec)}*PostProcessingAction*");
            await FluentActions.Awaiting(() => productRepo.AnyAsync((ISpecification<Product>)crossHybrid))
                .Should().ThrowAsync<NotSupportedException>()
                .WithMessage($"*{nameof(CrossEntityHybridSpec)}*PostProcessingAction*");
            await FluentActions.Awaiting(() => productRepo.DeleteRangeAsync((ISpecification<Product>)crossCustom))
                .Should().ThrowAsync<NotSupportedException>();
        }

        // Cross-entity specs remain valid entity specs for Customer bulk operations.
        await customerRepo.ExecuteDeleteAsync((ISpecification<Customer>)crossHybrid);
        (await customerRepo.CountAsync()).Should().Be(0);
    }

    private sealed class ReimplementedProjectionPostSpec : Specification<Customer, string>, ISpecification<Customer, string>
    {
        public ReimplementedProjectionPostSpec()
        {
            Query.Select(c => c.FirstName);
        }

        Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Customer, string>.PostProcessingAction
            => items => items.Reverse();
    }

    private sealed class DoubleProjectionPostSpec : Specification<Customer, string>, ISpecification<Customer, int>
    {
        public DoubleProjectionPostSpec()
        {
            Query.Select(c => c.FirstName);
        }

        Expression<Func<Customer, int>>? ISpecification<Customer, int>.Selector => c => c.Id;
        Expression<Func<Customer, IEnumerable<int>>>? ISpecification<Customer, int>.SelectorMany => null;
        Func<IEnumerable<int>, IEnumerable<int>>? ISpecification<Customer, int>.PostProcessingAction => items => items.Reverse();
        IEnumerable<int> ISpecification<Customer, int>.Evaluate(IEnumerable<Customer> entities) => entities.Select(c => c.Id);
        IEnumerable<OrderExpressionInfo<int>> ISpecification<Customer, int>.ResultOrderExpressions => [];
        int ISpecification<Customer, int>.ResultSkip => -1;
        int ISpecification<Customer, int>.ResultTake => -1;
        bool ISpecification<Customer, int>.IsGrouped => false;
        PagedResult<int> ISpecification<Customer, int>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter) => throw new NotImplementedException();
        PagedResult<int> ISpecification<Customer, int>.EvaluatePaged(IEnumerable<Customer> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
    }

    [Fact]
    public async Task UpcastNamedProjectionSubclass_WithReimplementedOrSecondProjectionPostProcessingAction_FailsFastWithZeroEnumerations()
    {
        var source = new CountingEnumerable<Customer>([new Customer(1, "Ada", "Lovelace")]);
        var filter = new PagingFilter { Page = 1, PageSize = 5 };
        var repo = new InMemoryRepository<Customer>([new Customer(1, "Ada", "Lovelace")]);

        ISpecification<Customer> reimpl = new ReimplementedProjectionPostSpec();
        ISpecification<Customer> dual = new DoubleProjectionPostSpec();

        FluentActions.Invoking(() => InMemorySpecificationEvaluator.Default.EvaluatePaged(source, reimpl, filter))
            .Should().Throw<NotSupportedException>()
            .WithMessage($"*{nameof(ReimplementedProjectionPostSpec)}*PostProcessingAction*");
        FluentActions.Invoking(() => InMemorySpecificationEvaluator.Default.EvaluatePaged(source, dual, filter))
            .Should().Throw<NotSupportedException>()
            .WithMessage($"*{nameof(DoubleProjectionPostSpec)}*PostProcessingAction*");
        source.EnumerationCount.Should().Be(0);

        await FluentActions.Awaiting(() => repo.CountAsync(reimpl))
            .Should().ThrowAsync<NotSupportedException>()
            .WithMessage($"*{nameof(ReimplementedProjectionPostSpec)}*PostProcessingAction*");
        await FluentActions.Awaiting(() => repo.AnyAsync(reimpl))
            .Should().ThrowAsync<NotSupportedException>()
            .WithMessage($"*{nameof(ReimplementedProjectionPostSpec)}*PostProcessingAction*");
        await FluentActions.Awaiting(() => repo.FirstOrDefaultAsync(reimpl))
            .Should().ThrowAsync<NotSupportedException>()
            .WithMessage($"*{nameof(ReimplementedProjectionPostSpec)}*PostProcessingAction*");

        await FluentActions.Awaiting(() => repo.CountAsync(dual))
            .Should().ThrowAsync<NotSupportedException>()
            .WithMessage($"*{nameof(DoubleProjectionPostSpec)}*PostProcessingAction*");
        await FluentActions.Awaiting(() => repo.AnyAsync(dual))
            .Should().ThrowAsync<NotSupportedException>()
            .WithMessage($"*{nameof(DoubleProjectionPostSpec)}*PostProcessingAction*");
        await FluentActions.Awaiting(() => repo.FirstOrDefaultAsync(dual))
            .Should().ThrowAsync<NotSupportedException>()
            .WithMessage($"*{nameof(DoubleProjectionPostSpec)}*PostProcessingAction*");
    }
}
