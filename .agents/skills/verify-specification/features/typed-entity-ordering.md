# Strongly typed entity ordering

Since #131 (v11), entity-level `OrderBy`, `OrderByDescending`, `ThenBy` and `ThenByDescending` take `Expression<Func<T, TKey>>`, and `ISpecification<T>.OrderExpressions` holds an `abstract` `OrderExpressionInfo<T>` built by `OrderExpressionInfo<T>.Create<TKey>(keySelector, orderType)`. A developer writing `Query.OrderBy(x => x.Id)` changes nothing, but the EF Core query no longer carries `Convert(x.Id, Object)` and in-memory evaluation no longer boxes value-type keys. `KeySelector` is a `LambdaExpression` whose `ReturnType` is the key's type, and the public constructor and `KeySelectorFunc` are gone.

## Sub-features

- `typed-api-surface`: `OrderExpressionInfo<T>` is `abstract` with no public constructors and no `KeySelectorFunc`, `KeySelector` is a `LambdaExpression`, `Create` returns a step whose `KeySelector` is `Expression<Func<T, int>>` for an `int` key, and builder steps report `int`, `DateTime`, `Guid`, `decimal`, an enum, `int?` and `string` as their `ReturnType`.
- `key-int` / `key-guid` / `key-datetime` / `key-decimal` / `key-enum` / `key-nullable-int` / `key-two-key-chain`: each spec's EF Core SQL equals direct EF Core's typed `OrderBy`/`ThenBy` SQL, its evaluated expression has no `Convert(..., Object)`, and `ListAsync` on SQL Server, `InMemorySpecificationEvaluator.Evaluate` and `spec.Evaluate` all return the direct order.
- `object-key-compat`: a stored `Expression<Func<T, object?>>` still compiles (`TKey = object`) and orders as direct EF Core does with it.
- `conditional-chains`: `OrderBy(..., false).ThenBy(...)`, `ThenBy(..., false).ThenBy(...)` and a new chain after a discarded one hold the steps `IsChainDiscarded` allows.
- `custom-ispecification`: a custom `ISpecification<T>` built from `OrderExpressionInfo<T>.Create` matches direct EF Core SQL and orders on SQL Server and in memory.
- `failure-duplicate-chain` / `failure-null-key-selector` / `failure-thenby-only-root`: two `OrderBy` chains throw `DuplicateOrderChainException` with 0 SQL and in memory; `Create<int>(null!, ...)` throws `ArgumentNullException` (`ParamName == "keySelector"`); a custom spec whose only step is `ThenBy` throws `ArgumentException` (`ParamName == "specification"`, naming `CustomOrderSpec` and the missing leading `OrderBy`) from the EF Core and in-memory evaluators with 0 SQL. Before #136 it threw `ArgumentNullException` (`ParamName == "source"`).
- `sql-parity`: the fluent-only probe prints the same SQL on the merge base and on the branch for every key shape, and `convert` flips from `True` to `False` for value-type keys.
- `legacy-compile-fail`: `new OrderExpressionInfo<T>(...)`, `KeySelectorFunc`, assigning `KeySelector` to `Expression<Func<T, object?>>`, and `OrderBy<T>(...)` with one explicit type argument fail to compile.

## How to get to it (user POV)

- Fluent specifications keep `Query.OrderBy(x => x.Key)` and `.ThenBy(...)` unchanged.
- Custom `ISpecification<T>` implementations build `OrderExpressions` with `OrderExpressionInfo<T>.Create(x => x.Key, OrderTypeEnum.OrderBy)`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` containing #131, `B` a tree of `git merge-base origin/HEAD HEAD`, and `S` is `.agents/skills/verify-specification/typed-entity-ordering`.

- **EF Core self-checking driver (`net11.0` and `net10.0`).** Replace a consumer's `.cs` files with `"$S"/efcore/TypedOrderingDriver.cs`, build (0 warnings, `build: exit 0`) and run:

  ```bash
  for fw in net11.0 net10.0; do
    C=$(verify efcore-consumer --framework "$fw" "$T" "$(basename "$T")-typed-ordering-$fw")
    verify replace-sources "$C" "$S"/efcore/TypedOrderingDriver.cs
    verify build "$C" 2>&1
    verify run "$C"
  done
  ```

  The driver prints one `label: PASS|FAIL` line per sub-feature above (except `sql-parity` and `legacy-compile-fail`) and a `sql <label>:` line per key, and exits `0` only when every check passes.

- **SQL parity with the merge base.** Run the fluent-only probe on both trees and diff its `sql` lines:

  ```bash
  for tree in "$B" "$T"; do
    C=$(verify efcore-consumer "$tree" "$(basename "$tree")-order-sql-probe")
    verify replace-sources "$C" "$S"/baseline/OrderSqlProbe.cs
    verify build "$C" 2>&1
    verify run "$C" > "probe-$(basename "$tree").txt"
  done
  diff <(grep '^sql ' "probe-$(basename "$B").txt") <(grep '^sql ' "probe-$(basename "$T").txt")
  ```

  Both outputs hold eight `sql` lines, the diff is empty, and `convert key-*: True` on the merge base becomes `False` on the branch for every key except `key-string`.

- **Legacy compile-failure checks.**

  ```bash
  .agents/skills/verify-specification/tests/compile-fail.sh --ref <commit> --fixture typed-entity-ordering
  ```

  Expect exit `0` with `ok: typed-entity-ordering/compile-fail/LegacyOrderChecks.cs (4/4 marked lines rejected: ...)`.

## Gotchas

- Remove the template's `.cs` files before copying either file, so only one file holds top-level statements (avoids CS8802).
- The driver uses its own database (`VerifySpecificationTypedOrderingEFCore`) and drops it in `finally`. The probe opens no connection.
- SQL Server orders `uniqueidentifier` by its last byte group first, while .NET's `Guid` compares its first group first. The seed's Guids increase in both their first and last groups, so the two orders agree; Guids whose first and last groups increase in opposite directions sort in opposite orders on SQL Server and in memory, for reasons outside the library.
- The probe compiles against trees before #131 (`feature-drivers.tsv` baseline `3952457`); the driver does not.
- A standalone `net10.0` consumer restoring `Microsoft.EntityFrameworkCore.SqlServer 10.0.14` reports transitive `NU1903` advisories for `System.Security.Cryptography.Pkcs 9.0.11` (`warnings: 2`); the `net11.0` consumer reports 0.
