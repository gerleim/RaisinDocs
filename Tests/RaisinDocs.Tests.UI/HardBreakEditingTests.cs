using System.Windows;
using System.Windows.Input;
using FluentAssertions;
using Xunit;

namespace RaisinDocs.Tests.UI;

/// <summary>
/// Edits around a hard break's marker - the trailing <c>\</c> or two spaces. In visual mode the
/// marker is hidden: it is the line break the user sees. See design/Hard Line Break Handling.md.
/// </summary>
public class HardBreakEditingTests
{
    private const int CanvasWidth = 800;
    private const int CanvasHeight = 600;

    private static DocsCanvas CreateCanvas(string text, DocsCanvas.EditMode mode = DocsCanvas.EditMode.Visual)
    {
        var canvas = new DocsCanvas();
        canvas.SetText(text);
        canvas.TestSetEditMode(mode);
        canvas.Measure(new Size(CanvasWidth, CanvasHeight));
        canvas.Arrange(new Rect(0, 0, CanvasWidth, CanvasHeight));
        canvas.TestComputeLayout();
        return canvas;
    }

    // --- A4: joining two lines in visual mode deletes the break, marker and all ---

    [StaTheory]
    [InlineData("\\")]
    [InlineData("  ")]
    public void Backspace_AtStartOfLineAfterHardBreak_JoinsWithoutMarker(string hardBreak)
    {
        var canvas = CreateCanvas($"foo{hardBreak}\nbar");
        canvas.TestSetCursor(1, 0);

        canvas.TestNavigate(Key.Back);

        canvas.TestBlockCount.Should().Be(1);
        canvas.TestGetBlockText(0).Should().Be("foobar");
        canvas.TestCursorBlock.Should().Be(0);
        canvas.TestCursorOffset.Should().Be(3);
    }

    [StaTheory]
    [InlineData("\\")]
    [InlineData("  ")]
    public void Delete_AtVisibleEndOfLineWithHardBreak_JoinsWithoutMarker(string hardBreak)
    {
        var canvas = CreateCanvas($"foo{hardBreak}\nbar");
        canvas.TestSetCursor(0, 3);

        canvas.TestNavigate(Key.Delete);

        canvas.TestBlockCount.Should().Be(1);
        canvas.TestGetBlockText(0).Should().Be("foobar");
        canvas.TestCursorBlock.Should().Be(0);
        canvas.TestCursorOffset.Should().Be(3);
    }

    [StaFact]
    public void Backspace_BeforePunctuation_DoesNotLeaveAnEscape()
    {
        // Left behind, the "\" would escape the "*" and the italics would be lost.
        var canvas = CreateCanvas("foo\\\n*x*");
        canvas.TestSetCursor(1, 0);

        canvas.TestNavigate(Key.Back);

        canvas.TestGetBlockText(0).Should().Be("foo*x*");
    }

    [StaFact]
    public void Backspace_OnEmptyLineAfterShiftEnter_RemovesTheBreak()
    {
        // The empty line is the break: deleting it takes the marker with it, as if Shift+Enter
        // had not been pressed.
        var canvas = CreateCanvas("foo\\\n");
        canvas.TestSetCursor(1, 0);

        canvas.TestNavigate(Key.Back);

        canvas.TestBlockCount.Should().Be(1);
        canvas.TestGetBlockText(0).Should().Be("foo");
        canvas.TestCursorOffset.Should().Be(3);
    }

    [StaFact]
    public void Backspace_InSourceMode_KeepsTheVisibleMarker()
    {
        // In source mode the "\" is text the user can see, and Backspace removes only the newline.
        var canvas = CreateCanvas("foo\\\nbar", DocsCanvas.EditMode.Source);
        canvas.TestSetCursor(1, 0);

        canvas.TestNavigate(Key.Back);

        canvas.TestGetBlockText(0).Should().Be("foo\\bar");
    }
}
