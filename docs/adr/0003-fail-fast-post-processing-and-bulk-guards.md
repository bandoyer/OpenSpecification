# Fail fast when a Post-Processing Action or Projection Specification hits an unsupported path

A **Post-Processing Action** runs only in list and in-memory evaluation (`ListAsync`, `DbSet` `ToListAsync`/`ToEnumerableAsync`, and `Evaluate`); every other execution path (scalar reads, counts, existence checks, streaming, paged queries, and **Bulk Operations**) throws `NotSupportedException` before sending SQL or enumerating the source. Likewise, **Bulk Operations** (`DeleteRangeAsync(spec)`, `ExecuteDeleteAsync`, `ExecuteUpdateAsync`) accept **Entity Specifications** only and throw `NotSupportedException` if handed an upcast **Projection Specification**.

## Considered Options

- **Silently ignore `PostProcessingAction` and projection selectors on unsupported paths**: matches Ardalis.Specification 6 to 9, but produces silent data bugs: wrong `CountAsync` totals, unprocessed `FirstOrDefaultAsync` rows, or `DeleteRangeAsync` deleting entities that a `GroupBy`/`Having`/`Select` was expected to filter.
- **Materialize all rows to run `PostProcessingAction` in memory for counts or paging**: defeats SQL-side counting and paging and hides unbounded memory use.
- **Fail fast with zero SQL and matching Analyzer Rules (chosen)**: surfaces the mismatch immediately at build time (`OSPEC004`, `OSPEC007`) and runtime with the offending specification type name.

## Consequences

- `WithSpecification(spec)` and `SpecificationEvaluator.GetQuery` return an unmaterialized `IQueryable` and cannot run an in-memory delegate, so callers composing from them must avoid **Post-Processing Actions**.
- Callers needing filtered counts, pages, or bulk writes express the filter in **Criteria** rather than a **Post-Processing Action**.
