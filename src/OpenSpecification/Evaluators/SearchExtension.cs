namespace OpenSpecification;

/// <summary>
/// In-memory SQL <c>LIKE</c> matching, used by <c>Search</c> in the in-memory evaluator and validator.
/// </summary>
public static class SearchExtension
{
    /// <summary>
    /// Returns whether <paramref name="input"/> matches the SQL <c>LIKE</c> <paramref name="pattern"/>, case-insensitively,
    /// as SQL Server's <c>LIKE</c> does without an <c>ESCAPE</c> clause.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>%</c> matches any run of characters, <c>_</c> any single character, <c>[abc]</c> and <c>[a-c]</c> one character in the set,
    /// and <c>[^abc]</c> one character outside it (every <c>^</c> right after <c>[</c> negates, so <c>[^]</c> matches any one character). Inside brackets <c>%</c>, <c>_</c> and <c>[</c> are literals, so <c>[%]</c> matches
    /// a percent sign. Every other character, <c>^</c> and <c>]</c> outside brackets included, matches itself.
    /// </para>
    /// <para>
    /// Characters compare with invariant upper and lower case, and ranges by upper-cased character code, not by a database
    /// collation: <c>[a-C]</c> holds <c>'b'</c> as in SQL Server, but <c>'é'</c> is not in <c>[a-z]</c> here, though SQL Server's
    /// default collation puts it there. Matching takes at most
    /// time proportional to the input's length times the pattern's, whatever the pattern.
    /// </para>
    /// </remarks>
    /// <param name="input">The text to match.</param>
    /// <param name="pattern">The SQL <c>LIKE</c> pattern.</param>
    /// <returns><see langword="true"/> when the whole of <paramref name="input"/> matches <paramref name="pattern"/>.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="input"/> or <paramref name="pattern"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidSearchPatternException">If <paramref name="pattern"/> has a <c>[</c> without a closing <c>]</c>, or an empty set, <c>[]</c>.</exception>
    public static bool Like(this string input, string pattern)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(pattern);

        EnsureValid(pattern);
        return IsMatch(input, pattern);
    }

    internal static bool LikeValidated(this string input, string pattern)
        => IsMatch(input, pattern);

    internal static void EnsureValid(ReadOnlySpan<char> pattern)
    {
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == '[')
            {
                i = SetEnd(pattern, i, out _);
            }
        }
    }

    // Greedy wildcard matching that remembers only the last '%': on a mismatch it retries from one character further
    // after that '%', so each input position is tried against each pattern position at most once.
    private static bool IsMatch(ReadOnlySpan<char> input, ReadOnlySpan<char> pattern)
    {
        var i = 0;
        var p = 0;
        var resumePattern = -1;
        var resumeInput = 0;

        while (i < input.Length)
        {
            if (p < pattern.Length && pattern[p] == '%')
            {
                while (p < pattern.Length && pattern[p] == '%')
                {
                    p++;
                }

                if (p == pattern.Length)
                {
                    return true;
                }

                resumePattern = p;
                resumeInput = i;
                continue;
            }

            if (p < pattern.Length && MatchesOne(pattern, p, input[i], out var next))
            {
                p = next;
                i++;
                continue;
            }

            if (resumePattern < 0)
            {
                return false;
            }

            p = resumePattern;
            i = ++resumeInput;
        }

        while (p < pattern.Length && pattern[p] == '%')
        {
            p++;
        }

        return p == pattern.Length;
    }

    // Matches the single-character element of the pattern at p ('_', a set, or a literal) against c, and returns the
    // position after that element.
    private static bool MatchesOne(ReadOnlySpan<char> pattern, int p, char c, out int next)
    {
        switch (pattern[p])
        {
            case '_':
                next = p + 1;
                return true;

            case '[':
                var end = SetEnd(pattern, p, out var membersStart);
                next = end + 1;
                var negated = membersStart > p + 1;
                return InSet(pattern[membersStart..end], c) != negated;

            default:
                next = p + 1;
                return EqualsIgnoreCase(pattern[p], c);
        }
    }

    // Returns the index of the ']' closing the set that opens at start, and where its members begin. As in SQL Server,
    // every '^' right after the '[' marks the set negated ('[^^a]' is any character but 'a', and '[^]' any character),
    // while a '^' further in is a member ('[a^]' and '[^a^]' list it). A set that isn't negated needs a member.
    private static int SetEnd(ReadOnlySpan<char> pattern, int start, out int membersStart)
    {
        membersStart = start + 1;
        while (membersStart < pattern.Length && pattern[membersStart] == '^')
        {
            membersStart++;
        }

        var close = membersStart < pattern.Length ? pattern[membersStart..].IndexOf(']') : -1;
        if (close < 0 || (close == 0 && membersStart == start + 1))
        {
            throw new InvalidSearchPatternException(pattern.ToString());
        }

        return membersStart + close;
    }

    // A range compares upper-cased endpoints with the upper-cased character, so '[a-C]' holds 'b' and '[A-z]' holds no
    // '_', as under SQL Server's case-insensitive collation. A '-' right after a range is skipped, as SQL Server skips it:
    // '[a-b-c]' holds 'c' but not '-'. A '-' first or last in the set is a member.
    private static bool InSet(ReadOnlySpan<char> set, char c)
    {
        var upper = char.ToUpperInvariant(c);

        for (var i = 0; i < set.Length; i++)
        {
            if (i + 2 < set.Length && set[i + 1] == '-')
            {
                if (upper >= char.ToUpperInvariant(set[i]) && upper <= char.ToUpperInvariant(set[i + 2]))
                {
                    return true;
                }

                i += 2;
                if (i + 2 < set.Length && set[i + 1] == '-')
                {
                    i++;
                }
            }
            else if (EqualsIgnoreCase(set[i], c))
            {
                return true;
            }
        }

        return false;
    }

    private static bool EqualsIgnoreCase(char a, char b)
        => a == b
        || char.ToUpperInvariant(a) == char.ToUpperInvariant(b)
        || char.ToLowerInvariant(a) == char.ToLowerInvariant(b);
}
