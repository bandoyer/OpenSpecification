namespace Tests.Evaluators;

public class SearchExtensionTests
{
    [Theory]
    [InlineData(true, "%", "")]
    [InlineData(true, "%", " ")]
    [InlineData(true, "%", "asdfa asdf asdf")]
    [InlineData(true, "%", "%")]
    [InlineData(false, "_", "")]
    [InlineData(true, "_", " ")]
    [InlineData(true, "_", "4")]
    [InlineData(true, "_", "C")]
    [InlineData(true, "_", "c")]
    [InlineData(false, "_", "CX")]
    [InlineData(false, "_", "cx")]
    [InlineData(true, "[A]", "a")]
    [InlineData(false, "[A]", "ab")]
    [InlineData(false, "[ABCD]", "")]
    [InlineData(true, "[ABCD]", "A")]
    [InlineData(true, "[ABCD]", "b")]
    [InlineData(false, "[ABCD]", "X")]
    [InlineData(false, "[ABCD]", "AB")]
    [InlineData(true, "[B-D]", "C")]
    [InlineData(true, "[B-D]", "D")]
    [InlineData(false, "[B-D]", "A")]
    [InlineData(false, "[^B-D]", "C")]
    [InlineData(false, "[^B-D]", "D")]
    [InlineData(true, "[^B-D)]", "A")]
    [InlineData(true, "%TEST[ABCD]XXX", "lolTESTBXXX")]
    [InlineData(false, "%TEST[ABCD]XXX", "lolTESTZXXX")]
    [InlineData(false, "%TEST[^ABCD]XXX", "lolTESTBXXX")]
    [InlineData(true, "%TEST[^ABCD]XXX", "lolTESTZXXX")]
    [InlineData(true, "%TEST[B-D]XXX", "lolTESTBXXX")]
    [InlineData(true, "%TEST[^B-D)]XXX", "lolTESTZXXX")]
    [InlineData(true, "%Stuff.txt", "Stuff.txt")]
    [InlineData(true, "%Stuff.txt", "MagicStuff.txt")]
    [InlineData(false, "%Stuff.txt", "MagicStuff.txt.img")]
    [InlineData(false, "%Stuff.txt", "Stuff.txt.img")]
    [InlineData(false, "%Stuff.txt", "MagicStuff001.txt.img")]
    [InlineData(true, "Stuff.txt%", "Stuff.txt")]
    [InlineData(false, "Stuff.txt%", "MagicStuff.txt")]
    [InlineData(false, "Stuff.txt%", "MagicStuff.txt.img")]
    [InlineData(true, "Stuff.txt%", "Stuff.txt.img")]
    [InlineData(false, "Stuff.txt%", "MagicStuff001.txt.img")]
    [InlineData(true, "%Stuff.txt%", "Stuff.txt")]
    [InlineData(true, "%Stuff.txt%", "MagicStuff.txt")]
    [InlineData(true, "%Stuff.txt%", "MagicStuff.txt.img")]
    [InlineData(true, "%Stuff.txt%", "Stuff.txt.img")]
    [InlineData(false, "%Stuff.txt%", "MagicStuff001.txt.img")]
    [InlineData(true, "%Stuff%.txt", "Stuff.txt")]
    [InlineData(true, "%Stuff%.txt", "MagicStuff.txt")]
    [InlineData(false, "%Stuff%.txt", "MagicStuff.txt.img")]
    [InlineData(false, "%Stuff%.txt", "Stuff.txt.img")]
    [InlineData(false, "%Stuff%.txt", "MagicStuff001.txt.img")]
    [InlineData(true, "%Stuff%.txt", "MagicStuff001.txt")]
    [InlineData(true, "Stuff%.txt%", "Stuff.txt")]
    [InlineData(false, "Stuff%.txt%", "MagicStuff.txt")]
    [InlineData(false, "Stuff%.txt%", "MagicStuff.txt.img")]
    [InlineData(true, "Stuff%.txt%", "Stuff.txt.img")]
    [InlineData(false, "Stuff%.txt%", "MagicStuff001.txt.img")]
    [InlineData(false, "Stuff%.txt%", "MagicStuff001.txt")]
    [InlineData(true, "%Stuff%.txt%", "Stuff.txt")]
    [InlineData(true, "%Stuff%.txt%", "MagicStuff.txt")]
    [InlineData(true, "%Stuff%.txt%", "MagicStuff.txt.img")]
    [InlineData(true, "%Stuff%.txt%", "Stuff.txt.img")]
    [InlineData(true, "%Stuff%.txt%", "MagicStuff001.txt.img")]
    [InlineData(true, "%Stuff%.txt%", "MagicStuff001.txt")]
    [InlineData(true, "_Stuff_.txt_", "1Stuff3.txt4")]
    [InlineData(false, "_Stuff_.txt_", "1Stuff.txt4")]
    [InlineData(false, "_Stuff_.txt_", "1Stuff3.txt")]
    [InlineData(false, "_Stuff_.txt_", "Stuff3.txt4")]
    [InlineData(true, "%ab%", "ab")]
    [InlineData(true, "%ab%", "abb")]
    [InlineData(true, "%ab%", "aaab")]
    [InlineData(true, "%ab%", "aaaab")]
    [InlineData(true, "%ab%", "aaaaab")]
    [InlineData(true, "%ab%", "aab")]
    // #130: SQL Server LIKE semantics the regex got wrong or never covered.
    [InlineData(true, "[%]", "%")]
    [InlineData(false, "[%]", ".")]
    [InlineData(false, "[%]", "*")]
    [InlineData(true, "%[%]%", "50% off")]
    [InlineData(true, "[_]", "_")]
    [InlineData(false, "[_]", ".")]
    [InlineData(false, "[_]", "a")]
    [InlineData(true, "a^b", "a^b")]
    [InlineData(true, "^%", "^x")]
    [InlineData(false, "^%", "x")]
    [InlineData(true, "[[]%", "[x")]
    [InlineData(true, "]", "]")]
    [InlineData(true, "x]y", "x]y")]
    [InlineData(true, "[a-]", "-")]
    [InlineData(true, "[-a]", "-")]
    [InlineData(true, "[a-]", "A")]
    [InlineData(false, "[c-a]", "b")]
    [InlineData(true, "[^^]", "a")]
    [InlineData(true, "[^^]", "^")]
    [InlineData(true, "[^^a]", "^")]
    [InlineData(false, "[^^a]", "a")]
    [InlineData(true, "[a^]", "^")]
    [InlineData(false, "[^a^]", "^")]
    [InlineData(true, "[^]", "x")]
    [InlineData(false, "[^]", "")]
    [InlineData(false, "[^]", "xy")]
    [InlineData(true, "[b-d]", "C")]
    [InlineData(true, "[a-C]", "b")]
    [InlineData(false, "[A-c]", "Z")]
    [InlineData(false, "[A-z]", "_")]
    [InlineData(false, "[a-b-c]", "-")]
    [InlineData(true, "[a-b-c]", "c")]
    [InlineData(true, "[a-b-]", "-")]
    [InlineData(false, "[a-c-x]", "d")]
    [InlineData(true, "[--a]", ".")]
    [InlineData(true, "[a-Z]", "m")]
    [InlineData(false, "[C-a]", "a")]
    [InlineData(false, "[0-a]", "z")]
    [InlineData(true, "[^A-c]", "z")]
    [InlineData(false, "[a-c-f]", "-")]
    [InlineData(true, "[a-c-f]", "f")]
    [InlineData(false, "[a-b-c-d]", "-")]
    [InlineData(true, "[a-b-c-d]", "d")]
    [InlineData(false, "[^b-d]", "C")]
    [InlineData(true, "a.c", "A.C")]
    [InlineData(false, "a.c", "abc")]
    [InlineData(true, "(a)+$", "(A)+$")]
    [InlineData(true, @"a\b", @"a\b")]
    [InlineData(true, "é", "É")]
    [InlineData(true, "%Ñ", "señ")]
    [InlineData(false, "é", "e")]
    [InlineData(true, "a%%c", "ac")]
    [InlineData(true, "%a%b%c%", "xaybzc")]
    [InlineData(false, "%a%b%c%", "xcybza")]
    [InlineData(false, "a%c", "ab")]
    public void ReturnsExpected_GivenPatternAndInput(bool expectedResult, string pattern, string input)
    {
        var result = input.Like(pattern);

        result.Should().Be(expectedResult);
    }

    [Theory]
    [InlineData("[", "asd")]
    [InlineData("[]", "asd")]
    [InlineData("ab[cd", "abc")]
    [InlineData("ab[cd", "")]
    public void ThrowsInvalidSearchPattern_GivenInvalidPattern(string pattern, string input)
    {
        var sut = () => input.Like(pattern);

        sut.Should().Throw<InvalidSearchPatternException>().WithMessage($"Invalid search pattern: {pattern}");
    }

    [Fact]
    public void ThrowsArgumentNullException_GivenNullInputOrPattern()
    {
        var nullInput = () => ((string)null!).Like("%");
        var nullPattern = () => "a".Like(null!);

        nullInput.Should().Throw<ArgumentNullException>();
        nullPattern.Should().Throw<ArgumentNullException>();
    }

    [Theory]
    [InlineData("%a%a%a%a%a%a%a%a%a%a%b")]
    [InlineData("%a%a%a%a%a%a%a%a%a%a%[b]")]
    [InlineData("%_%_%_%_%_%_%_%_%_%_%b")]
    public void ReturnsFalseQuickly_GivenPathologicalPattern(string pattern)
    {
        var input = new string('a', 10_000);
        var sw = System.Diagnostics.Stopwatch.StartNew();

        var result = input.Like(pattern);

        sw.Stop();
        result.Should().BeFalse();
        sw.ElapsedMilliseconds.Should().BeLessThan(1_000);
    }
}
