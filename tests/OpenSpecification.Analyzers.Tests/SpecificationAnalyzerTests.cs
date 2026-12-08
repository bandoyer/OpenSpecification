using FluentAssertions;
using Xunit;
using static Tests.AnalyzerHarness;

namespace Tests;

public class MissingSelectorTests
{
    [Fact]
    public Task ReportsProjectionSubclassAndInlineSpecificationWithoutSelector() => VerifyAsync("""
        public class NamesSpec : Specification<Product, string> // OSPEC001
        {
            public NamesSpec() => Query.Where(p => p.Price > 1);
        }
        public class EmptySpec : Specification<Product, string> { } // OSPEC001
        public static class Inline
        {
            public static object Spec() => Specification.For<Product, string>(q => q.Where(p => p.Price > 1)); // OSPEC001
        }
        """);

    [Fact]
    public Task IgnoresSpecificationsThatMaySetTheirSelector() => VerifyAsync("""
        public class WithSelect : Specification<Product, string> { public WithSelect() => Query.Select(p => p.Name); }
        public class WithSelectMany : Specification<Product, string> { public WithSelectMany() => Query.SelectMany(p => p.Tags); }
        public class WithGroupBy : Specification<Product, string> { public WithGroupBy() => Query.GroupBy(p => p.Category).Select(g => g.Key); }
        public class ConditionalSelect : Specification<Product, string>
        {
            public ConditionalSelect(bool flag) { if (flag) Query.Select(p => p.Name); else Query.Select(p => p.Category); }
        }
        public class HelperSelect : Specification<Product, string>
        {
            public HelperSelect() => Configure();
            private void Configure() => Query.Select(p => p.Name);
        }
        public class EscapingQuery : Specification<Product, string>
        {
            public EscapingQuery() => Helpers.Project(Query);
        }
        public static class Helpers { public static void Project(ISpecificationBuilder<Product, string> q) => q.Select(p => p.Name); }
        public abstract class AbstractNames : Specification<Product, string> { }
        public class DerivedNames : AbstractNames { }
        public class EntityOnly : Specification<Product> { public EntityOnly() => Query.Where(p => p.Price > 1); }
        public static class Inline
        {
            public static object A() => Specification.For<Product, string>(q => q.Where(p => p.Price > 1).Select(p => p.Name));
            public static object B() => Specification.For<Product, string>(q => Helpers.Project(q));
            public static object C() => Specification.For<Product, string>(Helpers.Project);
            public static object D() => Specification.For<Product>(q => q.Where(p => p.Price > 1));
            public static object E() => new Specification<Product, string>();
            public static object F() => Specification.For<Product, string>(q => q.ApplyCriteria(new EntityOnly()).Select(p => p.Name));
        }
        """);

    [Fact]
    public Task ReportsGroupByWithoutGroupedSelect() => VerifyAsync("""
        public class GroupByOnly : Specification<Product, string> // OSPEC001
        {
            public GroupByOnly() => Query.GroupBy(p => p.Category);
        }
        public class GroupByHavingOrderTake : Specification<Product, string> // OSPEC001
        {
            public GroupByHavingOrderTake() => Query
                .GroupBy(p => p.Category)
                .Having(g => g.Count() > 1)
                .OrderBy(g => g.Key)
                .Take(5);
        }
        public class GroupByConditionalNoSelect : Specification<Product, string> // OSPEC001
        {
            public GroupByConditionalNoSelect(bool flag)
            {
                if (flag) Query.GroupBy(p => p.Category);
            }
        }
        public class GroupByHelperNoSelect : Specification<Product, string> // OSPEC001
        {
            public GroupByHelperNoSelect() => Configure();
            private void Configure() => Query.GroupBy(p => p.Category);
        }
        public class GroupByOtherSpecSelect : Specification<Product, string> // OSPEC001
        {
            public GroupByOtherSpecSelect()
            {
                Query.GroupBy(p => p.Category);
                new Specification<Product, string>().Query.GroupBy(p => p.Category).Select(g => g.Key);
            }
        }
        public class GroupByOtherSpecTwoArg : Specification<Product, string> // OSPEC001
        {
            public GroupByOtherSpecTwoArg()
            {
                Query.GroupBy(p => p.Category);
                new Specification<Product, string>().Query.GroupBy(p => p.Category, g => g.Key);
            }
        }
        public class GroupByLinqSelect : Specification<Product, string> // OSPEC001
        {
            public GroupByLinqSelect()
            {
                _ = new[] { 1, 2 }.Select(x => x.ToString()).ToList();
                Query.GroupBy(p => p.Category);
            }
        }
        public static class Inline
        {
            public static object Only() => Specification.For<Product, string>(q => q.GroupBy(p => p.Category)); // OSPEC001
            public static object Having() => Specification.For<Product, string>(q => q.GroupBy(p => p.Category).Having(g => g.Count() > 1)); // OSPEC001
            public static object OtherLambda() => Specification.For<Product, string>(q => // OSPEC001
            {
                q.GroupBy(p => p.Category);
                _ = Specification.For<Product, string>(o => o.GroupBy(p => p.Category).Select(g => g.Key));
            });
        }
        """);

    [Fact]
    public Task IgnoresValidGroupedSelectorsAndEscapingBuilders() => VerifyAsync("""
        public static class GroupHelpers
        {
            public static void ProjectGroup(IGroupedSpecificationBuilder<Product, string, string> g) => g.Select(x => x.Key);
            public static void Configure(Specification<Product, string> spec) => spec.Query.GroupBy(p => p.Category).Select(g => g.Key);
        }
        public class WithGroupBySelect : Specification<Product, string>
        {
            public WithGroupBySelect() => Query.GroupBy(p => p.Category).Select(g => g.Key);
        }
        public class WithGroupByHavingSelect : Specification<Product, string>
        {
            public WithGroupByHavingSelect() => Query.GroupBy(p => p.Category).Having(g => g.Count() > 0).OrderBy(g => g.Key).Select(g => g.Key);
        }
        public class WithGroupByTwoArg : Specification<Product, string>
        {
            public WithGroupByTwoArg() => Query.GroupBy(p => p.Category, g => g.Key);
        }
        public class WithGroupByConditionalSelect : Specification<Product, string>
        {
            public WithGroupByConditionalSelect(bool byCategory)
            {
                if (byCategory) Query.GroupBy(p => p.Category).Select(g => g.Key);
                else Query.GroupBy(p => p.Name).Select(g => g.Key);
            }
        }
        public class WithGroupByHelperSelect : Specification<Product, string>
        {
            public WithGroupByHelperSelect() => Configure();
            private void Configure() => Query.GroupBy(p => p.Category).Select(g => g.Key);
        }
        public class WithGroupByEscaped : Specification<Product, string>
        {
            public WithGroupByEscaped() => GroupHelpers.ProjectGroup(Query.GroupBy(p => p.Category));
        }
        public class WithGroupByLocalSelect : Specification<Product, string>
        {
            public WithGroupByLocalSelect()
            {
                var g = Query.GroupBy(p => p.Category);
                g.Select(x => x.Key);
            }
        }
        public class WithGroupByEscapedThis : Specification<Product, string>
        {
            public WithGroupByEscapedThis() => GroupHelpers.Configure(this);
        }
        public abstract class AbstractGrouped : Specification<Product, string>
        {
            protected AbstractGrouped() => Query.GroupBy(p => p.Category);
        }
        public class DerivedGrouped : AbstractGrouped { }
        public static class Inline
        {
            public static object GroupBySelect() => Specification.For<Product, string>(q => q.GroupBy(p => p.Category).Select(g => g.Key));
            public static object GroupByTwoArg() => Specification.For<Product, string>(q => q.GroupBy(p => p.Category, g => g.Key));
            public static object GroupByEscaped() => Specification.For<Product, string>(q => GroupHelpers.ProjectGroup(q.GroupBy(p => p.Category)));
            public static object GroupByConditional(bool byCategory) => Specification.For<Product, string>(q =>
            {
                if (byCategory) q.GroupBy(p => p.Category).Select(g => g.Key);
                else q.GroupBy(p => p.Name).Select(g => g.Key);
            });
        }
        """);

    [Fact]
    public Task IgnoresTwoArgGroupByWhenConsumerShadowsGroupedResultInterface() => VerifyAsync("""
        namespace OpenSpecification
        {
            internal interface IGroupedResultSpecificationBuilder<T, TResult> { }
        }
        namespace ShadowedConsumer
        {
            public class TwoArgShadowed : global::OpenSpecification.Specification<Product, string>
            {
                public TwoArgShadowed() => Query.GroupBy(p => p.Category, g => g.Key);
            }
            public static class InlineShadowed
            {
                public static object Spec() => global::OpenSpecification.Specification.For<Product, string>(q => q.GroupBy(p => p.Category, g => g.Key));
            }
        }
        """);

    [Fact]
    public async Task MessageNamesTheSpecificationAndTheFix()
    {
        var diagnostics = await AnalyzeAsync("public class NamesSpec : Specification<Product, string> { }");

        diagnostics.Should().ContainSingle().Which.GetMessage().Should().Be(
            "Specification 'NamesSpec' projects to 'string' but never calls Select, SelectMany or GroupBy(...).Select(...), so evaluating it throws SelectorNotFoundException. Add Query.Select(...), Query.SelectMany(...) or Query.GroupBy(...).Select(...).");
    }
}

public class EntityOrderWithProjectionOrderTests
{
    [Fact]
    public Task ReportsEntityOrderWithDistinctOrPostProjectionOrder() => VerifyAsync("""
        public class DistinctNames : Specification<Product, string>
        {
            public DistinctNames()
            {
                Query.OrderBy(p => p.Name); // OSPEC002
                Query.Select(p => p.Name).Distinct();
            }
        }
        public class EntityDistinctNames : Specification<Product, string>
        {
            public EntityDistinctNames()
            {
                Query.Where(p => p.Price > 0).OrderByDescending(p => p.Price).Distinct(); // OSPEC002
                Query.Select(p => p.Name);
            }
        }
        public static class Inline
        {
            public static object Spec() => Specification.For<Product, string>(q =>
            {
                q.OrderBy(p => p.Price); // OSPEC002
                q.Select(p => p.Name).OrderBy(n => n);
            });
        }
        """);

    [Fact]
    public Task IgnoresValidOrdering() => VerifyAsync("""
        public class PostProjectionOnly : Specification<Product, string>
        {
            public PostProjectionOnly() => Query.Select(p => p.Name).Distinct().OrderBy(n => n);
        }
        public class EntityOrderOnly : Specification<Product, string>
        {
            public EntityOrderOnly() { Query.OrderBy(p => p.Price); Query.Select(p => p.Name); }
        }
        public class EntityDistinct : Specification<Product>
        {
            public EntityDistinct() { Query.OrderBy(p => p.Price); Query.Distinct(); }
        }
        public class ConditionalDistinct : Specification<Product, string>
        {
            public ConditionalDistinct(bool flag) { Query.OrderBy(p => p.Price); Query.Select(p => p.Name).Distinct(flag); }
        }
        public class ConditionalOrder : Specification<Product, string>
        {
            public ConditionalOrder(bool flag) { Query.OrderBy(p => p.Price, flag); Query.Select(p => p.Name).Distinct(); }
        }
        public class Grouped : Specification<Product, string>
        {
            public Grouped() { Query.OrderBy(p => p.Price); Query.GroupBy(p => p.Category).Select(g => g.Key).Distinct(); }
        }
        """);

    [Fact]
    public async Task MessageNamesBothCallsAndTheFix()
    {
        var diagnostics = await AnalyzeAsync("""
            public class S : Specification<Product, string> { public S() { Query.OrderBy(p => p.Price); Query.Select(p => p.Name).OrderBy(n => n); } }
            """);

        diagnostics.Should().ContainSingle().Which.GetMessage().Should().Be(
            "Specification 'S' orders entities with OrderBy and also orders the projected results with Select(...).OrderBy(...), so evaluating it throws NotSupportedException. Order after the projection with Query.Select(...).OrderBy(...), or remove the entity OrderBy.");
    }
}

public class PagedWithSkipTakeTests
{
    [Fact]
    public Task ReportsPagedCallsOnSpecificationsThatSetSkipOrTake() => VerifyAsync("""
        public class FirstTen : Specification<Product> { public FirstTen() => Query.Where(p => p.Price > 0).Take(10); }
        public class SkipFive : Specification<Product> { public SkipFive() => Query.Skip(5); }
        public class GroupTake : Specification<Product, string> { public GroupTake() => Query.GroupBy(p => p.Category).Take(2).Select(g => g.Key); }
        public class ProjectedTake : Specification<Product, string> { public ProjectedTake() => Query.Select(p => p.Name).Take(3); }
        public class Derived : FirstTen { }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, ShopContext db, InMemoryRepository<Product> memory, IPagingFilter filter, List<Product> products)
            {
                await repo.PagedListAsync(new FirstTen(), filter); // OSPEC003
                await db.Products.ToPagedListAsync(new SkipFive(), filter); // OSPEC003
                await memory.PagedListAsync(new GroupTake(), filter); // OSPEC003
                await repo.PagedListAsync(new ProjectedTake(), filter); // OSPEC003
                new FirstTen().EvaluatePaged(products, filter); // OSPEC003
                var derived = new Derived();
                derived.EvaluatePaged(products, filter); // OSPEC003
                await repo.PagedListAsync(Specification.For<Product>(q => q.Take(5)), filter); // OSPEC003
            }
        }
        """);

    [Fact]
    public Task IgnoresSpecificationsThatMayNotSetSkipOrTake() => VerifyAsync("""
        public class FirstTen : Specification<Product> { public FirstTen() => Query.Take(10); }
        public class MaybeTake : Specification<Product> { public MaybeTake(bool flag) => Query.Take(10, flag); }
        public class ConstantCondition : Specification<Product> { public ConstantCondition() => Query.Take(10, condition: true); }
        public class IfTake : Specification<Product> { public IfTake(bool flag) { if (flag) Query.Take(10); } }
        public class OneConstructorTakes : Specification<Product>
        {
            public OneConstructorTakes() { }
            public OneConstructorTakes(int take) => Query.Take(take);
        }
        public class HelperTake : Specification<Product> { public HelperTake() => Apply(); void Apply() => Query.Take(10); }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, IPagingFilter filter, ISpecification<Product> unknown, OneConstructorTakes either)
            {
                await repo.ListAsync(new FirstTen());
                await repo.PagedListAsync(new MaybeTake(true), filter);
                await repo.PagedListAsync(new ConstantCondition(), filter);
                await repo.PagedListAsync(new IfTake(true), filter);
                await repo.PagedListAsync(new OneConstructorTakes(), filter);
                await repo.PagedListAsync(either, filter);
                await repo.PagedListAsync(new HelperTake(), filter);
                await repo.PagedListAsync(unknown, filter);
                await repo.PagedListAsync(Specification.For<Product>(q => q.Take(5, false)), filter);
            }
        }
        """);

    [Fact]
    public async Task ReportsTheConstructorACreationCalls()
    {
        var diagnostics = await VerifyAsync("""
            public class OneConstructorTakes : Specification<Product>
            {
                public OneConstructorTakes() { }
                public OneConstructorTakes(int take) => Query.Take(take);
                public OneConstructorTakes(string _) : this(10) { }
            }
            public static class Calls
            {
                public static async Task Run(ProductRepository repo, IPagingFilter filter)
                {
                    await repo.PagedListAsync(new OneConstructorTakes(), filter);
                    await repo.PagedListAsync(new OneConstructorTakes(3), filter); // OSPEC003
                    await repo.PagedListAsync(new OneConstructorTakes("x"), filter); // OSPEC003
                }
            }
            """);

        diagnostics[0].GetMessage().Should().Be(
            "Specification 'OneConstructorTakes' sets Take, so PagedListAsync throws ArgumentException. Remove Skip and Take from the specification and pass an IPagingFilter to PagedListAsync.");
    }
}

public class PostProcessingNotSupportedTests
{
    [Fact]
    public Task ReportsEveryRejectingExecutionPath() => VerifyAsync("""
        public class Reversed : Specification<Product> { public Reversed() => Query.PostProcessingAction(items => items.Reverse()); }
        public class ReversedNames : Specification<Product, string>
        {
            public ReversedNames() { Query.Select(p => p.Name); Query.PostProcessingAction(items => items.Reverse()); }
        }
        public class EntityReversedNames : Specification<Product, string>
        {
            public EntityReversedNames() { Query.Select(p => p.Name); ((ISpecificationBuilder<Product>)Query).PostProcessingAction(items => items.Reverse()); }
        }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, ShopContext db, InMemoryRepository<Product> memory, IPagingFilter filter, List<Product> products)
            {
                await repo.FirstOrDefaultAsync(new Reversed()); // OSPEC004
                await repo.SingleOrDefaultAsync(new Reversed()); // OSPEC004
                await repo.CountAsync(new Reversed()); // OSPEC004
                await repo.AnyAsync(new Reversed()); // OSPEC004
                _ = repo.AsAsyncEnumerable(new Reversed()); // OSPEC004
                await repo.PagedListAsync(new Reversed(), filter); // OSPEC004
                await repo.ExecuteDeleteAsync(new Reversed()); // OSPEC004
                await repo.ExecuteUpdateAsync(new Reversed(), s => s.SetProperty(p => p.Price, 1m)); // OSPEC004
                await repo.DeleteRangeAsync(new Reversed()); // OSPEC004
                await memory.CountAsync(new ReversedNames()); // OSPEC004
                await memory.FirstOrDefaultAsync(new ReversedNames()); // OSPEC004
                await db.Products.ToPagedListAsync(new ReversedNames(), filter); // OSPEC004
                await db.Products.AnyAsync(new Reversed()); // OSPEC004
                new Reversed().EvaluatePaged(products, filter); // OSPEC004
                await repo.ListAsync(new EntityReversedNames()); // OSPEC004
                await db.Products.ToListAsync(new EntityReversedNames()); // OSPEC004
                await db.Products.ToEnumerableAsync(new EntityReversedNames()); // OSPEC004
                await repo.CountAsync(Specification.For<Product>(q => q.PostProcessingAction(x => x))); // OSPEC004
            }
        }
        """);

    [Fact]
    public Task IgnoresSupportedPaths() => VerifyAsync("""
        public class Reversed : Specification<Product> { public Reversed() => Query.PostProcessingAction(items => items.Reverse()); }
        public class ReversedNames : Specification<Product, string>
        {
            public ReversedNames() { Query.Select(p => p.Name); Query.PostProcessingAction(items => items.Reverse()); }
        }
        public class Plain : Specification<Product> { public Plain() => Query.Where(p => p.Price > 0); }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, ShopContext db, InMemoryRepository<Product> memory, List<Product> products, Func<IEnumerable<Product>, IEnumerable<Product>>? maybe)
            {
                await repo.ListAsync(new Reversed());
                await repo.ListAsync(new ReversedNames());
                await db.Products.ToListAsync(new ReversedNames());
                await db.Products.ToEnumerableAsync(new Reversed());
                await memory.ListAsync(new ReversedNames());
                new Reversed().Evaluate(products);
                await repo.CountAsync(new Plain());
                await repo.DeleteRangeAsync(products);
                await repo.CountAsync(Specification.For<Product>(q => { if (maybe is not null) q.PostProcessingAction(maybe); }));
            }
        }
        """);

    [Fact]
    public async Task MessageNamesTheMethodAndTheFix()
    {
        var diagnostics = await AnalyzeAsync("""
            public class Reversed : Specification<Product> { public Reversed() => Query.PostProcessingAction(items => items.Reverse()); }
            public static class Calls { public static Task<int> Run(ProductRepository repo) => repo.CountAsync(new Reversed()); }
            """);

        diagnostics.Should().ContainSingle().Which.GetMessage().Should().Be(
            "Specification 'Reversed' defines a PostProcessingAction, which CountAsync doesn't support, so it throws NotSupportedException. Remove the PostProcessingAction, or use ListAsync, ToListAsync, ToEnumerableAsync or Evaluate.");
    }
}

public class DuplicateCallTests
{
    [Fact]
    public Task ReportsTheSecondUnconditionalCall() => VerifyAsync("""
        public class Twice : Specification<Product>
        {
            public Twice()
            {
                Query.Take(10);
                Query.Where(p => p.Price > 0).Take(20); // OSPEC005
                Query.Skip(1);
                Query.Skip(2); // OSPEC005
                Query.OrderBy(p => p.Name).ThenBy(p => p.Price);
                Query.OrderByDescending(p => p.Price); // OSPEC005
            }
        }
        public class Projected : Specification<Product, string>
        {
            public Projected()
            {
                Query.Select(p => p.Name).OrderBy(n => n).Take(5);
                Query.Select(p => p.Name).OrderByDescending(n => n.Length); // OSPEC005
            }
        }
        public class TwoGroups : Specification<Product, string>
        {
            public TwoGroups()
            {
                Query.GroupBy(p => p.Category).Select(g => g.Key);
                Query.GroupBy(p => p.Name).Select(g => g.Key); // OSPEC005
            }
        }
        public static class Inline
        {
            public static object Spec() => Specification.For<Product>(q => q.Take(1).Take(2)); // OSPEC005
        }
        """);

    [Fact]
    public Task IgnoresConditionalAndSeparateConstructors() => VerifyAsync("""
        public class Ordered : Specification<Product>
        {
            public Ordered(bool flag)
            {
                Query.OrderBy(p => p.Name).ThenBy(p => p.Price).ThenByDescending(p => p.Id);
                if (flag) Query.OrderBy(p => p.Price);
                Query.Take(10, flag);
                Query.Take(20);
                Query.Skip(1, condition: false);
                Query.Skip(2);
            }
            public Ordered() { Query.Take(5); }
            public void Again() => Query.Take(6);
        }
        """);

    [Fact]
    public async Task OrderMessageSuggestsThenBy()
    {
        var diagnostics = await AnalyzeAsync("""
            public class S : Specification<Product> { public S() { Query.OrderBy(p => p.Name); Query.OrderBy(p => p.Price); } }
            """);

        diagnostics.Should().ContainSingle().Which.GetMessage().Should().Be(
            "Specification 'S' calls OrderBy a second time, so it throws DuplicateOrderChainException. Use ThenBy or ThenByDescending for secondary ordering.");
    }
}

public class ConcurrentSelectorsTests
{
    [Fact]
    public Task ReportsSelectWithSelectMany() => VerifyAsync("""
        public class Both : Specification<Product, string>
        {
            public Both()
            {
                Query.Select(p => p.Name);
                Query.SelectMany(p => p.Tags); // OSPEC006
            }
        }
        public class OneOrOther : Specification<Product, string>
        {
            public OneOrOther(bool many)
            {
                if (many) Query.SelectMany(p => p.Tags); else Query.Select(p => p.Name);
            }
        }
        public static class Inline
        {
            public static object Spec() => Specification.For<Product, string>(q =>
            {
                q.SelectMany(p => p.Tags);
                q.Select(p => p.Name); // OSPEC006
            });
        }
        """);
}

public class DescriptorTests
{
    [Fact]
    public void EveryRuleIsAWarningWithAHelpLink()
    {
        var rules = new OpenSpecification.Analyzers.SpecificationAnalyzer().SupportedDiagnostics;

        rules.Select(rule => rule.Id).Should().Equal("OSPEC001", "OSPEC002", "OSPEC003", "OSPEC004", "OSPEC005", "OSPEC006");
        rules.Should().OnlyContain(rule => rule.DefaultSeverity == Microsoft.CodeAnalysis.DiagnosticSeverity.Warning
            && rule.IsEnabledByDefault
            && rule.Category == "Usage"
            && rule.HelpLinkUri == "https://github.com/bandoyer/OpenSpecification/blob/main/docs/usage/analyzers.md#" + rule.Id.ToLowerInvariant());
    }
}

public class ReviewEdgeTests
{
    [Fact]
    public Task CallsAfterAnEarlyExitAreConditional() => VerifyAsync("""
        public class Guarded : Specification<Product> { public Guarded(bool limited) { if (!limited) return; Query.Take(10); } }
        public class Duplicate : Specification<Product> { public Duplicate(bool again) { Query.Take(2); if (!again) return; Query.Take(3); } }
        public class Thrown : Specification<Product> { public Thrown(bool ok) { if (!ok) throw new ArgumentException(); Query.Skip(1); } }
        public class LambdaReturn : Specification<Product> { public LambdaReturn() { Func<int> f = () => { return 1; }; Query.Take(f()); } }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, IPagingFilter filter)
            {
                await repo.PagedListAsync(new Guarded(true), filter);
                await repo.PagedListAsync(new Thrown(true), filter);
                await repo.PagedListAsync(new LambdaReturn(), filter); // OSPEC003
                await repo.PagedListAsync(Specification.For<Product>(q => { if (filter.Page is null) return; q.Take(5); }), filter);
            }
        }
        """);

    [Fact]
    public Task SkipZeroAndNegativeTakeDontTrapPagedQueries() => VerifyAsync("""
        public class FirstPage : Specification<Product> { public FirstPage() => Query.Skip(0); }
        public class NoTake : Specification<Product> { public NoTake() => Query.Take(-1); }
        public class TakeZero : Specification<Product> { public TakeZero() => Query.Take(0); }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, IPagingFilter filter)
            {
                await repo.PagedListAsync(new FirstPage(), filter);
                await repo.PagedListAsync(new NoTake(), filter);
                await repo.PagedListAsync(new TakeZero(), filter); // OSPEC003
            }
        }
        """);

    [Fact]
    public Task FollowsBaseInitializersAndMixedPagingConstructors() => VerifyAsync("""
        public class Base : Specification<Product>
        {
            public Base() { }
            public Base(int take) => Query.Take(take);
        }
        public class Derived : Base { public Derived() : base(10) { } }
        public class EitherPaged : Specification<Product>
        {
            public EitherPaged() => Query.Skip(1);
            public EitherPaged(int take) => Query.Take(take);
        }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, IPagingFilter filter, EitherPaged either, Base unknown)
            {
                await repo.PagedListAsync(new Derived(), filter); // OSPEC003
                await repo.PagedListAsync(either, filter); // OSPEC003
                await repo.PagedListAsync(unknown, filter);
            }
        }
        """);
}

public class ReviewEdgeTests2
{
    [Fact]
    public Task AConditionGuardsOnlyItsOwnCall() => VerifyAsync("""
        public class FilteredTake : Specification<Product> { public FilteredTake(bool on) => Query.Where(p => p.Price > 0, on).Take(10); }
        public class FilteredDupTake : Specification<Product> { public FilteredDupTake(bool on) => Query.Where(p => p.Price > 0, on).Take(10).Take(20); } // OSPEC005
        public class FilteredOrderDistinct : Specification<Product, string>
        {
            public FilteredOrderDistinct(bool on) => Query.Where(p => p.Price > 0, on).OrderBy(p => p.Name).Select(p => p.Name).Distinct(); // OSPEC002
        }
        public class FilteredBoth : Specification<Product, string>
        {
            public FilteredBoth(bool on)
            {
                Query.Where(p => p.Price > 0, on).Select(p => p.Name);
                Query.Where(p => p.Price > 0, on).SelectMany(p => p.Tags); // OSPEC006
            }
        }
        public class FilteredPost : Specification<Product> { public FilteredPost(bool on) => Query.Where(p => p.Price > 0, on).PostProcessingAction(x => x.Reverse()); }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, IPagingFilter filter, bool flag)
            {
                await repo.PagedListAsync(new FilteredTake(flag), filter); // OSPEC003
                await repo.CountAsync(new FilteredPost(flag)); // OSPEC004
            }
        }
        """);

    [Fact]
    public Task ChainedConstructorsShareOneSpecification() => VerifyAsync("""
        public class Chained : Specification<Product>
        {
            public Chained() => Query.Take(10);
            public Chained(int skip) : this() => Query.Take(skip); // OSPEC005
            public Chained(string name) : this() => Query.Skip(5);
        }
        public class BasePaged : Specification<Product> { public BasePaged() => Query.OrderBy(p => p.Name); }
        public class DerivedPaged : BasePaged { public DerivedPaged() => Query.OrderBy(p => p.Price); } // OSPEC005
        public class DerivedThenBy : BasePaged { public DerivedThenBy(bool on) : base() => Query.OrderBy(p => p.Price, on); }
        """);

    [Fact]
    public Task ReportsDuplicateGroupedOrders() => VerifyAsync("""
        public class DupGroupOrder : Specification<Product, string>
        {
            public DupGroupOrder() => Query.GroupBy(p => p.Category).OrderBy(g => g.Key).OrderBy(g => g.Count()).Select(g => g.Key); // OSPEC005
        }
        public class DupGroupedResultOrder : Specification<Product, string>
        {
            public DupGroupedResultOrder() => Query.GroupBy(p => p.Category).Select(g => g.Key).OrderBy(k => k).OrderByDescending(k => k.Length); // OSPEC005
        }
        public class GroupedThenBy : Specification<Product, string>
        {
            public GroupedThenBy() => Query.GroupBy(p => p.Category).OrderBy(g => g.Key).ThenBy(g => g.Count()).Select(g => g.Key).OrderBy(k => k).ThenBy(k => k.Length);
        }
        """);

    [Fact]
    public Task OnlyTheSpecificationsOwnSelectorCounts() => VerifyAsync("""
        public static class SpecHelpers { public static void Project(Specification<Product, string> spec) => spec.Query.Select(p => p.Name); }
        public class ValidViaThis : Specification<Product, string> { public ValidViaThis() => SpecHelpers.Project(this); }
        public class ComposedWithoutOwnSelect : Specification<Product, string> // OSPEC001
        {
            public ComposedWithoutOwnSelect() => Query.ApplyCriteria(Specification.For<Product, int>(o => o.Where(p => p.Price > 0).Select(p => p.Id)));
        }
        public class OtherSpecSelect : Specification<Product, string> // OSPEC001
        {
            public OtherSpecSelect() => new Specification<Product, string>().Query.Select(p => p.Name);
        }
        public static class Inline
        {
            public static object Spec() => Specification.For<Product, string>(q => // OSPEC001
                q.ApplyCriteria(Specification.For<Product, int>(o => o.Where(p => p.Price > 0).Select(p => p.Id))));
        }
        """);
}
