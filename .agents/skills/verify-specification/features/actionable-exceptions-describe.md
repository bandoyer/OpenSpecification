# Actionable exceptions and Describe()

Since #136, `Specification<T>.Describe()` returns a one-line, deterministic summary of a specification's clauses, such as `OrdersByCustomerSpec: Where(2), Search(1), Include(1), ThenInclude(1), OrderBy(2), Skip(10), Take(20), AsNoTracking, TagWith(1)`, and the debugger shows it through `[DebuggerDisplay("{Describe(),nq}")]` on `Specification<T>` and `Specification<T, TResult>`. `ToString()` still returns the type's name. The exceptions a misbuilt specification throws name its type and say how to fix it. The six specification exceptions gain `(string message)` and `(string message, Exception innerException)` constructors. A hand-written specification whose `OrderExpressions` start with `ThenBy` throws `ArgumentException` (`ParamName` `specification`), not `ArgumentNullException` (`source`).

## Sub-features

Each ID is a label the driver prints.

- `describe-*`: the entity, empty (`new Specification<T>()` and `Specification.For`), `Select`, `SelectMany` and `GroupBy` summaries, a repeat call, 0 SQL, `[DebuggerDisplay]` on both classes, and `ToString()`.
- `ctor-*`: each exception's `(string)`, `(string, Exception)`, `()` and `(Exception)` constructors, and the fix hint in the default message.
- `builder-*`: a second `Skip`, `Take`, `GroupBy`, group `Skip` or group `Take` while building.
- `eval-*`: `SelectorNotFoundException` (including `PagedListAsync`), `ConcurrentSelectorsException`, `DuplicateOrderChainException` on entity and post-projection ordering, the leading `ThenBy` (#131), the `GroupBy` and projection-ordering `NotSupportedException`s, and a projection passed to `ExecuteDeleteAsync`. Each runs through EF Core with 0 SQL and, where an in-memory path exists, through `InMemorySpecificationEvaluator`.

## How to get to it (user POV)

- `spec.Describe()` in a test failure message or a log line, or hover a specification in the debugger.
- Build or run a specification that breaks a rule, then read the exception's message.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>` at #136 or later, and `S` is `.agents/skills/verify-specification/actionable-exceptions-describe`.

Recipe:

```bash
C=$(verify efcore-consumer "$T" "$(basename "$T")-actionable-exceptions")
rm "${C:?}"/*.cs && cp "$S"/efcore/*.cs "$C/"
verify build "$C" 2>&1
verify run "$C"
```

`verify build` ends `build: exit 0` with `warnings: 0`. `verify run` prints `PASS` on every `describe-*`, `ctor-*`, `builder-*` and `eval-*` line, each exception check followed by the message it read, then `actionable-exceptions-describe: ALL PASS`, and exits 0.

## Gotchas

- A message check matches the specification's type name in single quotes (`'NoSelectorSpec'`) and each fix hint as an ordinal substring. A reworded hint fails the check, and the printed message shows the new wording.
- The driver doesn't compile before #136, since it calls `Describe()` and the new constructors.
