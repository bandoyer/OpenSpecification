using FluentAssertions;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;
using static Tests.AnalyzerHarness;

namespace Tests;

public class MissingSelectorTests
{
    [Fact]
    public Task BuiltInReadsAndFormattingHelpersCannotSupplyASelector() => VerifyAsync("""
        public class Described : Specification<Product, string> // OSPEC001
        {
            public Described() => Query.Where(p => p.Price > 0);
            public override string ToString() => Describe();
        }
        public class ReadsItems : Specification<Product, string> // OSPEC001
        {
            public ReadsItems() { if (TryGetItem("min", out _)) Query.Where(p => p.Price > 0); }
        }
        public partial class Formatted : Specification<Product, string> // OSPEC001
        {
            public override string ToString() => FormatTitle();
        }
        public partial class Formatted { private string FormatTitle() => "names"; }
        public class Configurable : Specification<Product, string>
        {
            public void Configure() => SetNames();
            private void SetNames() => Query.Select(p => p.Name);
        }
        public partial class PartialHelper : Specification<Product, string>
        {
            public void Configure() => SetNames();
            partial void SetNames();
            partial void SetNames() => Query.Select(p => p.Name);
        }
        """);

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
    public async Task MessageNamesTheSpecificationAndTheFix()
    {
        var diagnostics = await AnalyzeAsync("public class NamesSpec : Specification<Product, string> { }");

        diagnostics.Should().ContainSingle().Which.GetMessage().Should().Be(
            "Specification 'NamesSpec' projects to 'string' but never calls Select, SelectMany or GroupBy(...).Select(...), so evaluating it throws SelectorNotFoundException. Add Query.Select(...), Query.SelectMany(...) or Query.GroupBy(...).Select(...).");
    }

    [Fact]
    public Task RecognizesSelectorsFromExtensionsInterfaceImplementationsAndFactories() => VerifyAsync("""
        public static class SpecExtensions
        {
            public static void ApplyNames(this Specification<Product, string> spec) => spec.Query.Select(p => p.Name);
            public static void ProjectQuery(ISpecificationBuilder<Product, string> query) => query.Select(p => p.Name);
        }
        public class ViaThisExtension : Specification<Product, string>
        {
            public ViaThisExtension() => this.ApplyNames();
        }
        public class ExplicitInterfaceSelector : Specification<Product, string>, ISpecification<Product, string> // OSPEC008
        {
            System.Linq.Expressions.Expression<Func<Product, string>>? ISpecification<Product, string>.Selector => p => p.Name;
        }
        public class ExplicitInterfaceSelectorMany : Specification<Product, string>, ISpecification<Product, string> // OSPEC008
        {
            System.Linq.Expressions.Expression<Func<Product, IEnumerable<string>>>? ISpecification<Product, string>.SelectorMany => p => p.Tags;
        }
        public class ImplicitInterfaceSelector : Specification<Product, string>, ISpecification<Product, string> // OSPEC008
        {
            public new System.Linq.Expressions.Expression<Func<Product, string>>? Selector => p => p.Name;
        }
        public class GenericInterfaceSelector<T> : Specification<T, string>, ISpecification<T, string> // OSPEC008
        {
            System.Linq.Expressions.Expression<Func<T, string>>? ISpecification<T, string>.Selector => x => x!.ToString()!;
        }
        public class StaticFactorySelect : Specification<Product, string>
        {
            private StaticFactorySelect() => Query.Where(p => p.Price > 0);
            public static StaticFactorySelect Create()
            {
                var spec = new StaticFactorySelect();
                spec.Query.Select(p => p.Name);
                return spec;
            }
        }
        public class StaticFactoryEscapingQuery : Specification<Product, string>
        {
            private StaticFactoryEscapingQuery() { }
            public static StaticFactoryEscapingQuery Create()
            {
                var spec = new StaticFactoryEscapingQuery();
                SpecExtensions.ProjectQuery(spec.Query);
                return spec;
            }
        }
        public class GenericStaticFactory<T> : Specification<T, string>
        {
            private GenericStaticFactory() { }
            public static GenericStaticFactory<T> Create()
            {
                var spec = new GenericStaticFactory<T>();
                spec.Query.Select(x => x!.ToString()!);
                return spec;
            }
        }
        public class StaticPropertyFactory : Specification<Product, string>
        {
            private StaticPropertyFactory() { }
            public static StaticPropertyFactory All
            {
                get
                {
                    var spec = new StaticPropertyFactory();
                    spec.Query.Select(p => p.Name);
                    return spec;
                }
            }
        }
        """);

    [Fact]
    public Task ReportsNonEscapingThisCallsShadowedPropertiesAndNonSelectingStatics() => VerifyAsync("""
        public static class OtherExtensions
        {
            public static void ApplyNames(this Specification<Product, string> spec) => spec.Query.Select(p => p.Name);
        }
        public class CallsObjectToString : Specification<Product, string> // OSPEC001
        {
            public CallsObjectToString() { _ = this.ToString(); Query.Where(p => p.Price > 0); }
        }
        public class CallsOtherExtension : Specification<Product, string> // OSPEC001
        {
            public CallsOtherExtension() { new Specification<Product, string>().ApplyNames(); }
        }
        public class ShadowsSelectorWithoutInterface : Specification<Product, string> // OSPEC001
        {
            public new System.Linq.Expressions.Expression<Func<Product, string>>? Selector => p => p.Name;
        }
        public class StaticFactoryWhereOnly : Specification<Product, string> // OSPEC001
        {
            private StaticFactoryWhereOnly() { }
            public static StaticFactoryWhereOnly Create()
            {
                var spec = new StaticFactoryWhereOnly();
                spec.Query.Where(p => p.Price > 0);
                return spec;
            }
        }
        public class StaticFactoryOtherSpec : Specification<Product, string> // OSPEC001
        {
            private StaticFactoryOtherSpec() { }
            public static Specification<Product, string> CreateOther()
            {
                var other = new Specification<Product, string>();
                other.Query.Select(p => p.Name);
                return other;
            }
        }
        """);

    [Fact]
    public Task ReportsMultiConstructorMissingSelectorOnNonChainingConstructors() => VerifyAsync("""
        public class TwoCtorsOneMissing : Specification<Product, string>
        {
            public TwoCtorsOneMissing() => Query.Select(p => p.Name);
            public TwoCtorsOneMissing(decimal minPrice) => Query.Where(p => p.Price >= minPrice); // OSPEC001
        }
        public class TwoCtorsChainedForward : Specification<Product, string>
        {
            public TwoCtorsChainedForward() => Query.Select(p => p.Name);
            public TwoCtorsChainedForward(decimal minPrice) : this() => Query.Where(p => p.Price >= minPrice);
        }
        public class TwoCtorsChainedBackward : Specification<Product, string>
        {
            public TwoCtorsChainedBackward() : this(0m) { }
            public TwoCtorsChainedBackward(decimal minPrice) => Query.Where(p => p.Price >= minPrice).Select(p => p.Name);
        }
        public class PrivateSharedInit : Specification<Product, string>
        {
            private PrivateSharedInit() => Query.Where(p => p.Price > 0);
            public PrivateSharedInit(bool byCategory) : this()
            {
                if (byCategory) Query.Select(p => p.Category);
                else Query.Select(p => p.Name);
            }
        }
        public class ProtectedBaseCtor : Specification<Product, string>
        {
            public ProtectedBaseCtor() => Query.Select(p => p.Name);
            protected ProtectedBaseCtor(decimal minPrice) => Query.Where(p => p.Price >= minPrice);
        }
        public class HelperUsedByOnlyOneCtor : Specification<Product, string>
        {
            public HelperUsedByOnlyOneCtor() => Configure();
            public HelperUsedByOnlyOneCtor(int id) => Query.Where(p => p.Id == id); // OSPEC001
            public HelperUsedByOnlyOneCtor(string name) => FilterOnly(name); // OSPEC001
            private void Configure() => Query.Select(p => p.Name);
            private void FilterOnly(string name) => Query.Where(p => p.Name == name);
        }
        public class ChainedToMissingPublic : Specification<Product, string>
        {
            public ChainedToMissingPublic() => Query.Select(p => p.Name);
            public ChainedToMissingPublic(string name) => Query.Where(p => p.Name == name); // OSPEC001
            public ChainedToMissingPublic(int id) : this(id.ToString()) => Query.Where(p => p.Id == id);
        }
        public class ChainedToMissingPrivate : Specification<Product, string>
        {
            public ChainedToMissingPrivate() => Query.Select(p => p.Name);
            private ChainedToMissingPrivate(string name) => Query.Where(p => p.Name == name);
            public ChainedToMissingPrivate(int id) : this(id.ToString()) => Query.Where(p => p.Id == id); // OSPEC001
        }
        public class AllCtorsMissing : Specification<Product, string> // OSPEC001
        {
            public AllCtorsMissing() => Query.Where(p => p.Price > 0);
            public AllCtorsMissing(int id) => Query.Where(p => p.Id == id);
        }
        public class PrimaryMissingExtraSelects(int id) : Specification<Product, string> // OSPEC001
        {
            public int Id { get; } = id;
            public PrimaryMissingExtraSelects() : this(0) => Query.Select(p => p.Name);
        }
        public class PublicFluentMethodCoversAllCtors : Specification<Product, string>
        {
            public PublicFluentMethodCoversAllCtors() => Query.Where(p => p.Price > 0);
            public PublicFluentMethodCoversAllCtors(int id) => Query.Where(p => p.Id == id);
            public void ProjectNames() => Query.Select(p => p.Name);
        }
        public class PublicHelperDelegatesToPrivateHelper : Specification<Product, string>
        {
            public PublicHelperDelegatesToPrivateHelper() => Configure();
            public void Configure() => Build();
            private void Build() => Query.Select(p => p.Name);
        }
        public class HelperCalledOnOtherInstance : Specification<Product, string>
        {
            public HelperCalledOnOtherInstance() => Configure();
            public HelperCalledOnOtherInstance(HelperCalledOnOtherInstance other) => other.Configure(); // OSPEC001
            private void Configure() => Query.Select(p => p.Name);
        }
        public class StaticHelperDoesNotHideOmittingCtor : Specification<Product, string>
        {
            public StaticHelperDoesNotHideOmittingCtor() => Configure(Query);
            public StaticHelperDoesNotHideOmittingCtor(int min) => Query.Where(p => p.Price > min); // OSPEC001
            private static void Configure(ISpecificationBuilder<Product, string> q) => q.Select(p => p.Name);
        }
        public class UnusedPrivateStaticHelperDoesNotSilenceClass : Specification<Product, string> // OSPEC001
        {
            public UnusedPrivateStaticHelperDoesNotSilenceClass() => Query.Where(p => p.Price > 0);
            private static void Configure(ISpecificationBuilder<Product, string> q) => q.Select(p => p.Name);
        }
        public class StaticOtherSpecViaLocalBuilder : Specification<Product, string> // OSPEC001
        {
            public static void Project(Specification<Product, string> other)
            {
                var builder = other.Query;
                builder.Select(p => p.Name);
            }
        }
        public class StaticFactoryViaLocalBuilderOnOwnType : Specification<Product, string>
        {
            private StaticFactoryViaLocalBuilderOnOwnType() { }
            public static StaticFactoryViaLocalBuilderOnOwnType Create()
            {
                var spec = new StaticFactoryViaLocalBuilderOnOwnType();
                var builder = spec.Query;
                builder.Select(p => p.Name);
                return spec;
            }
        }
        """);

    [Fact]
    public Task StaysQuietWhenConfigurationIsIndirect() => VerifyAsync("""
        public class Indirect : Specification<Product, string>
        {
            public Indirect() => this.Configure();
            private void Configure() => Project();
            private void Project() => Query.Select(p => p.Name);
        }
        public class ViaDelegate : Specification<Product, string>
        {
            public ViaDelegate()
            {
                Action project = Configure;
                project.Invoke();
            }
            private void Configure() => Query.Select(p => p.Name);
        }
        public class FilterOnly : Specification<Product, string> // OSPEC001
        {
            public FilterOnly() => this.Filter();
            private void Filter() => Query.Where(p => p.Price > 0);
        }
        """);
}

public class ClauseDiagnosticsTests
{
    [Fact]
    public async Task DistinctTakesPrecedenceAndEachRulePointsAtTheContributingCall()
    {
        var diagnostics = await VerifyAsync("""
            public static class Inline
            {
                public static object Build() => Specification.For<Product, string>(q =>
                {
                    q.OrderByDescending(p => p.Price).Skip(0); // OSPEC002, OSPEC002
                    q.Select(p => p.Name).Distinct().OrderBy(n => n).Take(2);
                    q.SelectMany(p => p.Tags).Take(3); // OSPEC006, OSPEC005
                });
            }
            """);

        var ordered = diagnostics.OrderBy(d => d.Location.SourceSpan.Start).ToArray();
        ordered.Select(d => (d.Id, d.Location.SourceTree!.GetText().ToString(d.Location.SourceSpan))).Should().Equal(
            ("OSPEC002", "OrderByDescending"), ("OSPEC002", "Skip"), ("OSPEC006", "SelectMany"), ("OSPEC005", "Take"));
        ordered[0].GetMessage().Should().Contain("also calls Distinct()");
        ordered[1].GetMessage().Should().Contain("before Distinct()");
    }

    [Fact]
    public Task ChainedConstructorsInheritClausesWithoutSharingDiagnosticsWithSiblings() => VerifyAsync("""
        public class Parent : Specification<Product, string>
        {
            public Parent() { Query.Skip(0); Query.Select(p => p.Name); }
        }
        public class Child : Parent
        {
            public Child() => Query.SelectMany(p => p.Tags).Skip(1); // OSPEC006, OSPEC005
            public Child(int id) : this() => Query.Where(p => p.Id == id);
        }
        public class Sibling : Parent
        {
            public Sibling() => Query.Select(p => p.Name).Take(1); // OSPEC002
        }
        public class Grandchild : Child
        {
            public Grandchild() => Query.SelectMany(p => p.Tags).Skip(2); // OSPEC006, OSPEC005
        }
        """);

    [Fact]
    public Task GroupedPagingIsSharedAcrossSelectAndOrderingIsStageSpecific() => VerifyAsync("""
        public class Groups : Specification<Product, string>
        {
            public Groups()
            {
                Query.GroupBy(p => p.Name)
                    .OrderBy(g => g.Key) // OSPEC002
                    .Skip(1).Take(2).Select(g => g.Key)
                    .OrderByDescending(name => name)
                    .Skip(3).Take(4); // OSPEC005, OSPEC005
            }
        }
        """);

    [Fact]
    public Task DuplicateChecksCountAnUnknownOffsetWhileExternalPagingRequiresAPositiveOffset() => VerifyAsync("""
        public class Offset : Specification<Product>
        {
            public Offset(int offset) => Query.Skip(offset);
            public Offset() : this(0) => Query.Skip(2); // OSPEC005
        }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, IPagingFilter filter)
            {
                await repo.PagedListAsync(new Offset(), filter); // OSPEC003
                await repo.PagedListAsync(new Offset(0), filter);
            }
        }
        """);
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
            public ThisChained() => Query.Skip(2); // OSPEC001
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

    [Fact]
    public Task ReportsNonGroupedEntityPagingProjectionConflicts() => VerifyAsync("""
        public class EntitySkipZeroDistinct : Specification<Product, string>
        {
            public EntitySkipZeroDistinct()
            {
                Query.Skip(0); // OSPEC002
                Query.Select(p => p.Name).Distinct();
            }
        }
        public class EntityTakePreDistinct : Specification<Product, string>
        {
            public EntityTakePreDistinct()
            {
                Query.Take(5).Distinct(); // OSPEC002
                Query.Select(p => p.Name);
            }
        }
        public class EntitySkipProjectedOrder : Specification<Product, string>
        {
            public EntitySkipProjectedOrder()
            {
                Query.Skip(2); // OSPEC002
                Query.Select(p => p.Name).OrderBy(n => n);
            }
        }
        public class EntityTakeProjectedOrderDesc : Specification<Product, string>
        {
            public EntityTakeProjectedOrderDesc()
            {
                Query.Take(5); // OSPEC002
                Query.SelectMany(p => p.Tags).OrderByDescending(t => t);
            }
        }
        public class EntitySkipProjectedTake : Specification<Product, string>
        {
            public EntitySkipProjectedTake()
            {
                Query.Skip(1); // OSPEC002
                Query.Select(p => p.Name).Take(5);
            }
        }
        public class EntityTakeProjectedSkipZero : Specification<Product, string>
        {
            public EntityTakeProjectedSkipZero()
            {
                Query.Take(5); // OSPEC002
                Query.Select(p => p.Name).Skip(0);
            }
        }
        public class CrossStageSameKindSkip : Specification<Product, string>
        {
            public CrossStageSameKindSkip()
            {
                Query.Skip(1);
                Query.Select(p => p.Name).Skip(2); // OSPEC005
            }
        }
        public class CrossStageSameKindTake : Specification<Product, string>
        {
            public CrossStageSameKindTake()
            {
                Query.Take(5);
                Query.Select(p => p.Name).Take(2); // OSPEC005
            }
        }
        public class ValidPreProjectionPaging : Specification<Product, string>
        {
            public ValidPreProjectionPaging()
            {
                Query.Skip(1).Take(5);
                Query.Select(p => p.Name);
            }
        }
        public class ValidPostProjectionPaging : Specification<Product, string>
        {
            public ValidPostProjectionPaging() => Query.Select(p => p.Name).Distinct().OrderBy(n => n).Skip(1).Take(5);
        }
        public abstract class BaseEntitySkip : Specification<Product, string>
        {
            protected BaseEntitySkip() => Query.Skip(2);
        }
        public class DerivedDistinctAfterBaseSkip : BaseEntitySkip
        {
            public DerivedDistinctAfterBaseSkip() => Query.Select(p => p.Name).Distinct(); // OSPEC002
        }
        public class DerivedProjectedOrderAfterBaseSkip : BaseEntitySkip
        {
            public DerivedProjectedOrderAfterBaseSkip() => Query.Select(p => p.Name).OrderBy(n => n); // OSPEC002
        }
        public class DerivedProjectedTakeAfterBaseSkip : BaseEntitySkip
        {
            public DerivedProjectedTakeAfterBaseSkip() => Query.Select(p => p.Name).Take(5); // OSPEC002
        }
        public class ThisChainedEntityTake : Specification<Product, string>
        {
            public ThisChainedEntityTake() => Query.Take(5); // OSPEC001
            public ThisChainedEntityTake(int _) : this() => Query.Select(p => p.Name).Skip(1); // OSPEC002
        }
        public class BasePagingConflict : Specification<Product, string>
        {
            public BasePagingConflict()
            {
                Query.Skip(1); // OSPEC002
                Query.Select(p => p.Name).Distinct();
            }
        }
        public class DerivedDoesNotRepeatBasePagingConflict : BasePagingConflict
        {
            public DerivedDoesNotRepeatBasePagingConflict() => Query.Where(p => p.Price > 0);
        }
        public static class Inline
        {
            public static object SkipDistinct() => Specification.For<Product, string>(q =>
            {
                q.Skip(0); // OSPEC002
                q.Select(p => p.Name).Distinct();
            });
            public static object TakeProjectedSkip() => Specification.For<Product, string>(q =>
            {
                q.Take(3); // OSPEC002
                q.Select(p => p.Name).Skip(1);
            });
        }
        """);

    [Fact]
    public async Task EntityPagingConflictMessagesNameTheProblemAndFix()
    {
        var distinct = await AnalyzeAsync("""
            public class S : Specification<Product, string> { public S() { Query.Skip(0); Query.Select(p => p.Name).Distinct(); } }
            """);
        var order = await AnalyzeAsync("""
            public class S : Specification<Product, string> { public S() { Query.Take(5); Query.Select(p => p.Name).OrderBy(n => n); } }
            """);
        var crossStage = await AnalyzeAsync("""
            public class S : Specification<Product, string> { public S() { Query.Skip(1); Query.Select(p => p.Name).Take(5); } }
            """);

        distinct.Should().ContainSingle().Which.GetMessage().Should().Be(
            "Specification 'S' applies entity Skip before Distinct(), so evaluating it throws NotSupportedException. Move Skip and Take after Select(...).Distinct() or SelectMany(...).Distinct().");
        order.Should().ContainSingle().Which.GetMessage().Should().Be(
            "Specification 'S' applies entity Take before post-projection OrderBy, so evaluating it throws NotSupportedException. Move Skip and Take after Select(...).OrderBy(...) or SelectMany(...).OrderBy(...).");
        crossStage.Should().ContainSingle().Which.GetMessage().Should().Be(
            "Specification 'S' combines entity Skip with post-projection Take, so evaluating it throws NotSupportedException. Use either entity Skip/Take before Select/SelectMany or post-projection Skip/Take after it, not both.");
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

    [Fact]
    public Task ReportsGroupedEvaluateWithEntityPostProcessingAndWithProjectionOf() => VerifyAsync("""
        public class Reversed : Specification<Product> { public Reversed() => Query.PostProcessingAction(items => items.Reverse()); }
        public class Plain : Specification<Product> { public Plain() => Query.Where(p => p.Price > 0); }
        public class FirstTen : Specification<Product> { public FirstTen() => Query.Take(10); }
        public class Names : Specification<Product, string> { public Names() => Query.Select(p => p.Name); }
        public class GroupedNames : Specification<Product, string> { public GroupedNames() => Query.GroupBy(p => p.Category).Select(g => g.Key); }
        public class ProjectedTake : Specification<Product, string> { public ProjectedTake() => Query.Select(p => p.Name).Take(3); }
        public class GroupTake : Specification<Product, string> { public GroupTake() => Query.GroupBy(p => p.Category).Take(2).Select(g => g.Key); }
        public class EntityTakeNames : Specification<Product, string> { public EntityTakeNames() { Query.Take(5); Query.Select(p => p.Name); } }
        public class ProjPostNames : Specification<Product, string> { public ProjPostNames() => Query.Select(p => p.Name).PostProcessingAction(x => x.Reverse()); }
        public class GroupedProjPost : Specification<Product, string> { public GroupedProjPost() => Query.GroupBy(p => p.Category).Select(g => g.Key).PostProcessingAction(x => x.Reverse()); }
        public class EntityPostSelect : Specification<Product, string>
        {
            public EntityPostSelect() { Query.Select(p => p.Name); ((ISpecificationBuilder<Product>)Query).PostProcessingAction(x => x.Reverse()); }
        }
        public class EntityPostGrouped : Specification<Product, string>
        {
            public EntityPostGrouped() { Query.GroupBy(p => p.Category).Select(g => g.Key); ((ISpecificationBuilder<Product>)Query).PostProcessingAction(x => x.Reverse()); }
        }
        public class MaybeGroupedEntityPost : Specification<Product, string>
        {
            public MaybeGroupedEntityPost() { Query.Select(p => p.Name); ((ISpecificationBuilder<Product>)Query).PostProcessingAction(x => x.Reverse()); }
            public MaybeGroupedEntityPost(bool _) { Query.GroupBy(p => p.Category).Select(g => g.Key); ((ISpecificationBuilder<Product>)Query).PostProcessingAction(x => x.Reverse()); }
        }
        public class CustomInMemEvaluator : InMemorySpecificationEvaluator { }
        public static class Calls
        {
            public static async Task Run(
                ProductRepository repo,
                ShopContext db,
                InMemoryRepository<Product> memory,
                IInMemorySpecificationEvaluator evalInterface,
                CustomInMemEvaluator customEval,
                IPagingFilter filter,
                List<Product> products,
                Specification<Product> unknownSource,
                Specification<Product, string> unknownProj,
                MaybeGroupedEntityPost maybeGrouped)
            {
                // Grouped Evaluate with entity-level PostProcessingAction
                _ = new EntityPostGrouped().Evaluate(products); // OSPEC004
                _ = InMemorySpecificationEvaluator.Default.Evaluate(products, new EntityPostGrouped()); // OSPEC004
                _ = evalInterface.Evaluate(products, new EntityPostGrouped()); // OSPEC004
                _ = customEval.Evaluate(products, new EntityPostGrouped()); // OSPEC004
                _ = new MaybeGroupedEntityPost(true).Evaluate(products); // OSPEC004
                _ = Specification.For<Product, string>(q =>
                {
                    ((ISpecificationBuilder<Product>)q).PostProcessingAction(x => x.Reverse());
                    q.GroupBy(p => p.Category).Select(g => g.Key);
                }).Evaluate(products); // OSPEC004

                // Quiet Evaluate cases
                _ = new EntityPostSelect().Evaluate(products);
                _ = InMemorySpecificationEvaluator.Default.Evaluate(products, new EntityPostSelect());
                _ = new GroupedProjPost().Evaluate(products);
                _ = ((ISpecification<Product>)new EntityPostGrouped()).Evaluate(products);
                _ = InMemorySpecificationEvaluator.Default.Evaluate(products, (ISpecification<Product>)new EntityPostGrouped());
                _ = maybeGrouped.Evaluate(products);
                _ = WhereEvaluator.Instance.Evaluate(products, new Reversed());

                // WithProjectionOf propagation (OSPEC003 & OSPEC004)
                await repo.PagedListAsync(new FirstTen().WithProjectionOf(new Names()), filter); // OSPEC003
                await repo.PagedListAsync((ISpecification<Product>)new FirstTen().WithProjectionOf(new Names()), filter); // OSPEC003
                await repo.PagedListAsync(new Plain().WithProjectionOf(new ProjectedTake()), filter); // OSPEC003
                await repo.PagedListAsync(new Plain().WithProjectionOf(new GroupTake()), filter); // OSPEC003
                await repo.PagedListAsync(unknownSource.WithProjectionOf(new GroupTake()), filter); // OSPEC003
                await repo.PagedListAsync(new FirstTen().WithProjectionOf(unknownProj), filter); // OSPEC003
                await repo.ListAsync(new Reversed().WithProjectionOf(new Names())); // OSPEC004
                await db.Products.ToListAsync(new Reversed().WithProjectionOf(new Names())); // OSPEC004
                await db.Products.ToEnumerableAsync(new Reversed().WithProjectionOf(new Names())); // OSPEC004
                await repo.CountAsync(new Reversed().WithProjectionOf(new Names())); // OSPEC004
                await repo.CountAsync(new Plain().WithProjectionOf(new ProjPostNames())); // OSPEC004
                _ = new Reversed().WithProjectionOf(new GroupedNames()).Evaluate(products); // OSPEC004
                _ = InMemorySpecificationEvaluator.Default.Evaluate(products, new Reversed().WithProjectionOf(new GroupedNames())); // OSPEC004
                await repo.ListAsync(SpecificationExtensions.WithProjectionOf(projectionSpec: new Names(), source: new Reversed())); // OSPEC004

                // Single-assignment local + chained WithProjectionOf
                var srcLocal = Specification.For<Product>(q => q.PostProcessingAction(x => x.Reverse()));
                var grpLocal = Specification.For<Product, string>(q => q.GroupBy(p => p.Category).Select(g => g.Key));
                var composed = srcLocal.WithProjectionOf(grpLocal);
                _ = composed.Evaluate(products); // OSPEC004
                await memory.ListAsync(composed); // OSPEC004

                // Uncopied sides of WithProjectionOf must stay quiet
                await repo.PagedListAsync(new Plain().WithProjectionOf(new EntityTakeNames()), filter);
                await repo.PagedListAsync(new ProjectedTake().WithProjectionOf(new Names()), filter);
                await repo.PagedListAsync((ISpecification<Product>)new Plain().WithProjectionOf(new GroupTake()), filter);
                await repo.ListAsync(new Plain().WithProjectionOf(new EntityPostSelect()));
                await repo.CountAsync(new Plain().WithProjectionOf(new EntityPostSelect()));
                await repo.CountAsync(new ProjPostNames().WithProjectionOf(new Names()));
                await repo.ListAsync(new Plain().WithProjectionOf(new ProjPostNames()));
                _ = new Reversed().WithProjectionOf(new Names()).Evaluate(products);
                _ = new Plain().WithProjectionOf(new EntityPostGrouped()).Evaluate(products);
            }
        }
        """);

    [Fact]
    public Task CompositionUsesOnlyTheImmediateOperandsAndKeepsKnownFacts() => VerifyAsync("""
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, IPagingFilter filter)
            {
                var first = Specification.For<Product, string>(q => q.Select(p => p.Name).Take(1));
                var composed = first.WithProjectionOf(first);
                await repo.PagedListAsync(composed, filter); // OSPEC003
                await repo.PagedListAsync(composed.WithProjectionOf(composed), filter);

                var paged = Specification.For<Product>(q => q.Take(5));
                var reversed = Specification.For<Product>(q => q.PostProcessingAction(xs => xs.Reverse()));
                await repo.PagedListAsync(paged.WithProjectionOf(composed), filter); // OSPEC003
                await repo.CountAsync(reversed.WithProjectionOf(composed)); // OSPEC004
                await repo.PagedListAsync(composed.WithProjectionOf(first), filter); // OSPEC003
            }
        }
        """);

    [Fact]
    public Task SharedCompositionOperandsDoNotExpandRecursively()
    {
        var compositions = string.Join("\n", Enumerable.Range(1, 12).Select(i =>
            $"var s{i} = s{i - 1}.WithProjectionOf(s{i - 1});"));
        return VerifyAsync($$"""
            public static class Calls
            {
                public static async Task Run(ProductRepository repo, IPagingFilter filter)
                {
                    var s0 = Specification.For<Product, string>(q => q.Select(p => p.Name).Take(1));
                    {{compositions}}
                    await repo.PagedListAsync(s12, filter);
                    await repo.ExecuteDeleteAsync(s12); // OSPEC007
                }
            }
            """);
    }

    [Fact]
    public async Task GroupedEvaluateAndProjectionListMessagesGiveTargetedFix()
    {
        var grouped = await AnalyzeAsync("""
            public class EntityPostGrouped : Specification<Product, string>
            {
                public EntityPostGrouped() { Query.GroupBy(p => p.Category).Select(g => g.Key); ((ISpecificationBuilder<Product>)Query).PostProcessingAction(x => x.Reverse()); }
            }
            public static class Calls { public static object Run(List<Product> products) => new EntityPostGrouped().Evaluate(products); }
            """);

        grouped.Should().ContainSingle().Which.GetMessage().Should().Be(
            "Specification 'EntityPostGrouped' defines an entity-level PostProcessingAction, which Evaluate doesn't support, so it throws NotSupportedException. Remove the entity-level PostProcessingAction or move it to a projection-level PostProcessingAction.");
    }

}

public class BulkProjectionNotSupportedTests
{
    [Fact]
    public Task ReportsProjectionSpecificationsPassedToBulkOperations() => VerifyAsync("""
        public class ProductFactoryRepo(IDbContextFactory<ShopContext> f) : ContextFactoryRepositoryBase<Product, ShopContext>(f);
        public class Names : Specification<Product, string> { public Names() => Query.Select(p => p.Name); }
        public class GroupedNames : Specification<Product, string> { public GroupedNames() => Query.GroupBy(p => p.Category).Select(g => g.Key); }
        public class ReversedNames : Specification<Product, string> { public ReversedNames() => Query.Select(p => p.Name).PostProcessingAction(x => x.Reverse()); }
        public class Plain : Specification<Product> { public Plain() => Query.Where(p => p.Price > 0); }
        public class HybridSpec : Specification<Product>, ISpecification<Product, string> // OSPEC008
        {
            public HybridSpec() => Query.Where(p => p.Price > 0);
            public System.Linq.Expressions.Expression<Func<Product, string>>? Selector => p => p.Name;
            public System.Linq.Expressions.Expression<Func<Product, IEnumerable<string>>>? SelectorMany => null;
            public new Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
            public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
            public int ResultSkip => -1;
            public int ResultTake => -1;
            public bool IsGrouped => false;
            public new IEnumerable<string> Evaluate(IEnumerable<Product> entities) => [];
            public new PagedResult<string> EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => throw new NotImplementedException();
            public new PagedResult<string> EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
        }
        public sealed class CustomProj : ISpecification<Product, string>
        {
            public System.Linq.Expressions.Expression<Func<Product, string>>? Selector => p => p.Name;
            public System.Linq.Expressions.Expression<Func<Product, IEnumerable<string>>>? SelectorMany => null;
            public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
            public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => [];
            public int ResultSkip => -1;
            public int ResultTake => -1;
            public bool IsGrouped => false;
            public Dictionary<string, object> Items { get; } = [];
            public IEnumerable<WhereExpressionInfo<Product>> WhereExpressions => [];
            public IEnumerable<OrderExpressionInfo<Product>> OrderExpressions => [];
            public IEnumerable<IncludeExpressionInfo<Product>> IncludeExpressions => [];
            public IEnumerable<string> IncludeStrings => [];
            public IEnumerable<SearchExpressionInfo<Product>> SearchCriterias => [];
            public int Take => -1;
            public int Skip => -1;
            Func<IEnumerable<Product>, IEnumerable<Product>>? ISpecification<Product>.PostProcessingAction => null;
            public IEnumerable<string> QueryTags => [];
            public bool AsTracking => false;
            public bool AsNoTracking => false;
            public bool AsSplitQuery => false;
            public bool AsNoTrackingWithIdentityResolution => false;
            public bool IgnoreQueryFilters => false;
            public bool IgnoreAutoIncludes => false;
            public IEnumerable<string> IgnoredQueryFilters => [];
            public bool IsDistinct => false;
            public IEnumerable<string> Evaluate(IEnumerable<Product> entities) => [];
            IEnumerable<Product> ISpecification<Product>.Evaluate(IEnumerable<Product> entities) => [];
            public bool IsSatisfiedBy(Product entity) => true;
            public PagedResult<string> EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => throw new NotImplementedException();
            public PagedResult<string> EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
            PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter) => throw new NotImplementedException();
            PagedResult<Product> ISpecification<Product>.EvaluatePaged(IEnumerable<Product> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
        }
        public static class Calls
        {
            public static async Task Run<TSpec>(
                ProductRepository repo,
                ProductFactoryRepo factoryRepo,
                ShopContext db,
                InMemoryRepository<Product> memory,
                IRepositoryBase<Product> repoInterface,
                ISpecification<Product, string> projInterface,
                Specification<Product, string> projBase,
                ISpecification<Product> unknownEntity,
                TSpec constrainedProj)
                where TSpec : ISpecification<Product, string>
            {
                await repo.DeleteRangeAsync(new Names()); // OSPEC007
                await repo.ExecuteDeleteAsync(new Names()); // OSPEC007
                await repo.ExecuteUpdateAsync(new Names(), s => s.SetProperty(p => p.Price, 1m)); // OSPEC007
                await factoryRepo.DeleteRangeAsync(new GroupedNames()); // OSPEC007
                await factoryRepo.ExecuteDeleteAsync(new GroupedNames()); // OSPEC007
                await factoryRepo.ExecuteUpdateAsync(new GroupedNames(), s => s.SetProperty(p => p.Price, 1m)); // OSPEC007
                await memory.DeleteRangeAsync(new Names()); // OSPEC007
                await memory.ExecuteDeleteAsync(new Names()); // OSPEC007
                await repoInterface.DeleteRangeAsync(projInterface); // OSPEC007
                await repoInterface.ExecuteDeleteAsync(projBase); // OSPEC007
                await db.Products.ExecuteDeleteAsync(Specification.For<Product, string>(q => q.Select(p => p.Name))); // OSPEC007
                await db.Products.ExecuteUpdateAsync(new Plain().WithProjectionOf(new Names()), s => s.SetProperty(p => p.Price, 1m)); // OSPEC007
                await repo.ExecuteDeleteAsync(new CustomProj()); // OSPEC007
                await repo.ExecuteDeleteAsync(new HybridSpec()); // OSPEC007
                await repo.ExecuteDeleteAsync((ISpecification<Product>)new Names()); // OSPEC007
                await repo.ExecuteDeleteAsync((ISpecification<Product, string>)unknownEntity); // OSPEC007
                await repo.ExecuteDeleteAsync(constrainedProj); // OSPEC007
                await repo.ExecuteDeleteAsync(new ReversedNames()); // OSPEC004, OSPEC007

                ISpecification<Product> localProj = new Names();
                ISpecification<Product> localAlias = localProj;
                ISpecification<Product> localDowncast = (ISpecification<Product, string>)unknownEntity;
                await repo.DeleteRangeAsync(localProj); // OSPEC007
                await repo.ExecuteDeleteAsync(localAlias); // Its initializer is another entity-typed local.
                await repo.ExecuteDeleteAsync(localDowncast); // OSPEC007
            }
        }
        """);

    [Fact]
    public Task IgnoresValidBulkCallsCrossEntitySpecsAndReassignedLocals() => VerifyAsync("""
        public class Order { public int Id { get; set; } public string Code { get; set; } = ""; }
        public class Plain : Specification<Product> { public Plain() => Query.Where(p => p.Price > 0); }
        public class Names : Specification<Product, string> { public Names() => Query.Select(p => p.Name); }
        public sealed class CrossEntitySpec : Specification<Product>, ISpecification<Order, string> // OSPEC008
        {
            public CrossEntitySpec() => Query.Where(p => p.Price > 0);
            System.Linq.Expressions.Expression<Func<Order, string>>? ISpecification<Order, string>.Selector => o => o.Code;
            System.Linq.Expressions.Expression<Func<Order, IEnumerable<string>>>? ISpecification<Order, string>.SelectorMany => null;
            Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Order, string>.PostProcessingAction => null;
            IEnumerable<OrderExpressionInfo<string>> ISpecification<Order, string>.ResultOrderExpressions => [];
            int ISpecification<Order, string>.ResultSkip => -1;
            int ISpecification<Order, string>.ResultTake => -1;
            bool ISpecification<Order, string>.IsGrouped => false;
            Dictionary<string, object> ISpecification<Order>.Items => [];
            IEnumerable<WhereExpressionInfo<Order>> ISpecification<Order>.WhereExpressions => [];
            IEnumerable<OrderExpressionInfo<Order>> ISpecification<Order>.OrderExpressions => [];
            IEnumerable<IncludeExpressionInfo<Order>> ISpecification<Order>.IncludeExpressions => [];
            IEnumerable<string> ISpecification<Order>.IncludeStrings => [];
            IEnumerable<SearchExpressionInfo<Order>> ISpecification<Order>.SearchCriterias => [];
            int ISpecification<Order>.Take => -1;
            int ISpecification<Order>.Skip => -1;
            Func<IEnumerable<Order>, IEnumerable<Order>>? ISpecification<Order>.PostProcessingAction => null;
            IEnumerable<string> ISpecification<Order>.QueryTags => [];
            bool ISpecification<Order>.AsTracking => false;
            bool ISpecification<Order>.AsNoTracking => false;
            bool ISpecification<Order>.AsSplitQuery => false;
            bool ISpecification<Order>.AsNoTrackingWithIdentityResolution => false;
            bool ISpecification<Order>.IgnoreQueryFilters => false;
            bool ISpecification<Order>.IgnoreAutoIncludes => false;
            IEnumerable<string> ISpecification<Order>.IgnoredQueryFilters => [];
            bool ISpecification<Order>.IsDistinct => false;
            IEnumerable<string> ISpecification<Order, string>.Evaluate(IEnumerable<Order> entities) => [];
            IEnumerable<Order> ISpecification<Order>.Evaluate(IEnumerable<Order> entities) => [];
            bool ISpecification<Order>.IsSatisfiedBy(Order entity) => true;
            PagedResult<string> ISpecification<Order, string>.EvaluatePaged(IEnumerable<Order> entities, IPagingFilter filter) => throw new NotImplementedException();
            PagedResult<string> ISpecification<Order, string>.EvaluatePaged(IEnumerable<Order> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
            PagedResult<Order> ISpecification<Order>.EvaluatePaged(IEnumerable<Order> entities, IPagingFilter filter) => throw new NotImplementedException();
            PagedResult<Order> ISpecification<Order>.EvaluatePaged(IEnumerable<Order> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
        }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, ShopContext db, InMemoryRepository<Product> memory, ISpecification<Product> unknown, List<Product> products, bool flag)
            {
                await repo.DeleteRangeAsync(new Plain());
                await repo.DeleteRangeAsync(products);
                await repo.ExecuteDeleteAsync(new Plain());
                await repo.ExecuteUpdateAsync(new Plain(), s => s.SetProperty(p => p.Price, 1m));
                await repo.ExecuteDeleteAsync(Specification.For<Product>(q => q.Where(p => p.Price > 0)));
                await repo.ExecuteDeleteAsync(unknown);
                await repo.ExecuteDeleteAsync((ISpecification<Product>)null!);
                await memory.DeleteRangeAsync(new CrossEntitySpec());
                await db.Products.ExecuteDeleteAsync(new CrossEntitySpec());
                await db.Products.ExecuteUpdateAsync(new CrossEntitySpec(), s => s.SetProperty(p => p.Price, 1m));

                ISpecification<Product> reassigned = new Names();
                if (flag) reassigned = new Plain();
                await repo.ExecuteDeleteAsync(reassigned);
            }
        }
        """);

    [Fact]
    public async Task MessageNamesTheSpecificationMethodAndFix()
    {
        var diagnostics = await AnalyzeAsync("""
            public class Names : Specification<Product, string> { public Names() => Query.Select(p => p.Name); }
            public static class Calls { public static Task<int> Run(ProductRepository repo) => repo.ExecuteDeleteAsync(new Names()); }
            """);

        diagnostics.Should().ContainSingle().Which.GetMessage().Should().Be(
            "Specification 'Names' is a projection specification (ISpecification<T, TResult>), which ExecuteDeleteAsync doesn't support, so it throws NotSupportedException. Use an entity specification (ISpecification<T>) instead.");
    }

    [Fact]
    public async Task ReportsCrossAssemblyProjectionSpecificationPassedToBulkOperation()
    {
        var lib = CreateCompilation("""
            public class ExternalNames : Specification<Product, string>
            {
                public ExternalNames() => Query.Select(p => p.Name);
            }
            """);

        var appTree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("""
            using System.Threading.Tasks;
            public static class AppCalls
            {
                public static Task<int> Run(ProductRepository repo) => repo.ExecuteDeleteAsync(new ExternalNames());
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

        diagnostics.Where(d => d.Id == "AD0001").Should().BeEmpty();
        diagnostics.Where(d => d.Id.StartsWith("OSPEC", StringComparison.Ordinal))
            .Should().ContainSingle().Which.Id.Should().Be("OSPEC007");
    }
}

public class ExecutionTargetPrecisionTests
{
    [Fact]
    public Task UsesOnlySharedConstructorFactsWhenALocalCannotBeResolved() => VerifyAsync("""
        public class Limited : Specification<Product> { public Limited() => Query.Take(10); }
        public class Reversed : Specification<Product> { public Reversed() => Query.PostProcessingAction(xs => xs.Reverse()); }
        public class Sometimes : Specification<Product>
        {
            public Sometimes() { }
            public Sometimes(int count) => Query.Take(count);
        }
        public static class Calls
        {
            public static async Task<Limited> Run(ProductRepository repo, IPagingFilter page,
                Limited? maybe, IEnumerable<Limited> specs, IEnumerable<Reversed> reversed, bool flag)
            {
                var spec = new Limited();
                await repo.PagedListAsync(spec, page); // OSPEC003
                if (maybe is Limited matched) await repo.PagedListAsync(matched, page); // OSPEC003
                foreach (var item in specs)
                {
                    await repo.PagedListAsync(item, page); // OSPEC003
                    await repo.PagedListAsync(item.WithProjectionOf(Specification.For<Product, int>(q => q.Select(p => p.Id))), page); // OSPEC003
                }
                foreach (var item in reversed) await repo.CountAsync(item); // OSPEC004
                var post = new Reversed();
                if (post != null) await repo.CountAsync(post); // OSPEC004

                var original = new Limited();
                var alias = original;
                await repo.PagedListAsync(alias, page); // OSPEC003
                if (flag) original = new Limited();
                await repo.PagedListAsync(original, page); // OSPEC003

                var mixed = new Sometimes(2);
                if (flag) mixed = new Sometimes();
                await repo.PagedListAsync(mixed, page);
                return spec;
            }
        }
        """);

    [Fact]
    public Task HarmlessReadsPreserveAnInitializerButWritesInvalidateIt() => VerifyAsync("""
        public static class Calls
        {
            public static async Task<ISpecification<Product>> Run(ProductRepository repo, IPagingFilter page, bool flag)
            {
                var paged = Specification.For<Product>(q => q.Take(5));
                if (paged is not null) await repo.PagedListAsync(paged, page); // OSPEC003
                var post = Specification.For<Product>(q => q.PostProcessingAction(xs => xs.Reverse()));
                if (post != null) await repo.CountAsync(post); // OSPEC004
                ISpecification<Product> projected = Specification.For<Product, int>(q => q.Select(p => p.Id));
                if (projected is Specification<Product>) await repo.ExecuteDeleteAsync(projected); // OSPEC007

                var returned = Specification.For<Product>(q => q.Take(1));
                ISpecification<Product> copy;
                copy = returned;
                await repo.PagedListAsync(returned, page); // OSPEC003
                await repo.PagedListAsync(copy, page);
                var updated = Specification.For<Product>(q => q.Take(1));
                if (flag) updated = new Specification<Product>();
                await repo.PagedListAsync(updated, page);
                return returned;
            }
        }
        """);

    [Fact]
    public Task IgnoresStaticRepositoryAndEvaluatorHelpersButChecksDbSetExtensions() => VerifyAsync("""
        public class Limited : Specification<Product> { public Limited() => Query.Take(10); }
        public class Reversed : Specification<Product> { public Reversed() => Query.PostProcessingAction(xs => xs.Reverse()); }
        public class HelperRepo : InMemoryRepository<Product>
        {
            public static int CountAsync(ISpecification<Product> spec) => 0;
        }
        public class HelperEvaluator : InMemorySpecificationEvaluator
        {
            public static int EvaluatePaged(ISpecification<Product> spec) => 0;
        }
        public static class Calls
        {
            public static async Task Run(ShopContext db)
            {
                _ = HelperRepo.CountAsync(new Reversed());
                _ = HelperEvaluator.EvaluatePaged(new Limited());
                await OpenSpecification.EntityFrameworkCore.DbSetExtensions.CountAsync(db.Products, new Reversed()); // OSPEC004
            }
        }
        """);

    [Fact]
    public async Task ReportsBothProblemsAtTheExecutionMethodWithTheComposedName()
    {
        var diagnostics = await VerifyAsync("""
            public class Names : Specification<Product, string> { public Names() => Query.Select(p => p.Name); }
            public static class Calls
            {
                public static async Task Run(ProductRepository repo, IPagingFilter filter)
                {
                    var source = Specification.For<Product>(q => q.Take(1).PostProcessingAction(x => x.Reverse()));
                    var names = new Names();
                    var query = SpecificationExtensions.WithProjectionOf(projectionSpec: names, source: source);
                    await repo.PagedListAsync(query, filter); // OSPEC003, OSPEC004
                }
            }
            """);

        foreach (var diagnostic in diagnostics)
        {
            diagnostic.GetMessage().Should().StartWith("Specification 'Specification.For<Product>.WithProjectionOf(Names)' ");
            var location = diagnostic.Location;
            location.SourceTree!.GetText().ToString(location.SourceSpan).Should().Be("PagedListAsync");
        }
    }

    [Fact]
    public Task OnlyInstanceEvaluationUsesTheSpecificationReceiver() => VerifyAsync("""
        public class Limited : Specification<Product>
        {
            public Limited() => Query.Take(1);
            public static int EvaluatePaged(ISpecification<Product> spec) => 0;
        }
        public static class Calls
        {
            public static void Run(List<Product> items, IPagingFilter filter)
            {
                _ = Limited.EvaluatePaged(new Limited());
                _ = new Limited().EvaluatePaged(items, filter); // OSPEC003
            }
        }
        """);

    [Fact]
    public Task IgnoresUnrelatedServicesAndExtensionsWithMatchingMethodNames() => VerifyAsync("""
        public class TakeSpec : Specification<Product> { public TakeSpec() => Query.Take(10); }
        public class PostSpec : Specification<Product> { public PostSpec() => Query.PostProcessingAction(x => x.Reverse()); }
        public class NamesSpec : Specification<Product, string> { public NamesSpec() => Query.Select(p => p.Name); }
        public class EntityPostGrouped : Specification<Product, string>
        {
            public EntityPostGrouped() { Query.GroupBy(p => p.Category).Select(g => g.Key); ((ISpecificationBuilder<Product>)Query).PostProcessingAction(x => x.Reverse()); }
        }
        public class UnrelatedService
        {
            public Task<PagedResult<Product>> PagedListAsync(ISpecification<Product> spec, IPagingFilter filter) => throw new NotImplementedException();
            public Task<PagedResult<Product>> ToPagedListAsync(ISpecification<Product> spec, IPagingFilter filter) => throw new NotImplementedException();
            public PagedResult<Product> EvaluatePaged(IEnumerable<Product> items, ISpecification<Product> spec, IPagingFilter filter) => throw new NotImplementedException();
            public Task<Product?> FirstOrDefaultAsync(ISpecification<Product> spec) => Task.FromResult<Product?>(null);
            public Task<Product?> SingleOrDefaultAsync(ISpecification<Product> spec) => Task.FromResult<Product?>(null);
            public Task<int> CountAsync(ISpecification<Product> spec) => Task.FromResult(0);
            public Task<bool> AnyAsync(ISpecification<Product> spec) => Task.FromResult(false);
            public IAsyncEnumerable<Product> AsAsyncEnumerable(ISpecification<Product> spec) => throw new NotImplementedException();
            public Task<List<string>> ListAsync(ISpecification<Product, string> spec) => Task.FromResult(new List<string>());
            public Task<List<string>> ToListAsync(ISpecification<Product, string> spec) => Task.FromResult(new List<string>());
            public Task<IEnumerable<string>> ToEnumerableAsync(ISpecification<Product, string> spec) => Task.FromResult<IEnumerable<string>>([]);
            public IEnumerable<string> Evaluate(IEnumerable<Product> items, ISpecification<Product, string> spec) => [];
            public Task<int> DeleteRangeAsync(ISpecification<Product> spec) => Task.FromResult(0);
            public Task<int> ExecuteDeleteAsync(ISpecification<Product> spec) => Task.FromResult(0);
            public Task<int> ExecuteUpdateAsync(ISpecification<Product> spec) => Task.FromResult(0);
        }
        public static class UserSpecExtensions
        {
            public static Task<int> CountAsync(this IReadRepositoryBase<Product> repo, ISpecification<Product> spec, string tag) => Task.FromResult(0);
            public static Task<int> ExecuteDeleteAsync(this UnrelatedService svc, ISpecification<Product> spec) => Task.FromResult(0);
        }
        public static class Calls
        {
            public static async Task Run(UnrelatedService svc, IReadRepositoryBase<Product> repo, IPagingFilter filter, List<Product> products)
            {
                await svc.PagedListAsync(new TakeSpec(), filter);
                await svc.ToPagedListAsync(new TakeSpec(), filter);
                svc.EvaluatePaged(products, new TakeSpec(), filter);
                await svc.FirstOrDefaultAsync(new PostSpec());
                await svc.SingleOrDefaultAsync(new PostSpec());
                await svc.CountAsync(new PostSpec());
                await svc.AnyAsync(new PostSpec());
                _ = svc.AsAsyncEnumerable(new PostSpec());
                await svc.ListAsync(new EntityPostGrouped());
                await svc.ToListAsync(new EntityPostGrouped());
                await svc.ToEnumerableAsync(new EntityPostGrouped());
                _ = svc.Evaluate(products, new EntityPostGrouped());
                await svc.DeleteRangeAsync(new NamesSpec());
                await svc.ExecuteDeleteAsync(new NamesSpec());
                await svc.ExecuteUpdateAsync(new NamesSpec());
                await repo.CountAsync(new PostSpec(), "custom");
                await svc.ExecuteDeleteAsync(new PostSpec());
            }
        }
        """);

    [Fact]
    public Task MatchesCustomRepositoryAndEvaluatorImplementations() => VerifyAsync("""
        public class TakeSpec : Specification<Product> { public TakeSpec() => Query.Take(10); }
        public class PostSpec : Specification<Product> { public PostSpec() => Query.PostProcessingAction(x => x.Reverse()); }
        public class NamesSpec : Specification<Product, string> { public NamesSpec() => Query.Select(p => p.Name); }
        public class EntityPostGrouped : Specification<Product, string>
        {
            public EntityPostGrouped() { Query.GroupBy(p => p.Category).Select(g => g.Key); ((ISpecificationBuilder<Product>)Query).PostProcessingAction(x => x.Reverse()); }
        }
        public interface IAppRepo : IRepositoryBase<Product> { }
        public sealed class CustomRepo : IRepositoryBase<Product>
        {
            public Task<Product?> GetByIdAsync<TId>(TId id, System.Threading.CancellationToken ct = default) where TId : notnull => throw new NotImplementedException();
            public Task<Product?> FirstOrDefaultAsync(ISpecification<Product> spec, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<TResult?> FirstOrDefaultAsync<TResult>(ISpecification<Product, TResult> spec, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<Product?> SingleOrDefaultAsync(ISpecification<Product> spec, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<TResult?> SingleOrDefaultAsync<TResult>(ISpecification<Product, TResult> spec, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<List<Product>> ListAsync(System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<List<Product>> ListAsync(ISpecification<Product> spec, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<List<TResult>> ListAsync<TResult>(ISpecification<Product, TResult> spec, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<int> CountAsync(ISpecification<Product> spec, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<int> CountAsync(System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<int> CountAsync<TResult>(ISpecification<Product, TResult> spec, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<bool> AnyAsync(ISpecification<Product> spec, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<bool> AnyAsync(System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<bool> AnyAsync<TResult>(ISpecification<Product, TResult> spec, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<PagedResult<Product>> PagedListAsync(ISpecification<Product> spec, IPagingFilter filter, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<PagedResult<TResult>> PagedListAsync<TResult>(ISpecification<Product, TResult> spec, IPagingFilter filter, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public IAsyncEnumerable<Product> AsAsyncEnumerable(ISpecification<Product> spec) => throw new NotImplementedException();
            public IAsyncEnumerable<TResult> AsAsyncEnumerable<TResult>(ISpecification<Product, TResult> spec) => throw new NotImplementedException();
            public Task<Product> AddAsync(Product entity, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<IEnumerable<Product>> AddRangeAsync(IEnumerable<Product> entities, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<int> UpdateAsync(Product entity, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<int> UpdateRangeAsync(IEnumerable<Product> entities, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<int> DeleteAsync(Product entity, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<int> DeleteRangeAsync(IEnumerable<Product> entities, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<int> DeleteRangeAsync(ISpecification<Product> spec, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
            public Task<int> ExecuteDeleteAsync(ISpecification<Product> spec, System.Threading.CancellationToken ct = default) => throw new NotImplementedException();
        }
        public sealed class CustomEval : IInMemorySpecificationEvaluator
        {
            public IEnumerable<TResult> Evaluate<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> spec) => [];
            public IEnumerable<T> Evaluate<T>(IEnumerable<T> source, ISpecification<T> spec) => [];
            public PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> spec, IPagingFilter filter) => throw new NotImplementedException();
            public PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> spec, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
            public PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> spec, IPagingFilter filter) => throw new NotImplementedException();
            public PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> spec, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
        }
        public static class Calls
        {
            public static async Task Run(IAppRepo appRepo, CustomRepo customRepo, CustomEval eval, IPagingFilter filter, List<Product> products)
            {
                await appRepo.PagedListAsync(new TakeSpec(), filter); // OSPEC003
                await customRepo.CountAsync(new PostSpec()); // OSPEC004
                await customRepo.ExecuteDeleteAsync(new NamesSpec()); // OSPEC007
                eval.EvaluatePaged(products, new TakeSpec(), filter); // OSPEC003
                _ = eval.Evaluate(products, new EntityPostGrouped()); // OSPEC004
            }
        }
        """);

    [Fact]
    public async Task WorksWhenCompilationReferencesCoreOnlyWithoutEfCore()
    {
        var efCoreRefs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(System.IO.Path.PathSeparator)
            .Where(path => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                && !System.IO.Path.GetFileName(path).Contains("EntityFrameworkCore", StringComparison.OrdinalIgnoreCase))
            .Select(path => (Microsoft.CodeAnalysis.MetadataReference)Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(path))
            .ToArray();

        var tree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("""
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading.Tasks;
            using OpenSpecification;
            using OpenSpecification.Paging;
            using OpenSpecification.Testing;
            public class Item { public int Id { get; set; } public string Name { get; set; } = ""; }
            public class TakeItems : Specification<Item> { public TakeItems() => Query.Take(5); }
            public class ItemNames : Specification<Item, string> { public ItemNames() => Query.Select(i => i.Name); }
            public static class CoreCalls
            {
                public static async Task Run(InMemoryRepository<Item> repo, IPagingFilter filter)
                {
                    await repo.PagedListAsync(new TakeItems(), filter);
                    await repo.ExecuteDeleteAsync(new ItemNames());
                }
            }
            """, new Microsoft.CodeAnalysis.CSharp.CSharpParseOptions(Microsoft.CodeAnalysis.CSharp.LanguageVersion.CSharp13), path: "CoreOnly.cs");

        var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
            "CoreOnlyApp",
            [tree],
            efCoreRefs,
            new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));

        compilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();

        var diagnostics = await compilation
            .WithAnalyzers([new OpenSpecification.Analyzers.SpecificationAnalyzer()])
            .GetAllDiagnosticsAsync();

        diagnostics.Where(d => d.Id == "AD0001").Should().BeEmpty();
        diagnostics.Where(d => d.Id.StartsWith("OSPEC", StringComparison.Ordinal))
            .Select(d => d.Id)
            .Should().BeEquivalentTo(["OSPEC003", "OSPEC007"]);
    }

    [Fact]
    public async Task CoreOnlyConsumerShadowingDbSetExtensionsStaysQuiet()
    {
        var coreOnlyRefs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(System.IO.Path.PathSeparator)
            .Where(path => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                && !System.IO.Path.GetFileName(path).Contains("EntityFrameworkCore", StringComparison.OrdinalIgnoreCase))
            .Select(path => (Microsoft.CodeAnalysis.MetadataReference)Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(path))
            .ToArray();

        var tree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("""
            using OpenSpecification;
            namespace OpenSpecification.EntityFrameworkCore
            {
                public static class DbSetExtensions
                {
                    public static int ExecuteDeleteAsync(this string service, ISpecification<string> value) => 0;
                }
            }
            namespace ConsumerApp
            {
                using OpenSpecification.EntityFrameworkCore;
                public class Calls
                {
                    public int Run(ISpecification<string, int> projected) => "".ExecuteDeleteAsync(projected);
                }
            }
            """, new Microsoft.CodeAnalysis.CSharp.CSharpParseOptions(Microsoft.CodeAnalysis.CSharp.LanguageVersion.CSharp13), path: "ShadowDbSet.cs");

        var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
            "ConsumerShadow",
            [tree],
            coreOnlyRefs,
            new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));

        compilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();

        var diagnostics = await compilation
            .WithAnalyzers([new OpenSpecification.Analyzers.SpecificationAnalyzer()])
            .GetAllDiagnosticsAsync();

        diagnostics.Where(d => d.Id == "AD0001" || d.Id.StartsWith("OSPEC", StringComparison.Ordinal)).Should().BeEmpty();
    }

    [Fact]
    public void WarmExecutionCallbackAllocatesNothingOnUnrelatedOrValidCalls()
    {
        var compilation = CreateCompilation("""
            public interface IUserService { Task<int> CountAsync(ISpecification<Product> spec); }
            public class PostSpec : Specification<Product> { public PostSpec() => Query.PostProcessingAction(x => x.Reverse()); }
            public class NamesSpec : Specification<Product, string> { public NamesSpec() => Query.Select(p => p.Name); }
            public class UserService : IUserService, IDisposable
            {
                public Task<int> CountAsync(ISpecification<Product> spec) => Task.FromResult(0);
                public Task<int> ExecuteDeleteAsync(ISpecification<Product> spec) => Task.FromResult(0);
                public Task<PagedResult<Product>> PagedListAsync(ISpecification<Product> spec, IPagingFilter filter) => throw new NotImplementedException();
                public void Dispose() { }
            }
            public static class Calls
            {
                public static async Task Run(UserService svc, IPagingFilter filter, List<int> numbers, ShopContext db, ProductRepository repo)
                {
                    _ = await svc.CountAsync(new PostSpec());
                    _ = await svc.ExecuteDeleteAsync(new NamesSpec());
                    _ = await svc.PagedListAsync(new PostSpec(), filter);
                    numbers.Add(1);
                    _ = await db.Products.ToListAsync();
                    _ = await db.Products.FirstOrDefaultAsync();
                    _ = await db.Products.SingleOrDefaultAsync();
                    _ = await db.Products.CountAsync();
                    _ = await db.Products.AnyAsync();
                    _ = await repo.PagedListAsync(Specification.For<Product>(q => q.Where(p => p.Id > 0)), filter);
                    _ = await repo.PagedListAsync(new Specification<Product>().WithProjectionOf(new NamesSpec()), filter);
                }
            }
            """);

        var symbols = OpenSpecification.Analyzers.KnownSymbols.Create(compilation)!;
        var analysis = new OpenSpecification.Analyzers.SpecificationAnalyzer.CompilationAnalysis(compilation, symbols);
        var tree = compilation.SyntaxTrees[0];
        var model = compilation.GetSemanticModel(tree);
        var invocations = tree.GetRoot()
            .DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == "Run")
            .DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>()
            .Where(node => !node.Ancestors().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>().Any())
            .Select(node => model.GetOperation(node))
            .OfType<Microsoft.CodeAnalysis.Operations.IInvocationOperation>()
            .ToArray();

        invocations.Should().HaveCount(11);

        var reported = 0;
        Action<Microsoft.CodeAnalysis.Diagnostic> count = _ => reported++;
        var ctor = typeof(OperationAnalysisContext)
            .GetConstructors(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            .OrderBy(c => c.GetParameters().Length)
            .First();
        var contexts = invocations.Select(op => (OperationAnalysisContext)ctor.Invoke(
            ctor.GetParameters().Select(p =>
                p.ParameterType == typeof(Microsoft.CodeAnalysis.IOperation) ? (object)op
                : p.ParameterType == typeof(Microsoft.CodeAnalysis.ISymbol) ? compilation.Assembly
                : p.ParameterType == typeof(Microsoft.CodeAnalysis.Compilation) ? compilation
                : p.ParameterType == typeof(AnalyzerOptions) ? new AnalyzerOptions(System.Collections.Immutable.ImmutableArray<Microsoft.CodeAnalysis.AdditionalText>.Empty)
                : p.ParameterType == typeof(Action<Microsoft.CodeAnalysis.Diagnostic>) ? count
                : p.ParameterType == typeof(Func<Microsoft.CodeAnalysis.Diagnostic, bool>) ? (Func<Microsoft.CodeAnalysis.Diagnostic, bool>)(_ => true)
                : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType)
                : null).ToArray())).ToArray();

        foreach (var ctx in contexts)
        {
            analysis.AnalyzeInvocation(ctx);
        }

        reported.Should().Be(0);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            foreach (var ctx in contexts)
            {
                analysis.AnalyzeInvocation(ctx);
            }
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        allocated.Should().Be(0);
        reported.Should().Be(0);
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

        rules.Select(rule => rule.Id).Should().Equal("OSPEC001", "OSPEC002", "OSPEC003", "OSPEC004", "OSPEC005", "OSPEC006", "OSPEC007", "OSPEC008");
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
    public Task OnlyWarnsForKnownPositiveOffsetsAndApplicableLimits() => VerifyAsync("""
        public class FirstPage : Specification<Product> { public FirstPage() => Query.Skip(0); }
        public class Offset : Specification<Product> { public Offset(int skip) => Query.Skip(skip); }
        public class NegativeSkip : Specification<Product> { public NegativeSkip() => Query.Skip(-1); }
        public class NegativeTake : Specification<Product> { public NegativeTake() => Query.Take(-1); }
        public class TakeZero : Specification<Product> { public TakeZero() => Query.Take(0); }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, IPagingFilter filter)
            {
                await repo.PagedListAsync(new FirstPage(), filter);
                await repo.PagedListAsync(new Offset(0), filter);
                await repo.PagedListAsync(new Offset(5), filter);
                await repo.PagedListAsync(new NegativeSkip(), filter);
                await repo.PagedListAsync(new NegativeTake(), filter);
                var offset = Environment.TickCount;
                await repo.PagedListAsync(Specification.For<Product>(q => q.Skip(offset)), filter);
                await repo.PagedListAsync(Specification.For<Product, string>(q => q.Select(p => p.Name).Skip(offset)), filter);
                await repo.PagedListAsync(Specification.For<Product, string>(q => q.GroupBy(p => p.Name).Skip(offset).Select(g => g.Key)), filter);
                await repo.PagedListAsync(Specification.For<Product>(q => q.Skip(1 + 1)), filter); // OSPEC003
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
                await repo.PagedListAsync(mixed, filter); // No shared paging stage.
            }
        }
        """);

    [Fact]
    public Task DistinguishesKnownConstructorCallsFromMixedPagingOnAParameter() => VerifyAsync("""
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
                await repo.PagedListAsync(either, filter);
                await repo.PagedListAsync(new EitherPaged(), filter); // OSPEC003
                await repo.PagedListAsync(new EitherPaged(5), filter); // OSPEC003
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
    public Task DoesNotInferClausesThroughAliasesOrRefLocals() => VerifyAsync("""
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, IPagingFilter filter)
            {
                var first = Specification.For<Product>(q => q.Take(5));
                var alias = first;
                await repo.PagedListAsync(first, filter); // OSPEC003
                await repo.PagedListAsync(alias, filter);

                var post = Specification.For<Product>(q => q.PostProcessingAction(xs => xs.Reverse()));
                var postAlias = post;
                await repo.CountAsync(post); // OSPEC004
                await repo.CountAsync(postAlias);

                var changed = Specification.For<Product>(q => q.Take(1));
                ref var byRef = ref changed;
                byRef = new Specification<Product>();
                await repo.PagedListAsync(changed, filter);
            }
        }
        """);

    [Fact]
    public Task OnlyInfersAnImplicitBaseCallWithASingleAccessibleCandidate() => VerifyAsync("""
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
    public Task OnlyUsesUnambiguousOrCompilerBoundBaseConstructors() => VerifyAsync("""
        public class Base : Specification<Product>
        {
            protected Base() => Query.Take(1);
            protected Base(int skip = 0) { }
        }
        public class Implicit : Base { }
        public class Explicit : Base { public Explicit() : base() { } }
        public class OwnClause : Base { public OwnClause() : base(0) => Query.Take(3); }
        public static class Calls
        {
            public static async Task Run(ProductRepository repo, IPagingFilter filter)
            {
                await repo.PagedListAsync(new Implicit(), filter);
                await repo.PagedListAsync(new Explicit(), filter); // OSPEC003
                await repo.PagedListAsync(new OwnClause(), filter); // OSPEC003
            }
        }
        """);

    [Fact]
    public async Task HandlesLargeFlatTopLevelProgram()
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
