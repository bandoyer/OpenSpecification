// Self-checking driver for #130 (span-based SQL LIKE matcher and cached Selector/SelectorMany delegates).
// Replaces the default consumer's *.cs files. It needs no database of its own: SQL Server is only the LIKE oracle,
// queried as `SELECT CASE WHEN @input LIKE @pattern ...` on the server's default database.
// Prints one "label: PASS|FAIL" line per check and exits 0 only when all pass. The `like-fixed-*` lines also print
// each result, so the merge base's output can be diffed against the branch's.
using System.Data;
using System.Diagnostics;
using System.Reflection;
using Microsoft.Data.SqlClient;
using OpenSpecification;
using OpenSpecification.Paging;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User Id=sa;Password=P@ssW0rd!;TrustServerCertificate=True";

var failures = new List<string>();
void Check(string name, bool condition, string detail = "")
{
    Console.WriteLine($"{name}: {(condition ? "PASS" : "FAIL")}{(string.IsNullOrEmpty(detail) ? "" : " - " + detail)}");
    if (!condition) failures.Add(name);
}

await using var sql = new SqlConnection(connectionString);
await sql.OpenAsync();

async Task<bool> SqlLike(string input, string pattern)
{
    await using var cmd = sql.CreateCommand();
    cmd.CommandText = "SELECT CASE WHEN @input LIKE @pattern THEN 1 ELSE 0 END";
    cmd.Parameters.Add("@input", SqlDbType.NVarChar, 4000).Value = input;
    cmd.Parameters.Add("@pattern", SqlDbType.NVarChar, 4000).Value = pattern;
    return (int)(await cmd.ExecuteScalarAsync())! == 1;
}

string? TryLike(string input, string pattern)
{
    try { return input.Like(pattern) ? "True" : "False"; }
    catch (Exception ex) { return ex.GetType().Name; }
}

// 1. LIKE corpus against SQL Server. Ranges stay within ASCII letters and digits, and no input holds a character
//    the collation expands (such as ß), because SQL Server orders ranges and compares by collation, not ordinal.
{
    var collation = await new SqlCommand("SELECT CAST(SERVERPROPERTY('Collation') AS nvarchar(128))", sql).ExecuteScalarAsync();
    string[] patterns =
    [
        "%", "_", "__", "abc", "ABC", "a%", "%c", "%b%", "a_c", "a%c", "%a%b%c%", "a%%c", "%%",
        "[abc]", "[ABC]%", "[a-c]", "[A-C]_", "[^a-c]", "[^A-C]%", "[0-9]%", "%[0-9]", "[a-]", "[-a]", "[c-a]",
        "[%]", "%[%]%", "[_]", "%[_]%", "[[]%", "%[[]", "]", "%]%", "a^b", "^%", "[^^]", "[a^]", "[^^a]", "[^a^]", "[^]", "[^^^]",
            "[a-C]", "[A-c]", "[^a-C]", "[a-b-c]", "[a-b-]", "[a-c-x]", "[a--]", "[C-a]", "[0-a]", "[^A-c]", "[a-c-f]", "[a-b-c-d]",
        "a-b", "%.txt", "x.y", "a\\b", "(a)", "a+", "a*", "a?", "$1", "{a}", "a|b",
        "é", "%É%", "ñ%", "[ñÑ]", "%ü",
    ];
    string[] inputs =
    [
        "", " ", "a", "A", "abc", "ABC", "aBc", "ac", "abbc", "b", "-", "1a", "a1", "%", "50%", "_", "a_b", "[", "[x", "]",
        "x]y", "a^b", "^", "a-b", "file.txt", "x.y", "xzy", "a\\b", "(a)", "a+", "aa", "a*", "a?", "$1", "{a}", "a|b",
        "é", "É", "e", "ñ", "Ñ", "ü", "Ü", "café", "Z", ".", "x", "d", "m", "z", "f",
    ];

    var pairs = 0;
    var mismatches = new List<string>();
    foreach (var pattern in patterns)
    {
        foreach (var input in inputs)
        {
            pairs++;
            var expected = (await SqlLike(input, pattern)) ? "True" : "False";
            var actual = TryLike(input, pattern);
            if (actual != expected) mismatches.Add($"'{input}' LIKE '{pattern}': sql {expected}, in-memory {actual}");
        }
    }

    Check("like-oracle", pairs >= 150 && mismatches.Count == 0,
        $"{pairs} pairs, {mismatches.Count} mismatches, collation {collation}{(mismatches.Count == 0 ? "" : ": " + string.Join("; ", mismatches.Take(12)))}");

    foreach (var (label, input, pattern) in new[]
    {
        ("like-fixed-bracket-percent", "%", "[%]"),
        ("like-fixed-bracket-underscore", "_", "[_]"),
        ("like-fixed-caret", "a^b", "a^b"),
    })
    {
        var expected = (await SqlLike(input, pattern)) ? "True" : "False";
        var actual = TryLike(input, pattern);
        Check(label, actual == expected, $"'{input}' LIKE '{pattern}': sql {expected}, in-memory {actual}");
    }
}

// 2. A pathological pattern, in-memory Search over one 10,000-character row. The merge base never answers, so the
//    work runs on a background thread with a 10 s cutoff, and the process exits at the end whatever it left running.
{
    var spec = new Specification<Row>();
    spec.Query.Search(x => x.Name, "%a%a%a%a%a%a%a%a%a%a%b");
    var rows = new[] { new Row(1, new string('a', 10_000), []) };
    var sw = Stopwatch.StartNew();
    var task = Task.Run(() => spec.Evaluate(rows).Count());
    var answered = task.Wait(TimeSpan.FromSeconds(10));
    sw.Stop();
    Check("like-pathological", answered && task.Result == 0 && sw.ElapsedMilliseconds < 100,
        answered ? $"{task.Result} rows in {sw.ElapsedMilliseconds} ms" : $"no answer after {sw.ElapsedMilliseconds} ms");
}

// 3. Invalid patterns keep the InvalidSearchPatternException contract through Like, Search evaluation and IsSatisfiedBy.
foreach (var pattern in new[] { "[", "[]", "ab[cd" })
{
    var spec = new Specification<Row>();
    spec.Query.Search(x => x.Name, pattern);
    var row = new Row(1, "abc", []);
    var outcomes = new[]
    {
        Outcome(() => "abc".Like(pattern)),
        Outcome(() => spec.Evaluate([row]).ToList()),
        Outcome(() => spec.IsSatisfiedBy(row)),
    };
    var expected = $"InvalidSearchPatternException: Invalid search pattern: {pattern}";
    Check($"like-invalid '{pattern}'", outcomes.All(o => o == expected), string.Join(" | ", outcomes));
}

// 4. Null arguments.
{
    var nullInput = Outcome(() => ((string)null!).Like("%"));
    var nullPattern = Outcome(() => "a".Like(null!));
    Check("like-null", nullInput.StartsWith("ArgumentNullException") && nullPattern.StartsWith("ArgumentNullException"), $"{nullInput} | {nullPattern}");
}

// 5. No Regex left in the library.
{
    var assembly = typeof(SearchExtension).Assembly;
    var regexReference = assembly.GetReferencedAssemblies().Any(a => a.Name == "System.Text.RegularExpressions");
    var deadCode = typeof(SearchExtension).GetMethod("SqlLikeOption2", BindingFlags.NonPublic | BindingFlags.Static) is not null;
    Check("like-no-regex", !regexReference && !deadCode, $"references System.Text.RegularExpressions: {regexReference}, SqlLikeOption2: {deadCode}");
}

// 6. Projections evaluated repeatedly return the same results on every call, through every in-memory path.
{
    var rows = Enumerable.Range(1, 30).Select(i => new Row(i, $"name{i % 7}", [$"t{i % 3}", $"u{i % 4}"])).ToList();
    var filter = new PagingFilter { Page = 2, PageSize = 4 };

    var select = new Specification<Row, string>();
    select.Query.Where(x => x.Id > 2).Select(x => x.Name);
    var selectMany = new Specification<Row, string>();
    selectMany.Query.Where(x => x.Id > 2).SelectMany(x => x.Tags);
    var selectDistinct = new Specification<Row, string>();
    selectDistinct.Query.Where(x => x.Id > 2).Select(x => x.Name).Distinct();
    var selectManyDistinct = new Specification<Row, string>();
    selectManyDistinct.Query.Where(x => x.Id > 2).SelectMany(x => x.Tags).Distinct();
    var selectOrdered = new Specification<Row, string>();
    selectOrdered.Query.Where(x => x.Id > 2).Select(x => x.Name).OrderByDescending(x => x).ThenBy(x => x.Length);
    var selectManyOrdered = new Specification<Row, string>();
    selectManyOrdered.Query.Where(x => x.Id > 2).SelectMany(x => x.Tags).OrderBy(x => x);

    var source = rows.Where(x => x.Id > 2).ToList();
    var cases = new (string Label, Specification<Row, string> Spec, List<string> Expected)[]
    {
        ("select", select, source.Select(x => x.Name).ToList()),
        ("selectmany", selectMany, source.SelectMany(x => x.Tags).ToList()),
        ("select-distinct", selectDistinct, source.Select(x => x.Name).Distinct().ToList()),
        ("selectmany-distinct", selectManyDistinct, source.SelectMany(x => x.Tags).Distinct().ToList()),
        ("select-ordered", selectOrdered, source.Select(x => x.Name).OrderByDescending(x => x).ThenBy(x => x.Length).ToList()),
        ("selectmany-ordered", selectManyOrdered, source.SelectMany(x => x.Tags).OrderBy(x => x).ToList()),
    };

    foreach (var (label, spec, expected) in cases)
    {
        var evaluated = Enumerable.Range(0, 3).Select(_ => spec.Evaluate(rows).ToList()).ToList();
        var paged = Enumerable.Range(0, 3).Select(_ => spec.EvaluatePaged(rows, filter)).ToList();
        var expectedPage = expected.Skip(4).Take(4).ToList();
        Check($"projection-{label}",
            expected.Count > 4
            && evaluated.All(r => r.SequenceEqual(expected))
            && paged.All(p => p.Items.SequenceEqual(expectedPage) && p.Pagination.TotalItems == expected.Count),
            $"Evaluate x3 [{string.Join(",", evaluated[0].Take(6))}...] of {evaluated[0].Count}; EvaluatePaged x3 page 2 [{string.Join(",", paged[0].Items)}] of {paged[0].Pagination.TotalItems}");
    }
}

// 7. A selector reassigned after evaluation is used on the next call, and a subclass uses its builder selector.
{
    var rows = Enumerable.Range(1, 5).Select(i => new Row(i, $"n{i}", [$"t{i}"])).ToList();
    var filter = new PagingFilter { Page = 1, PageSize = 10 };

    var spec = new Specification<Row, string>();
    spec.Query.Select(x => x.Name);
    var before = string.Join(",", spec.Evaluate(rows));
    var pagedBefore = string.Join(",", spec.EvaluatePaged(rows, filter).Items);
    spec.Query.Select(x => "id" + x.Id);
    var after = string.Join(",", spec.Evaluate(rows));
    var pagedAfter = string.Join(",", spec.EvaluatePaged(rows, filter).Items);
    Check("selector-reassigned", before == "n1,n2,n3,n4,n5" && pagedBefore == before && after == "id1,id2,id3,id4,id5" && pagedAfter == after,
        $"{before} | {pagedBefore} -> {after} | {pagedAfter}");

    var many = new Specification<Row, string>();
    many.Query.SelectMany(x => x.Tags);
    var manyBefore = string.Join(",", many.Evaluate(rows));
    many.Query.SelectMany(x => new[] { x.Name, x.Name });
    var manyAfter = string.Join(",", many.Evaluate(rows));
    Check("selectormany-reassigned", manyBefore == "t1,t2,t3,t4,t5" && manyAfter == "n1,n1,n2,n2,n3,n3,n4,n4,n5,n5", $"{manyBefore} -> {manyAfter}");

    var custom = new ReimplementedSelectorSpec();
    var customRuns = Enumerable.Range(0, 3).Select(_ => string.Join(",", custom.Evaluate(rows))).ToList();
    var customPaged = string.Join(",", custom.EvaluatePaged(rows, filter).Items);
    Check("selector-reimplemented", customRuns.All(r => r == "n1,n2,n3,n4,n5") && customPaged == customRuns[0],
        $"{string.Join(" | ", customRuns)} | paged {customPaged}");

    var customMany = new ReimplementedSelectorManySpec();
    var customManyRuns = Enumerable.Range(0, 3).Select(_ => string.Join(",", customMany.Evaluate(rows))).ToList();
    Check("selectormany-reimplemented", customManyRuns.All(r => r == "t1,t2,t3,t4,t5"), string.Join(" | ", customManyRuns));
}

Console.WriteLine(failures.Count == 0 ? "like-selector-cache: ALL PASS" : $"like-selector-cache: {failures.Count} FAILED: {string.Join(", ", failures)}");
// Exit hard: the merge base's pathological match may still be running on a pool thread.
Environment.Exit(failures.Count == 0 ? 0 : 1);

static string Outcome(Func<object?> action)
{
    try { action(); return "no exception"; }
    catch (Exception ex) { return $"{ex.GetType().Name}: {ex.Message}"; }
}

public record Row(int Id, string Name, List<string> Tags);

// These interface getters deliberately conflict with the builder.
#pragma warning disable OSPEC008
public class ReimplementedSelectorSpec : Specification<Row, string>, ISpecification<Row, string>
{
    public ReimplementedSelectorSpec() => Query.Select(x => x.Name);
    System.Linq.Expressions.Expression<Func<Row, string>>? ISpecification<Row, string>.Selector => x => x.Name.ToUpperInvariant() + "!";
}

public class ReimplementedSelectorManySpec : Specification<Row, string>, ISpecification<Row, string>
{
    public ReimplementedSelectorManySpec() => Query.SelectMany(x => x.Tags);
    System.Linq.Expressions.Expression<Func<Row, IEnumerable<string>>>? ISpecification<Row, string>.SelectorMany => x => x.Tags.Select(t => t + "?");
}
#pragma warning restore OSPEC008
