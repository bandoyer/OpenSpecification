// Negative compile-time checks for #95's v11 staged projection builders and removal of legacy OrderByResult APIs.
// ACCEPT-CODES: CS0246, CS0411, CS1061, CS1929
// Every marked line must fail to compile:
// - LEGACY_ORDERBYRESULT / LEGACY_ORDERBYRESULTDESC / LEGACY_THENBYRESULT / LEGACY_THENBYRESULTDESC / LEGACY_IFACE:
//   OrderByResult/ThenByResult and IOrderedResultSpecificationBuilder<T, TResult> are removed in v11.
// - WHERE_AFTER_SELECT / SEARCH_AFTER_SELECT / INCLUDE_AFTER_SELECT / SELECT_AFTER_SELECT / SELECTMANY_AFTER_SELECT /
//   GROUPBY_AFTER_SELECT / ENTITY_ORDERBY_AFTER_SELECT / ASNOTRACKING_AFTER_SELECT / TAGWITH_AFTER_SELECT /
//   WHERE_AFTER_ORDERED_SELECT:
//   pre-projection methods are compile-time unreachable on IProjectedSpecificationBuilder / IOrderedProjectedSpecificationBuilder.
// - THENBY_WITHOUT_PROJ_ORDERBY / THENBYDESC_WITHOUT_PROJ_ORDERBY:
//   ThenBy/ThenByDescending are unreachable on IProjectedSpecificationBuilder without post-projection OrderBy/OrderByDescending.
// - THENBY_AFTER_PROJ_DISTINCT / THENBY_AFTER_PROJ_SKIP / THENBY_AFTER_PROJ_TAKE / THENBY_AFTER_PROJ_POSTPROCESSING:
//   post-projection non-ordering methods strip IOrderedProjectedSpecificationBuilder back to IProjectedSpecificationBuilder.
// - THENBY_WITHOUT_GROUPRESULT_ORDERBY / THENBYDESC_WITHOUT_GROUPRESULT_ORDERBY /
//   THENBY_AFTER_GROUPRESULT_DISTINCT / THENBY_AFTER_GROUPRESULT_SKIP / THENBY_AFTER_GROUPRESULT_TAKE /
//   THENBY_AFTER_GROUPRESULT_POSTPROCESSING:
//   grouped result builder isolation and stripping remain intact.
using OpenSpecification;

static class OrderResultCompileChecks
{
    sealed class Item
    {
        public int Id { get; set; }
        public string Category { get; set; } = "";
        public string Name { get; set; } = "";
        public List<string> Tags { get; set; } = [];
    }

    sealed class ItemDto
    {
        public string Name { get; set; } = "";
        public string Category { get; set; } = "";
    }

    static void InvalidLegacyCalls()
    {
        _ = typeof(IOrderedResultSpecificationBuilder<Item, ItemDto>); // LEGACY_IFACE
        var projSpec = new Specification<Item, ItemDto>();
        _ = projSpec.Query.OrderByResult(r => r.Name); // LEGACY_ORDERBYRESULT
        _ = projSpec.Query.OrderByResultDescending(r => r.Name); // LEGACY_ORDERBYRESULTDESC
        _ = projSpec.Query.ThenByResult(r => r.Name); // LEGACY_THENBYRESULT
        _ = projSpec.Query.ThenByResultDescending(r => r.Name); // LEGACY_THENBYRESULTDESC
    }

    static void InvalidStagedProjectionCalls()
    {
        var projSpec = new Specification<Item, ItemDto>();
        IProjectedSpecificationBuilder<Item, ItemDto> projected =
            projSpec.Query.Select(x => new ItemDto { Name = x.Name, Category = x.Category });

        _ = projected.Where(x => x.Id > 0); // WHERE_AFTER_SELECT
        _ = projected.Search(x => x.Name, "%a%"); // SEARCH_AFTER_SELECT
        _ = projected.Include(x => x.Tags); // INCLUDE_AFTER_SELECT
        _ = projected.Select(x => new ItemDto { Name = x.Name, Category = x.Category }); // SELECT_AFTER_SELECT
        _ = projected.SelectMany(x => x.Tags); // SELECTMANY_AFTER_SELECT
        _ = projected.GroupBy(x => x.Category); // GROUPBY_AFTER_SELECT
        _ = projected.OrderBy((Item x) => x.Id); // ENTITY_ORDERBY_AFTER_SELECT
        _ = projected.AsNoTracking(); // ASNOTRACKING_AFTER_SELECT
        _ = projected.TagWith("after-select"); // TAGWITH_AFTER_SELECT

        _ = projected.ThenBy(r => r.Name); // THENBY_WITHOUT_PROJ_ORDERBY
        _ = projected.ThenByDescending(r => r.Name); // THENBYDESC_WITHOUT_PROJ_ORDERBY

        IOrderedProjectedSpecificationBuilder<Item, ItemDto> orderedProjected = projected.OrderBy(r => r.Category);
        _ = orderedProjected.Where(x => x.Id > 0); // WHERE_AFTER_ORDERED_SELECT
        _ = orderedProjected.Distinct().ThenBy(r => r.Name); // THENBY_AFTER_PROJ_DISTINCT
        _ = orderedProjected.Distinct().ThenByDescending(r => r.Name); // THENBYDESC_AFTER_PROJ_DISTINCT
        _ = orderedProjected.Skip(1).ThenBy(r => r.Name); // THENBY_AFTER_PROJ_SKIP
        _ = orderedProjected.Skip(1).ThenByDescending(r => r.Name); // THENBYDESC_AFTER_PROJ_SKIP
        _ = orderedProjected.Take(1).ThenBy(r => r.Name); // THENBY_AFTER_PROJ_TAKE
        _ = orderedProjected.Take(1).ThenByDescending(r => r.Name); // THENBYDESC_AFTER_PROJ_TAKE
        _ = orderedProjected.PostProcessingAction(x => x).ThenBy(r => r.Name); // THENBY_AFTER_PROJ_POSTPROCESSING
        _ = orderedProjected.PostProcessingAction(x => x).ThenByDescending(r => r.Name); // THENBYDESC_AFTER_PROJ_POSTPROCESSING

        var groupedSpec = new Specification<Item, ItemDto>();
        IGroupedResultSpecificationBuilder<Item, ItemDto> groupResult =
            groupedSpec.Query.GroupBy(x => x.Category, g => new ItemDto { Category = g.Key, Name = g.Key });
        _ = groupResult.ThenBy(r => r.Name); // THENBY_WITHOUT_GROUPRESULT_ORDERBY
        _ = groupResult.ThenByDescending(r => r.Name); // THENBYDESC_WITHOUT_GROUPRESULT_ORDERBY

        IOrderedGroupedResultSpecificationBuilder<Item, ItemDto> orderedGroupResult = groupResult.OrderBy(r => r.Category);
        _ = orderedGroupResult.Distinct().ThenBy(r => r.Name); // THENBY_AFTER_GROUPRESULT_DISTINCT
        _ = orderedGroupResult.Distinct().ThenByDescending(r => r.Name); // THENBYDESC_AFTER_GROUPRESULT_DISTINCT
        _ = orderedGroupResult.Skip(1).ThenBy(r => r.Name); // THENBY_AFTER_GROUPRESULT_SKIP
        _ = orderedGroupResult.Skip(1).ThenByDescending(r => r.Name); // THENBYDESC_AFTER_GROUPRESULT_SKIP
        _ = orderedGroupResult.Take(1).ThenBy(r => r.Name); // THENBY_AFTER_GROUPRESULT_TAKE
        _ = orderedGroupResult.Take(1).ThenByDescending(r => r.Name); // THENBYDESC_AFTER_GROUPRESULT_TAKE
        _ = orderedGroupResult.PostProcessingAction(x => x).ThenBy(r => r.Name); // THENBY_AFTER_GROUPRESULT_POSTPROCESSING
        _ = orderedGroupResult.PostProcessingAction(x => x).ThenByDescending(r => r.Name); // THENBYDESC_AFTER_GROUPRESULT_POSTPROCESSING
    }
}
