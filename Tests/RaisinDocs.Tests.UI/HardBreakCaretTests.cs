using System.Windows;
using System.Windows.Input;
using FluentAssertions;
using Xunit;

namespace RaisinDocs.Tests.UI;

/// <summary>
/// In visual mode the caret must not rest after a hard break's hidden <c>\</c>: it looks like the
/// end of the line, but anything inserted there pushes the <c>\</c> off the end of the line, where
/// it is no longer a hard break. Click, drag, typing and End always kept the caret before it; these
/// cover the keys that did not. See design/Hard Line Break Handling.md, item A9.
/// </summary>
public class HardBreakCaretTests
{
    private const int CanvasWidth = 800;
    private const int CanvasHeight = 600;

    private static DocsCanvas CreateCanvas(string text)
    {
        var canvas = new DocsCanvas();
        canvas.SetText(text);
        canvas.TestSetEditMode(DocsCanvas.EditMode.Visual);
        canvas.Measure(new Size(CanvasWidth, CanvasHeight));
        canvas.Arrange(new Rect(0, 0, CanvasWidth, CanvasHeight));
        canvas.TestComputeLayout();
        return canvas;
    }

    private static void CaretShouldBe(DocsCanvas canvas, int block, int offset)
    {
        canvas.TestCursorBlock.Should().Be(block);
        canvas.TestCursorOffset.Should().Be(offset);
    }

    // --- Navigation keys stop before the hidden marker ---

    [StaFact]
    public void Left_FromStartOfNextLine_StopsBeforeHardBreak()
    {
        var canvas = CreateCanvas("foo\\\nbar");
        canvas.TestSetCursor(1, 0);
        canvas.TestNavigate(Key.Left);
        CaretShouldBe(canvas, 0, 3);
    }

    [StaFact]
    public void CtrlLeft_FromStartOfNextLine_StopsBeforeHardBreak()
    {
        var canvas = CreateCanvas("foo\\\nbar");
        canvas.TestSetCursor(1, 0);
        canvas.TestNavigate(Key.Left, ctrl: true);
        CaretShouldBe(canvas, 0, 3);
    }

    [StaFact]
    public void CtrlRight_ToEndOfLine_StopsBeforeHardBreak_ThenMovesOn()
    {
        var canvas = CreateCanvas("foo\\\nbar");
        canvas.TestSetCursor(0, 0);

        canvas.TestNavigate(Key.Right, ctrl: true);
        CaretShouldBe(canvas, 0, 3);

        // From the visible end of the line the next word is on the next line; stepping onto the
        // hidden marker and being put back before it would leave the caret stuck.
        canvas.TestNavigate(Key.Right, ctrl: true);
        CaretShouldBe(canvas, 1, 0);
    }

    [StaFact]
    public void Down_WithGoalPastLineEnd_StopsBeforeHardBreak()
    {
        var canvas = CreateCanvas("a much longer line\n\nfoo\\\nbar");
        canvas.TestSetCursor(0, 18);
        canvas.TestNavigate(Key.Down);
        canvas.TestNavigate(Key.Down);
        CaretShouldBe(canvas, 2, 3);
    }

    [StaFact]
    public void Up_WithGoalPastLineEnd_StopsBeforeHardBreak()
    {
        var canvas = CreateCanvas("foo\\\na much longer line");
        canvas.TestSetCursor(1, 18);
        canvas.TestNavigate(Key.Up);
        CaretShouldBe(canvas, 0, 3);
    }

    // On the document's last line a "\" has no line to break before: it is shown, as text (B2),
    // and the caret goes past it like past any other character.

    [StaFact]
    public void CtrlEnd_OnLastLineEndingInBackslash_GoesPastIt()
    {
        var canvas = CreateCanvas("# title\nfoo\\");
        canvas.TestSetCursor(0, 2);
        canvas.TestNavigate(Key.End, ctrl: true);
        CaretShouldBe(canvas, 1, 4);
    }

    [StaFact]
    public void Right_BeforeBackslashOnLastLine_GoesPastIt()
    {
        var canvas = CreateCanvas("# title\nfoo\\");
        canvas.TestSetCursor(1, 3);
        canvas.TestNavigate(Key.Right);
        CaretShouldBe(canvas, 1, 4);
    }

    [StaFact]
    public void Right_BeforeHardBreak_MovesToNextLine()
    {
        var canvas = CreateCanvas("foo\\\nbar");
        canvas.TestSetCursor(0, 3);
        canvas.TestNavigate(Key.Right);
        CaretShouldBe(canvas, 1, 0);
    }

    [StaFact]
    public void TrailingSpacesHardBreak_LeftFromNextLine_StopsBeforeSpaces()
    {
        var canvas = CreateCanvas("foo  \nbar");
        canvas.TestSetCursor(1, 0);
        canvas.TestNavigate(Key.Left);
        CaretShouldBe(canvas, 0, 3);
    }

    // --- What gets inserted at the line end stays in front of the marker ---

    [StaFact]
    public void Paste_AfterLeftFromNextLine_KeepsHardBreak()
    {
        var canvas = CreateCanvas("foo\\\nbar");
        canvas.TestSetCursor(1, 0);
        canvas.TestNavigate(Key.Left);
        canvas.TestPaste("X");
        canvas.TestGetBlockText(0).Should().Be("fooX\\");
    }

    [StaFact]
    public void ToggleBold_AfterLeftFromNextLine_KeepsHardBreak()
    {
        var canvas = CreateCanvas("foo\\\nbar");
        canvas.TestSetCursor(1, 0);
        canvas.TestNavigate(Key.Left);
        canvas.ToggleBold();
        canvas.TestGetBlockText(0).Should().Be("foo****\\");
    }

    [StaFact]
    public void FgColor_AfterLeftFromNextLine_KeepsHardBreak()
    {
        var canvas = CreateCanvas("foo\\\nbar");
        canvas.TestSetCursor(1, 0);
        canvas.TestNavigate(Key.Left);
        canvas.InsertFgColor("red");
        canvas.TestGetBlockText(0).Should().StartWith("foo<!--@fg:red-->").And.EndWith("<!--/@fg-->\\");
    }

    // --- A link made from a selection that reaches the marker leaves the marker out ---

    [StaTheory]
    [InlineData(DocsCanvas.EditMode.Source)]
    [InlineData(DocsCanvas.EditMode.Visual)]
    public void LinkSelection_EndingAfterHardBreak_StopsBeforeIt(DocsCanvas.EditMode mode)
    {
        // "[foo\](url)" would escape the bracket: no link, and no hard break either.
        var canvas = CreateCanvas("foo\\\nbar");
        canvas.TestSetEditMode(mode);
        canvas.TestComputeLayout();
        canvas.TestSetSelection(0, 0, 0, 4);
        canvas.TestLinkSelection().Should().Be((0, 3, "foo"));
    }
}
