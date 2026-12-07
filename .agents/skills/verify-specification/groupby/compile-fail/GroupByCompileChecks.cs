// Negative compile-time checks for #99, #100, #101, and #96's isolated grouped builder stages. Every marked line must fail to compile:
// ACCEPT-CODES: CS0411, CS1061
// - GROUPBY_ON_ENTITY / GROUPBY2_ON_ENTITY: Query.GroupBy(...) (1-arg and 2-arg) are unavailable on ISpecificationBuilder<T>.
// - WHERE_AFTER_GROUPBY / INCLUDE_AFTER_GROUPBY / ORDERBY_ENTITY_AFTER_GROUPBY / SELECT_ENTITY_AFTER_GROUPBY:
//   entity-stage clauses are unreachable on IGroupedSpecificationBuilder<T, TKey, TResult>.
// - THENBY_WITHOUT_ORDERBY / THENBYDESC_WITHOUT_ORDERBY:
//   ThenBy/ThenByDescending are unreachable on IGroupedSpecificationBuilder without a preceding OrderBy/OrderByDescending.
// - THENBY_AFTER_HAVING / THENBYDESC_AFTER_HAVING:
//   Having returns IGroupedSpecificationBuilder, making ThenBy/ThenByDescending unreachable after Having.
// - THENBY_AFTER_GROUP_SKIP / THENBYDESC_AFTER_GROUP_SKIP / THENBY_AFTER_GROUP_TAKE / THENBYDESC_AFTER_GROUP_TAKE:
//   group Skip/Take return IGroupedSpecificationBuilder, making ThenBy/ThenByDescending unreachable after Skip/Take.
// - DISTINCT_ON_GROUPED_BUILDER / DISTINCT_ON_ORDERED_GROUPED_BUILDER:
//   Distinct() is only available pre-GroupBy or on IGroupedResultSpecificationBuilder after Select(...).
// - WHERE_AFTER_ORDERED_GROUPBY / INCLUDE_AFTER_ORDERED_GROUPBY / SELECT_ENTITY_AFTER_ORDERED_GROUPBY:
//   entity-stage clauses remain unreachable on IOrderedGroupedSpecificationBuilder<T, TKey, TResult>.
// - SECOND_SELECT_AFTER_RESULT: a second Select(...) is unreachable on IGroupedResultSpecificationBuilder<T, TResult>.
// - HAVING_AFTER_GROUPBY2 / ORDERBY_AFTER_GROUPBY2 / SECOND_SELECT_AFTER_GROUPBY2:
//   2-arg GroupBy(keySelector, resultSelector) returns IGroupedResultSpecificationBuilder<T, TResult>, so Having, grouped OrderBy, and a second Select are unreachable.
using OpenSpecification;

static class GroupByCompileChecks
{
    sealed class Item
    {
        public string Category { get; set; } = "";
        public string Name { get; set; } = "";
        public Item? Parent { get; set; }
    }

    static void InvalidCalls()
    {
        var entitySpec = new Specification<Item>();
        _ = entitySpec.Query.GroupBy(x => x.Category); // GROUPBY_ON_ENTITY
        _ = entitySpec.Query.GroupBy(x => x.Category, g => g.Key); // GROUPBY2_ON_ENTITY

        var groupedSpec = new Specification<Item, string>();
        var grouped = groupedSpec.Query.GroupBy(x => x.Category);
        _ = grouped.Where(x => x.Name == "A"); // WHERE_AFTER_GROUPBY
        _ = grouped.Include(x => x.Parent); // INCLUDE_AFTER_GROUPBY
        _ = grouped.OrderBy(x => x.Name); // ORDERBY_ENTITY_AFTER_GROUPBY
        _ = grouped.Select(x => x.Name); // SELECT_ENTITY_AFTER_GROUPBY
        _ = grouped.ThenBy(g => g.Key); // THENBY_WITHOUT_ORDERBY
        _ = grouped.ThenByDescending(g => g.Key); // THENBYDESC_WITHOUT_ORDERBY
        _ = grouped.Distinct(); // DISTINCT_ON_GROUPED_BUILDER

        var ordered = grouped.OrderBy(g => g.Key);
        _ = ordered.Where(x => x.Name == "A"); // WHERE_AFTER_ORDERED_GROUPBY
        _ = ordered.Include(x => x.Parent); // INCLUDE_AFTER_ORDERED_GROUPBY
        _ = ordered.Select(x => x.Name); // SELECT_ENTITY_AFTER_ORDERED_GROUPBY
        _ = ordered.Distinct(); // DISTINCT_ON_ORDERED_GROUPED_BUILDER

        var afterHaving = ordered.Having(g => g.Count() > 0);
        _ = afterHaving.ThenBy(g => g.Count()); // THENBY_AFTER_HAVING
        _ = afterHaving.ThenByDescending(g => g.Count()); // THENBYDESC_AFTER_HAVING

        var afterSkip = ordered.Skip(1);
        _ = afterSkip.ThenBy(g => g.Count()); // THENBY_AFTER_GROUP_SKIP
        _ = afterSkip.ThenByDescending(g => g.Count()); // THENBYDESC_AFTER_GROUP_SKIP

        var afterTake = ordered.Take(1);
        _ = afterTake.ThenBy(g => g.Count()); // THENBY_AFTER_GROUP_TAKE
        _ = afterTake.ThenByDescending(g => g.Count()); // THENBYDESC_AFTER_GROUP_TAKE

        var result = grouped.Select(g => g.Key);
        _ = result.Select(g => g.Key); // SECOND_SELECT_AFTER_RESULT

        var shorthandSpec = new Specification<Item, string>();
        var shorthandResult = shorthandSpec.Query.GroupBy(x => x.Category, g => g.Key);
        _ = shorthandResult.Having(g => g.Count() > 0); // HAVING_AFTER_GROUPBY2
        _ = shorthandResult.OrderBy(g => g.Key); // ORDERBY_AFTER_GROUPBY2
        _ = shorthandResult.Select(g => g.Key); // SECOND_SELECT_AFTER_GROUPBY2
    }
}
