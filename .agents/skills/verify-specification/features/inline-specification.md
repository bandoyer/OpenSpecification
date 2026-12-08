# Inline specifications

Since #133, the core package has `Specification.For<T>(Action<ISpecificationBuilder<T>> configure)` and `Specification.For<T, TResult>(Action<ISpecificationBuilder<T, TResult>> configure)`. Each creates a plain `Specification<T>` / `Specification<T, TResult>`, passes its `Query` builder to `configure` once, and returns it, so a query used in one place needs no subclass. A null `configure` throws `ArgumentNullException`, and anything `configure` throws reaches the caller.

## Sub-features

Each ID is a label the driver prints.

- `pair-*`: each query runs with a named subclass and with the same query built by `Specification.For`, printed as `named=<result> inline=<result>`: through `RepositoryBase<T>` (`ListAsync` with `Where`/`Include`/`OrderBy`/`ThenByDescending`/`Skip`/`Take`, `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `CountAsync`, `AnyAsync`, entity and projection `PagedListAsync`, projection `ListAsync` with `.Select(...).OrderByDescending(...)`, `GroupBy(...).Select(...)`, `AsAsyncEnumerable`), `ContextFactoryRepositoryBaseOfT` (`ListAsync`, `FirstOrDefaultAsync`), the `DbSet` extensions (`ToListAsync`, `WithSpecification`), `InMemoryRepository<T>` seeded with the database's rows (`ListAsync`, `SingleOrDefaultAsync`, `PagedListAsync`), and `Evaluate`/`EvaluatePaged` on those rows. The run ends `inline: <n>/<n> equal`; a pair counts only when its results are equal and not empty (`null`, `[]` and an empty page don't count).
- `failure-*`: `Specification.For<Country>(null!)` and `Specification.For<Country, string>(null!)` (`ArgumentNullException`, `ParamName` `configure`); a `configure` calling `.Skip(1).Skip(2)` (`DuplicateSkipException`); an inline projection without `Select` passed to `ListAsync` (both named and inline throw `SelectorNotFoundException` naming their respective specification types); an inline `PostProcessingAction` passed to `CountAsync` (`NotSupportedException` naming `Specification<Country>`, 0 SQL commands, after a plain `CountAsync` shows the counter counts 1).
- `inline-for-null`, `inline-for-projection-null`: probes; passing `null` to either overload warns CS8625 under nullable.
- `docs-example`: the in-memory example on `docs/usage/create-specifications.md`, built and run as written.

## How to get to it (user POV)

- `var spec = Specification.For<Order>(q => q.Where(x => x.Total > 100).OrderBy(x => x.Id));`, or `Specification.For<Order, OrderDto>(q => q.Where(...).Select(...))` for a projection.
- Pass it wherever a named specification goes.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #133 or later, and `S` is `.agents/skills/verify-specification/inline-specification`.

Recipes:

- **Self-checking EF Core driver.** Replace a consumer's `.cs` files with the driver and its probes, then build and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-inline-specification")
  verify replace-sources "$C" "$S"/efcore/*.cs "$S"/probes/*.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `verify build` ends `build: exit 0` with `warnings: 2`, both CS8625 in `InlineProbes.cs`, and two `probe` lines that got CS8625. `verify run` prints a `pair-*` line per query whose `named=` and `inline=` agree and aren't empty, `PASS` on every `failure-*` line, then `inline: 20/20 equal` and `inline-specification: ALL PASS`, and exits 0.

- **Docs example.** Copy the page's in-memory example into a consumer, then build and run it:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-inline-docs")
  "$S"/docs-example.sh "$T" "$C"
  verify build "$C" 2>&1
  verify run "$C"
  ```

  The build ends `build: exit 0` with `warnings: 0`; the run prints the page's stated output, `Ann, Cid`.

## Gotchas

- `docs-example.sh` takes the page's fourth `csharp` block and the `public record Customer(...)` its prose declares; moving the example or the record breaks it, and it says so. It hands the file to `verify replace-sources`, which refuses any folder but a consumer `bin/verify` made.
