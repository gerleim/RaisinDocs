using FluentAssertions;
using Xunit;

namespace RaisinDocs.Tests;

public class VisualSelectionTests
{
    private static (ParsedBlock Parsed, BlockVisualMap Map) Parse(string text)
    {
        var parsed = MarkdownParser.Parse(_ => text, 1);
        return (parsed[0], BlockVisualMap.Compute(parsed[0], text, parsed, _ => text));
    }

    private static string Copy(string text, int from, int to)
    {
        var (parsed, map) = Parse(text);
        return VisualSelection.BlockSelectionText(parsed, map, text, from, to);
    }

    private static List<(string Open, string Content, string Close)> Constructs(string text)
    {
        var (parsed, _) = Parse(text);
        return VisualSelection.FindConstructs(parsed, text)
            .Select(c => (text.Substring(c.Open.Start, c.Open.Length),
                          text[c.ContentStart..c.ContentEnd],
                          text.Substring(c.Close.Start, c.Close.Length)))
            .ToList();
    }

    // --- Constructs ---

    [Fact]
    public void NestedEmphasis_PairsEachOpenerWithItsOwnCloser()
    {
        Constructs("**a *b* c**").Should().BeEquivalentTo(new[]
        {
            ("**", "a *b* c", "**"),
            ("*", "b", "*"),
        });
    }

    [Fact]
    public void TripleDelimiters_SplitIntoBoldAndItalic()
    {
        Constructs("***x***").Should().BeEquivalentTo(new[]
        {
            ("*", "**x**", "*"),
            ("**", "x", "**"),
        });
    }

    [Fact]
    public void StrikethroughCodeLinkAndColour_AreEachAConstruct()
    {
        Constructs("~~s~~ `c` [t](u) <!--@fg:red-->r<!--/@fg-->").Should().BeEquivalentTo(new[]
        {
            ("~~", "s", "~~"),
            ("`", "c", "`"),
            ("[", "t", "](u)"),
            ("<!--@fg:red-->", "r", "<!--/@fg-->"),
        });
    }

    [Fact]
    public void FencedCode_HasNoConstructs()
    {
        var lines = new[] { "```", "**not bold**", "```" };
        var parsed = MarkdownParser.Parse(i => lines[i], lines.Length);

        VisualSelection.FindConstructs(parsed[1], lines[1]).Should().BeEmpty();
    }

    // --- Copy text for one block ---

    [Fact]
    public void ContentInsideAConstruct_GetsBothMarkers()
    {
        Copy("**whole**", 2, 5).Should().Be("**who**");
    }

    [Fact]
    public void AConstructWhoseContentIsNotSelected_ContributesNoMarkers()
    {
        // The range ends after the opening "**" but before "b".
        Copy("a **b** c", 0, 4).Should().Be("a ");
    }

    [Fact]
    public void ReachingTheLastVisibleCharacter_TakesTrailingMarkup()
    {
        Copy("2*3=6 **x**", 0, 9).Should().Be("2*3=6 **x**");
    }

    [Fact]
    public void ReachingTheFirstVisibleCharacter_TakesTheBlockPrefix()
    {
        Copy("> quoted *it*", 2, 9).Should().Be("> quoted ");
    }

    [Fact]
    public void AnImageAtTheStart_IsNotPulledIntoASelectionAfterIt()
    {
        Copy("![alt](a.png) text", 14, 18).Should().Be("text");
    }

    [Fact]
    public void EmptyRange_IsEmpty()
    {
        Copy("**x**", 2, 2).Should().BeEmpty();
    }

    // --- The hard break ending the selection's last line (A7) ---

    private static string CopyLines(string[] lines, int startBlock, int startOffset, int endBlock, int endOffset)
    {
        var parsed = MarkdownParser.Parse(i => lines[i], lines.Length);
        var maps = parsed.Select((p, i) => BlockVisualMap.Compute(p, lines[i], parsed, j => lines[j])).ToList();
        return VisualSelection.BuildCopyText(i => lines[i], parsed, maps, startBlock, startOffset, endBlock, endOffset);
    }

    [Theory]
    [InlineData("foo\\", 1, 3, "oo")]
    [InlineData("foo\\", 0, 3, "foo")]
    [InlineData("foo  ", 0, 3, "foo")]
    public void ReachingTheLastVisibleCharacter_LeavesTheHardBreak(string text, int from, int to, string expected)
    {
        Copy(text, from, to).Should().Be(expected);
    }

    [Fact]
    public void ReachingTheLastVisibleCharacter_TakesTrailingMarkupButNotTheBreak()
    {
        Copy("**x**\\", 2, 3).Should().Be("**x**");
    }

    [Fact]
    public void AColourCloseAfterTheBreak_StillComesAlong()
    {
        Copy("<!--@fg:red-->x\\<!--/@fg-->", 14, 15).Should().Be("<!--@fg:red-->x<!--/@fg-->");
    }

    [Fact]
    public void AnEscapedBackslash_IsText()
    {
        Copy("C:\\\\", 0, 4).Should().Be("C:\\\\");
    }

    [Fact]
    public void AShownBackslash_IsCopied()
    {
        // With no line to break before, the "\" is shown as text (B2), and is copied like text.
        const string text = "# Title\\";
        var parsed = MarkdownParser.Parse(_ => text, 1);
        var map = BlockVisualMap.Compute(parsed[0], text, parsed, _ => text,
            nextLineContinues: MarkdownParser.NextLineContinues(parsed, 0, _ => text));

        VisualSelection.BlockSelectionText(parsed[0], map, text, 2, 8).Should().Be("# Title\\");
    }

    [Fact]
    public void ABreakBetweenSelectedLines_IsKept()
    {
        CopyLines(["foo\\", "bar\\"], 0, 0, 1, 3).Should().Be("foo\\\r\nbar");
    }
}
