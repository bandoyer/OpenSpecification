using System.Collections;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using OpenSpecification.Paging;
using OpenSpecification.Testing;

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

    private sealed class AllSingleClausesEntitySpec : Specification<Customer>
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

    private sealed class AllSingleClausesProjectedSpec : Specification<Customer, string>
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
    public void NamedSubclass_TryGetOwnAndDescribe_KeepSingleItemOneOrManyUnboxed_WithoutAllocatingArraysOrItems()
    {
        var entitySpec = new AllSingleClausesEntitySpec();
        var projectedSpec = new AllSingleClausesProjectedSpec();
        var entityOrderProj = new SingleOrderProjectedSpec();

        // Warm up per-Type caches on throwaway instances.
        _ = new AllSingleClausesEntitySpec().Describe();
        _ = new AllSingleClausesProjectedSpec().Describe();
        _ = ResultOrderHelper.HasOwnOrdering(new SingleOrderProjectedSpec());

        // Exercise Describe(), TryGetOwn*, evaluators, validators, ApplyCriteria, and HasOwnOrdering.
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

    private sealed class LazyUnusedGettersSpec : Specification<Customer>, ISpecification<Customer>
    {
        public int OrderGetterCalls { get; private set; }
        public int IncludeGetterCalls { get; private set; }
        public int IncludeStringGetterCalls { get; private set; }
        public int QueryTagGetterCalls { get; private set; }
        public int IgnoredFilterGetterCalls { get; private set; }

        public LazyUnusedGettersSpec()
        {
            Query.Where(c => c.Id > 0);
        }

        IEnumerable<OrderExpressionInfo<Customer>> ISpecification<Customer>.OrderExpressions
        {
            get { OrderGetterCalls++; throw new InvalidOperationException("OrderExpressions probed eagerly"); }
        }

        IEnumerable<IncludeExpressionInfo<Customer>> ISpecification<Customer>.IncludeExpressions
        {
            get { IncludeGetterCalls++; throw new InvalidOperationException("IncludeExpressions probed eagerly"); }
        }

        IEnumerable<string> ISpecification<Customer>.IncludeStrings
        {
            get { IncludeStringGetterCalls++; throw new InvalidOperationException("IncludeStrings probed eagerly"); }
        }

        IEnumerable<string> ISpecification<Customer>.QueryTags
        {
            get { QueryTagGetterCalls++; throw new InvalidOperationException("QueryTags probed eagerly"); }
        }

        IEnumerable<string> ISpecification<Customer>.IgnoredQueryFilters
        {
            get { IgnoredFilterGetterCalls++; throw new InvalidOperationException("IgnoredQueryFilters probed eagerly"); }
        }
    }

    [Fact]
    public async Task LazyProbing_CountAsyncAndWhereEvaluator_NeverInvokeUnrequestedGetters()
    {
        var repo = new InMemoryRepository<Customer>([new Customer { Id = 1, Name = "Ada" }, new Customer { Id = 0, Name = "Zero" }]);
        var spec = new LazyUnusedGettersSpec();

        var count = await repo.CountAsync(spec);
        var any = await repo.AnyAsync(spec);
        var isValid = spec.IsSatisfiedBy(new Customer { Id = 1, Name = "Ada" });

        count.Should().Be(1);
        any.Should().BeTrue();
        isValid.Should().BeTrue();
        spec.OrderGetterCalls.Should().Be(0);
        spec.IncludeGetterCalls.Should().Be(0);
        spec.IncludeStringGetterCalls.Should().Be(0);
        spec.QueryTagGetterCalls.Should().Be(0);
        spec.IgnoredFilterGetterCalls.Should().Be(0);
    }

    private sealed class ConditionalBaseDelegationSpec : Specification<Customer>, ISpecification<Customer>
    {
        private static readonly WhereExpressionInfo<Customer>[] Custom = [new(c => c.Id == 2)];
        public bool UseCustom { get; set; }

        public ConditionalBaseDelegationSpec()
        {
            Query.Where(c => c.Id == 1);
        }

        IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions
            => UseCustom ? Custom : base.WhereExpressions;
    }

    private sealed class ImplicitNewReimplSpec : Specification<Customer>, ISpecification<Customer>
    {
        private static readonly WhereExpressionInfo<Customer>[] Override = [new(c => c.Id == 2)];

        public ImplicitNewReimplSpec()
        {
            Query.Where(c => c.Id == 1);
        }

        public new IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => Override;
    }

    private sealed class CrossPropertyDelegatingSpec : Specification<Customer>, ISpecification<Customer>
    {
        public CrossPropertyDelegatingSpec()
        {
            Query.Include("Orders").TagWith("builder-tag");
        }

        // Delegates QueryTags to ISpecification<T>.IncludeStrings — must NOT trigger false Own via shared sentinel.
        IEnumerable<string> ISpecification<Customer>.QueryTags => ((ISpecification<Customer>)this).IncludeStrings;
    }

    private sealed class CrossInstanceDelegatingSpec(Specification<Customer> other) : Specification<Customer>, ISpecification<Customer>
    {
        IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions
            => ((ISpecification<Customer>)other).WhereExpressions;
    }

    [Fact]
    public void Reimplementations_ConditionalBaseImplicitNewCrossPropertyAndCrossInstance_NeverFalseFastPath()
    {
        var items = new[]
        {
            new Customer { Id = 1, Name = "One" },
            new Customer { Id = 2, Name = "Two" },
        };

        // Conditional delegation to base.WhereExpressions first returns base (must NOT cache Own!)
        var conditional = new ConditionalBaseDelegationSpec { UseCustom = false };
        InMemorySpecificationEvaluator.Default.Evaluate(items, conditional).Select(c => c.Id).Should().Equal(1);
        conditional.UseCustom = true;
        InMemorySpecificationEvaluator.Default.Evaluate(items, conditional).Select(c => c.Id).Should().Equal(2);
        conditional.IsSatisfiedBy(items[1]).Should().BeTrue();
        conditional.IsSatisfiedBy(items[0]).Should().BeFalse();

        // Implicit (: ISpecification<T> + public new) re-implementation
        var implicitSpec = new ImplicitNewReimplSpec();
        InMemorySpecificationEvaluator.Default.Evaluate(items, implicitSpec).Select(c => c.Id).Should().Equal(2);
        implicitSpec.Describe().Should().Be("ImplicitNewReimplSpec: Where(1)");

        // Cross-property delegation (QueryTags -> ISpecification<T>.IncludeStrings)
        var crossProp = new CrossPropertyDelegatingSpec();
        Specification<Customer>.TryGetOwnQueryTags(crossProp, out _, out var fallbackTags).Should().BeFalse();
        fallbackTags.Should().Equal("Orders");

        // Cross-instance delegation (WhereExpressions -> other spec's ISpecification<T>.WhereExpressions)
        var other = new AllSingleClausesEntitySpec();
        var crossInst = new CrossInstanceDelegatingSpec(other);
        Specification<Customer>.TryGetOwnWhereExpressions(crossInst, out _, out var fallbackWhere).Should().BeFalse();
        fallbackWhere.Should().ContainSingle();
    }

    private sealed class ThrowingFirstProbeSpec : Specification<Customer>, ISpecification<Customer>
    {
        public bool ShouldThrow { get; set; } = true;

        public ThrowingFirstProbeSpec()
        {
            Query.Where(c => c.Id == 1);
        }

        IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions
            => ShouldThrow
                ? throw new InvalidOperationException("boom-on-probe")
                : [new(c => c.Id == 2)];
    }

    [Fact]
    public void ThrowingFirstProbe_RestoresProbeStateAndKeepsBitmaskUnknown()
    {
        var items = new[] { new Customer { Id = 1 }, new Customer { Id = 2 } };
        var failing = new ThrowingFirstProbeSpec { ShouldThrow = true };

        FluentActions.Invoking(() => InMemorySpecificationEvaluator.Default.Evaluate(items, failing))
            .Should().Throw<InvalidOperationException>().WithMessage("boom-on-probe");

        // Probe state restored: an ordinary named subclass works right away on the same thread.
        InMemorySpecificationEvaluator.Default.Evaluate(items, new AllSingleClausesEntitySpec())
            .Should().BeEmpty();

        // Bitmask remained Unknown (not falsely cached Own): second attempt still invokes re-implemented getter.
        var secondFailing = new ThrowingFirstProbeSpec { ShouldThrow = true };
        FluentActions.Invoking(() => InMemorySpecificationEvaluator.Default.Evaluate(items, secondFailing))
            .Should().Throw<InvalidOperationException>().WithMessage("boom-on-probe");

        // Once the getter succeeds, it caches Reimplemented and honors the override.
        var recovering = new ThrowingFirstProbeSpec { ShouldThrow = false };
        InMemorySpecificationEvaluator.Default.Evaluate(items, recovering).Select(c => c.Id).Should().Equal(2);
    }

    private sealed class PartialReimplSpec : Specification<Customer>, ISpecification<Customer>
    {
        private static readonly OrderExpressionInfo<Customer>[] Desc =
            [OrderExpressionInfo<Customer>.Create(c => c.Id, OrderTypeEnum.OrderByDescending)];

        public PartialReimplSpec()
        {
            Query.Where(c => c.Id > 0).OrderBy(c => c.Id);
        }

        IEnumerable<OrderExpressionInfo<Customer>> ISpecification<Customer>.OrderExpressions => Desc;
    }

    [Fact]
    public void PartialReimplementation_HonorsReimplementedProperty_WhileKeepingUnchangedPropertiesOnZeroAllocFastPath()
    {
        var items = new[] { new Customer { Id = 1 }, new Customer { Id = 2 } };
        _ = InMemorySpecificationEvaluator.Default.Evaluate(items, new PartialReimplSpec()).ToList();

        var spec = new PartialReimplSpec();
        var result = InMemorySpecificationEvaluator.Default.Evaluate(items, spec).Select(c => c.Id).ToArray();

        result.Should().Equal(2, 1);
        // WhereExpressions was NOT re-implemented, so its OneOrMany stays bare (unboxed).
        spec.OneOrManyWhereExpressions.RawValue.Should().BeOfType<WhereExpressionInfo<Customer>>();
    }

    private sealed class ConcurrentFreshNamedSpec : Specification<Customer>
    {
        public ConcurrentFreshNamedSpec()
        {
            Query.Where(c => c.Id > 0).OrderBy(c => c.Id).TagWith("t");
        }
    }

    private sealed class ConcurrentFreshPartialSpec : Specification<Customer>, ISpecification<Customer>
    {
        private static readonly OrderExpressionInfo<Customer>[] Desc =
            [OrderExpressionInfo<Customer>.Create(c => c.Id, OrderTypeEnum.OrderByDescending)];

        public ConcurrentFreshPartialSpec()
        {
            Query.Where(c => c.Id > 0).OrderBy(c => c.Id);
        }

        IEnumerable<OrderExpressionInfo<Customer>> ISpecification<Customer>.OrderExpressions => Desc;
    }

    [Fact]
    public async Task ConcurrentFirstUseProbing_AcrossDistinctProperties_ProducesConsistentResults()
    {
        var items = new[] { new Customer { Id = 1, Name = "A" }, new Customer { Id = 2, Name = "B" } };
        const int threads = 16;
        using var barrier = new Barrier(threads);

        var tasks = Enumerable.Range(0, threads).Select(i => Task.Run(() =>
        {
            barrier.SignalAndWait();
            var named = new ConcurrentFreshNamedSpec();
            var namedIds = InMemorySpecificationEvaluator.Default.Evaluate(items, named).Select(c => c.Id).ToArray();
            var namedDesc = named.Describe();
            var namedRawOk = named.OneOrManyWhereExpressions.RawValue is WhereExpressionInfo<Customer>;

            var partial = new ConcurrentFreshPartialSpec();
            var partialIds = InMemorySpecificationEvaluator.Default.Evaluate(items, partial).Select(c => c.Id).ToArray();
            var partialDesc = partial.Describe();

            return namedIds.SequenceEqual([1, 2])
                && namedDesc == "ConcurrentFreshNamedSpec: Where(1), OrderBy(1), TagWith(1)"
                && namedRawOk
                && partialIds.SequenceEqual([2, 1])
                && partialDesc == "ConcurrentFreshPartialSpec: Where(1), OrderBy(1)";
        })).ToArray();

        var results = await Task.WhenAll(tasks);
        results.Should().AllSatisfy(r => r.Should().BeTrue());
    }

    private sealed class ReimplClearToEmptySpec : Specification<Customer>, ISpecification<Customer>
    {
        public ReimplClearToEmptySpec()
        {
            Query.Where(c => c.Id == 999);
        }

        IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions => [];
    }

    [Fact]
    public void ClearToEmptyReimplementation_UsingArrayEmpty_NeverFalselyCachesOwn()
    {
        var items = new[] { new Customer { Id = 1 }, new Customer { Id = 2 } };
        var spec = new ReimplClearToEmptySpec();

        InMemorySpecificationEvaluator.Default.Evaluate(items, spec).Select(c => c.Id).Should().Equal(1, 2);
        InMemorySpecificationEvaluator.Default.Evaluate(items, new ReimplClearToEmptySpec()).Select(c => c.Id).Should().Equal(1, 2);
        spec.Describe().Should().Be("ReimplClearToEmptySpec: (empty)");
    }

    private sealed class ReentrantProbingSpec : Specification<Customer>, ISpecification<Customer>
    {
        public string NestedDescription { get; private set; } = string.Empty;

        public ReentrantProbingSpec()
        {
            Query.Where(c => c.Id == 1);
        }

        IEnumerable<WhereExpressionInfo<Customer>> ISpecification<Customer>.WhereExpressions
        {
            get
            {
                NestedDescription = new AllSingleClausesEntitySpec().Describe();
                return [new(c => c.Id == 2)];
            }
        }
    }

    [Fact]
    public void ReentrantProbe_InsideExplicitGetter_PreservesOuterProbeAndInnerFastPath()
    {
        var items = new[] { new Customer { Id = 1 }, new Customer { Id = 2 } };
        var spec = new ReentrantProbingSpec();

        var result = InMemorySpecificationEvaluator.Default.Evaluate(items, spec).Select(c => c.Id).ToArray();

        result.Should().Equal(2);
        spec.NestedDescription.Should().Contain("AllSingleClausesEntitySpec: Where(1)");
    }
}
