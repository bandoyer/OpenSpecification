# Explicit ISpecification<T> re-implementations and single-pass ordering ownership

Since #171, all built-in evaluators (`OrderEvaluator`, `WhereEvaluator`, `SearchEvaluator`, `SearchMemoryEvaluator`, `IncludeEvaluator`, `IncludeStringEvaluator`, `QueryTagEvaluator`), validators (`WhereValidator`, `SearchValidator`), `ResultOrderHelper.HasEntityOrdering`, and `Specification<T>.Describe()` / `Specification<T, TResult>.Describe()` honor explicit `ISpecification<T>` and `ISpecification<T, TResult>` re-implementations on `Specification<T>` subclasses across empty, single-item, and multi-item builder states while keeping normal `Specification<T>` instances on the zero-allocation `OneOrMany` fast path. Every evaluation and paged query (`ListAsync`, `PagedListAsync`, `ToPagedListAsync`, `Evaluate`, `EvaluatePaged`) enumerates single-pass `OrderExpressions` and `ResultOrderExpressions` at most once.

## Sub-features

- `order-evaluator-reimpl`: `OrderEvaluator` (`GetQuery` and `Evaluate`) honors explicit `ISpecification<T>.OrderExpressions` across empty-builder, 1-item replacement, 2-item replacement, clear-to-empty, leading `ThenBy` (`ArgumentException`, 0 SQL), and duplicate primary `OrderBy` (`DuplicateOrderChainException`, 0 SQL).
- `has-entity-ordering-reimpl`: `ResultOrderHelper.HasEntityOrdering` rejects explicit `ISpecification<T>.OrderExpressions` combined with `Distinct()`, post-projection `OrderBy`, or `GroupBy` (`NotSupportedException`, 0 SQL) and permits `Distinct()` when an explicit re-implementation clears builder ordering to `[]`.
- `where-search-reimpl`: `WhereEvaluator`, `WhereValidator`, `SearchEvaluator`, `SearchMemoryEvaluator`, and `SearchValidator` honor explicit `ISpecification<T>.WhereExpressions` and `SearchCriterias` across empty, single, multi, and clear-to-empty states on SQL Server and in memory.
- `include-tag-reimpl`: `IncludeEvaluator` (including `ThenIncludeAfterEnumerable`), `IncludeStringEvaluator`, and `QueryTagEvaluator` honor explicit `ISpecification<T>.IncludeExpressions`, `IncludeStrings`, and `QueryTags` on SQL Server (verified by hydrated navigation graphs and intercepted SQL comments).
- `describe-reimpl`: `Specification<T>.Describe()` and `Specification<T, TResult>.Describe()` reflect explicitly re-implemented members and tolerate `null!` explicit collection re-implementations without throwing.
- `single-pass-ordering-ownership`: Strict single-pass `OrderExpressions` and `ResultOrderExpressions` (custom `ISpecification<T, TResult>` and explicitly re-implemented `Specification<T, TResult>` subclasses) are enumerated at most once per evaluation across `RepositoryBase<T>.ListAsync`, `RepositoryBase<T>.PagedListAsync`, `ContextFactoryRepositoryBaseOfT.PagedListAsync`, `DbSetExtensions.ToPagedListAsync`, `InMemorySpecificationEvaluator.Evaluate`, and `InMemorySpecificationEvaluator.EvaluatePaged` (including `Distinct`, `Skip(0)`, post-projection ordering, and `GroupBy`).
- `normal-fast-path-control`: Exact built-in `Specification.For<T>` queries, validators, and `Describe()` remain intact on SQL Server and in memory.

## How to get to it (user POV)

- Derive from `Specification<T>` or `Specification<T, TResult>` and explicitly re-implement any `ISpecification<T>` / `ISpecification<T, TResult>` member, or pass a custom/re-implemented single-pass `OrderExpressions` / `ResultOrderExpressions` sequence to EF Core repositories, `DbSet` extensions, `InMemorySpecificationEvaluator`, validators, or `Describe()`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #171 or later, and `S` is `.agents/skills/verify-specification/reimplemented-ispecification-members`.

- **EF Core SQL Server and In-Memory self-checking driver (`net11.0` and `net10.0`):**

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-reimplemented-ispecification-members")
  verify replace-sources "$C" "$S"/efcore/ReimplementedISpecificationMembersDriver.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `verify build` ends `build: exit 0` with `warnings: 0` on `net11.0` (on `net10.0`, only pre-existing transitive `NU1902`/`NU1903` advisories from `System.Security.Cryptography.Pkcs` 9.0.11 appear, with zero C#/OSPEC warnings). `verify run` exits `0` and prints `reimplemented-ispecification-members: ALL PASS`. Pass `--framework net10.0` to `verify efcore-consumer` for the EF Core 10 check.

- **Package consumer check (`net11.0` and `net10.0`):**

  ```bash
  verify pack "$T"
  C=$(verify efcore-consumer --package "$T" "$(basename "$T")-reimplemented-ispecification-members-pkg")
  verify replace-sources "$C" "$S"/efcore/ReimplementedISpecificationMembersDriver.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `verify build` ends `build: exit 0` with `warnings: 0` on `net11.0` (zero C#/OSPEC warnings on `net10.0`) and `verify run` prints `reimplemented-ispecification-members: ALL PASS`.

## Gotchas

- `ReimplementedISpecificationMembersDriver.cs` uses its own database (`VerifySpecificationReimplementedMembers`) and drops it in `finally`.
- When running inside a skillflow run, wrap `verify` commands with `SOURCES/skillflow/bin/sandbox`.
