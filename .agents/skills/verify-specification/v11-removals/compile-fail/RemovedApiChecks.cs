// Negative compile-time checks for #127: every marked line references a removed v11 public API
// and must fail to compile against OpenSpecification v11+.
// ACCEPT-CODES: CS0117, CS0246, CS1061
using OpenSpecification;

static class RemovedApiChecks
{
    sealed class Item
    {
        public int Id { get; set; }
        public string Category { get; set; } = "";
        public string Name { get; set; } = "";
    }

    static void InvalidCalls()
    {
        var entitySpec = new Specification<Item>();
        var projSpec = new Specification<Item, string>();
        var groupedSpec = new Specification<Item, string>();
        var groupResult = groupedSpec.Query.GroupBy(x => x.Category, g => g.Key);

        _ = entitySpec.Query.EnableCache("k", 1); // ENABLECACHE_ENTITY
        _ = projSpec.Query.EnableCache("k", 1); // ENABLECACHE_PROJ
        _ = groupResult.EnableCache("k", 1); // ENABLECACHE_GROUPED
        _ = entitySpec.Query.WithCacheKey("k"); // WITHCACHEKEY_ENTITY
        _ = projSpec.Query.WithCacheKey("k"); // WITHCACHEKEY_PROJ
        _ = groupResult.WithCacheKey("k"); // WITHCACHEKEY_GROUPED
        _ = ((ISpecification<Item>)entitySpec).CacheKey; // CACHEKEY_PROP
        _ = ((ISpecification<Item>)entitySpec).CacheEnabled; // CACHEENABLED_PROP
        _ = typeof(ICacheSpecificationBuilder<Item>); // ICACHEBUILDER_ENTITY
        _ = typeof(ICacheSpecificationBuilder<Item, string>); // ICACHEBUILDER_PROJ
        _ = new SingleResultSpecification<Item>(); // SINGLERESULT_CLASS_ENTITY
        _ = new SingleResultSpecification<Item, string>(); // SINGLERESULT_CLASS_PROJ
        _ = typeof(ISingleResultSpecification); // ISINGLERESULT_NONGENERIC
        _ = typeof(ISingleResultSpecification<Item>); // ISINGLERESULT_ENTITY
        _ = typeof(ISingleResultSpecification<Item, string>); // ISINGLERESULT_PROJ
        _ = Specification<Item>.IsChainDiscarded; // ISCHAINDISCARDED_FIELD
    }
}
