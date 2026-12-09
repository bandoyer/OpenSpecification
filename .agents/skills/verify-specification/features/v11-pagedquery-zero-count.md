# v11 PagedQuery zero-count short-circuit

Since #180, both `PagedQuery.ToPagedResultAsync` overloads in `OpenSpecification.EntityFrameworkCore` short-circuit when the `COUNT` query returns `0`, returning `new PagedResult<TResult>([], pagination)` without executing the second page `SELECT` query. This eliminates a wasted database round-trip on empty searches/filters and prevents `READ COMMITTED` concurrent-insert races from returning `Pagination.TotalItems == 0` with `Items.Count > 0`, while preserving eager specification validation (0 SQL on invalid specifications on empty tables) and existing non-zero paging behavior.

## Sub-features

- `entity-zero-count`: `RepositoryBase<T>.PagedListAsync`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>.PagedListAsync`, and `DbSetExtensions.ToPagedListAsync` on an empty table or a zero-match entity specification (with `Include` and `OrderBy`) execute only 1 `COUNT` SQL command and return an empty `Items` list with `Page = 1, TotalPages = 1, TotalItems = 0, HasPrevious = false, HasNext = false`.
- `projection-zero-count`: `Select`, `SelectMany` (matching parent with 0 children), `Distinct` (scalar and positional record across EF Core 10 and EF Core 11), and `GroupBy`+`Having` (filtering out all groups on a non-empty table) execute only 1 `COUNT` SQL command across `RepositoryBase<T>`, `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, and `DbSetExtensions`.
- `concurrent-insert-consistency`: a row inserted between `COUNT` (returning `0`) and the page step under `READ COMMITTED` cannot produce `TotalItems == 0` with `Items.Count > 0` for either overload (`sql == 1`, `items == 0`).
- `nonzero-threshold-1`: a specification matching `1` row executes 2 SQL commands (`COUNT` + `SELECT`) and returns the matched item with `TotalItems = 1, Page = 1, TotalPages = 1`.
- `invalid-specs-empty-table`: invalid specifications (`DuplicateOrderChainException`, `SelectorNotFoundException`, `ConcurrentSelectorsException`, entity `OrderBy` + `Distinct`, `PostProcessingAction`, and separate `Skip` and `Take` rejections across repository, context-factory repository, and `DbSet` via typed `PagingRejectionEntryPoint` cases) still throw on empty tables with `0` SQL commands.
- `multi-tfm-and-packed`: `verify warnings` on `OpenSpecification.EntityFrameworkCore` (`net10.0` and `net11.0`) reports `0` warnings and `net10.0`/`net11.0` consumers build and pass.

## How to get to it (user POV)

- Call `await repository.PagedListAsync(spec, filter)` on `RepositoryBase<T>` or `ContextFactoryRepositoryBaseOfT<TEntity, TContext>`, or `await dbContext.Set<T>().ToPagedListAsync(spec, filter)` when no rows/groups/flattened elements match.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` containing #180, and `S` is `.agents/skills/verify-specification/pagedquery-zero-count`.

- **EF Core self-checking driver (`net11.0` and `net10.0`).** Replace an EF Core consumer's `.cs` files with `"$S"/efcore/PagedQueryZeroCountDriver.cs`, build (`warnings: 0` on `net11.0`, `build: exit 0` on both frameworks; see Gotchas for `net10.0` transitive NuGet advisories), and run:

  ```bash
  for fw in net10.0 net11.0; do
    C=$(verify efcore-consumer --framework "$fw" "$T" "$(basename "$T")-pagedquery-zero-count-$fw")
    verify replace-sources "$C" "$S"/efcore/PagedQueryZeroCountDriver.cs
    verify build "$C" 2>&1
    verify run "$C"
  done
  ```

  `PagedQueryZeroCountDriver.cs` asserts every check internally (including separate `Skip` and `Take` rejections across repository, context-factory repository, and `DbSet` via typed `PagingRejectionEntryPoint` cases) and exits `0` only when every check passes and prints `ALL CHECKS PASSED`.

- **Multi-TFM warnings and existing paging parity.** Check warnings on `OpenSpecification.EntityFrameworkCore` across `net10.0` and `net11.0`, and drive the `paged-results` EF Core driver ([Paged results](./paged-results.md)):

  ```bash
  .agents/skills/verify-specification/tests/warnings.sh
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"
  ```

  `verify warnings` reports 0 warnings across `net10.0` and `net11.0`.

## Gotchas

- `PagedQueryZeroCountDriver.cs` uses its own database (`VerifySpecificationPagedQueryZeroCountEFCore`) and drops it in `finally`.
- Standalone `net10.0` consumers restoring `Microsoft.EntityFrameworkCore.SqlServer 10.0.14` may emit transitive `NU1902`/`NU1903` advisories for `System.Security.Cryptography.Pkcs 9.0.11`; library builds (`verify warnings`) still report 0 warnings.
