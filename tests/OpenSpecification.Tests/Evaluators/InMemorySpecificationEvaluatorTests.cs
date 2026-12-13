namespace Tests.Evaluators;

public class InMemorySpecificationEvaluatorTests
{
    private static readonly InMemorySpecificationEvaluator _evaluator = InMemorySpecificationEvaluator.Default;

    public record Customer(int Id, string FirstName, string LastName);
    public record CustomerWithMails(int Id, string FirstName, string LastName, List<string> Emails);

    [Fact]
    public void Evaluate_ThrowsSelectorNotFoundException_GivenNoSelector()
    {
        var spec = new Specification<Customer, string>();

        var sut = () => _evaluator.Evaluate([], spec);

        sut.Should().Throw<SelectorNotFoundException>();
    }

    [Fact]
    public void Evaluate_ThrowsConcurrentSelectorsException_GivenSelectAndSelectMany()
    {
        var spec = new Specification<CustomerWithMails, string>();
        spec.Query.Select(x => x.FirstName);
        spec.Query.SelectMany(x => x.Emails);

        var sut = () => _evaluator.Evaluate([], spec);

        sut.Should().Throw<ConcurrentSelectorsException>();
    }

    [Fact]
    public void Evaluate_Filters_GivenSpec()
    {
        List<Customer> input =
        [
            new(1, "axxa", "axya"),
            new(2, "aaaa", "axya"),
            new(3, "aaaa", "axya"),
            new(4, "aaaa", "axya")
        ];

        List<Customer> expected =
        [
            new(3, "aaaa", "axya")
        ];

        var spec = new Specification<Customer>();
        spec.Query
            .Where(x => x.Id > 1)
            .Search(x => x.LastName, "%xy%")
            .OrderBy(x => x.Id)
            .Skip(1)
            .Take(1);

        var actual = _evaluator.Evaluate(input, spec).ToList();
        var actualFromSpec = spec.Evaluate(input).ToList();

        actual.Should().Equal(actualFromSpec);
        actual.Should().Equal(expected);
    }

    [Fact]
    public void Evaluate_Filters_GivenSpecWithSelect()
    {
        List<Customer> input =
        [
            new(1, "axxa", "axya"),
            new(2, "aaaa", "axya"),
            new(3, "vvvv", "axya"),
            new(4, "aaaa", "axya")
        ];

        List<string> expected = ["vvvv"];

        var spec = new Specification<Customer, string>();
        spec.Query
            .Where(x => x.Id > 1)
            .Search(x => x.LastName, "%xy%")
            .OrderBy(x => x.Id)
            .Skip(1)
            .Take(1)
            .Select(x => x.FirstName);

        var actual = _evaluator.Evaluate(input, spec).ToList();
        var actualFromSpec = spec.Evaluate(input).ToList();

        actual.Should().Equal(actualFromSpec);
        actual.Should().Equal(expected);
    }

    [Fact]
    public void Evaluate_Filters_GivenSpecWithSelectMany()
    {
        List<CustomerWithMails> input =
        [
            new(1, "axxa", "axya", []),
            new(2, "aaaa", "axya", []),
            new(3, "aaaa", "axya", ["zzz", "www"]),
            new(4, "aaaa", "axya", ["yyy"])
        ];

        // TODO: This is a known flaw. Pagination should be applied after SelectMany [Fati, 11/03/2025]
        // It's a major breaking change, so it will be postponed to v10.
        List<string> expected = ["zzz", "www", "yyy"];

        var spec = new Specification<CustomerWithMails, string>();
        spec.Query
            .Where(x => x.Id > 1)
            .Search(x => x.LastName, "%xy%")
            .OrderBy(x => x.Id)
            .Skip(1)
            .Take(2)
            .SelectMany(x => x.Emails);

        var actual = _evaluator.Evaluate(input, spec).ToList();
        var actualFromSpec = spec.Evaluate(input).ToList();

        actual.Should().Equal(actualFromSpec);
        actual.Should().Equal(expected);
    }

    [Fact]
    public void Evaluate_Filters_GivenSpecAndPostProcessingAction()
    {
        List<Customer> input =
        [
            new(1, "axxa", "axya"),
            new(2, "aaaa", "axya"),
            new(3, "aaaa", "axya"),
            new(4, "aaaa", "axya")
        ];

        List<Customer> expected =
        [
            new(3, "aaaa", "axya")
        ];

        var spec = new Specification<Customer>();
        spec.Query
            .Where(x => x.Id > 1)
            .PostProcessingAction(x => x.Where(c => c.Id == 3));

        var actual = _evaluator.Evaluate(input, spec).ToList();
        var actualFromSpec = spec.Evaluate(input).ToList();

        actual.Should().Equal(actualFromSpec);
        actual.Should().Equal(expected);
    }

    [Fact]
    public void Evaluate_Filters_GivenSpecWithSelectAndPostProcessingAction()
    {
        List<Customer> input =
        [
            new(1, "axxa", "axya"),
            new(2, "aaaa", "axya"),
            new(3, "vvvv", "axya"),
            new(4, "aaaa", "axya")
        ];

        List<string> expected = ["vvvv"];

        var spec = new Specification<Customer, string>();
        spec.Query
            .Where(x => x.Id > 1)
            .PostProcessingAction(x => x.Where(c => c == "vvvv"))
            .Select(x => x.FirstName);

        var actual = _evaluator.Evaluate(input, spec).ToList();
        var actualFromSpec = spec.Evaluate(input).ToList();

        actual.Should().Equal(actualFromSpec);
        actual.Should().Equal(expected);
    }

    [Fact]
    public void Evaluate_DoesNotFilter_GivenEmptySpec()
    {
        List<Customer> input =
        [
            new(1, "axxa", "axya"),
            new(2, "aaaa", "axya"),
            new(3, "aaaa", "axya"),
            new(4, "aaaa", "axya")
        ];

        List<Customer> expected =
        [
            new(1, "axxa", "axya"),
            new(2, "aaaa", "axya"),
            new(3, "aaaa", "axya"),
            new(4, "aaaa", "axya")
        ];

        var spec = new Specification<Customer>();

        var actual = _evaluator.Evaluate(input, spec).ToList();
        var actualFromSpec = spec.Evaluate(input).ToList();

        actual.Should().Equal(actualFromSpec);
        actual.Should().Equal(expected);
    }

    [Fact]
    public void Constructor_SetsProvidedEvaluators()
    {
        var evaluators = new List<IInMemoryEvaluator>
        {
            WhereEvaluator.Instance,
            OrderEvaluator.Instance,
            WhereEvaluator.Instance,
        };

        var evaluator = new InMemorySpecificationEvaluator(evaluators);

        var result = EvaluatorsOf(evaluator);
        result.Should().HaveSameCount(evaluators);
        result.Should().Equal(evaluators);
    }

    [Fact]
    public void DerivedSpecificationEvaluatorCanAlterDefaultEvaluator()
    {
        var evaluator = new SpecificationEvaluatorDerived();

        var result = EvaluatorsOf(evaluator);
        result.Should().HaveCount(7);
        result[0].Should().BeOfType<SearchMemoryEvaluator>();
        result[1].Should().BeOfType<WhereEvaluator>();
        result[2].Should().BeOfType<SearchMemoryEvaluator>();
        result[3].Should().BeOfType<DistinctEvaluator>();
        result[4].Should().BeOfType<OrderEvaluator>();
        result[5].Should().BeOfType<PaginationEvaluator>();
        result[6].Should().BeOfType<WhereEvaluator>();
    }

    [Fact]
    public void Evaluate_DeduplicatesEntityBeforeOrderAndPaging_GivenEntityDistinctSpec()
    {
        List<Customer> input =
        [
            new(3, "c", "xy"),
            new(1, "a", "xy"),
            new(2, "b", "xy"),
            new(1, "a", "xy"),
            new(3, "c", "xy"),
            new(4, "d", "zz"),
        ];

        var spec = new Specification<Customer>();
        spec.Query
            .Where(x => x.Id > 0)
            .Search(x => x.LastName, "%xy%")
            .Distinct()
            .OrderBy(x => x.Id)
            .Skip(1)
            .Take(2);

        var actual = spec.Evaluate(input).ToList();

        actual.Should().Equal([new Customer(2, "b", "xy"), new Customer(3, "c", "xy")]);
    }

    [Fact]
    public void Evaluate_DeduplicatesValueTypes_GivenEntityDistinctSpec()
    {
        var spec = new Specification<int>();
        spec.Query
            .Where(x => x > 0)
            .Distinct()
            .OrderBy(x => x);

        var actual = spec.Evaluate([3, 1, 2, 1, 3, -5]).ToList();

        actual.Should().Equal([1, 2, 3]);
    }

    [Fact]
    public void Evaluate_DeduplicatesAfterSelectAndBeforeSkipTakeAndPostProcessing()
    {
        List<Customer> input =
        [
            new(1, "dup", "xy"),
            new(2, "dup", "xy"),
            new(3, "mid", "xy"),
            new(4, "end", "xy"),
            new(5, "end", "xy"),
        ];

        var spec = new Specification<Customer, string>();
        spec.Query
            .Select(x => x.FirstName)
            .Distinct()
            .Skip(1)
            .Take(2)
            .PostProcessingAction(items => items.Select(x => x.ToUpperInvariant()));

        var actual = spec.Evaluate(input).ToList();

        actual.Should().Equal(["MID", "END"]);
    }

    [Fact]
    public void Evaluate_DeduplicatesAfterSelectManyAndBeforeSkipTakeAndPostProcessing()
    {
        List<CustomerWithMails> input =
        [
            new(1, "a", "xy", ["m1", "m2"]),
            new(2, "b", "xy", ["m2", "m3"]),
            new(3, "c", "xy", ["m3", "m4"]),
        ];

        var spec = new Specification<CustomerWithMails, string>();
        spec.Query
            .SelectMany(x => x.Emails)
            .Distinct()
            .Skip(1)
            .Take(2)
            .PostProcessingAction(items => items.Select(x => $"*{x}"));

        var actual = spec.Evaluate(input).ToList();

        actual.Should().Equal(["*m2", "*m3"]);
    }

    [Fact]
    public void Evaluate_ThrowsNotSupportedException_GivenEntitySkipOrTakeWithDistinctProjection()
    {
        var selectSpec = new Specification<Customer, string>();
        selectSpec.Query.Skip(1).Select(x => x.FirstName).Distinct();

        var selectManySpec = new Specification<CustomerWithMails, string>();
        selectManySpec.Query.Take(1).Distinct().SelectMany(x => x.Emails);

        var skipZeroSpec = new Specification<Customer, string>();
        skipZeroSpec.Query.Skip(0).Select(x => x.FirstName).Distinct();

        FluentActions.Invoking(() => _evaluator.Evaluate([], selectSpec).ToList())
            .Should().Throw<NotSupportedException>().WithMessage("*entity Skip or Take before a distinct projection*");
        FluentActions.Invoking(() => _evaluator.Evaluate([], selectManySpec).ToList())
            .Should().Throw<NotSupportedException>().WithMessage("*entity Skip or Take before a distinct projection*");
        FluentActions.Invoking(() => _evaluator.Evaluate([], skipZeroSpec).ToList())
            .Should().Throw<NotSupportedException>().WithMessage("*entity Skip or Take before a distinct projection*");
    }

    [Fact]
    public void Evaluate_ThrowsNotSupportedException_GivenOrderByWithDistinctSelectProjection()
    {
        var spec = new Specification<Customer, string>();
        spec.Query
            .OrderBy(x => x.Id)
            .Distinct()
            .Select(x => x.FirstName);

        var sut = () => _evaluator.Evaluate([], spec).ToList();

        sut.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void Evaluate_ThrowsNotSupportedException_GivenOrderByWithDistinctSelectManyProjection()
    {
        var spec = new Specification<CustomerWithMails, string>();
        spec.Query
            .OrderByDescending(x => x.Id)
            .Distinct()
            .SelectMany(x => x.Emails);

        var sut = () => _evaluator.Evaluate([], spec).ToList();

        sut.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void IsSatisfiedBy_RemainsEntityCriteriaOnly_GivenDistinctSpec()
    {
        var spec = new Specification<Customer, string>();
        spec.Query.Where(x => x.Id > 1).Distinct().Select(x => x.FirstName);

        spec.IsSatisfiedBy(new Customer(2, "a", "b")).Should().BeTrue();
        spec.IsSatisfiedBy(new Customer(1, "a", "b")).Should().BeFalse();
    }

    [Fact]
    public void SearchMemoryEvaluator_AppliesToFullAndCriteriaOnly()
    {
        SearchMemoryEvaluator.Instance.AppliesTo(SpecificationEvaluationStage.Full).Should().BeTrue();
        SearchMemoryEvaluator.Instance.AppliesTo(SpecificationEvaluationStage.CriteriaOnly).Should().BeTrue();
        SearchMemoryEvaluator.Instance.AppliesTo((SpecificationEvaluationStage)2).Should().BeFalse();
        SearchMemoryEvaluator.Instance.AppliesTo((SpecificationEvaluationStage)99).Should().BeFalse();
    }

    [Fact]
    public void CustomInMemoryEvaluators_ParticipateOnlyInDeclaredStages_AcrossEvaluateAndEvaluatePaged()
    {
        var calls = new List<string>();
        var evaluator = new InMemorySpecificationEvaluator(
        [
            WhereEvaluator.Instance,
            new StageRecordingMemoryEvaluator("all", static s => s is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly, calls),
            new StageRecordingMemoryEvaluator("full", static s => s == SpecificationEvaluationStage.Full, calls),
            new StageRecordingMemoryEvaluator("criteria", static s => s == SpecificationEvaluationStage.CriteriaOnly, calls),
            DistinctEvaluator.Instance,
            OrderEvaluator.Instance,
            PaginationEvaluator.Instance,
        ]);

        var customers = new List<Customer>
        {
            new(2, "B", "Last"),
            new(1, "A", "Last"),
            new(3, "A", "Last"),
        };

        var entitySpec = new Specification<Customer>();
        entitySpec.Query.Where(x => x.Id > 0);
        calls.Clear();
        evaluator.Evaluate(customers, entitySpec).Should().HaveCount(3);
        calls.Should().Equal("all", "full");

        calls.Clear();
        evaluator.EvaluatePaged(customers, entitySpec, new OpenSpecification.Paging.PagingFilter { Page = 1, PageSize = 2 }).Items.Should().HaveCount(2);
        calls.Should().Equal("all", "full");

        var plainProjSpec = new Specification<Customer, string>();
        plainProjSpec.Query.Select(x => x.FirstName);
        calls.Clear();
        evaluator.Evaluate(customers, plainProjSpec).Should().Equal("B", "A", "A");
        calls.Should().Equal("all", "full");

        calls.Clear();
        evaluator.EvaluatePaged(customers, plainProjSpec, new OpenSpecification.Paging.PagingFilter { Page = 1, PageSize = 2 }).Items.Should().Equal("B", "A");
        calls.Should().Equal("all", "full");

        var distinctSpec = new Specification<Customer, string>();
        distinctSpec.Query.Distinct().Select(x => x.FirstName);
        calls.Clear();
        evaluator.Evaluate(customers, distinctSpec).Should().Equal("B", "A");
        calls.Should().Equal("all", "full");

        calls.Clear();
        evaluator.EvaluatePaged(customers, distinctSpec, new OpenSpecification.Paging.PagingFilter { Page = 1, PageSize = 10 }).Items.Should().Equal("B", "A");
        calls.Should().Equal("all", "full");

        var orderResultSpec = new Specification<Customer, string>();
        orderResultSpec.Query.Select(x => x.FirstName).OrderBy(x => x);
        calls.Clear();
        evaluator.Evaluate(customers, orderResultSpec).Should().Equal("A", "A", "B");
        calls.Should().Equal("all", "full");

        calls.Clear();
        evaluator.EvaluatePaged(customers, orderResultSpec, new OpenSpecification.Paging.PagingFilter { Page = 1, PageSize = 10 }).Items.Should().Equal("A", "A", "B");
        calls.Should().Equal("all", "full");

        var groupSpec = new Specification<Customer, string>();
        groupSpec.Query.GroupBy(x => x.FirstName).Select(g => g.Key);
        calls.Clear();
        evaluator.Evaluate(customers, groupSpec).Should().HaveCount(2);
        calls.Should().Equal("all", "criteria");

        calls.Clear();
        evaluator.EvaluatePaged(customers, groupSpec, new OpenSpecification.Paging.PagingFilter { Page = 1, PageSize = 10 }).Items.Should().HaveCount(2);
        calls.Should().Equal("all", "criteria");

        calls.Clear();
        evaluator.CountProjected(customers, distinctSpec).Should().Be(2);
        calls.Should().Equal("all", "criteria");
    }

    [Fact]
    public void DerivedEvaluatorOverride_InterceptsOrdinaryAndShapedNonGroupedProjections_AndRunsActionsOnceInOrder()
    {
        var evaluator = new InterceptingInMemoryEvaluator();
        List<Customer> customers =
        [
            new(2, "B", "Last"),
            new(1, "A", "Last"),
            new(3, "A", "Last"),
            new(99, "Excluded", "Last"),
        ];

        var plainSpec = new Specification<Customer, string>();
        plainSpec.Query.Select(c => c.FirstName);
        evaluator.Evaluate(customers, plainSpec).Should().Equal("B", "A", "A");
        evaluator.EntityEvaluateCalls.Should().Be(1);

        var distinctSpec = new Specification<Customer, string>();
        distinctSpec.Query.Distinct().Select(c => c.FirstName);
        evaluator.Evaluate(customers, distinctSpec).Should().Equal("B", "A");
        evaluator.EntityEvaluateCalls.Should().Be(2);

        var actionLog = new List<string>();
        var entityBase = new Specification<Customer>();
        entityBase.Query.PostProcessingAction(items =>
        {
            actionLog.Add("entity");
            return items.Where(c => c.Id != 2);
        });
        var shapedProjection = new Specification<Customer, string>();
        shapedProjection.Query
            .Select(c => c.FirstName)
            .OrderBy(n => n)
            .PostProcessingAction(items =>
            {
                actionLog.Add("result");
                return items.Select(n => n.ToLowerInvariant());
            });
        var composed = entityBase.WithProjectionOf(shapedProjection);

        evaluator.Evaluate(customers, composed).Should().Equal("a", "a");
        evaluator.EntityEvaluateCalls.Should().Be(3);
        actionLog.Should().Equal("entity", "result");
    }

    [Fact]
    public void Constructor_ThrowsArgumentNullException_GivenNullEvaluatorsOrNullElement()
    {
        FluentActions.Invoking(() => new InMemorySpecificationEvaluator(null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("evaluators");
        FluentActions.Invoking(() => new InMemorySpecificationEvaluator([WhereEvaluator.Instance, null!]))
            .Should().Throw<ArgumentNullException>().WithParameterName("evaluators");
    }

    [Fact]
    public void Evaluate_AndEvaluatePaged_TolerateNullCollectionsOnCustomProjectedSpec()
    {
        List<Customer> customers = [new(1, "A", "Last"), new(2, "B", "Last")];
        var custom = new CustomNullCollectionsProjectedSpec();

        _evaluator.Evaluate(customers, custom).Should().Equal("A", "B");
        _evaluator.EvaluatePaged(customers, custom, new OpenSpecification.Paging.PagingFilter { Page = 1, PageSize = 10 }).Items.Should().Equal("A", "B");
        ResultOrderHelper.HasOrdering(custom).Should().BeFalse();
        ResultOrderHelper.HasEntityOrdering(custom).Should().BeFalse();
        ResultOrderHelper.GetSteps(custom).IsEmpty.Should().BeTrue();
    }

    private sealed class CustomNullCollectionsProjectedSpec : ISpecification<Customer, string>
    {
        public Expression<Func<Customer, string>>? Selector => c => c.FirstName;
        public Expression<Func<Customer, IEnumerable<string>>>? SelectorMany => null;
        public Func<IEnumerable<string>, IEnumerable<string>>? PostProcessingAction => null;
        Func<IEnumerable<Customer>, IEnumerable<Customer>>? ISpecification<Customer>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions => null!;
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public Dictionary<string, object> Items => null!;
        public IEnumerable<WhereExpressionInfo<Customer>> WhereExpressions => null!;
        public IEnumerable<OrderExpressionInfo<Customer>> OrderExpressions => null!;
        public IEnumerable<IncludeExpressionInfo<Customer>> IncludeExpressions => null!;
        public IEnumerable<string> IncludeStrings => null!;
        public IEnumerable<SearchExpressionInfo<Customer>> SearchCriterias => null!;
        public int Take => -1;
        public int Skip => -1;
        public IEnumerable<string> QueryTags => null!;
        public bool AsTracking => false;
        public bool AsNoTracking => false;
        public bool AsSplitQuery => false;
        public bool AsNoTrackingWithIdentityResolution => false;
        public bool IgnoreQueryFilters => false;
        public bool IgnoreAutoIncludes => false;
        public IEnumerable<string> IgnoredQueryFilters => null!;
        public bool IsDistinct => false;
        public IEnumerable<string> Evaluate(IEnumerable<Customer> entities) => [];
        IEnumerable<Customer> ISpecification<Customer>.Evaluate(IEnumerable<Customer> entities) => entities;
        public bool IsSatisfiedBy(Customer entity) => true;
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public OpenSpecification.Paging.PagedResult<string> EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Customer> ISpecification<Customer>.EvaluatePaged(IEnumerable<Customer> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class StageRecordingMemoryEvaluator(string name, Func<SpecificationEvaluationStage, bool> predicate, List<string> calls) : IInMemoryEvaluator
    {
        public bool AppliesTo(SpecificationEvaluationStage stage) => predicate(stage);

        public IEnumerable<T> Evaluate<T>(IEnumerable<T> query, ISpecification<T> specification)
        {
            calls.Add(name);
            return query;
        }
    }

    private sealed class InterceptingInMemoryEvaluator : InMemorySpecificationEvaluator
    {
        public int EntityEvaluateCalls { get; private set; }

        public override IEnumerable<T> Evaluate<T>(IEnumerable<T> source, ISpecification<T> specification)
        {
            EntityEvaluateCalls++;
            if (typeof(T) == typeof(Customer))
            {
                source = ((IEnumerable<Customer>)source).Where(c => c.Id != 99).Cast<T>();
            }

            return base.Evaluate(source, specification);
        }
    }

    private class SpecificationEvaluatorDerived : InMemorySpecificationEvaluator
    {
        public SpecificationEvaluatorDerived()
        {
            Evaluators.Add(WhereEvaluator.Instance);
            Evaluators.Insert(0, SearchMemoryEvaluator.Instance);
        }
    }

    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "<Evaluators>k__BackingField")]
    public static extern ref List<IInMemoryEvaluator> EvaluatorsOf(InMemorySpecificationEvaluator @this);
}
