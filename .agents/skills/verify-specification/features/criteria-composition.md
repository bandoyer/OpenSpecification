# Criteria composition

Since #15, the core package has `Query.ApplyCriteria(ISpecification<T> specification)` and `Query.ApplyCriteria(specification, bool condition)` on `ISpecificationBuilder<T>` and `ISpecificationBuilder<T, TResult>`. It copies the other specification's `Where` and `Search` criteria into the one being built, and nothing else: its ordering, paging, includes, tracking flags, `Distinct`, selector and `PostProcessingAction` stay behind. Its search groups get new numbers above `1` and above every group the target already has, so they stay ANDed with the target's own searches. A null specification throws `ArgumentNullException`.

## Sub-features

Each ID is a label the driver prints.

- `compose-*`: `ActiveAdultsIn(city)` (`ApplyCriteria(new ActiveAdults()).Where(City == city)`) through `RepositoryBase<T>` in one SQL command whose text holds all three predicates, `InMemoryRepository<T>` seeded with the database's rows, `Evaluate` and `IsSatisfiedBy`; a projected named spec, an inline `Specification.For` entity and projected spec, `EvaluatePaged`, `WithProjectionOf`, and criteria taken from a projected inline spec.
- `search-*`: `NameOrEmailLike` (two group-1 searches) applied to a spec that then searches `City` in the default group; the group numbers, and (Name OR Email) AND City through EF Core, in memory and `Evaluate`.
- `ignore-*`: a source spec with `Include`, `OrderByDescending`, `Skip`, `Take`, `AsNoTracking`, `Distinct` and `PostProcessingAction`; the composed spec has none of them and returns every matching row, `CountAsync` included.
- `failure-*`: `condition: false`; a null specification on either builder (`ArgumentNullException`, `ParamName` `specification`, 0 SQL); the source spec unchanged after the target adds its own `Where` and `Search`.

## How to get to it (user POV)

- In a specification's constructor, `Query.ApplyCriteria(new ActiveCustomers()).Where(c => c.City == city);`, or `Specification.For<Customer>(q => q.ApplyCriteria(new ActiveCustomers()))`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #15 or later, and `S` is `.agents/skills/verify-specification/criteria-composition`.

Recipe:

```bash
C=$(verify efcore-consumer "$T" "$(basename "$T")-criteria-composition")
rm "${C:?}"/*.cs && cp "$S"/efcore/*.cs "$C/"
verify build "$C" 2>&1
verify run "$C"
```

`verify build` ends `build: exit 0` with `warnings: 0`. `verify run` prints `PASS` on every `compose-*`, `search-*`, `ignore-*` and `failure-*` line, then `criteria-composition: ALL PASS`, and exits 0.

## Gotchas

- `compose-ef-sql-where` reads SQL Server's command text for the bracketed column names; another provider quotes them differently.
