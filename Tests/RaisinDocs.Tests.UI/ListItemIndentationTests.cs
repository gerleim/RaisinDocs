using System.Windows;
using FluentAssertions;
using Xunit;

namespace RaisinDocs.Tests.UI;

/// <summary>
/// A list item's content sits on the item's text column in visual mode, however it is laid out.
/// See design/List Item Indentation.md.
/// </summary>
public class ListItemIndentationTests
{
    private const int CanvasWidth = 800;
    private const int CanvasHeight = 600;

    private static DocsCanvas CreateCanvas(string text, int width = CanvasWidth)
    {
        var canvas = new DocsCanvas();
        canvas.SetText(text);
        canvas.TestSetEditMode(DocsCanvas.EditMode.Visual);
        canvas.Measure(new Size(width, CanvasHeight));
        canvas.Arrange(new Rect(0, 0, width, CanvasHeight));
        canvas.TestComputeLayout();
        return canvas;
    }

    private static int LineOf(DocsCanvas canvas, int block, int nth = 0)
    {
        int seen = 0;
        for (int i = 0; i < canvas.TestVisualLineCount; i++)
            if (canvas.TestGetVisualLineBlockIndex(i) == block && seen++ == nth)
                return i;
        throw new InvalidOperationException($"no visual line {nth} for block {block}");
    }

    private static int[] LinesOf(DocsCanvas canvas, int block) =>
        Enumerable.Range(0, canvas.TestVisualLineCount)
            .Where(i => canvas.TestGetVisualLineBlockIndex(i) == block).ToArray();

    // --- 1: continuation lines merged into one block are a joined group ---

    private const string TwoContinuations = "- item text\n  one two\n  three four";

    [StaFact]
    public void TwoContinuationLines_AreOneJoinedGroup()
    {
        var canvas = CreateCanvas(TwoContinuations);

        canvas.TestBlockCount.Should().Be(2, "the two continuation lines merge into one block");
        canvas.TestVisualLines[LineOf(canvas, 1)].Group.Should().NotBeNull(
            "this is the joined path the rest of this section tests");
    }

    [StaFact]
    public void TwoContinuationLines_StartOnTheItemsTextColumn()
    {
        var canvas = CreateCanvas(TwoContinuations);
        double itemText = canvas.TestGetVisualLineContentStartX(LineOf(canvas, 0));

        canvas.TestLineGlyphOriginXs(LineOf(canvas, 1))[0].Should().BeApproximately(itemText, 0.01,
            "a continuation belongs under the item's text, not at the margin");
    }

    [StaFact]
    public void TwoContinuationLines_StartWhereOneContinuationLineDoes()
    {
        var one = CreateCanvas("- item text\n  one two");
        var two = CreateCanvas(TwoContinuations);

        two.TestLineGlyphOriginXs(LineOf(two, 1))[0].Should().BeApproximately(
            one.TestLineGlyphOriginXs(LineOf(one, 1))[0], 0.01,
            "a second continuation line must not move the first one");
    }

    [StaFact]
    public void TwoContinuationLines_TheCaretSitsOnTheGlyphs()
    {
        var canvas = CreateCanvas(TwoContinuations);
        int vi = LineOf(canvas, 1);

        // "one two" comes before the soft break, so its characters and glyphs pair up one to one.
        var carets = canvas.TestLineVisibleOffsetXs(vi).Take(7).ToList();
        var glyphs = canvas.TestLineGlyphLeftEdges(vi);
        for (int k = 0; k < carets.Count; k++)
            carets[k].X.Should().BeApproximately(glyphs[k], 0.01, $"character {k} of \"one two\"");
    }

    [StaFact]
    public void TwoContinuationLines_AClickLandsOnTheCharacterUnderIt()
    {
        var canvas = CreateCanvas(TwoContinuations);
        int vi = LineOf(canvas, 1);
        double y = canvas.TestGetLineYPosition(vi) + 2;
        var glyphs = canvas.TestLineGlyphLeftEdges(vi);

        // Just right of the middle of "n", the second character: the caret goes after it.
        canvas.HitTestToPosition(new Point((glyphs[1] + glyphs[2]) / 2 + 0.6, y), out int block, out int offset);

        block.Should().Be(1);
        canvas.TestGetBlockText(1)[..offset].Should().Be("  on");
    }

    [StaFact]
    public void TwoLongContinuationLines_WrapInsideTheWidth()
    {
        string words = string.Join(' ', Enumerable.Repeat("alpha beta gamma delta", 8));
        var canvas = CreateCanvas($"- item\n  {words}\n  {words}", width: 500);
        var lines = LinesOf(canvas, 1);
        lines.Length.Should().BeGreaterThan(2, "the continuation has to wrap for this test");

        double rightEdge = 500 - DocsCanvas._padding;
        foreach (int vi in lines)
        {
            string joined = canvas.TestVisualLines[vi].Group!.JoinedText;
            var stops = canvas.TestLineVisibleOffsetXs(vi);
            // The last visible character may be the space the line broke at, which hangs.
            var last = stops.Last(s => joined[s.Offset] != ' ');
            last.X.Should().BeLessThan(rightEdge, $"line {vi} wraps against the width left after the indent");
        }
    }

    [StaFact]
    public void ATopLevelParagraphGroup_StaysAtTheMargin()
    {
        var canvas = CreateCanvas("one two\nthree four");

        canvas.TestVisualLines[LineOf(canvas, 0)].Group.Should().NotBeNull();
        canvas.TestLineGlyphOriginXs(LineOf(canvas, 0))[0].Should().BeApproximately(DocsCanvas._padding, 0.01);
    }
}
