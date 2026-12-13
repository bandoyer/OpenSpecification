# Builder collections and reusable custom specifications

The driver retains the original folder name so existing verification commands still work. It checks builder ownership on named specifications and repeatable clause evaluation on direct Custom Specifications.

- A named subclass filters on code 2 through the builder and supplies code 1 through an explicit interface property. SQL Server, in-memory evaluation and validation must select only code 2.
- `WithProjectionOf` copies the builder filter, tags and items.
- `ExecuteDeleteAsync` removes code 2. A fresh context must find exactly codes 1 and 3.
- Direct Custom Specifications with repeatable lazy ordering iterators (entity ordering with `Skip(0)`, post-projection ordering, and `Distinct`) produce stable results when the same instance is described, counted, queried for existence, listed, paged, and listed again across a scoped repository, a factory repository, a `DbSet`, and in-memory evaluation.

## Running the driver

Use the helper from the parent skill. Start with a tree exported by `verify tree <commit>` and the shared spec-sql container.

```bash
S=.agents/skills/verify-specification/reimplemented-ispecification-members
verify pack "$T"
for fw in net10.0 net11.0; do
    C=$(verify efcore-consumer --package --framework "$fw" "$T" "$(basename "$T")-collections-$fw")
    verify replace-sources "$C" "$S"/efcore/*.cs
    verify build "$C"
    verify run "$C"
done
```

Expect no compiler or analyzer warnings, exit code 0 and `reimplemented-ispecification-members: ALL PASS`. The intentional hybrid fixture suppresses OSPEC008 at its declaration. The [analyzer probes](analyzers.md) verify the warning separately. The driver creates and drops its own `VerifySpecificationReimplementedMembers` database.
