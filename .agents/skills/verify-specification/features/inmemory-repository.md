# InMemoryRepository

Since #134, the core package's `OpenSpecification.Testing` namespace has `InMemoryRepository<T>`, an `IRepositoryBase<T>` and `IUnitOfWork` that holds its entities in a list and runs real specifications against them through `InMemorySpecificationEvaluator`. A developer passes it to a handler in a unit test in place of a repository mock, which never runs the handler's specifications. It follows EF Core's `RepositoryBase<T>`: criteria-only counts, `PagedListAsync` with its `PaginationSettings`, `PostProcessingAction` only in `ListAsync`, and, with `AutoSaveChanges = false`, writes that wait for `SaveChangesAsync`. `GetByIdAsync` finds entities by an `Id` or `<TypeName>Id` property, or by a `keySelector` passed to the constructor.

## Sub-features

Each ID is a label the driver prints.

- `parity-*`: the same specifications through EF Core's `RepositoryBase<T>` on SQL Server and through `InMemoryRepository<T>` seeded with the rows the database holds, printed as `ef=<result> mem=<result>`: entity `Where`/`Search`/`OrderBy`/`ThenBy`/`Skip`/`Take` lists, `Select`, `SelectMany`, `Distinct()` projections, `GroupBy` with `Having` and with post-group `Distinct()`, `.Select(...).OrderBy(...).ThenByDescending(...)`, a projection-level `PostProcessingAction` in `ListAsync`, `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, entity and projection `CountAsync`/`AnyAsync` on a specification with `Skip`/`Take`, entity and projection `PagedListAsync` first and last pages, and entity and projected `AsAsyncEnumerable`. The run ends `parity: <n>/<n> equal`.
- `uow-*`: with `AutoSaveChanges = false`, `AddAsync` returns the entity, `UpdateAsync`/`DeleteAsync` return 0, and queries show the seeded state until `SaveChangesAsync`, which returns 3; with the default `UpdateAsync`/`DeleteAsync` return 1 and every write shows at once; `ExecuteDeleteAsync` deletes at once either way.
- `key-*`: `GetByIdAsync` by `Id`, by `<TypeName>Id`, by a `keySelector`, a missing id, and a type with no key (`InvalidOperationException` naming `keySelector`).
- `failure-*`: each prints its exception and message, then the unchanged count of 7: `PostProcessingAction` on every non-list path (`NotSupportedException` naming `PostProcessedCountries` for the entity specification), `SingleOrDefaultAsync` with two matches, `PagedListAsync` with `Take`, `UpdateAsync`/`DeleteAsync` of an entity never added, a null specification, and an upcast projection specification to `ExecuteDeleteAsync`.
- `docs-example`: the handler example on `docs/usage/test-handlers-with-inmemoryrepository.md`, copied as written into a consumer that references only the core package.

## How to get to it (user POV)

- Add `using OpenSpecification.Testing;` and construct `new InMemoryRepository<Order>(seed)`, optionally with `keySelector:`, `evaluator:`, `{ AutoSaveChanges = false }` or `{ PaginationSettings = ... }`.
- Pass it where a handler takes `IReadRepositoryBase<T>`, `IRepositoryBase<T>` or `IUnitOfWork`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #134 or later, and `S` is `.agents/skills/verify-specification/inmemory-repository`.

Recipes:

- **Self-checking EF Core driver.** Replace a consumer's `.cs` files with `"$S"/efcore/*.cs`, then build and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-inmemory-repository")
  verify replace-sources "$C" "$S"/efcore/*.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `verify build` ends `build: exit 0` with `warnings: 0`. `verify run` prints a `parity-*` line per query whose `ef=` and `mem=` agree and aren't empty, `PASS` on every other line, then `parity: 25/25 equal` and `inmemory-repository: ALL PASS`, and exits 0.

- **Docs example.** Copy the page's example into a consumer that references the core project alone, then build and run it; then remove its `using` and build again:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-inmemory-repository-docs")
  "$S"/docs-example.sh "$T" "$C"
  sed -i -e '/Microsoft\.EntityFrameworkCore\.SqlServer/d' -e 's|OpenSpecification\.EntityFrameworkCore/OpenSpecification\.EntityFrameworkCore\.csproj|OpenSpecification/OpenSpecification.csproj|' "$C/Consumer.csproj"
  verify build "$C" 2>&1
  verify run "$C"
  sed -i '/^using OpenSpecification.Testing;$/d' "$C/Program.cs"
  verify build "$C" 2>&1
  ```

  The first build ends `build: exit 0` with `warnings: 0`; the run prints the page's stated output, `marked 1`, `unpaid 1` and `order 1 paid True`. The second build ends `build: exit 1` with `error CS0246` naming `InMemoryRepository<>`.

## Gotchas

- Remove the template's `.cs` files before copying the driver, so there is only one top-level statements file (avoids `CS8802`).
- The driver's names are lower case: SQL Server's default collation ignores case and in-memory comparisons don't, so mixed-case names could order differently and that would be a real, documented difference, not a parity bug.
- The in-memory repository is seeded from `AsNoTracking().Include(c => c.Cities)`, so `SelectMany` over `Cities` sees the same rows; without the `Include` the in-memory `Cities` lists are empty.
- `verify run` takes the shared lock itself; don't wrap it in `flock`.
