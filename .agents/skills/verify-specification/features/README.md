# Specification verification map

This folder lists what `verify` drives in the Specification library, one file per feature. Read this index first, then use the feature's file as the recipe.

## Baseline preconditions

- `verify doctor` passes.
- Each commit under test has a tree from `verify tree <commit>`, and each tree has a consumer from `verify efcore-consumer`.
- SQL Server is the spec-sql container from CONTRIBUTING.md, or the server `SPECIFICATION_TEST_SQL_SERVER` names.

## Driving conventions

- Drive a commit through its tree. The working copy's uncommitted edits never reach a tree.
- Compare a branch with `git merge-base origin/HEAD HEAD`, since `main` moves while a branch waits.
- Run the consumer through `verify run`, which holds the shared lock the test suite also takes.

## Proof and skip reporting

- A proof names the tree's commit and the command, and keeps the command's whole output.
- A comparison shows that both outputs hold rows before it calls them equal.
- Report a recipe you couldn't drive with its command and what stopped it. A different recipe can't stand in for it.

## Feature entry contract

Each feature file starts with an H1 title and a paragraph on what a developer using the library sees. Four H2s follow, in this order: `Sub-features`, `How to get to it (user POV)`, `Driving it with verify`, and `Gotchas`.

## Features

- [DbSet read extensions](./dbset-read-extensions.md): `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `CountAsync`, `AnyAsync`, `AsAsyncEnumerable`, and the projection overloads on an EF Core `DbSet`, and where a `default` or `null` argument binds.
- [EF Core context-factory repository](./efcore-context-factory-repository.md): `AsAsyncEnumerable`, `SingleOrDefaultAsync` and `FirstOrDefaultAsync` through `ContextFactoryRepositoryBaseOfT`, and whether each context its factory made is disposed, whether the caller reads every row, stops early, or never starts, and whether two matches throw.
- [Projected AsAsyncEnumerable](./projected-async-enumerable.md): streaming a projection specification with `AsAsyncEnumerable` through both EF Core repository bases and a `DbSet`, with a `break`, a cancel, a `PostProcessingAction`, a missing `Select` and a `null`, and which overload a call binds to before and after #16.
- [Packages](./packages.md): the packages `verify pack` writes (`OpenSpecification` and `OpenSpecification.EntityFrameworkCore`) and their metadata, a 9.x project moved to OpenSpecification by CHANGELOG.md's migration steps, and an app that loads Ardalis.Specification 9.3.1 and OpenSpecification side by side.
- [Target frameworks](./target-frameworks.md): the frameworks each package builds for (`net10.0` and `net11.0`), the EF Core version behind each of the EF Core provider's builds (10.0.x and 11.0.x), projects on `net10.0` and `net11.0` that reference the feed's packages, and `NU1202` refusal on unsupported `net9.0`.
- [NuGet audit](./nuget-audit.md): the NU1901 to NU1904 advisories each library, test, benchmark and sample project builds with, per project.
- [Query builder](./query-builder.md): reading `Query` through the specification classes and through `ISpecification<T>`, a specification class that implements `ISpecification<T>` without it, and the XML docs of the classes' `Query`.
- [Paged results](./paged-results.md): `PagedListAsync` and `ToPagedListAsync` in EF Core since #59 and `EvaluatePaged` for in-memory evaluation since #70, through each repository base, `DbSet`, `Specification`, and `InMemorySpecificationEvaluator`, with projections, `Distinct`, `GroupBy`, clamped filters, settings, single-pass enumeration, ignored `PostProcessingAction`, the SQL each call sends, the calls it refuses, a JSON round trip, and a consumer's own `Pagination` beside the library's namespace.
- [Sample App3](./sample-app3.md): App3's `GET /customers` page and pagination JSON, and which paging classes App3 defines itself.
- [Optional SaveChangesAsync (AutoSaveChanges)](./auto-save-changes.md): default and deferred writes across all seven EF Core `RepositoryBase<T>` write methods, multi-repository Unit of Work commit, `DbUpdateException` rollback, uncommitted dispose, and source compatibility.
- [Builder chain isolation](./builder-chains.md): interleaved `Include`/`OrderBy` chains and cross-thread continuations in EF Core.
- [Distinct specifications](./distinct.md): entity and `Select`/`SelectMany` projection `Distinct()` across In-Memory and EF Core, `OrderBy` conflicts, upcast criteria-only counting, `WithProjectionOf` propagation, and EF Core distinct projection paging (including positional records).
- [Grouped projections (GroupBy)](./groupby.md): `GroupBy().Select()` and 2-argument `GroupBy(keySelector, resultSelector)` grouped projections, `Having` filtering, strongly typed post-group `OrderBy`/`ThenBy` ordering, group `Skip`/`Take`, post-group `Distinct()`, and grouped `PagedListAsync`/`ToPagedListAsync` across In-Memory and EF Core, compile-time builder isolation, per-builder chain discarding, `PostProcessingAction`, builder/evaluator conflict validation, `WithProjectionOf` cloning, custom evaluator inheritance, and upcast criteria-only queries.
- [Staged projection builders and post-projection ordering](./post-projection-ordering.md): v11 `IProjectedSpecificationBuilder<T, TResult>` / `IOrderedProjectedSpecificationBuilder<T, TResult>` returned by `Select` and `SelectMany` (natural LINQ-order `.Distinct()`, `.OrderBy`/`.ThenBy`, `.Skip`/`.Take`, `.PostProcessingAction`), removal of legacy `OrderByResult`/`ThenByResult`/`IOrderedResultSpecificationBuilder<T, TResult>`, pre-projection `Distinct`/`PostProcessingAction` compatibility, post-select `OrderBy`/`ThenBy` on `IGroupedResultSpecificationBuilder<T, TResult>` across In-Memory and EF Core, identity projections preserving `Include`/`IncludeString` and `WithProjectionOf`, deterministic SQL ordering and `Skip`/`Take`, EF Core `PagedListAsync`/`ToPagedListAsync` on ordered `Distinct()`, `SelectMany`, and `GroupBy` projections, compile-time builder isolation and stripping, atomic null guards, chain discarding, and conflict fail-fast.
- [Named query filters](./named-query-filters.md): `IgnoreQueryFilters(params string[])` and `IgnoreQueryFilters(bool, params string[])` via `IIgnoredQueryFiltersSpecification` on EF Core 10 and 11 across repositories, `DbSet` extensions, paging, projections, `Clone`/`WithProjectionOf`, precedence, validation, and In-Memory no-ops.
- [EF Core bulk operations](./efcore-bulk-operations.md): `ExecuteDeleteAsync` and `ExecuteUpdateAsync` (`Action<UpdateSettersBuilder<T>>`) on `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, and `DbSetExtensions`, entity-only specification evaluation (`Where`, `Search`, `OrderBy` + `Skip`/`Take`, `IgnoreQueryFilters`, `TagWith`, ignored `PostProcessingAction`, required-navigation `Include` join behavior), projection rejection (`NotSupportedException` for `ISpecification<T, TResult>`) and cross-entity acceptance, `AutoSaveChanges` bypass and transaction rollback, `ApplySpecification` overrides, eager null guards, `DbSetExtensions.ExecuteDeleteAsync(default)` `CS8625` probe, `IRepositoryBase<T>` compatibility, and `net10.0`/`net11.0` warnings and packed consumers.
- [v11 caching, SingleResultSpecification, and IsChainDiscarded removals](./v11-cache-singleresult-removals.md): compile-failure and reflection checks for removed caching, `SingleResultSpecification`/`ISingleResultSpecification`, and `Specification<T>.IsChainDiscarded` APIs, `SingleOrDefaultAsync` accepting `ISpecification<T>`/`ISpecification<T, TResult>` directly across repositories and `DbSetExtensions` (including `CS8625` null/default probes and context disposal), and custom `ISpecification<T>` without cache properties.
- [Evaluation stages](./evaluation-stages.md): `SpecificationEvaluationStage` (`Full`, `CriteriaOnly`, `ProjectionInput`) on `ISpecificationEvaluator.GetQuery<T>`, `SpecificationEvaluator.GetQuery<T>`, `RepositoryBase<T>.ApplySpecification`, and `ContextFactoryRepositoryBaseOfT.ApplySpecification`, `AppliesTo(SpecificationEvaluationStage)` on `IEvaluator` and `IInMemoryEvaluator`, removal of `[ThreadStatic]` projection-input shims, built-in stage participation matrix, custom EF Core and In-Memory evaluators, re-entrant `GetQuery` and `ApplySpecification` overrides, invalid-stage `ArgumentOutOfRangeException` with 0 SQL, and compile-failure checks for removed v10 APIs.
- [AOT-safe generic IncludeEvaluator](./aot-include-evaluator.md): generic `IncludeExpressionInfo<T>` and static factories (`Include`, `ThenInclude`, `ThenIncludeAfterEnumerable`) on `ISpecification<T>.IncludeExpressions`, zero-reflection/zero-codegen `IncludeEvaluator`, AOT/trim analyzer cleanliness on include files, SQL Server query and hydration parity across reference/collection/filtered/inheritance/mixed-string/projection/cloned includes, conditional `IsChainDiscarded` chains, null and orphan/mismatched `ThenInclude` failure paths, and removed non-generic API compile failures.

Of the EF Core provider, the map covers only the context-factory repository's `AsAsyncEnumerable`, `SingleOrDefaultAsync` and `FirstOrDefaultAsync`, both repository bases' projected `AsAsyncEnumerable` and `PagedListAsync`, and the `DbSet` extensions. It doesn't cover the rest of that provider, the core library's in-memory evaluation, or the sample apps other than App3's customers page yet. A run that changes one adds its file here.
