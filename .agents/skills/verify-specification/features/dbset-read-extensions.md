# DbSet read extensions

A developer reads through a specification straight from an EF Core `DbSet`, without a repository: `FirstOrDefaultAsync`, `SingleOrDefaultAsync`, `CountAsync`, `AnyAsync`, `AsAsyncEnumerable`, and the projection overloads of the first two and of `ToListAsync` and `ToEnumerableAsync`. #11 added them. Each applies the specification as the repository's method of the same name does. A `default` or `null` passed as the only argument binds to the specification overload, which throws `ArgumentNullException`.

## Sub-features

Each ID is a label the EF Core consumer prints as `efcore-dbset-<ID>`. The consumer seeds a shop of its own and runs the specifications in `consumer-shared/DbSetReads.cs`.

- `first`, `first-missing`, `first-projected`, `first-projected-missing`: `FirstOrDefaultAsync`, with and without a projection, for a row that exists and for one that doesn't.
- `single`, `single-missing`, `single-two-matches`, `single-projected`, `single-projected-missing`: `SingleOrDefaultAsync` with a single-result specification, the same way, and a specification two rows match.
- `count-ignores-paging`, `any-match`, `any-missing`, `any-ignores-paging`: `CountAsync` and `AnyAsync`, which evaluate the criteria only, so `Skip` and `Take` change nothing.
- `to-list-projected`, `to-list-projected-post-processing`, `to-enumerable-projected`, `to-list-no-selector`: `ToListAsync` and `ToEnumerableAsync` given a projection specification, with and without a `PostProcessingAction`, and given a `Specification<Store, string>` with no `Select`.
- `first-default`, `first-null`: `FirstOrDefaultAsync(default)` and `FirstOrDefaultAsync(null)`, printed as the exception and the parameter it names. The probes of the same names show the warning a nullable-enabled caller gets.
- `as-async-enumerable`: `AsAsyncEnumerable` read with `await foreach`.
- `to-list`, `to-enumerable`: `ToListAsync` and `ToEnumerableAsync` entity overloads.

## How to get to it (user POV)

- Import `OpenSpecification.EntityFrameworkCore` beside `Microsoft.EntityFrameworkCore`, and call the methods on a context's `DbSet` with a specification.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `E` is a consumer from `verify efcore-consumer`, made from a tree that has #11's methods. The command looks for `FirstOrDefaultAsync` in `DbSetExtensions.cs` in the tree. When it finds it, the consumer's `DBSET_READS` lines build.

- **Run.** Run `verify run "$E"`. It exits 0. The `efcore-dbset-*` lines follow [EF Core context-factory repository](./efcore-context-factory-repository.md)'s sixteen lines:

  ```
  efcore-dbset-to-list: Globex Oslo
  efcore-dbset-to-enumerable: Acme Durres
  efcore-dbset-first: Globex
  efcore-dbset-first-missing: <null>
  efcore-dbset-first-projected: Norway
  efcore-dbset-first-projected-missing: <null>
  efcore-dbset-single: Initech
  efcore-dbset-single-missing: <null>
  efcore-dbset-single-two-matches: InvalidOperationException
  efcore-dbset-single-projected: Albania
  efcore-dbset-single-projected-missing: <null>
  efcore-dbset-count-ignores-paging: 4
  efcore-dbset-any-match: True
  efcore-dbset-any-missing: False
  efcore-dbset-any-ignores-paging: True
  efcore-dbset-to-list-projected: Bergen, Oslo
  efcore-dbset-to-list-projected-post-processing: Oslo, Bergen
  efcore-dbset-to-enumerable-projected: Bergen, Oslo
  efcore-dbset-to-list-no-selector: SelectorNotFoundException
  efcore-dbset-first-default: ArgumentNullException (specification)
  efcore-dbset-first-null: ArgumentNullException (specification)
  efcore-dbset-as-async-enumerable: Acme Durres, Acme Tirana
  ```

- **Probes.** Run `tests/probes.sh`. It builds the EF Core consumer from HEAD and from main before #11, at 9fb6d84, first with LF probe files and then with CRLF ones, and exits 0. The EF Core consumer from 9fb6d84 has no probe file. Its `efcore-consumer with:` lines show `efcore-dbset-first-default` and `efcore-dbset-first-null` each getting CS8625. Its `ok:` lines say the build without the extensions printed no DbSet probe, and that CRLF changed no probe line.

## Gotchas

- A consumer from a tree before #11 builds without the `DBSET_READS` lines, and without the template's `with-dbset-reads/` probe file, so its build prints none of these probes and its run prints only `efcore-dbset-to-list` and `efcore-dbset-to-enumerable`.
- The EF Core consumer seeds its shop in `Shop.cs`, beside its countries, and runs the specifications in `consumer-shared/DbSetReads.cs`.
- In EF Core, a `null` warns CS8625 whichever overload takes it, since EF Core's predicate parameter isn't nullable either. The `first-null` line's parameter tells them apart: `specification` is #11's overload, and `predicate` would be EF's. A `default` warns only when the specification overload takes it.
- `Shop.cs` passes `default!` and `null!`, so their warnings stay on the probe lines. The `!` changes no binding.
