using FluentAssertions;
using Microsoft.CodeAnalysis.Diagnostics;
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
            public Grouped() => Query.GroupBy(p => p.Category).Select(g => g.Key).Distinct().OrderBy(k => k);
        }
        public class GroupOrderOnly : Specification<Product, string>
        {
            public GroupOrderOnly() => Query.GroupBy(p => p.Category).OrderBy(g => g.Key).ThenBy(g => g.Count()).Select(g => g.Key);
        }
        public class ConditionalGroupBy : Specification<Product, string>
        {
            public ConditionalGroupBy(bool grouped)
            {
                if (grouped) Query.GroupBy(p => p.Category).Select(g => g.Key);
                else { Query.OrderBy(p => p.Price); Query.Select(p => p.Name); }
            }
        }
        public class GroupSkipAndTake : Specification<Product, string>
        {
            public GroupSkipAndTake() => Query.GroupBy(p => p.Category).Skip(1).Take(5).Select(g => g.Key);
        }
        public class GroupedResultSkipAndTake : Specification<Product, string>
        {
            public GroupedResultSkipAndTake() => Query.GroupBy(p => p.Category).Select(g => g.Key).Skip(1).Take(5);
        }
        """);

    [Fact]
    public Task ReportsGroupByOrderingAndPagingConflicts() => VerifyAsync("""
        public class EntityOrderBeforeGroupBy : Specification<Product, string>
        {
            public EntityOrderBeforeGroupBy()
            {
                Query.OrderBy(p => p.Price); // OSPEC002
                Query.GroupBy(p => p.Category).Select(g => g.Key);
            }
        }
        public class EntitySkipBeforeGroupBy : Specification<Product, string>
        {
            public EntitySkipBeforeGroupBy()
            {
                Query.Skip(0); // OSPEC002
                Query.GroupBy(p => p.Category).Select(g => g.Key);
            }
        }
        public class EntityTakeBeforeGroupBy : Specification<Product, string>
        {
            public EntityTakeBeforeGroupBy()
            {
                Query.Take(5); // OSPEC002
                Query.GroupBy(p => p.Category, g => g.Key);
            }
        }
        public class GroupOrderWithDistinct : Specification<Product, string>
        {
            public GroupOrderWithDistinct()
            {
                Query.GroupBy(p => p.Category)
                    .OrderBy(g => g.Key) // OSPEC002
                    .Select(g => g.Key)
                    .Distinct();
            }
        }
        public class PreDistinctWithGroupOrder : Specification<Product, string>
        {
            public PreDistinctWithGroupOrder()
            {
                Query.Distinct();
                Query.GroupBy(p => p.Category)
                    .OrderByDescending(g => g.Key) // OSPEC002
                    .Select(g => g.Key);
            }
        }
        public class GroupOrderWithPostSelectOrder : Specification<Product, string>
        {
            public GroupOrderWithPostSelectOrder()
            {
                Query.GroupBy(p => p.Category)
                    .OrderBy(g => g.Key) // OSPEC002
                    .Select(g => g.Key)
                    .OrderBy(k => k);
            }
        }
        public static class Inline
        {
            public static object GroupedConflict() => Specification.For<Product, string>(q =>
            {
                q.OrderBy(p => p.Price); // OSPEC002
                q.GroupBy(p => p.Category).Select(g => g.Key);
            });
        }
        """);

    [Fact]
    public Task ReportsChainedConstructorOrderAndGroupConflictsWithoutReReportingBase() => VerifyAsync("""
        public abstract class BaseOrder : Specification<Product, string>
        {
            protected BaseOrder() => Query.OrderBy(p => p.Price);
        }
        public class DerivedDistinct : BaseOrder
        {
            public DerivedDistinct() => Query.Select(p => p.Name).Distinct(); // OSPEC002
        }
        public class DerivedGroupBy : BaseOrder
        {
            public DerivedGroupBy() => Query.GroupBy(p => p.Category).Select(g => g.Key); // OSPEC002
        }
        public class ThisChained : Specification<Product, string>
        {
            public ThisChained() => Query.Skip(2);
            public ThisChained(bool _) : this() => Query.GroupBy(p => p.Category).Select(g => g.Key); // OSPEC002
        }
        public class BaseAlreadyBroken : Specification<Product, string>
        {
            public BaseAlreadyBroken()
            {
                Query.OrderBy(p => p.Price); // OSPEC002
                Query.Select(p => p.Name).Distinct();
            }
        }
        public class DerivedDoesNotRepeatBaseConflict : BaseAlreadyBroken
        {
            public DerivedDoesNotRepeatBaseConflict() => Query.Where(p => p.Price > 0);
        }
        """);

    [Fact]
    public async Task GroupByConflictMessageNamesTheProblemAndFix()
    {
        var diagnostics = await AnalyzeAsync("""
            public class S : Specification<Product, string> { public S() { Query.GroupBy(p => p.Category).OrderBy(g => g.Key).Select(g => g.Key).OrderBy(k => k); } }
            """);

        diagnostics.Should().ContainSingle().Which.GetMessage().Should().Be(
            "Specification 'S' combines group OrderBy with post-select OrderBy, so evaluating it throws NotSupportedException. Keep either group OrderBy or post-select OrderBy.");
    }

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

    [Fact]
    public Task ReportsGroupByWithSelectOrSelectManyAndChainedConstructors() => VerifyAsync("""
        public class GroupByAndSelect : Specification<Product, string>
        {
            public GroupByAndSelect()
            {
                Query.GroupBy(p => p.Category).Select(g => g.Key);
                Query.Select(p => p.Name); // OSPEC006
            }
        }
        public class SelectManyAndGroupBy : Specification<Product, string>
        {
            public SelectManyAndGroupBy()
            {
                Query.SelectMany(p => p.Tags);
                Query.GroupBy(p => p.Category, g => g.Key); // OSPEC006
            }
        }
        public class BaseSelect : Specification<Product, string>
        {
            public BaseSelect() => Query.Select(p => p.Name);
        }
        public class DerivedSelectMany : BaseSelect
        {
            public DerivedSelectMany() => Query.SelectMany(p => p.Tags); // OSPEC006
        }
        public class DerivedGroupBy : BaseSelect
        {
            public DerivedGroupBy() => Query.GroupBy(p => p.Category).Select(g => g.Key); // OSPEC006
        }
        public class ThisChainedSelectors : Specification<Product, string>
        {
            public ThisChainedSelectors() => Query.Select(p => p.Name);
            public ThisChainedSelectors(int _) : this() => Query.SelectMany(p => p.Tags); // OSPEC006
        }
        public class BaseAlreadyBoth : Specification<Product, string>
        {
            public BaseAlreadyBoth()
            {
                Query.Select(p => p.Name);
                Query.SelectMany(p => p.Tags); // OSPEC006
            }
        }
        public class DerivedDoesNotRepeatBaseBoth : BaseAlreadyBoth
        {
            public DerivedDoesNotRepeatBaseBoth() => Query.Where(p => p.Price > 0);
        }
        public static class Inline
        {
            public static object GroupAndSelect() => Specification.For<Product, string>(q =>
            {
                q.Select(p => p.Name);
                q.GroupBy(p => p.Category).Select(g => g.Key); // OSPEC006
            });
        }
        """);

    [Fact]
    public async Task MessageNamesBothSelectors()
    {
        var diagnostics = await AnalyzeAsync("""
            public class S : Specification<Product, string> { public S() { Query.GroupBy(p => p.Category).Select(g => g.Key); Query.Select(p => p.Name); } }
            """);

        diagnostics.Should().ContainSingle().Which.GetMessage().Should().Be(
            "Specification 'S' calls both GroupBy and Select, so evaluating it throws ConcurrentSelectorsException. Keep one selector.");
    }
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
        public class CoalesceThrown : Specification<Product, string>
        {
            public CoalesceThrown(string? name)
            {
                _ = name ?? throw new ArgumentNullException(nameof(name));
                Query.OrderBy(p => p.Price); // OSPEC002
                Query.Select(p => p.Name).Distinct();
            }
        }
        public class GuardedDup : Specification<Product>
        {
            public GuardedDup(int take)
            {
                if (take <= 0) throw new ArgumentOutOfRangeException(nameof(take));
                Query.Take(take);
                Query.Take(take); // OSPEC005
            }
        }
        public class GuardedBothSelectors : Specification<Product, string>
        {
            public GuardedBothSelectors(bool ok)
            {
                if (!ok) throw new ArgumentException();
                Query.Select(p => p.Name);
                Query.SelectMany(p => p.Tags); // OSPEC006
            }
        }
        public class GuardedPost : Specification<Product>
        {
            public GuardedPost(bool ok)
            {
                if (!ok) throw new ArgumentException();
                Query.PostProcessingAction(x => x.Reverse());
            }
        }
        public class LambdaReturn : Specification<Product> { public LambdaReturn() { Func<int> f = () => { return 1; }; Query.Take(f()); } }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, IPagingFilter filter)
            {
                await repo.PagedListAsync(new Guarded(true), filter);
                await repo.PagedListAsync(new Thrown(true), filter); // OSPEC003
                await repo.CountAsync(new GuardedPost(true)); // OSPEC004
                await repo.PagedListAsync(new LambdaReturn(), filter); // OSPEC003
                await repo.PagedListAsync(Specification.For<Product>(q => { if (filter.Page is null) return; q.Take(5); }), filter);
                await repo.PagedListAsync(Specification.For<Product>(q => { if (filter.Page is null) throw new ArgumentException(); q.Take(5); }), filter); // OSPEC003
            }
        }
        """);

    [Fact]
    public Task SkipZeroIsTheOnlyNonTrappingConstantForPagedQueries() => VerifyAsync("""
        public class FirstPage : Specification<Product> { public FirstPage() => Query.Skip(0); }
        public class NegativeSkip : Specification<Product> { public NegativeSkip() => Query.Skip(-1); }
        public class NegativeTake : Specification<Product> { public NegativeTake() => Query.Take(-1); }
        public class TakeZero : Specification<Product> { public TakeZero() => Query.Take(0); }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, IPagingFilter filter)
            {
                await repo.PagedListAsync(new FirstPage(), filter);
                await repo.PagedListAsync(new NegativeSkip(), filter); // OSPEC003
                await repo.PagedListAsync(new NegativeTake(), filter); // OSPEC003
                await repo.PagedListAsync(new TakeZero(), filter); // OSPEC003
            }
        }
        """);

    [Fact]
    public Task ResolvesSingleAssignmentLocalsAndIgnoresUpcastGroupOrProjectedPaging() => VerifyAsync("""
        public class FirstTen : Specification<Product> { public FirstTen() => Query.Take(10); }
        public class GroupTake : Specification<Product, string> { public GroupTake() => Query.GroupBy(p => p.Category).Take(2).Select(g => g.Key); }
        public class GroupSkip : Specification<Product, string> { public GroupSkip() => Query.GroupBy(p => p.Category).Select(g => g.Key).Skip(1); }
        public class ProjectedTake : Specification<Product, string> { public ProjectedTake() => Query.Select(p => p.Name).Take(3); }
        public class ProjectedSkip : Specification<Product, string> { public ProjectedSkip() => Query.Select(p => p.Name).Skip(2); }
        public class OneConstructorTakes : Specification<Product>
        {
            public OneConstructorTakes() { }
            public OneConstructorTakes(int take) => Query.Take(take);
        }
        public class MixedEntityAndGroupTake : Specification<Product, string>
        {
            public MixedEntityAndGroupTake() { Query.Take(10); Query.Select(p => p.Name); }
            public MixedEntityAndGroupTake(int take) => Query.GroupBy(p => p.Category).Take(take).Select(g => g.Key);
        }
        public static class Calls
        {
            private static void Mutate(ref ISpecification<Product> s) => s = new OneConstructorTakes();

            public static async Task Run(ProductRepository repo, ShopContext db, IPagingFilter filter, List<Product> products, bool flag, MixedEntityAndGroupTake mixed)
            {
                var inlineTake = Specification.For<Product>(q => q.Take(5));
                await repo.PagedListAsync(inlineTake, filter); // OSPEC003

                ISpecification<Product> interfaceInlineTake = Specification.For<Product>(q => q.Take(5));
                await repo.PagedListAsync(interfaceInlineTake, filter); // OSPEC003
                interfaceInlineTake.EvaluatePaged(products, filter); // OSPEC003

                var inlinePost = Specification.For<Product>(q => q.PostProcessingAction(items => items));
                await repo.CountAsync(inlinePost); // OSPEC004

                var ctorTake = new OneConstructorTakes(3);
                await repo.PagedListAsync(ctorTake, filter); // OSPEC003

                var ctorSafe = new OneConstructorTakes();
                await repo.PagedListAsync(ctorSafe, filter);

                var reassigned = Specification.For<Product>(q => q.Take(5));
                if (flag) reassigned = Specification.For<Product>(q => q.Where(p => p.Price > 0));
                await repo.PagedListAsync(reassigned, filter);

                ISpecification<Product> refPassed = Specification.For<Product>(q => q.Take(5));
                if (flag) Mutate(ref refPassed);
                await repo.PagedListAsync(refPassed, filter);

                var captured = Specification.For<Product>(q => q.Take(5));
                Action reassignLater = () => captured = Specification.For<Product>(q => q.Where(p => p.Price > 0));
                await repo.PagedListAsync(captured, filter);
                reassignLater();

                var conditional = flag ? Specification.For<Product>(q => q.Take(5)) : Specification.For<Product>(q => q.Where(p => p.Price > 0));
                await repo.PagedListAsync(conditional, filter);

                // Upcast grouped/projected specs do not trigger OSPEC003 on ISpecification<T> paged calls.
                await repo.PagedListAsync((ISpecification<Product>)new GroupTake(), filter);
                await db.Products.ToPagedListAsync((ISpecification<Product>)new GroupSkip(), filter);
                await repo.PagedListAsync((ISpecification<Product>)new ProjectedTake(), filter);
                await db.Products.ToPagedListAsync((ISpecification<Product>)new ProjectedSkip(), filter);
                ((ISpecification<Product>)new GroupTake()).EvaluatePaged(products, filter);
                ((Specification<Product>)new GroupTake()).EvaluatePaged(products, filter);
                ((ISpecification<Product>)new ProjectedTake()).EvaluatePaged(products, filter);
                ISpecification<Product> upcastGroupLocal = new GroupTake();
                await repo.PagedListAsync(upcastGroupLocal, filter);
                await repo.PagedListAsync((ISpecification<Product>)mixed, filter);

                // Projection paged calls and upcast entity paging still report OSPEC003.
                await repo.PagedListAsync((ISpecification<Product>)new FirstTen(), filter); // OSPEC003
                new GroupTake().EvaluatePaged(products, filter); // OSPEC003
                new ProjectedTake().EvaluatePaged(products, filter); // OSPEC003
                ISpecification<Product, string> projGroupLocal = new GroupTake();
                projGroupLocal.EvaluatePaged(products, filter); // OSPEC003
                await repo.PagedListAsync(mixed, filter); // OSPEC003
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

    [Fact]
    public Task FollowsImplicitBaseAndPrimaryConstructorTrapsAndChainedCalls() => VerifyAsync("""
        public class MixedBase : Specification<Product>
        {
            public MixedBase() => Query.Take(10);
            public MixedBase(bool _) { }
            public MixedBase(int take) => Query.Take(take);
        }
        public class ImplicitDerived : MixedBase { }
        public class ExplicitNoInit : MixedBase { public ExplicitNoInit() { } }
        public class ExplicitSafe : MixedBase { public ExplicitSafe() : base(true) { } }
        public class PrimaryDerived(int take) : MixedBase(take);
        public class PrimarySafe(bool ok) : MixedBase(ok);
        public class PrimaryImplicit(int _) : MixedBase;
        public class PrimaryChained(int take) : MixedBase(take)
        {
            public PrimaryChained() : this(10) => Query.Take(5); // OSPEC005
        }
        public class EmptyDefaultBase : Specification<Product>
        {
            public EmptyDefaultBase() { }
            public EmptyDefaultBase(int take) => Query.Take(take);
        }
        public class PrimaryOnlyArgChained(int take) : EmptyDefaultBase(take)
        {
            public PrimaryOnlyArgChained() : this(10) => Query.Take(5); // OSPEC005
        }
        public class GenericBase<T> : Specification<Product>
        {
            public GenericBase() => Query.Take(10);
            public GenericBase(bool _) { }
        }
        public class GenericDerived : GenericBase<int> { }
        public class OptionalBase : Specification<Product>
        {
            public OptionalBase(int take = 10) => Query.Take(take);
            public OptionalBase(bool _) { }
        }
        public class OptionalDerived : OptionalBase { }
        public static class Calls
        {
            public static async Task Run(
                ProductRepository repo,
                IPagingFilter filter,
                ImplicitDerived implicitVar,
                ExplicitNoInit explicitVar,
                PrimaryDerived primaryVar,
                PrimarySafe primarySafeVar,
                PrimaryImplicit primaryImplicitVar)
            {
                await repo.PagedListAsync(new ImplicitDerived(), filter); // OSPEC003
                await repo.PagedListAsync(implicitVar, filter); // OSPEC003
                await repo.PagedListAsync(new ExplicitNoInit(), filter); // OSPEC003
                await repo.PagedListAsync(explicitVar, filter); // OSPEC003
                await repo.PagedListAsync(new ExplicitSafe(), filter);
                await repo.PagedListAsync(new PrimaryDerived(3), filter); // OSPEC003
                await repo.PagedListAsync(primaryVar, filter); // OSPEC003
                await repo.PagedListAsync(new PrimarySafe(true), filter);
                await repo.PagedListAsync(primarySafeVar, filter);
                await repo.PagedListAsync(new PrimaryImplicit(1), filter); // OSPEC003
                await repo.PagedListAsync(primaryImplicitVar, filter); // OSPEC003
                await repo.PagedListAsync(new GenericDerived(), filter); // OSPEC003
                await repo.PagedListAsync(new OptionalDerived(), filter); // OSPEC003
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
            public GroupedThenBy() => Query.GroupBy(p => p.Category).OrderBy(g => g.Key).ThenBy(g => g.Count()).Select(g => g.Key);
        }
        public class GroupedResultThenBy : Specification<Product, string>
        {
            public GroupedResultThenBy() => Query.GroupBy(p => p.Category).Select(g => g.Key).OrderBy(k => k).ThenBy(k => k.Length);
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

    [Fact]
    public void AnalyzeExecutionAllocatesNothingOnNonSpecificationInvocations()
    {
        var compilation = CreateCompilation("""
            public static class PlainEfCalls
            {
                public static async Task Run(ShopContext db)
                {
                    _ = await db.Products.ToListAsync();
                    _ = await db.Products.FirstOrDefaultAsync();
                    _ = await db.Products.SingleOrDefaultAsync();
                    _ = await db.Products.CountAsync();
                    _ = await db.Products.AnyAsync();
                }
            }
            """);

        var symbols = OpenSpecification.Analyzers.KnownSymbols.Create(compilation)!;
        var analysis = new OpenSpecification.Analyzers.SpecificationAnalyzer.CompilationAnalysis(compilation, symbols);
        var tree = compilation.SyntaxTrees[0];
        var model = compilation.GetSemanticModel(tree);
        var invocations = tree.GetRoot()
            .DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>()
            .Select(node => model.GetOperation(node))
            .OfType<Microsoft.CodeAnalysis.Operations.IInvocationOperation>()
            .Where(op => op.TargetMethod.Name is "ToListAsync" or "FirstOrDefaultAsync" or "SingleOrDefaultAsync" or "CountAsync" or "AnyAsync")
            .ToArray();

        invocations.Should().HaveCount(5);

        Action<Microsoft.CodeAnalysis.Diagnostic> noop = static _ => { };
        foreach (var invocation in invocations)
        {
            analysis.AnalyzeExecution(invocation, noop);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            foreach (var invocation in invocations)
            {
                analysis.AnalyzeExecution(invocation, noop);
            }
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        allocated.Should().Be(0);
    }

    [Fact]
    public Task IgnoresLocalsReassignedViaRefConditionalDynamicRefOrSwitchSection() => VerifyAsync("""
        public class FirstTen : Specification<Product> { public FirstTen() => Query.Take(10); }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, IPagingFilter filter, bool flag, int step, dynamic editor)
            {
                // Ref conditional alias
                var s = Specification.For<Product>(q => q.Take(1));
                var other = Specification.For<Product>(q => q.Where(x => true));
                ref var selected = ref (flag ? ref s : ref other);
                selected = Specification.For<Product>(q => q.Where(x => true));
                await repo.PagedListAsync(s, filter);

                // Direct ref conditional write
                var a = Specification.For<Product>(q => q.Take(5));
                var b = Specification.For<Product>(q => q.Take(5));
                (flag ? ref a : ref b) = Specification.For<Product>(q => q.Where(p => p.Price > 0));
                await repo.PagedListAsync(a, filter);

                // Dynamic ref argument
                var post = Specification.For<Product>(q => q.PostProcessingAction(x => x));
                editor.Reset(ref post);
                await repo.CountAsync(post);

                // Reassigned in another switch section
                switch (step)
                {
                    case 0:
                        var switched = Specification.For<Product>(q => q.Take(5));
                        if (flag) goto case 1;
                    paged:
                        await repo.PagedListAsync(switched, filter);
                        break;
                    case 1:
                        switched = Specification.For<Product>(q => q.Where(p => p.Price > 0));
                        goto paged;
                }

                // Plain ref local alias
                var aliased = Specification.For<Product>(q => q.Take(1));
                ref var alias = ref aliased;
                alias = Specification.For<Product>(q => q.Where(x => true));
                await repo.PagedListAsync(aliased, filter);

                // Multi-declarator mutation
                Specification<Product> first = Specification.For<Product>(q => q.Take(1)), second = (first = Specification.For<Product>(q => q.Where(x => true)));
                _ = second;
                await repo.PagedListAsync(first, filter);

                // Write captured inside a lambda in the local's own initializer
                Action reset = () => { };
                ISpecification<Product> selfMutated = Specification.For<Product>(q =>
                {
                    q.Take(1);
                    reset = () => selfMutated = Specification.For<Product>(b => b.Where(p => true));
                });
                reset();
                await repo.PagedListAsync(selfMutated, filter);

                // Parenthesized dynamic ref argument
                var dynParen = Specification.For<Product>(q => q.Take(1));
                editor.Reset(ref (dynParen));
                await repo.PagedListAsync(dynParen, filter);

                // Single-assignment local in switch section still warns
                switch (step)
                {
                    case 0:
                        var cleanSwitch = Specification.For<Product>(q => q.Take(5));
                        await repo.PagedListAsync(cleanSwitch, filter); // OSPEC003
                        break;
                }
            }
        }
        """);

    [Fact]
    public Task FollowsNestedPrivateAndParamsImplicitBaseConstructors() => VerifyAsync("""
        public class B : Specification<Product>
        {
            private B() { }
            protected B(int n = 1) => Query.Take(n);
            public class D : B { }
            public class P(int n) : B { public int N { get; } = n; }
        }
        public class V : Specification<Product>
        {
            protected V(params int[] values) => Query.Take(1);
        }
        public class Child : V { }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, IPagingFilter filter)
            {
                await repo.PagedListAsync(new B.D(), filter);
                await repo.PagedListAsync(new B.P(1), filter);
                await repo.PagedListAsync(new Child(), filter); // OSPEC003
            }
        }
        """);

    [Fact]
    public Task FollowsDeepInheritanceChainsBeyondSixteenLevels() => VerifyAsync("""
        public abstract class B0 : Specification<Product, string>
        {
            protected B0() => Query.OrderBy(p => p.Id);
        }
        """ + "\n" + string.Join("\n", Enumerable.Range(1, 18).Select(i => $"public class B{i} : B{i - 1} {{ }}")) + "\n" + """
        public class Leaf : B18
        {
            public Leaf() => Query.GroupBy(p => p.Name).Select(g => g.Key); // OSPEC002
        }
        """);

    [Fact]
    public async Task DoesNotCrashOnSpecificationFromCompilationReference()
    {
        var lib = CreateCompilation("""
            public class BaseTake : Specification<Product>
            {
                public BaseTake() => Query.Take(10);
                public BaseTake(bool _) { }
            }
            """);

        var appTree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("""
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using OpenSpecification;
            using OpenSpecification.Paging;
            public class Derived : BaseTake { public Derived() { } }
            public static class AppCalls
            {
                public static async Task Run(ProductRepository repo, List<Product> products, IPagingFilter filter)
                {
                    await repo.PagedListAsync(new Derived(), filter);
                    new BaseTake(true).EvaluatePaged(products, filter);
                }
            }
            """, new Microsoft.CodeAnalysis.CSharp.CSharpParseOptions(Microsoft.CodeAnalysis.CSharp.LanguageVersion.CSharp13), path: "App.cs");

        var app = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
            "App",
            [appTree],
            lib.References.Append(lib.ToMetadataReference()),
            new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));

        app.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();

        var diagnostics = await app
            .WithAnalyzers([new OpenSpecification.Analyzers.SpecificationAnalyzer()])
            .GetAllDiagnosticsAsync();

        diagnostics.Where(d => d.Id == "AD0001" || d.Id.StartsWith("OSPEC", StringComparison.Ordinal)).Should().BeEmpty();
    }

    [Fact]
    public Task ResolvesOverloadResolutionPriorityAndParamsTieBreakingOnImplicitBase() => VerifyAsync("""
        public class ParamsBase : Specification<Product>
        {
            protected ParamsBase(params int[] xs) => Query.Take(1);
            protected ParamsBase(int n = 0, params string[] ys) { }
        }
        public class ParamsImplicit : ParamsBase { }
        public class ParamsPrimary(int x) : ParamsBase { public int X { get; } = x; }
        public class ParamsExplicit : ParamsBase { public ParamsExplicit() { } }

        public class PriorityBase : Specification<Product>
        {
            [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
            protected PriorityBase(int n = 0) => Query.Take(1);
            protected PriorityBase(string s = "") { }
        }
        public class PriorityImplicit : PriorityBase { }
        public class PriorityPrimary(int x) : PriorityBase { public int X { get; } = x; }
        public class PriorityExplicit : PriorityBase { public PriorityExplicit() { } }

        public class PriorityBeatsParameterlessBase : Specification<Product>
        {
            protected PriorityBeatsParameterlessBase() { }
            [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
            protected PriorityBeatsParameterlessBase(int n = 0) => Query.Take(1);
        }
        public class PriorityBeatsImplicit : PriorityBeatsParameterlessBase { }

        public static class Calls
        {
            public static async Task Run(ProductRepository repo, IPagingFilter filter)
            {
                await repo.PagedListAsync(new ParamsImplicit(), filter); // OSPEC003
                await repo.PagedListAsync(new ParamsPrimary(0), filter); // OSPEC003
                await repo.PagedListAsync(new ParamsExplicit(), filter); // OSPEC003
                await repo.PagedListAsync(new PriorityImplicit(), filter); // OSPEC003
                await repo.PagedListAsync(new PriorityPrimary(0), filter); // OSPEC003
                await repo.PagedListAsync(new PriorityExplicit(), filter); // OSPEC003
                await repo.PagedListAsync(new PriorityBeatsImplicit(), filter); // OSPEC003
            }
        }
        """);

    [Fact]
    public async Task LargeFlatTopLevelProgramAnalyzesInLinearTime()
    {
        const int calls = 200;
        var statements = string.Join("\n", Enumerable.Range(0, calls).Select(i =>
            $"var s{i} = Specification.For<Product>(q => q.Where(p => p.Id > {i}));\nvar p{i} = await repo.PagedListAsync(s{i}, filter);\nConsole.WriteLine(p{i});"));

        var source = $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading.Tasks;
            using Microsoft.EntityFrameworkCore;
            using OpenSpecification;
            using OpenSpecification.EntityFrameworkCore;
            using OpenSpecification.Paging;
            ProductRepository repo = null!;
            IPagingFilter filter = null!;
            {{statements}}
            public class Product { public int Id { get; set; } }
            public class ShopContext(DbContextOptions options) : DbContext(options) { public DbSet<Product> Products => Set<Product>(); }
            public class ProductRepository(ShopContext db) : RepositoryBase<Product>(db) { }
            """;

        var baseComp = CreateCompilation("public class Dummy { }");
        var tree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(
            source,
            new Microsoft.CodeAnalysis.CSharp.CSharpParseOptions(Microsoft.CodeAnalysis.CSharp.LanguageVersion.CSharp13),
            path: "Program.cs");
        var comp = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
            "FlatTopLevel",
            [tree],
            baseComp.References,
            new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.ConsoleApplication));

        comp.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var diagnostics = await comp
            .WithAnalyzers([new OpenSpecification.Analyzers.SpecificationAnalyzer()])
            .GetAnalyzerDiagnosticsAsync();
        sw.Stop();

        diagnostics.Where(d => d.Id.StartsWith("OSPEC", StringComparison.Ordinal)).Should().BeEmpty();
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(15));
    }
}
