using System.Data;
using Microsoft.Data.SqlClient;

namespace Tests.Evaluators;

[Collection("SharedCollection")]
public class SearchExtensionTests(TestFactory factory) : IntegrationTest(factory)
{
    [Fact]
    public void QueriesMatch_GivenMultipleSearchAsSpan()
    {
        var storeTerm = "ab1";
        var companyTerm = "ab2";

        var array = new SearchExpressionInfo<Store>[]
        {
            new(x => x.Name, $"%{storeTerm}%"),
            new(x => x.Company.Name, $"%{companyTerm}%")
        };

        var actual = DbContext.Stores
            .ApplyLikesAsOrGroup(array)
            .ToQueryString();

        var expected = DbContext.Stores
            .Where(x => EF.Functions.Like(x.Name, $"%{storeTerm}%")
                    || EF.Functions.Like(x.Company.Name, $"%{companyTerm}%"))
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void QueriesMatch_GivenMultipleSearchAsEnumerable()
    {
        var storeTerm = "ab1";
        var companyTerm = "ab2";

        var array = new SearchExpressionInfo<Store>[]
        {
            new(x => x.Name, $"%{storeTerm}%"),
            new(x => x.Company.Name, $"%{companyTerm}%")
        };

        var actual = DbContext.Stores
            .ApplyLikesAsOrGroup(array.AsEnumerable())
            .ToQueryString();

        var expected = DbContext.Stores
            .Where(x => EF.Functions.Like(x.Name, $"%{storeTerm}%")
                    || EF.Functions.Like(x.Company.Name, $"%{companyTerm}%"))
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void QueriesMatch_GivenEmptyAsSpan()
    {
        var array = Array.Empty<SearchExpressionInfo<Store>>();

        var actual = DbContext.Stores
            .ApplyLikesAsOrGroup(array)
            .ToQueryString();

        var expected = DbContext.Stores
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void QueriesMatch_GivenEmptyAsEnumerable()
    {
        var array = Array.Empty<SearchExpressionInfo<Store>>();

        var actual = DbContext.Stores
            .ApplyLikesAsOrGroup(array.AsEnumerable())
            .ToQueryString();

        var expected = DbContext.Stores
            .ToQueryString();

        actual.Should().Be(expected);
    }

    [Fact]
    public void ApplySingleLikeAndApplyLikesAsOrGroup_ThrowArgumentNullWithAccurateParamName_GivenNullInputsOrElements()
    {
        var searchInfo = new SearchExpressionInfo<Store>(x => x.Name, "%ab%");

        FluentActions.Invoking(() => ((IQueryable<Store>)null!).ApplySingleLike(searchInfo))
            .Should().Throw<ArgumentNullException>().WithParameterName("source");
        FluentActions.Invoking(() => DbContext.Stores.ApplySingleLike(null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("searchExpression");

        FluentActions.Invoking(() => ((IQueryable<Store>)null!).ApplyLikesAsOrGroup(ReadOnlySpan<SearchExpressionInfo<Store>>.Empty))
            .Should().Throw<ArgumentNullException>().WithParameterName("source");
        FluentActions.Invoking(() => ((IQueryable<Store>)null!).ApplyLikesAsOrGroup((IEnumerable<SearchExpressionInfo<Store>>)Array.Empty<SearchExpressionInfo<Store>>()))
            .Should().Throw<ArgumentNullException>().WithParameterName("source");
        FluentActions.Invoking(() => DbContext.Stores.ApplyLikesAsOrGroup((IEnumerable<SearchExpressionInfo<Store>>)null!))
            .Should().Throw<ArgumentNullException>().WithParameterName("searchExpressions");

        var withNull = new SearchExpressionInfo<Store>[] { searchInfo, null! };
        FluentActions.Invoking(() => DbContext.Stores.ApplyLikesAsOrGroup(withNull.AsSpan()))
            .Should().Throw<ArgumentNullException>().WithParameterName("searchExpressions");
        FluentActions.Invoking(() => DbContext.Stores.ApplyLikesAsOrGroup((IEnumerable<SearchExpressionInfo<Store>>)withNull))
            .Should().Throw<ArgumentNullException>().WithParameterName("searchExpressions");
    }

    // #130: the in-memory matcher answers as SQL Server's LIKE does, on every pair of a corpus that covers literals,
    // regex metacharacters, wildcards, sets, ranges and the bracket escapes. Ranges stay within ASCII letters and digits,
    // and no input expands under the collation (such as ß), since SQL Server compares those by collation, not by code.
    [Fact]
    public async Task Like_MatchesSqlServerLike_GivenCorpus()
    {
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

        var connection = DbContext.Database.GetDbConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CASE WHEN @input LIKE @pattern THEN 1 ELSE 0 END";
        var inputParameter = new SqlParameter("@input", SqlDbType.NVarChar, 4000);
        var patternParameter = new SqlParameter("@pattern", SqlDbType.NVarChar, 4000);
        command.Parameters.Add(inputParameter);
        command.Parameters.Add(patternParameter);

        var mismatches = new List<string>();
        foreach (var pattern in patterns)
        {
            foreach (var input in inputs)
            {
                inputParameter.Value = input;
                patternParameter.Value = pattern;
                var sqlResult = (int)(await command.ExecuteScalarAsync())! == 1;
                if (input.Like(pattern) != sqlResult)
                {
                    mismatches.Add($"'{input}' LIKE '{pattern}': SQL Server {sqlResult}");
                }
            }
        }

        (patterns.Length * inputs.Length).Should().BeGreaterThanOrEqualTo(150);
        mismatches.Should().BeEmpty();
    }
}
