# In-memory LIKE matching and cached projection selectors

Since #130, `SearchExtension.Like` (public, and behind in-memory `Search` through `InMemorySpecificationEvaluator`, `Specification<T>.Evaluate` and `IsSatisfiedBy`) matches with a span-based SQL `LIKE` matcher, not `Regex`. It follows SQL Server's `LIKE`: `%`, `_`, `[abc]`, `[a-c]`, `[^...]` (every `^` right after `[` negates, so `[^]` matches any one character), case-insensitive, with `[%]`, `[_]` and `[[]` matching the literal character and `^`, `]` and `-` outside brackets matching themselves. Its worst case is input length × pattern length, so no pattern can hang it. An unclosed set or an empty one that isn't negated (`[`, `[]`, `ab[cd`) still throws `InvalidSearchPatternException`. Projection specifications compile their `Selector` or `SelectorMany` once and reuse the delegate across `Evaluate` and `EvaluatePaged` calls, compiling again only when the selector changes.

## Sub-features

Each ID is a label the driver prints after `PASS` or `FAIL`.

- `like-oracle`: 3,468 pattern/input pairs (68 patterns × 51 inputs: literals, regex metacharacters, `%`, `_`, sets, ranges, negated and reversed ranges, mixed-case range endpoints (`[a-C]`, `[A-c]`), a `-` after a range (`[a-b-c]`, `[a-b-]`, `[a-c-x]`), `^` inside sets (`[a^]`, `[^^a]`, `[^a^]`, `[^]`), `[%]`, `[_]`, `[[]`, `]` and `^` outside brackets, `-` at a set's edge, mixed case, accented letters) give the same result in memory as SQL Server's `CASE WHEN @input LIKE @pattern` on spec-sql, and the line names the server's collation.
- `like-fixed-*`: `'%' LIKE '[%]'`, `'_' LIKE '[_]'` and `'a^b' LIKE 'a^b'`, each printing SQL Server's and the in-memory result (all `True` on the branch; the merge base gives `False`).
- `like-pathological`: an in-memory `Search(x => x.Name, "%a%a%a%a%a%a%a%a%a%a%b")` over one row of 10,000 `a`s returns 0 rows within 100 ms (the merge base gives no answer within its 10 s cutoff).
- `like-invalid '<pattern>'`: `[`, `[]` and `ab[cd` throw `InvalidSearchPatternException` (`Invalid search pattern: <pattern>`) from `Like`, a `Search` evaluation and `IsSatisfiedBy`.
- `like-null`: a null input or pattern throws `ArgumentNullException`.
- `like-no-regex`: `OpenSpecification.dll` references no `System.Text.RegularExpressions`, and `SqlLikeOption2` is gone.
- `projection-*`: `Select`, `SelectMany`, each plain, with `Distinct()` and with post-projection `OrderBy`/`ThenBy`, evaluated 3 times through `Evaluate` and `EvaluatePaged` (page 2 of 4), equal LINQ's results every time.
- `selector-reassigned` / `selectormany-reassigned`: calling `spec.Query.Select(...)` or `SelectMany(...)` again after evaluating makes the next `Evaluate` and `EvaluatePaged` use the new selector.
- `selector-reimplemented` / `selectormany-reimplemented`: a `Specification<T, TResult>` subclass that re-implements `ISpecification<T, TResult>.Selector` or `SelectorMany` gets its own selector's results on every call.

The compile-once behaviour itself isn't visible to a consumer; the unit tests check the cached delegate instance, and the run's BenchmarkDotNet workload shows its cost.

## How to get to it (user POV)

- Call `"text".Like("pattern")`, or add `Query.Search(x => x.Prop, "pattern")` and evaluate the specification in memory or call `IsSatisfiedBy`.
- Build a `Specification<T, TResult>` with `Query.Select(...)` or `Query.SelectMany(...)` and call `Evaluate` or `EvaluatePaged` repeatedly.

## Driving it with verify

Preconditions:

- `verify doctor` passes, and `SPECIFICATION_TEST_SQL_SERVER` (or CONTRIBUTING.md's default) reaches spec-sql: the driver uses it only as the `LIKE` oracle and creates no database.
- `T` is a tree from `verify tree <commit>` at #130 or later, `B` the merge base's tree, and `S` is `.agents/skills/verify-specification/like-selector-cache`.

Recipes:

- **Self-checking driver.** Replace a consumer's `.cs` files, build and run:

  ```bash
  C=$(verify efcore-consumer "$T" "$(basename "$T")-like-selector-cache")
  rm "${C:?}"/*.cs && cp "$S"/efcore/*.cs "$C/"
  verify build "$C" 2>&1
  verify run "$C"
  ```

  `verify build` ends `build: exit 0`. `verify run` prints `PASS` on every line and ends `like-selector-cache: ALL PASS`.

- **Merge-base comparison.** Run the same driver on `$B` (it compiles there): every `projection-*`, `selector*` and `like-invalid` line passes on both, while `like-oracle`, `like-fixed-*`, `like-pathological`, `like-null` and `like-no-regex` fail on the merge base. Diff the two outputs.

## Gotchas

- SQL Server compares and orders ranges by collation; the matcher compares upper-cased character codes, which agrees on ranges between ASCII letters or digits (`[a-C]` holds `b`, `[A-c]` doesn't hold `Z`) but not beyond. So on SQL_Latin1_General_CP1_CI_AS `'é' LIKE '[a-z]'`, `'é' LIKE '[A-z]'`, `'é' LIKE '[a-Z]'`, `' ' LIKE '[--a]'` and `'ss' LIKE 'ß'` are true in SQL and false in memory. The corpus keeps range endpoints within ASCII letters and digits (plus the reversed `[a--]`) and leaves out expanding characters.
- A doubled `-` inside a set follows SQL Server's collation weights, not a rule the matcher can follow: `[a--z]` holds a to z, `[a--]` holds nothing, `[a---]` holds `a` and `-`, and `[a-c--e]` holds only a to c. Only `[a--]` is in the corpus; the rest are a known limit.
- `[^]` matched nothing through the merge base's regex (it threw `InvalidSearchPatternException`); like SQL Server, it now matches any one character.
- SQL Server treats an unclosed or empty set (`'a[' LIKE 'a['`, `']' LIKE '[]]'`) as no match; the in-memory matcher throws `InvalidSearchPatternException`, as the regex did, so the corpus has no invalid pattern.
- The merge base's pathological match keeps a pool thread busy after its cutoff; the driver ends with `Environment.Exit` so the run still finishes.
