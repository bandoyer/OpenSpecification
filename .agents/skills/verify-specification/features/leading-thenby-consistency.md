# Leading ThenBy consistency

Since #172 (v11 breaking behavior change), `ResultOrderHelper.Apply`, `GroupingStagePlan.Apply`, and `OrderEvaluator` throw the same actionable `ArgumentException` (`ParamName == "specification"`, naming the specification type, offending ordering clause, and asking for a leading `OrderBy` or `OrderByDescending` step) whenever an order sequence starts with `ThenBy` or `ThenByDescending` — across single-step and multi-step paths, EF Core (`IQueryable`, 0 SQL) and in-memory (`IEnumerable`, `Evaluate` and `EvaluatePaged`), and custom `ISpecification` implementations as well as explicit `ISpecification` re-implementations on `Specification<T>` / `Specification<T, TResult>` subclasses. `ResultOrderHelper.HasOrdering` and `GroupingStagePlan.HasOrdering` no longer mask `ThenBy`-only ordering sequences.

## Sub-features

- `custom-result-order-leading-thenby`: Custom `ISpecification<T, TResult>` with single `ThenBy`, single `ThenByDescending`, multi `[ThenBy, OrderBy]`, multi `[ThenBy, ThenByDescending]`, or `Distinct` + single `ThenBy` throws `ArgumentException` (`ParamName == "specification"`, naming spec type and `ResultOrderExpressions`) with 0 SQL across `RepositoryBase<T>.ListAsync`/`PagedListAsync`, `DbSetExtensions.ToListAsync`, `SpecificationEvaluator.Default.GetQuery`, `InMemorySpecificationEvaluator.Evaluate`/`EvaluatePaged`, and `InMemoryRepository<T>.ListAsync`.
- `reimpl-result-order-leading-thenby`: Explicit `ISpecification<T, TResult>.ResultOrderExpressions` re-implementations on `Specification<T, TResult>` subclasses (non-grouped single/multi and grouped) throw the same `ArgumentException` with 0 SQL.
- `has-ordering-conflicts-not-masked`: `ThenBy`-only `ResultOrderExpressions` combined with entity `OrderBy`, entity `Skip`, or group `OrderBy` throws `NotSupportedException` with 0 SQL across EF Core and in-memory `ListAsync`/`CountAsync`/`AnyAsync`.
- `order-evaluator-single-step`: `OrderEvaluator` single-step own-storage `ThenBy`/`ThenByDescending` throws `ArgumentException` (`ParamName == "specification"`, naming spec type and `OrderExpressions`) with 0 SQL.
- `group-stage-plan-leading-thenby`: `GroupingStagePlan.Apply` single-step and multi-step leading `ThenBy`/`ThenByDescending` throws `ArgumentException` (`ParamName == "specification"`, naming spec type and `group ordering`) with 0 SQL.
- `valid-ordering-control`: Valid entity, post-projection, and grouped `OrderBy` + `ThenBy` chains match identically across SQL Server and in-memory evaluation.

## How to get to it (user POV)

- Pass a custom `ISpecification<T, TResult>` or explicitly re-implemented `Specification<T, TResult>` whose `ResultOrderExpressions` starts with `ThenBy`/`ThenByDescending` (or an entity/group ordering chain starting with `ThenBy`/`ThenByDescending`) to EF Core repositories, `DbSet` extensions, `SpecificationEvaluator`, `OrderEvaluator`, `InMemorySpecificationEvaluator`, or `InMemoryRepository<T>`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #172 or later, and `S` is `.agents/skills/verify-specification/leading-thenby-consistency`.

- **EF Core SQL Server and In-Memory self-checking driver (`net11.0` and `net10.0`):**

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-leading-thenby-consistency")
  verify replace-sources "$C" "$S"/efcore/LeadingThenByConsistencyDriver.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `verify build` ends `build: exit 0` with `warnings: 0` on `net11.0` (on `net10.0`, only pre-existing transitive `NU1902`/`NU1903` advisories from `System.Security.Cryptography.Pkcs` 9.0.11 appear, with zero C#/OSPEC warnings). `verify run` exits `0` and prints `leading-thenby-consistency: ALL PASS`. Pass `--framework net10.0` to `verify efcore-consumer` for the EF Core 10 check.

- **Package consumer check (`net11.0` and `net10.0`):**

  ```bash
  verify pack "$T"
  C=$(verify efcore-consumer --package "$T" "$(basename "$T")-leading-thenby-consistency-pkg")
  verify replace-sources "$C" "$S"/efcore/LeadingThenByConsistencyDriver.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `verify build` ends `build: exit 0` with `warnings: 0` on `net11.0` (zero C#/OSPEC warnings on `net10.0`) and `verify run` prints `leading-thenby-consistency: ALL PASS`.

## Gotchas

- `LeadingThenByConsistencyDriver.cs` uses its own database (`VerifySpecificationLeadingThenBy`) and drops it in `finally`.
- When running inside a skillflow run, wrap `verify` commands with `SOURCES/skillflow/bin/sandbox`.
