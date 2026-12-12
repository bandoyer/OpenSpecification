# Named subclass fast paths and NativeAOT

Named and inline specifications use the same built-in collection storage. The driver compares their SQL, rows, navigation loading, descriptions, named query filters and single-clause allocation behavior. It verifies that a direct custom implementation with an invalid filter key fails before SQL. It also checks projection guards, cross-entity distinct queries and description of an additional projection contract.

The deliberate projection fixtures suppress OSPEC008 on their declarations. Calls exercising runtime error paths suppress the corresponding warning at the call. Unexpected warnings still fail the packaged consumer check.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #216 or later, and `S` is `.agents/skills/verify-specification/named-subclass-fastpath-aot`.

- **EF Core SQL Server and In-Memory self-checking driver (`net11.0` and `net10.0`):**

  ```bash
  for fw in net10.0 net11.0; do
    C=$(verify efcore-consumer --framework "$fw" "$T" "$(basename "$T")-named-subclass-fastpath-$fw")
    verify replace-sources "$C" "$S"/efcore/NamedSubclassFastpathDriver.cs
    verify build "$C" 2>&1
    verify run "$C"
  done
  ```

  `verify build` ends `build: exit 0` with `warnings: 0` on `net11.0` (zero C#/OSPEC warnings on `net10.0`; transitive `NU1902`/`NU1903` advisories may appear on standalone `net10.0` restores). `verify run` exits `0` and prints `named-subclass-fastpath-aot: ALL PASS`.

- **Package consumer check (`net11.0` and `net10.0`):**

  ```bash
  verify pack "$T"
  for fw in net10.0 net11.0; do
    C=$(verify efcore-consumer --framework "$fw" --package "$T" "$(basename "$T")-named-subclass-fastpath-pkg-$fw")
    verify replace-sources "$C" "$S"/efcore/NamedSubclassFastpathDriver.cs
    verify build "$C" 2>&1
    verify run "$C"
  done
  ```

  Expect `build: exit 0` (zero C#/OSPEC warnings) and `named-subclass-fastpath-aot: ALL PASS`.

- **NativeAOT + trimmed JIT publish-and-run and compiler warnings (`net10.0` and `net11.0`):**

  ```bash
  verify warnings "$T/src/OpenSpecification/OpenSpecification.csproj"
  verify warnings "$T/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj"
  .agents/skills/verify-specification/tests/aot-publish.sh --root "$T"
  ```

  Expect `0` warnings on both projects and `aot-publish.sh` exit `0` with `0` `OpenSpecification*` `IL*` warnings on `net10.0` and `net11.0` (`aot` and `trimmed`).

## Gotchas

- `NamedSubclassFastpathDriver.cs` creates its own SQL Server database (`VerifySpecificationNamedSubclassFastpath`) and drops it in `finally`.
- When running inside a skillflow run, wrap `verify` and `aot-publish.sh` commands with `SOURCES/skillflow/bin/sandbox`.
