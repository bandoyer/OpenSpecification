# Specification verification map

This folder lists what `verify` drives in the Specification library, one file per feature. Read this index first, then use the feature's file as the recipe.

## Baseline preconditions

- `verify doctor` passes.
- Each commit under test has a tree from `verify tree <commit>`, and each tree has a consumer from `verify consumer`, or from `verify efcore-consumer` for an EF Core feature.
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

- [EF6 nullable annotations](./ef6-nullable-annotations.md): the warnings a nullable-enabled caller gets from the EF6 provider's public members, and the warnings the provider and its test project build with.
- [EF6 ordering](./ef6-ordering.md): ordering a query through the EF6 provider, a spec with two order chains, and the `OrderEvaluator`'s in-memory `Evaluate`.
- [EF6 repository queries](./ef6-repository-queries.md): querying SQL Server through the EF6 provider's `RepositoryBase<T>` and `DbSet` extensions.
- [DbSet read extensions](./dbset-read-extensions.md): `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `CountAsync`, `AnyAsync` and the projection overloads on a `DbSet`, in both providers, EF Core's `AsAsyncEnumerable`, and where a `default` or `null` argument binds.
- [EF6 include chains](./ef6-include-chains.md): two `Include` and `ThenInclude` chains in one specification, as a repository loads them.
- [EF6 include strings](./ef6-include-strings.md): navigations loaded by include strings, the SQL EF6 builds for them, and a custom evaluator list holding one include evaluator.
- [EF Core context-factory repository](./efcore-context-factory-repository.md): `AsAsyncEnumerable`, `SingleOrDefaultAsync` and `FirstOrDefaultAsync` through `ContextFactoryRepositoryBaseOfT`, and whether each context its factory made is disposed, whether the caller reads every row, stops early, or never starts, and whether two matches throw.
- [Projected AsAsyncEnumerable](./projected-async-enumerable.md): streaming a projection specification with `AsAsyncEnumerable` through both EF Core repository bases and a `DbSet`, with a `break`, a cancel, a `PostProcessingAction`, a missing `Select` and a `null`, which overload a call binds to before and after #16, and EF6's `NotImplementedException`.
- [Packages](./packages.md): the packages `verify pack` writes and their metadata, a 9.x project moved to OpenSpecification by CHANGELOG.md's migration steps, and an app that loads Ardalis.Specification 9.3.1 and OpenSpecification side by side.
- [Target frameworks](./target-frameworks.md): the frameworks each package builds for, the EF Core version behind each of the EF Core provider's builds, and a project on net10.0, net9.0 or net8.0 that references the feed's provider packages.
- [NuGet audit](./nuget-audit.md): the NU1901 to NU1904 advisories each test, benchmark and sample project builds with, per project.
- [Query builder](./query-builder.md): reading `Query` through the specification classes and through `ISpecification<T>`, a specification class that implements `ISpecification<T>` without it, and the XML docs of the classes' `Query`.
- [Paged results](./paged-results.md): `PagedListAsync` and `ToPagedListAsync` in both providers since #59 and `EvaluatePaged` for in-memory evaluation since #70, through each repository base, `DbSet`, `Specification`, and `InMemorySpecificationEvaluator`, with projections, `Distinct`, `GroupBy`, clamped filters, settings, single-pass enumeration, ignored `PostProcessingAction`, the SQL each provider call sends, the calls it refuses, a JSON round trip, and a consumer's own `Pagination` beside the library's namespace.
- [Sample App3](./sample-app3.md): App3's `GET /customers` page and pagination JSON, and which paging classes App3 defines itself.
- [Optional SaveChangesAsync (AutoSaveChanges)](./auto-save-changes.md): default and deferred writes across all seven `RepositoryBase<T>` write methods in both providers, multi-repository Unit of Work commit, `DbUpdateException` rollback, uncommitted dispose, and source compatibility.
- [Builder chain isolation](./builder-chains.md): interleaved `Include`/`OrderBy`/`EnableCache` chains, cross-thread continuations, and `Specification<T>.IsChainDiscarded` 10.x compatibility in both providers.
- [Distinct specifications](./distinct.md): entity and `Select`/`SelectMany` projection `Distinct()` across In-Memory, EF Core, and EF6, `OrderBy` conflicts, upcast criteria-only counting, `WithProjectionOf` propagation, EF Core distinct projection paging, and EF6 up-front unordered paging refusal.
- [Grouped projections (GroupBy)](./groupby.md): `GroupBy().Select()` and 2-argument `GroupBy(keySelector, resultSelector)` grouped projections, `Having` filtering, strongly typed post-group `OrderBy`/`ThenBy` ordering, group `Skip`/`Take`, post-group `Distinct()`, and grouped `PagedListAsync`/`ToPagedListAsync` across In-Memory, EF Core, and EF6, compile-time builder isolation, per-builder chain discarding, `PostProcessingAction` and caching, builder/evaluator conflict validation, `WithProjectionOf` cloning, custom evaluator inheritance, and upcast criteria-only queries.
- [Post-projection ordering](./post-projection-ordering.md): `OrderByResult`/`ThenByResult` on `ISpecificationBuilder<T, TResult>` (`Select` and `SelectMany`, with and without `Distinct()`) and post-select `OrderBy`/`ThenBy` on `IGroupedResultSpecificationBuilder<T, TResult>` across In-Memory, EF Core, and EF6, identity projections preserving `Include`/`IncludeString` and `WithProjectionOf`, deterministic SQL ordering and `Skip`/`Take`, EF Core and EF6 `PagedListAsync`/`ToPagedListAsync` on ordered `Distinct()`, `SelectMany`, and `GroupBy` projections, compile-time builder isolation and stripping, chain discarding, conflict fail-fast, and EF6 unordered paging guards.
- [Named query filters](./named-query-filters.md): `IgnoreQueryFilters(params string[])` and `IgnoreQueryFilters(bool, params string[])` via `IIgnoredQueryFiltersSpecification` on EF Core 10 across repositories, `DbSet` extensions, paging, projections, `Clone`/`WithProjectionOf`, precedence, validation, `net9.0` runtime `NotSupportedException` / `net8.0` build, and EF6/In-Memory no-ops.
- [EF Core bulk operations](./efcore-bulk-operations.md): `ExecuteDeleteAsync` and `ExecuteUpdateAsync` on `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, and `DbSetExtensions`, entity-only specification evaluation (`Where`, `Search`, `OrderBy` + `Skip`/`Take`, `IgnoreQueryFilters`, `TagWith`, ignored `PostProcessingAction`, required-navigation `Include` join behavior), projection rejection (`NotSupportedException` for `ISpecification<T, TResult>`) and cross-entity acceptance, `AutoSaveChanges` bypass and transaction rollback, `ApplySpecification` overrides, eager null guards, `DbSetExtensions.ExecuteDeleteAsync(default)` `CS8625` probe, `IRepositoryBase<T>` compatibility, and `net8.0`/`net9.0` (`SetPropertyCalls<T>`) vs `net10.0` (`UpdateSettersBuilder<T>`) consumers.

Of the EF Core provider, the map covers only the context-factory repository's `AsAsyncEnumerable`, `SingleOrDefaultAsync` and `FirstOrDefaultAsync`, both repository bases' projected `AsAsyncEnumerable` and `PagedListAsync`, and the `DbSet` extensions. It doesn't cover the rest of that provider, the core library's in-memory evaluation, or the sample apps other than App3's customers page yet. A run that changes one adds its file here.
