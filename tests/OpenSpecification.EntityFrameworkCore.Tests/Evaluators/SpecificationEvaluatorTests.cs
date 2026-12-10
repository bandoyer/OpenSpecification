using System.Runtime.CompilerServices;

namespace Tests.Evaluators;

[Collection("SharedCollection")]
public class SpecificationEvaluatorTests(TestFactory factory) : IntegrationTest(factory)
{
    private static readonly SpecificationEvaluator _evaluator = SpecificationEvaluator.Default;

    [Fact]
    public void ThrowsArgumentNullException_GivenNullQuery()
    {
        var spec = new Specification<Country>();
        var sut = () => _evaluator.GetQuery((IQueryable<Country>)null!, spec);

        sut.Should().Throw<ArgumentNullException>().WithParameterName("query");
    }

    [Fact]
    public void ThrowsArgumentNullException_GivenNullQueryWithSelector()
    {
        var spec = new Specification<Country, string?>();
        spec.Query.Select(x => x.Name);
        var sut = () => _evaluator.GetQuery((IQueryable<Country>)null!, spec);

        sut.Should().Throw<ArgumentNullException>().WithParameterName("query");
    }

    [Fact]
    public void ThrowsArgumentNullException_GivenNullSpec()
    {
        var sut = () => _evaluator.GetQuery(DbContext.Countries, (Specification<Country>)null!);

        sut.Should().Throw<ArgumentNullException>().WithParameterName("specification");
    }

    [Fact]
    public void ThrowsArgumentNullException_GivenNullSpecificationWithSelector()
    {
        var sut = () => _evaluator.GetQuery(DbContext.Countries, (Specification<Country, string>)null!);

        sut.Should().Throw<ArgumentNullException>().WithParameterName("specification");
    }

    [Fact]
    public void ThrowsSelectorNotFoundException_GivenNoSelector()
    {
        var spec = new Specification<Country, string>();

        var sut = () => _evaluator.GetQuery(DbContext.Countries, spec);

        sut.Should().Throw<SelectorNotFoundException>();
    }

    [Fact]
    public void Evaluate_ThrowsConcurrentSelectorsException_GivenSelectAndSelectMany()
    {
        var spec = new Specification<Company, string?>();
        spec.Query.Select(x => x.Name);
        spec.Query.SelectMany(x => x.Stores.Select(x => x.Name));

        var sut = () => _evaluator.GetQuery(DbContext.Companies, spec);

        sut.Should().Throw<ConcurrentSelectorsException>();
    }

    [Fact]
    public void GivenEmptySpec()
    {
        var spec = new Specification<Store>();

        var actual = _evaluator.GetQuery(DbContext.Stores, spec)
            .ToQueryString();

        var expected = DbContext.Stores
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void GivenFullQuery()
    {
        var id = 2;
        var name = "Store1";
        var storeTerm = "ab1";
        var companyTerm = "ab2";
        var streetTerm = "ab3";

        var spec = new Specification<Store>();
        spec.Query
            .Where(x => x.Id > id)
            .Where(x => x.Name == name)
            .Search(x => x.Name, $"%{storeTerm}%")
            .Search(x => x.Company.Name, $"%{companyTerm}%")
            .Search(x => x.Address.Street, $"%{streetTerm}%", 2)
            .Include(nameof(Address))
            .Include(x => x.Products.Where(x => x.Id > 10))
                .ThenInclude(x => x.Images)
            .Include(x => x.Company)
                .ThenInclude(x => x.Country)
            .OrderBy(x => x.Id)
                .ThenByDescending(x => x.Name)
            .Skip(1)
            .Take(10)
            .IgnoreQueryFilters();

        var actual = _evaluator.GetQuery(DbContext.Stores, spec)
            .ToQueryString();

        // The expression in the spec are applied in a predefined order.
        var expected = DbContext.Stores
            .Where(x => x.Id > id)
            .Where(x => x.Name == name)
            .Where(x => EF.Functions.Like(x.Name, $"%{storeTerm}%")
                     || EF.Functions.Like(x.Company.Name, $"%{companyTerm}%"))
            .Where(x => EF.Functions.Like(x.Address.Street, $"%{streetTerm}%"))
            .Include(nameof(Address))
            .Include(x => x.Products.Where(x => x.Id > 10))
                .ThenInclude(x => x.Images)
            .Include(x => x.Company)
                .ThenInclude(x => x.Country)
            .OrderBy(x => x.Id)
                .ThenByDescending(x => x.Name)
            .IgnoreQueryFilters()
            // Pagination always applied in the end
            .Skip(1)
            .Take(10)
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void GivenExpressionsInRandomOrder()
    {
        var id = 2;
        var name = "Store1";
        var storeTerm = "ab1";
        var companyTerm = "ab2";
        var streetTerm = "ab3";

        var spec = new Specification<Store>();
        spec.Query
            .Where(x => x.Id > id)
            .Search(x => x.Name, $"%{storeTerm}%")
            .Search(x => x.Company.Name, $"%{companyTerm}%")
            .Where(x => x.Name == name)
            .OrderBy(x => x.Id)
                .ThenByDescending(x => x.Name)
            .Include(nameof(Address))
            .Include(x => x.Products.Where(x => x.Id > 10))
                .ThenInclude(x => x.Images)
            .Include(x => x.Company)
                .ThenInclude(x => x.Country)
            .Search(x => x.Address.Street, $"%{streetTerm}%", 2)
            .Skip(1)
            .Take(10)
            .IgnoreQueryFilters();

        var actual = _evaluator.GetQuery(DbContext.Stores, spec)
            .ToQueryString();

        // The expression in the spec are applied in a predefined order.
        var expected = DbContext.Stores
            .Where(x => x.Id > id)
            .Where(x => x.Name == name)
            .Where(x => EF.Functions.Like(x.Name, $"%{storeTerm}%")
                     || EF.Functions.Like(x.Company.Name, $"%{companyTerm}%"))
            .Where(x => EF.Functions.Like(x.Address.Street, $"%{streetTerm}%"))
            .Include(nameof(Address))
            .Include(x => x.Products.Where(x => x.Id > 10))
                .ThenInclude(x => x.Images)
            .Include(x => x.Company)
                .ThenInclude(x => x.Country)
            .OrderBy(x => x.Id)
                .ThenByDescending(x => x.Name)
            .IgnoreQueryFilters()
            // Pagination always applied in the end
            .Skip(1)
            .Take(10)
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void GivenFullQueryWithSelect()
    {
        var id = 2;
        var name = "Store1";
        var storeTerm = "ab1";
        var companyTerm = "ab2";
        var streetTerm = "ab3";

        var spec = new Specification<Store, string?>();
        spec.Query
            .Where(x => x.Id > id)
            .Where(x => x.Name == name)
            .Search(x => x.Name, $"%{storeTerm}%")
            .Search(x => x.Company.Name, $"%{companyTerm}%")
            .Search(x => x.Address.Street, $"%{streetTerm}%", 2)
            .Include(nameof(Address))
            .Include(x => x.Products.Where(x => x.Id > 10))
                .ThenInclude(x => x.Images)
            .Include(x => x.Company)
                .ThenInclude(x => x.Country)
            .OrderBy(x => x.Id)
                .ThenByDescending(x => x.Name)
            .Skip(1)
            .Take(10)
            .IgnoreQueryFilters()
            .Select(x => x.Name);

        var actual = _evaluator.GetQuery(DbContext.Stores, spec)
            .ToQueryString();

        // The expression in the spec are applied in a predefined order.
        var expected = DbContext.Stores
            .Where(x => x.Id > id)
            .Where(x => x.Name == name)
            .Where(x => EF.Functions.Like(x.Name, $"%{storeTerm}%")
                    || EF.Functions.Like(x.Company.Name, $"%{companyTerm}%"))
            .Where(x => EF.Functions.Like(x.Address.Street, $"%{streetTerm}%"))
            .Include(nameof(Address))
            .Include(x => x.Products.Where(x => x.Id > 10))
                .ThenInclude(x => x.Images)
            .Include(x => x.Company)
                .ThenInclude(x => x.Country)
            .OrderBy(x => x.Id)
                .ThenByDescending(x => x.Name)
            .IgnoreQueryFilters()
            .Select(x => x.Name)
            // Pagination always applied in the end
            .Skip(1)
            .Take(10)
            .ToQueryString();

        actual.Should().Be(expected);
    }

    // TODO: There is a known flaw. Pagination should be applied after SelectMany [Fati, 11/03/2025]
    // It's a major breaking change, so it will be postponed to v10.
    [Fact]
    public void GivenFullQueryWithSelectMany()
    {
        var id = 2;
        var name = "Store1";
        var storeTerm = "ab1";
        var companyTerm = "ab2";
        var streetTerm = "ab3";

        var spec = new Specification<Store, string?>();
        spec.Query
            .Where(x => x.Id > id)
            .Where(x => x.Name == name)
            .Search(x => x.Name, $"%{storeTerm}%")
            .Search(x => x.Company.Name, $"%{companyTerm}%")
            .Search(x => x.Address.Street, $"%{streetTerm}%", 2)
            .Include(nameof(Address))
            .Include(x => x.Products.Where(x => x.Id > 10))
                .ThenInclude(x => x.Images)
            .Include(x => x.Company)
                .ThenInclude(x => x.Country)
            .OrderBy(x => x.Id)
                .ThenByDescending(x => x.Name)
            .Skip(1)
            .Take(10)
            .IgnoreQueryFilters()
            .SelectMany(x => x.Products.Select(x => x.Name));

        var actual = _evaluator.GetQuery(DbContext.Stores, spec)
            .ToQueryString();

        // The expression in the spec are applied in a predefined order.
        var expected = DbContext.Stores
            .Where(x => x.Id > id)
            .Where(x => x.Name == name)
            .Where(x => EF.Functions.Like(x.Name, $"%{storeTerm}%")
                    || EF.Functions.Like(x.Company.Name, $"%{companyTerm}%"))
            .Where(x => EF.Functions.Like(x.Address.Street, $"%{streetTerm}%"))
            .Include(nameof(Address))
            .Include(x => x.Products.Where(x => x.Id > 10))
                .ThenInclude(x => x.Images)
            .Include(x => x.Company)
                .ThenInclude(x => x.Country)
            .OrderBy(x => x.Id)
                .ThenByDescending(x => x.Name)
            .Skip(1)
            .Take(10)
            .IgnoreQueryFilters()
            .SelectMany(x => x.Products.Select(x => x.Name))
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void GivenSpecAndIgnorePagination()
    {
        var id = 2;

        var spec = new Specification<Store>();
        spec.Query
            .Where(x => x.Id > id)
            .Skip(1)
            .Take(10);

        var actual = _evaluator.GetQuery(DbContext.Stores, spec, SpecificationEvaluationStage.CriteriaOnly)
            .ToQueryString();

        var expected = DbContext.Stores
            .Where(x => x.Id > id)
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void GivenSpecWithMultipleFlags()
    {
        var spec = new Specification<Country>();
        spec.Query
            .AsTracking()
            .AsNoTrackingWithIdentityResolution()
            .AsNoTracking() // the last one overwrites other Tracking behavior.
            .IgnoreQueryFilters()
            .AsSplitQuery();

        var actual = _evaluator.GetQuery(DbContext.Countries, spec)
            .Expression
            .ToString();

        var expected = DbContext.Countries
            .AsNoTracking()
            .IgnoreQueryFilters()
            .AsSplitQuery()
            .Expression
            .ToString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void Constructor_SetsProvidedEvaluators()
    {
        var evaluators = new List<IEvaluator>
        {
            WhereEvaluator.Instance,
            OrderEvaluator.Instance,
            WhereEvaluator.Instance,
        };

        var evaluator = new SpecificationEvaluator(evaluators);

        var result = EvaluatorsOf(evaluator);
        result.Should().HaveSameCount(evaluators);
        result.Should().Equal(evaluators);
    }

    [Fact]
    public void Constructor_ThrowsArgumentNullException_GivenNullEvaluatorsOrNullElement()
    {
        FluentActions.Invoking(() => new SpecificationEvaluator(null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("evaluators");
        FluentActions.Invoking(() => new SpecificationEvaluator([WhereEvaluator.Instance, null!]))
            .Should().Throw<ArgumentNullException>().WithParameterName("evaluators");
    }

    [Fact]
    public void DerivedSpecificationEvaluatorCanAlterDefaultEvaluator()
    {
        var evaluator = new SpecificationEvaluatorDerived();

        var result = EvaluatorsOf(evaluator);
        result.Should().HaveCount(16);
        result[0].Should().BeOfType<SearchEvaluator>();
        result[1].Should().BeOfType<WhereEvaluator>();
        result[2].Should().BeOfType<SearchEvaluator>();
        result[3].Should().BeOfType<DistinctEvaluator>();
        result[4].Should().BeOfType<IncludeStringEvaluator>();
        result[5].Should().BeOfType<IncludeEvaluator>();
        result[6].Should().BeOfType<OrderEvaluator>();
        result[7].Should().BeOfType<PaginationEvaluator>();
        result[8].Should().BeOfType<AsNoTrackingEvaluator>();
        result[9].Should().BeOfType<AsNoTrackingWithIdentityResolutionEvaluator>();
        result[10].Should().BeOfType<AsTrackingEvaluator>();
        result[11].Should().BeOfType<IgnoreQueryFiltersEvaluator>();
        result[12].Should().BeOfType<IgnoreAutoIncludesEvaluator>();
        result[13].Should().BeOfType<AsSplitQueryEvaluator>();
        result[14].Should().BeOfType<QueryTagEvaluator>();
        result[15].Should().BeOfType<WhereEvaluator>();
    }

    [Fact]
    public void GivenEntityDistinctQuery_AppliesDistinctBeforeOrderAndPagination()
    {
        var spec = new Specification<Store>();
        spec.Query
            .Where(x => x.Id > 0)
            .Distinct()
            .OrderBy(x => x.Name)
            .Skip(1)
            .Take(5);

        var actual = _evaluator.GetQuery(DbContext.Stores, spec).ToQueryString();
        var expected = DbContext.Stores
            .Where(x => x.Id > 0)
            .Distinct()
            .OrderBy(x => x.Name)
            .Skip(1)
            .Take(5)
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void GivenDistinctSelectProjection_AppliesDistinctBeforeSkipAndTake_AndOmitsSkipZero()
    {
        var spec = new Specification<Store, string?>();
        spec.Query
            .Where(x => x.Id > 0)
            .Select(x => x.Name)
            .Distinct()
            .Skip(1)
            .Take(5);

        var actual = _evaluator.GetQuery(DbContext.Stores, spec).ToQueryString();
        var expected = DbContext.Stores
            .Where(x => x.Id > 0)
            .Select(x => x.Name)
            .Distinct()
            .Skip(1)
            .Take(5)
            .ToQueryString();

        actual.Should().Be(expected);

        var skipZeroSpec = new Specification<Store, string?>();
        skipZeroSpec.Query
            .Where(x => x.Id > 0)
            .Select(x => x.Name)
            .Distinct()
            .Skip(0)
            .Take(5);

        var skipZeroActual = _evaluator.GetQuery(DbContext.Stores, skipZeroSpec).ToQueryString();
        var skipZeroExpected = DbContext.Stores
            .Where(x => x.Id > 0)
            .Select(x => x.Name)
            .Distinct()
            .Take(5)
            .ToQueryString();

        skipZeroActual.Should().Be(skipZeroExpected);
    }

    [Fact]
    public void GivenDistinctSelectManyProjection_AppliesDistinctBeforeSkipAndTake()
    {
        var spec = new Specification<Store, string?>();
        spec.Query
            .Where(x => x.Id > 0)
            .SelectMany(x => x.Products.Select(p => p.Name))
            .Distinct()
            .Skip(1)
            .Take(5);

        var actual = _evaluator.GetQuery(DbContext.Stores, spec).ToQueryString();
        var expected = DbContext.Stores
            .Where(x => x.Id > 0)
            .SelectMany(x => x.Products.Select(p => p.Name))
            .Distinct()
            .Skip(1)
            .Take(5)
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void GivenSelectManyPostProjectionPaging_SlicesProjectedRowsRegardlessOfOrderByCondition()
    {
        var condFalse = new Specification<Store, string?>();
        condFalse.Query
            .SelectMany(x => x.Products.Select(p => p.Name))
            .OrderBy(n => n, false)
            .Skip(1)
            .Take(2);

        var expectedPost = DbContext.Stores
            .SelectMany(x => x.Products.Select(p => p.Name))
            .Skip(1)
            .Take(2)
            .ToQueryString();

        _evaluator.GetQuery(DbContext.Stores, condFalse).ToQueryString().Should().Be(expectedPost);

        var preTake = new Specification<Store, string?>();
        preTake.Query
            .OrderBy(x => x.Name)
            .Take(2)
            .SelectMany(x => x.Products.Select(p => p.Name));

        var expectedPre = DbContext.Stores
            .OrderBy(x => x.Name)
            .Take(2)
            .SelectMany(x => x.Products.Select(p => p.Name))
            .ToQueryString();

        _evaluator.GetQuery(DbContext.Stores, preTake).ToQueryString().Should().Be(expectedPre);

        var entityOrderPostTake = new Specification<Store, string?>();
        entityOrderPostTake.Query
            .OrderBy(x => x.Name)
            .Select(x => x.Name)
            .OrderBy(n => n, false)
            .Take(2);

        var expectedEntityOrderPostTake = DbContext.Stores
            .OrderBy(x => x.Name)
            .Select(x => x.Name)
            .Take(2)
            .ToQueryString();

        _evaluator.GetQuery(DbContext.Stores, entityOrderPostTake).ToQueryString().Should().Be(expectedEntityOrderPostTake);
    }

    [Fact]
    public void GivenConflictingEntityAndPostProjectionPagingOrDistinctOrOrder_ThrowsNotSupportedException()
    {
        var entitySkipDistinct = new Specification<Store, string?>();
        entitySkipDistinct.Query.Skip(1).Select(x => x.Name).Distinct();

        var entityTakeResultOrder = new Specification<Store, string?>();
        entityTakeResultOrder.Query.Take(2).Select(x => x.Name).OrderBy(n => n);

        var mixedCrossStage = new Specification<Store, string?>();
        mixedCrossStage.Query.Skip(1).Select(x => x.Name).Take(2);

        FluentActions.Invoking(() => _evaluator.GetQuery(DbContext.Stores, entitySkipDistinct))
            .Should().Throw<NotSupportedException>().WithMessage("*entity Skip or Take before a distinct projection*");
        FluentActions.Invoking(() => _evaluator.GetQuery(DbContext.Stores, entityTakeResultOrder))
            .Should().Throw<NotSupportedException>().WithMessage("*entity Skip or Take before post-projection OrderBy*");
        FluentActions.Invoking(() => _evaluator.GetQuery(DbContext.Stores, mixedCrossStage))
            .Should().Throw<NotSupportedException>().WithMessage("*combines entity Skip or Take with post-projection Skip or Take*");
    }

    [Fact]
    public void GivenEvaluateCriteriaOnly_AppliesEntityDistinct_AndSkipsProjectionDistinct()
    {
        var entitySpec = new Specification<Store>();
        entitySpec.Query.Where(x => x.Id > 0).Distinct();

        var projectionSpec = new Specification<Store, string?>();
        projectionSpec.Query.Where(x => x.Id > 0).Distinct().Select(x => x.Name);

        var entitySql = _evaluator.GetQuery(DbContext.Stores, entitySpec, SpecificationEvaluationStage.CriteriaOnly).ToQueryString();
        var projectionSql = _evaluator.GetQuery(DbContext.Stores, (ISpecification<Store>)projectionSpec, SpecificationEvaluationStage.CriteriaOnly).ToQueryString();

        entitySql.Should().Contain("DISTINCT");
        projectionSql.Should().NotContain("DISTINCT");
    }

    [Fact]
    public void GivenOrderByWithDistinctProjection_ThrowsNotSupportedException()
    {
        var selectSpec = new Specification<Store, string?>();
        selectSpec.Query.OrderBy(x => x.Name).Distinct().Select(x => x.Name);

        var selectManySpec = new Specification<Store, string?>();
        selectManySpec.Query.OrderByDescending(x => x.Name).Distinct().SelectMany(x => x.Products.Select(p => p.Name));

        var selectAction = () => _evaluator.GetQuery(DbContext.Stores, selectSpec);
        var selectManyAction = () => _evaluator.GetQuery(DbContext.Stores, selectManySpec);

        selectAction.Should().Throw<NotSupportedException>();
        selectManyAction.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void DerivedEvaluatorOverride_IsHonoredForDistinctProjection()
    {
        var evaluator = new TenantFilteringEvaluator();
        var spec = new Specification<Country, string?>();
        spec.Query.Distinct().Select(x => x.Name);

        var sql = evaluator.GetQuery(DbContext.Countries, spec).ToQueryString();

        sql.Should().Contain("DISTINCT");
        sql.Should().Contain("tenant");
    }

    [Fact]
    public void DerivedEvaluatorOverride_IsHonoredForPostProjectionOrderBy()
    {
        var evaluator = new TenantFilteringEvaluator();
        var spec = new Specification<Country, string?>();
        spec.Query.Select(x => x.Name).OrderBy(x => x);

        var sql = evaluator.GetQuery(DbContext.Countries, spec).ToQueryString();

        sql.Should().Contain("ORDER BY");
        sql.Should().Contain("tenant");
    }

    [Fact]
    public void CustomNonCriteriaEvaluator_RunsInRegisteredOrder_ForPostProjectionOrderingAndDistinct()
    {
        var calls = new List<string>();
        var customNonCriteria = new RecordingNonCriteriaEvaluator("custom", calls);
        var trailingCriteria = new RecordingCriteriaEvaluator("trailing", calls);
        var evaluator = new SpecificationEvaluator(
        [
            WhereEvaluator.Instance,
            DistinctEvaluator.Instance,
            customNonCriteria,
            IncludeEvaluator.Instance,
            OrderEvaluator.Instance,
            PaginationEvaluator.Instance,
            trailingCriteria,
        ]);

        var orderedSpec = new Specification<Company, Company>();
        orderedSpec.Query.Include(c => c.Country).Select(c => c).OrderBy(c => c.Id).Skip(1).Take(2);

        var orderedSql = evaluator.GetQuery(DbContext.Companies, orderedSpec).ToQueryString();
        calls.Should().Equal("custom", "trailing");
        orderedSql.Should().Contain("ORDER BY");

        calls.Clear();
        var distinctSpec = new Specification<Company, Company>();
        distinctSpec.Query.Include(c => c.Country).Distinct().Select(c => c);

        evaluator.GetQuery(DbContext.Companies, distinctSpec).ToQueryString();
        calls.Should().Equal("custom", "trailing");

        // Criteria-only evaluation (CountAsync) must still exclude non-criteria evaluators.
        calls.Clear();
        evaluator.GetQuery(DbContext.Companies, (ISpecification<Company>)orderedSpec, SpecificationEvaluationStage.CriteriaOnly);
        calls.Should().Equal("trailing");
    }

    [Fact]
    public void BuiltInEfCoreEvaluators_ReportExpectedStageParticipation()
    {
        IEvaluator[] allStageEvaluators =
        [
            SearchEvaluator.Instance,
            AsNoTrackingEvaluator.Instance,
            AsNoTrackingWithIdentityResolutionEvaluator.Instance,
            AsTrackingEvaluator.Instance,
            IgnoreQueryFiltersEvaluator.Instance,
            IgnoreAutoIncludesEvaluator.Instance,
            AsSplitQueryEvaluator.Instance,
            QueryTagEvaluator.Instance,
        ];

        foreach (var evaluator in allStageEvaluators)
        {
            evaluator.AppliesTo(SpecificationEvaluationStage.Full).Should().BeTrue();
            evaluator.AppliesTo(SpecificationEvaluationStage.CriteriaOnly).Should().BeTrue();
            evaluator.AppliesTo(SpecificationEvaluationStage.ProjectionInput).Should().BeTrue();
            evaluator.AppliesTo((SpecificationEvaluationStage)99).Should().BeFalse();
        }

        foreach (var includeEvaluator in new IEvaluator[] { IncludeEvaluator.Instance, IncludeStringEvaluator.Instance })
        {
            includeEvaluator.AppliesTo(SpecificationEvaluationStage.Full).Should().BeTrue();
            includeEvaluator.AppliesTo(SpecificationEvaluationStage.CriteriaOnly).Should().BeFalse();
            includeEvaluator.AppliesTo(SpecificationEvaluationStage.ProjectionInput).Should().BeTrue();
            includeEvaluator.AppliesTo((SpecificationEvaluationStage)99).Should().BeFalse();
        }
    }

    [Fact]
    public void SpecificationEvaluator_HasNoThreadStaticFieldsOrProjectionInputShims()
    {
        const System.Reflection.BindingFlags allFlags =
            System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Static
            | System.Reflection.BindingFlags.Instance;

        typeof(SpecificationEvaluator).GetFields(allFlags)
            .Should()
            .NotContain(f => f.GetCustomAttributes(typeof(ThreadStaticAttribute), false).Length > 0
                || f.Name == "_projectionInputSpecification");

        typeof(SpecificationEvaluator).GetMethods(allFlags)
            .Should()
            .NotContain(m => m.Name == "EvaluateProjectionInput" || m.Name == "IsDeferredProjectionTailEvaluator");
    }

    [Fact]
    public void GetQuery_ThrowsArgumentOutOfRangeException_GivenInvalidStage()
    {
        var spec = new Specification<Store>();
        spec.Query.Where(x => x.Id > 0);

        var act = () => _evaluator.GetQuery(DbContext.Stores, spec, (SpecificationEvaluationStage)99);

        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("stage");
    }

    [Fact]
    public void ReentrantGetQueryOverride_PreservesOuterProjectionInputStage()
    {
        var evaluator = new ReentrantStageEvaluator();
        var spec = new Specification<Store, string?>();
        spec.Query.Where(s => s.Id > 0).Select(s => s.Name).OrderBy(name => name).Skip(1).Take(2);

        var actual = evaluator.GetQuery(DbContext.Stores, spec).ToQueryString();
        var expected = DbContext.Stores
            .Where(s => s.Id > 0)
            .Select(s => s.Name)
            .OrderBy(name => name)
            .Skip(1)
            .Take(2)
            .ToQueryString();

        actual.Should().Be(expected);
        evaluator.ObservedStages.Should().Equal(
            SpecificationEvaluationStage.ProjectionInput,
            SpecificationEvaluationStage.Full,
            SpecificationEvaluationStage.CriteriaOnly);
    }

    [Fact]
    public void NullCollectionProperties_DoNotThrow_AcrossAllEfCoreEvaluators()
    {
        var custom = new CustomNullCollectionsStoreSpec();
        var reimpl = new ReimplNullCollectionsStoreSpec();

        SearchEvaluator.Instance.GetQuery(DbContext.Stores, custom).ToQueryString().Should().NotBeNullOrWhiteSpace();
        IncludeEvaluator.Instance.GetQuery(DbContext.Stores, custom).ToQueryString().Should().NotBeNullOrWhiteSpace();
        IncludeStringEvaluator.Instance.GetQuery(DbContext.Stores, custom).ToQueryString().Should().NotBeNullOrWhiteSpace();
        QueryTagEvaluator.Instance.GetQuery(DbContext.Stores, custom).ToQueryString().Should().NotBeNullOrWhiteSpace();
        IgnoreQueryFiltersEvaluator.Instance.GetQuery(DbContext.Stores, custom).ToQueryString().Should().NotBeNullOrWhiteSpace();
        _evaluator.GetQuery(DbContext.Stores, custom).ToQueryString().Should().NotBeNullOrWhiteSpace();

        SearchEvaluator.Instance.GetQuery(DbContext.Stores, reimpl).ToQueryString().Should().NotBeNullOrWhiteSpace();
        IncludeEvaluator.Instance.GetQuery(DbContext.Stores, reimpl).ToQueryString().Should().NotBeNullOrWhiteSpace();
        IncludeStringEvaluator.Instance.GetQuery(DbContext.Stores, reimpl).ToQueryString().Should().NotBeNullOrWhiteSpace();
        QueryTagEvaluator.Instance.GetQuery(DbContext.Stores, reimpl).ToQueryString().Should().NotBeNullOrWhiteSpace();
        _evaluator.GetQuery(DbContext.Stores, reimpl).ToQueryString().Should().NotBeNullOrWhiteSpace();
    }

    private sealed class CustomNullCollectionsStoreSpec : ISpecification<Store, string?>
    {
        public System.Linq.Expressions.Expression<Func<Store, string?>>? Selector => s => s.Name;
        public System.Linq.Expressions.Expression<Func<Store, IEnumerable<string?>>>? SelectorMany => null;
        public Func<IEnumerable<string?>, IEnumerable<string?>>? PostProcessingAction => null;
        Func<IEnumerable<Store>, IEnumerable<Store>>? ISpecification<Store>.PostProcessingAction => null;
        public IEnumerable<OrderExpressionInfo<string?>> ResultOrderExpressions => null!;
        public int ResultSkip => -1;
        public int ResultTake => -1;
        public bool IsGrouped => false;
        public Dictionary<string, object> Items => null!;
        public IEnumerable<WhereExpressionInfo<Store>> WhereExpressions => null!;
        public IEnumerable<OrderExpressionInfo<Store>> OrderExpressions => null!;
        public IEnumerable<IncludeExpressionInfo<Store>> IncludeExpressions => null!;
        public IEnumerable<string> IncludeStrings => null!;
        public IEnumerable<SearchExpressionInfo<Store>> SearchCriterias => null!;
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
        public IEnumerable<string?> Evaluate(IEnumerable<Store> entities) => [];
        IEnumerable<Store> ISpecification<Store>.Evaluate(IEnumerable<Store> entities) => entities;
        public bool IsSatisfiedBy(Store entity) => true;
        public OpenSpecification.Paging.PagedResult<string?> EvaluatePaged(IEnumerable<Store> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        public OpenSpecification.Paging.PagedResult<string?> EvaluatePaged(IEnumerable<Store> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Store> ISpecification<Store>.EvaluatePaged(IEnumerable<Store> entities, OpenSpecification.Paging.IPagingFilter filter) => throw new NotImplementedException();
        OpenSpecification.Paging.PagedResult<Store> ISpecification<Store>.EvaluatePaged(IEnumerable<Store> entities, OpenSpecification.Paging.IPagingFilter filter, OpenSpecification.Paging.PaginationSettings settings) => throw new NotImplementedException();
    }

    private sealed class ReimplNullCollectionsStoreSpec : Specification<Store>, ISpecification<Store>
    {
        IEnumerable<WhereExpressionInfo<Store>> ISpecification<Store>.WhereExpressions => null!;
        IEnumerable<SearchExpressionInfo<Store>> ISpecification<Store>.SearchCriterias => null!;
        IEnumerable<OrderExpressionInfo<Store>> ISpecification<Store>.OrderExpressions => null!;
        IEnumerable<IncludeExpressionInfo<Store>> ISpecification<Store>.IncludeExpressions => null!;
        IEnumerable<string> ISpecification<Store>.IncludeStrings => null!;
        IEnumerable<string> ISpecification<Store>.QueryTags => null!;
        IEnumerable<string> ISpecification<Store>.IgnoredQueryFilters => null!;
    }

    private sealed class ReentrantStageEvaluator : SpecificationEvaluator
    {
        private bool _nestedInvoked;
        public List<SpecificationEvaluationStage> ObservedStages { get; } = [];

        public override IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
        {
            ObservedStages.Add(stage);
            if (!_nestedInvoked && stage == SpecificationEvaluationStage.ProjectionInput)
            {
                _nestedInvoked = true;
                _ = GetQuery(query, specification, SpecificationEvaluationStage.Full);
                _ = GetQuery(query, specification, SpecificationEvaluationStage.CriteriaOnly);
            }

            return base.GetQuery(query, specification, stage);
        }
    }

    private sealed class RecordingNonCriteriaEvaluator(string name, List<string> calls) : IEvaluator
    {
        public bool AppliesTo(SpecificationEvaluationStage stage)
            => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.ProjectionInput;

        public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
        {
            calls.Add(name);
            return query;
        }
    }

    private sealed class RecordingCriteriaEvaluator(string name, List<string> calls) : IEvaluator
    {
        public bool AppliesTo(SpecificationEvaluationStage stage) => true;

        public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
        {
            calls.Add(name);
            return query;
        }
    }

    private sealed class TenantFilteringEvaluator : SpecificationEvaluator
    {
        public override IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
        {
            if (typeof(T) == typeof(Country))
            {
                query = ((IQueryable<Country>)query).Where(c => c.Name == "tenant").Cast<T>();
            }
            return base.GetQuery(query, specification, stage);
        }
    }

    private class SpecificationEvaluatorDerived : SpecificationEvaluator
    {
        public SpecificationEvaluatorDerived()
        {
            Evaluators.Add(WhereEvaluator.Instance);
            Evaluators.Insert(0, SearchEvaluator.Instance);
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Evaluators>k__BackingField")]
    public static extern ref List<IEvaluator> EvaluatorsOf(SpecificationEvaluator @this);

}
