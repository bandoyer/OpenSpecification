// Negative compile-time checks for #93's post-projection ordering builders. Every marked line must fail to compile:
// - ORDERBYRESULT_ON_ENTITY / ORDERBYRESULTDESC_ON_ENTITY: OrderByResult/OrderByResultDescending are unavailable on Specification<T>.
// - THENBYRESULT_WITHOUT_ORDERBYRESULT / THENBYRESULTDESC_WITHOUT_ORDERBYRESULT: ThenByResult/ThenByResultDescending require OrderByResult/OrderByResultDescending.
// - THENBYRESULT_AFTER_WHERE / THENBYRESULT_AFTER_DISTINCT / THENBYRESULT_AFTER_SKIP / THENBYRESULT_AFTER_TAKE:
//   Where/Distinct/Skip/Take return ISpecificationBuilder<T, TResult>, stripping IOrderedResultSpecificationBuilder<T, TResult>.
// - THENBY_WITHOUT_GROUPRESULT_ORDERBY / THENBYDESC_WITHOUT_GROUPRESULT_ORDERBY:
//   ThenBy/ThenByDescending are unreachable on IGroupedResultSpecificationBuilder without post-select OrderBy/OrderByDescending.
// - THENBY_AFTER_GROUPRESULT_DISTINCT / THENBY_AFTER_GROUPRESULT_SKIP / THENBY_AFTER_GROUPRESULT_TAKE /
//   THENBY_AFTER_GROUPRESULT_POSTPROCESSING / THENBY_AFTER_GROUPRESULT_ENABLECACHE / THENBY_AFTER_GROUPRESULT_WITHCACHEKEY:
//   post-select non-ordering methods strip IOrderedGroupedResultSpecificationBuilder<T, TResult> back to IGroupedResultSpecificationBuilder<T, TResult>.
using OpenSpecification;

static class OrderResultCompileChecks
{
    sealed class Item
    {
        public int Id { get; set; }
        public string Category { get; set; } = "";
        public string Name { get; set; } = "";
    }

    sealed class ItemDto
    {
        public string Name { get; set; } = "";
        public string Category { get; set; } = "";
    }

    static void InvalidCalls()
    {
        var entitySpec = new Specification<Item>();
        _ = entitySpec.Query.OrderByResult(x => x.Name); // ORDERBYRESULT_ON_ENTITY
        _ = entitySpec.Query.OrderByResultDescending(x => x.Name); // ORDERBYRESULTDESC_ON_ENTITY

        var projSpec = new Specification<Item, ItemDto>();
        _ = projSpec.Query.ThenByResult(r => r.Name); // THENBYRESULT_WITHOUT_ORDERBYRESULT
        _ = projSpec.Query.ThenByResultDescending(r => r.Name); // THENBYRESULTDESC_WITHOUT_ORDERBYRESULT

        var orderedResult = projSpec.Query.OrderByResult(r => r.Category);
        _ = orderedResult.Where(x => x.Id > 0).ThenByResult(r => r.Name); // THENBYRESULT_AFTER_WHERE
        _ = orderedResult.Distinct().ThenByResult(r => r.Name); // THENBYRESULT_AFTER_DISTINCT
        _ = orderedResult.Skip(1).ThenByResult(r => r.Name); // THENBYRESULT_AFTER_SKIP
        _ = orderedResult.Take(1).ThenByResult(r => r.Name); // THENBYRESULT_AFTER_TAKE

        var groupedSpec = new Specification<Item, ItemDto>();
        var groupResult = groupedSpec.Query.GroupBy(x => x.Category, g => new ItemDto { Category = g.Key, Name = g.Key });
        _ = groupResult.ThenBy(r => r.Name); // THENBY_WITHOUT_GROUPRESULT_ORDERBY
        _ = groupResult.ThenByDescending(r => r.Name); // THENBYDESC_WITHOUT_GROUPRESULT_ORDERBY

        var orderedGroupResult = groupResult.OrderBy(r => r.Category);
        _ = orderedGroupResult.Distinct().ThenBy(r => r.Name); // THENBY_AFTER_GROUPRESULT_DISTINCT
        _ = orderedGroupResult.Skip(1).ThenBy(r => r.Name); // THENBY_AFTER_GROUPRESULT_SKIP
        _ = orderedGroupResult.Take(1).ThenBy(r => r.Name); // THENBY_AFTER_GROUPRESULT_TAKE
        _ = orderedGroupResult.PostProcessingAction(x => x).ThenBy(r => r.Name); // THENBY_AFTER_GROUPRESULT_POSTPROCESSING
        _ = orderedGroupResult.EnableCache("k").ThenBy(r => r.Name); // THENBY_AFTER_GROUPRESULT_ENABLECACHE
        _ = orderedGroupResult.WithCacheKey("k").ThenBy(r => r.Name); // THENBY_AFTER_GROUPRESULT_WITHCACHEKEY
    }
}
