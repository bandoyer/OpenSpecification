// Drives #70's in-memory paged results through Specification<T>.EvaluatePaged, Specification<T, TResult>.EvaluatePaged,
// and InMemorySpecificationEvaluator.Default.EvaluatePaged. It prints one "label: result" line per call. The recipe in
// features/paged-results.md copies this folder into an EF Core consumer in place of the template's files, and
// `verify run` runs it. The output holds no ids or paths.
using System.Collections;
using OpenSpecification;
using OpenSpecification.Paging;

var countries = Seed.Countries().ToList();
var page2 = new PagingFilter { Page = 2, PageSize = 10 };
var customSettings = new PaginationSettings(5, 20);

Print("spec-entity-page-2", () => Show(new Matches().EvaluatePaged(countries, page2)));
Print("eval-entity-page-2", () => Show(InMemorySpecificationEvaluator.Default.EvaluatePaged(countries, new Matches(), page2)));
Print("spec-entity-settings", () => Show(new Matches().EvaluatePaged(countries, new PagingFilter { Page = 2 }, customSettings)));
Print("eval-entity-settings-limit", () => Show(InMemorySpecificationEvaluator.Default.EvaluatePaged(countries, new Matches(), new PagingFilter { Page = 1, PageSize = 50 }, customSettings)));

Print("spec-entity-distinct", () => Show(new DistinctMatches().EvaluatePaged(Seed.DuplicateCountries(), new PagingFilter { Page = 2, PageSize = 2 })));
Print("spec-select-page-2", () => Show(new MatchNames().EvaluatePaged(countries, page2)));
Print("eval-select-page-2", () => Show(InMemorySpecificationEvaluator.Default.EvaluatePaged(countries, new MatchNames(), page2)));
Print("spec-select-orderbyresult", () => Show(new MatchNamesDesc().EvaluatePaged(countries, new PagingFilter { Page = 1, PageSize = 5 })));
Print("spec-selectmany-last", () => Show(new MatchCities().EvaluatePaged(countries, new PagingFilter { Page = 5, PageSize = 12 })));
Print("spec-selectmany-ordered", () => Show(new MatchCitiesOrdered().EvaluatePaged(countries, new PagingFilter { Page = 5, PageSize = 12 })));
Print("spec-distinct-select", () => Show(new DistinctGroups().EvaluatePaged(countries, new PagingFilter { Page = 2, PageSize = 2 })));
Print("spec-distinct-selectmany", () => Show(new DistinctTags().EvaluatePaged(countries, new PagingFilter { Page = 2, PageSize = 2 })));
Print("spec-groupby-having-order", () => Show(new GroupByBucketHaving().EvaluatePaged(countries, new PagingFilter { Page = 2, PageSize = 2 })));
Print("spec-groupby-postselect-order", () => Show(new GroupByBucketPostSelect().EvaluatePaged(countries, new PagingFilter { Page = 2, PageSize = 2 })));
Print("spec-groupby-distinct", () => Show(new GroupByBucketDistinct().EvaluatePaged(countries, new PagingFilter { Page = 1, PageSize = 2 })));

Print("clamp-page-99", () => Show(new Matches().EvaluatePaged(countries, new PagingFilter { Page = 99, PageSize = 10 })));
Print("clamp-page-0", () => Show(new Matches().EvaluatePaged(countries, new PagingFilter { Page = 0, PageSize = 10 })));
Print("clamp-page-minus-1", () => Show(new Matches().EvaluatePaged(countries, new PagingFilter { Page = -1, PageSize = 10 })));
Print("clamp-page-null", () => Show(new Matches().EvaluatePaged(countries, new PagingFilter { PageSize = 10 })));
Print("clamp-size-0", () => Show(new Matches().EvaluatePaged(countries, new PagingFilter { Page = 1, PageSize = 0 })));
Print("clamp-size-minus-1", () => Show(new Matches().EvaluatePaged(countries, new PagingFilter { Page = 1, PageSize = -5 })));
Print("clamp-size-null", () => Show(new Matches().EvaluatePaged(countries, new PagingFilter { Page = 1 })));
Print("clamp-size-1000", () => Show(new Matches().EvaluatePaged(countries, new PagingFilter { Page = 1, PageSize = 1000 })));
Print("no-match", () => Show(new NoMatches().EvaluatePaged(countries, page2)));

Print("single-pass-select", () =>
{
    var source = new SinglePassEnumerable<Country>(countries);
    var selectorCalls = 0;
    var spec = new CountingSelectSpec(() => selectorCalls++);
    var result = spec.EvaluatePaged(source, page2);
    return $"enumerations={source.EnumerationCount}, selectorCalls={selectorCalls}; {Show(result)}";
});

Print("post-processing-ignored-entity", () => Show(new MatchesWithThrowingPostProcessing().EvaluatePaged(countries, page2)));
Print("post-processing-ignored-projection", () => Show(new MatchNamesWithThrowingPostProcessing().EvaluatePaged(countries, page2)));
Print("skip-zero-allowed", () => Show(new MatchesWithSkipZero().EvaluatePaged(countries, page2)));

Print("null-source-eval", () => { InMemorySpecificationEvaluator.Default.EvaluatePaged<Country>(null!, new Matches(), page2); return "ok"; });
Print("null-entities-spec", () => { new Matches().EvaluatePaged(null!, page2); return "ok"; });
Print("null-spec-eval", () => { var s = new SinglePassEnumerable<Country>(countries); try { InMemorySpecificationEvaluator.Default.EvaluatePaged<Country>(s, null!, page2); return "ok"; } catch (ArgumentNullException ex) { return $"{FormatException(ex)}; enumerations={s.EnumerationCount}"; } });
Print("null-filter-spec", () => { var s = new SinglePassEnumerable<Country>(countries); try { new Matches().EvaluatePaged(s, null!); return "ok"; } catch (ArgumentNullException ex) { return $"{FormatException(ex)}; enumerations={s.EnumerationCount}"; } });
Print("null-settings-spec", () => { var s = new SinglePassEnumerable<Country>(countries); try { new Matches().EvaluatePaged(s, page2, null!); return "ok"; } catch (ArgumentNullException ex) { return $"{FormatException(ex)}; enumerations={s.EnumerationCount}"; } });

Print("refuse-skip", () => { var s = new SinglePassEnumerable<Country>(countries); try { new MatchesWithSkip(5).EvaluatePaged(s, page2); return "ok"; } catch (ArgumentException ex) { return $"{FormatException(ex)}; enumerations={s.EnumerationCount}"; } });
Print("refuse-take", () => { var s = new SinglePassEnumerable<Country>(countries); try { new MatchesWithTake(5).EvaluatePaged(s, page2); return "ok"; } catch (ArgumentException ex) { return $"{FormatException(ex)}; enumerations={s.EnumerationCount}"; } });
Print("refuse-take-zero", () => { var s = new SinglePassEnumerable<Country>(countries); try { new MatchesWithTake(0).EvaluatePaged(s, page2); return "ok"; } catch (ArgumentException ex) { return $"{FormatException(ex)}; enumerations={s.EnumerationCount}"; } });
Print("refuse-group-skip", () => { var s = new SinglePassEnumerable<Country>(countries); try { new GroupByWithSkip().EvaluatePaged(s, page2); return "ok"; } catch (ArgumentException ex) { return $"{FormatException(ex)}; enumerations={s.EnumerationCount}"; } });
Print("refuse-group-take", () => { var s = new SinglePassEnumerable<Country>(countries); try { new GroupByWithTake().EvaluatePaged(s, page2); return "ok"; } catch (ArgumentException ex) { return $"{FormatException(ex)}; enumerations={s.EnumerationCount}"; } });

var empty = Array.Empty<Country>();
Print("empty-missing-selector", () => { new Specification<Country, string>().EvaluatePaged(empty, page2); return "ok"; });
Print("empty-concurrent-selectors", () => { new ConcurrentSelectorsSpec().EvaluatePaged(empty, page2); return "ok"; });
Print("empty-dup-entity-order", () => { new DuplicateEntityOrderSpec().EvaluatePaged(empty, page2); return "ok"; });
Print("empty-dup-result-order", () => { new DuplicateResultOrderSpec().EvaluatePaged(empty, page2); return "ok"; });
Print("empty-dup-group-order", () => { new DuplicateGroupOrderSpec().EvaluatePaged(empty, page2); return "ok"; });
Print("empty-conflict-entity-order-distinct", () => { new ConflictEntityOrderDistinctSpec().EvaluatePaged(empty, page2); return "ok"; });
Print("empty-conflict-entity-order-result", () => { new ConflictEntityOrderResultSpec().EvaluatePaged(empty, page2); return "ok"; });
Print("empty-conflict-entity-order-groupby", () => { new ConflictEntityOrderGroupBySpec().EvaluatePaged(empty, page2); return "ok"; });
Print("empty-conflict-group-order-distinct", () => { new ConflictGroupOrderDistinctSpec().EvaluatePaged(empty, page2); return "ok"; });
Print("empty-conflict-group-order-postselect", () => { new ConflictGroupOrderPostSelectSpec().EvaluatePaged(empty, page2); return "ok"; });

Print("custom-foreign-evaluator-entity", () => { var spec = new ForeignEvaluatorEntitySpec(); var page = spec.EvaluatePaged(countries, page2); return $"Page {page.Pagination.Page}, TotalItems {page.Pagination.TotalItems}; foreignCalls={spec.Foreign.PagedCalls}"; });
Print("custom-foreign-evaluator-projection", () => { var spec = new ForeignEvaluatorProjectionSpec(); var page = spec.EvaluatePaged(countries, page2); return $"Page {page.Pagination.Page}, TotalItems {page.Pagination.TotalItems}; foreignCalls={spec.Foreign.PagedCalls}"; });
Print("custom-derived-evaluator", () => Show(new DerivedEvaluatorSpec().EvaluatePaged(countries, new PagingFilter { Page = 1, PageSize = 5 })));

return 0;

static void Print(string label, Func<string> action)
{
    try
    {
        Console.WriteLine($"{label}: {action()}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"{label}: {FormatException(ex)}");
    }
}

static string FormatException(Exception ex) => ex switch
{
    ArgumentException arg => $"{ex.GetType().Name} (parameter {arg.ParamName}): {ex.Message.Split('\n')[0].Trim()}",
    _ => $"{ex.GetType().Name}: {ex.Message.Split('\n')[0].Trim()}",
};

static string Show<T>(PagedResult<T> page)
{
    var p = page.Pagination;
    var items = page.Items.Count == 0
        ? "<none>"
        : $"[{string.Join(", ", page.Items)}] ({page.Items.Count} items)";
    return $"{items}; Page {p.Page}, PageSize {p.PageSize}, TotalItems {p.TotalItems}, TotalPages {p.TotalPages}, HasPrevious {p.HasPrevious}, HasNext {p.HasNext}";
}

static class Seed
{
    public static IEnumerable<Country> Countries()
    {
        var order = new[] { 7, 19, 1, 25, 13, 4, 22, 10, 16, 2, 24, 8, 14, 20, 5, 11, 23, 3, 17, 9, 21, 6, 15, 12, 18 };
        for (var i = 0; i < order.Length; i++)
        {
            if (i % 5 == 0) yield return new Country($"Other {i / 5 + 1}", "Other", [], []);
            var n = order[i];
            var name = $"Match {n:00}";
            var bucket = $"Bucket {(n - 1) / 5 + 1}";
            var tag = $"Tag {(n - 1) % 4 + 1}";
            yield return new Country(name, bucket, [$"{name} a", $"{name} b"], [tag, "Common"]);
        }
    }

    public static List<Country> DuplicateCountries()
    {
        var a = new Country("Match 01", "B1", [], []);
        var b = new Country("Match 02", "B1", [], []);
        var c = new Country("Match 03", "B2", [], []);
        var d = new Country("Match 04", "B2", [], []);
        return [c, a, b, a, d, c];
    }
}

public sealed record Country(string Name, string Bucket, IReadOnlyList<string> Cities, IReadOnlyList<string> Tags)
{
    public override string ToString() => Name;
}

sealed class SinglePassEnumerable<T>(IEnumerable<T> inner) : IEnumerable<T>
{
    public int EnumerationCount { get; private set; }

    public IEnumerator<T> GetEnumerator()
    {
        EnumerationCount++;
        if (EnumerationCount > 1)
            throw new InvalidOperationException("Source was enumerated more than once.");
        return inner.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

sealed class Matches : Specification<Country>
{
    public Matches() => Query.Where(c => c.Name.StartsWith("Match")).Search(c => c.Name, "%Match%").OrderBy(c => c.Name);
}

sealed class DistinctMatches : Specification<Country>
{
    public DistinctMatches() => Query.Where(c => c.Name.StartsWith("Match")).Distinct().OrderBy(c => c.Name);
}

sealed class MatchNames : Specification<Country, string>
{
    public MatchNames() => Query.Where(c => c.Name.StartsWith("Match")).OrderBy(c => c.Name).Select(c => c.Name);
}

sealed class MatchNamesDesc : Specification<Country, string>
{
    public MatchNamesDesc()
    {
        Query.Where(c => c.Name.StartsWith("Match")).Select(c => c.Name).OrderByDescending(n => n);
    }
}

sealed class MatchCities : Specification<Country, string>
{
    public MatchCities() => Query.Where(c => c.Name.StartsWith("Match")).OrderBy(c => c.Name).SelectMany(c => c.Cities);
}

sealed class MatchCitiesOrdered : Specification<Country, string>
{
    public MatchCitiesOrdered()
    {
        Query.Where(c => c.Name.StartsWith("Match")).SelectMany(c => c.Cities).OrderBy(city => city);
    }
}

sealed class DistinctGroups : Specification<Country, string>
{
    public DistinctGroups()
    {
        Query.Where(c => c.Name.StartsWith("Match")).Select(c => c.Bucket).Distinct().OrderBy(b => b);
    }
}

sealed class DistinctTags : Specification<Country, string>
{
    public DistinctTags()
    {
        Query.Where(c => c.Name.StartsWith("Match")).SelectMany(c => c.Tags).Distinct().OrderBy(t => t);
    }
}

sealed class GroupByBucketHaving : Specification<Country, string>
{
    public GroupByBucketHaving() =>
        Query.Where(c => c.Name.StartsWith("Match"))
             .GroupBy(c => c.Bucket)
             .Having(g => g.Count() >= 5)
             .OrderBy(g => g.Key)
             .Select(g => $"{g.Key}:{g.Count()}");
}

sealed class GroupByBucketPostSelect : Specification<Country, string>
{
    public GroupByBucketPostSelect() =>
        Query.Where(c => c.Name.StartsWith("Match"))
             .GroupBy(c => c.Bucket, g => $"{g.Key}:{g.Count()}")
             .OrderByDescending(x => x);
}

sealed class GroupByBucketDistinct : Specification<Country, int>
{
    public GroupByBucketDistinct() =>
        Query.Where(c => c.Name.StartsWith("Match"))
             .GroupBy(c => c.Bucket)
             .Select(g => g.Count())
             .Distinct()
             .OrderBy(count => count);
}

sealed class NoMatches : Specification<Country>
{
    public NoMatches() => Query.Where(c => c.Name == "Never").OrderBy(c => c.Name);
}

sealed class CountingSelectSpec : Specification<Country, string>
{
    public CountingSelectSpec(Action onSelect)
    {
        Query.Where(c => c.Name.StartsWith("Match"))
             .OrderBy(c => c.Name)
             .Select(c => SelectName(c, onSelect));
    }

    private static string SelectName(Country c, Action onSelect)
    {
        onSelect();
        return c.Name;
    }
}

sealed class MatchesWithThrowingPostProcessing : Specification<Country>
{
    public MatchesWithThrowingPostProcessing() =>
        Query.Where(c => c.Name.StartsWith("Match"))
             .OrderBy(c => c.Name)
             .PostProcessingAction(_ => throw new InvalidOperationException("Should not run"));
}

sealed class MatchNamesWithThrowingPostProcessing : Specification<Country, string>
{
    public MatchNamesWithThrowingPostProcessing()
    {
        ((Specification<Country>)this).Query.PostProcessingAction(_ => throw new InvalidOperationException("Entity post should not run"));
        Query.Where(c => c.Name.StartsWith("Match"))
             .OrderBy(c => c.Name)
             .PostProcessingAction(_ => throw new InvalidOperationException("Projection post should not run"))
             .Select(c => c.Name);
    }
}

sealed class MatchesWithSkipZero : Specification<Country>
{
    public MatchesWithSkipZero() => Query.Where(c => c.Name.StartsWith("Match")).OrderBy(c => c.Name).Skip(0);
}

sealed class MatchesWithSkip : Specification<Country>
{
    public MatchesWithSkip(int skip) => Query.Where(c => c.Name.StartsWith("Match")).Skip(skip);
}

sealed class MatchesWithTake : Specification<Country>
{
    public MatchesWithTake(int take) => Query.Where(c => c.Name.StartsWith("Match")).Take(take);
}

sealed class GroupByWithSkip : Specification<Country, string>
{
    public GroupByWithSkip() => Query.GroupBy(c => c.Bucket).Skip(1).Select(g => g.Key);
}

sealed class GroupByWithTake : Specification<Country, string>
{
    public GroupByWithTake() => Query.GroupBy(c => c.Bucket).Select(g => g.Key).Take(1);
}

sealed class ConcurrentSelectorsSpec : Specification<Country, string>
{
    public ConcurrentSelectorsSpec()
    {
        Query.Select(c => c.Name);
        Query.SelectMany(c => c.Cities);
    }
}

sealed class DuplicateEntityOrderSpec : Specification<Country>
{
    public DuplicateEntityOrderSpec()
    {
        Query.OrderBy(c => c.Name);
        Query.OrderByDescending(c => c.Bucket);
    }
}

sealed class DuplicateResultOrderSpec : Specification<Country, string>
{
    public DuplicateResultOrderSpec()
    {
        Query.Select(c => c.Name).OrderBy(n => n).OrderByDescending(n => n);
    }
}

sealed class DuplicateGroupOrderSpec : Specification<Country, string>
{
    public DuplicateGroupOrderSpec()
    {
        var grouped = Query.GroupBy(c => c.Bucket);
        grouped.OrderBy(g => g.Key);
        grouped.OrderByDescending(g => g.Count());
        grouped.Select(g => g.Key);
    }
}

sealed class ConflictEntityOrderDistinctSpec : Specification<Country, string>
{
    public ConflictEntityOrderDistinctSpec() => Query.OrderBy(c => c.Name).Distinct().Select(c => c.Bucket);
}

sealed class ConflictEntityOrderResultSpec : Specification<Country, string>
{
    public ConflictEntityOrderResultSpec()
    {
        Query.OrderBy(c => c.Name).Select(c => c.Name).OrderBy(n => n);
    }
}

sealed class ConflictEntityOrderGroupBySpec : Specification<Country, string>
{
    public ConflictEntityOrderGroupBySpec() => Query.OrderBy(c => c.Name).GroupBy(c => c.Bucket).Select(g => g.Key);
}

sealed class ConflictGroupOrderDistinctSpec : Specification<Country, string>
{
    public ConflictGroupOrderDistinctSpec() => Query.GroupBy(c => c.Bucket).OrderBy(g => g.Key).Select(g => g.Key).Distinct();
}

sealed class ConflictGroupOrderPostSelectSpec : Specification<Country, string>
{
    public ConflictGroupOrderPostSelectSpec() => Query.GroupBy(c => c.Bucket).OrderBy(g => g.Key).Select(g => g.Key).OrderBy(k => k);
}

// Doesn't derive from InMemorySpecificationEvaluator. Since #84, Specification<T>.EvaluatePaged routes to its
// EvaluatePaged methods (before #84 it threw NotSupportedException); they count the call and delegate to the default.
sealed class ForeignEvaluator : IInMemorySpecificationEvaluator
{
    public int PagedCalls { get; private set; }
    public IEnumerable<TResult> Evaluate<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification) => [];
    public IEnumerable<T> Evaluate<T>(IEnumerable<T> source, ISpecification<T> specification) => [];
    public PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter)
    { PagedCalls++; return InMemorySpecificationEvaluator.Default.EvaluatePaged(source, specification, filter); }
    public PagedResult<TResult> EvaluatePaged<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification, IPagingFilter filter, PaginationSettings settings)
    { PagedCalls++; return InMemorySpecificationEvaluator.Default.EvaluatePaged(source, specification, filter, settings); }
    public PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter)
    { PagedCalls++; return InMemorySpecificationEvaluator.Default.EvaluatePaged(source, specification, filter); }
    public PagedResult<T> EvaluatePaged<T>(IEnumerable<T> source, ISpecification<T> specification, IPagingFilter filter, PaginationSettings settings)
    { PagedCalls++; return InMemorySpecificationEvaluator.Default.EvaluatePaged(source, specification, filter, settings); }
}

sealed class ForeignEvaluatorEntitySpec : Specification<Country>
{
    public ForeignEvaluator Foreign { get; } = new();
    protected override IInMemorySpecificationEvaluator Evaluator => Foreign;
}

sealed class ForeignEvaluatorProjectionSpec : Specification<Country, string>
{
    public ForeignEvaluator Foreign { get; } = new();
    protected override IInMemorySpecificationEvaluator Evaluator => Foreign;
    public ForeignEvaluatorProjectionSpec() => Query.Select(c => c.Name);
}

sealed class Bucket1OnlyEvaluator : IInMemoryEvaluator
{
    public bool AppliesTo(SpecificationEvaluationStage stage) => true;

    public IEnumerable<T> Evaluate<T>(IEnumerable<T> query, ISpecification<T> specification)
        => query.Where(item => item is not Country c || c.Bucket == "Bucket 1");
}

sealed class DerivedInMemoryEvaluator : InMemorySpecificationEvaluator
{
    public DerivedInMemoryEvaluator()
    {
        Evaluators.Insert(0, new Bucket1OnlyEvaluator());
    }
}

sealed class DerivedEvaluatorSpec : Specification<Country>
{
    protected override IInMemorySpecificationEvaluator Evaluator { get; } = new DerivedInMemoryEvaluator();
    public DerivedEvaluatorSpec() => Query.OrderBy(c => c.Name);
}
