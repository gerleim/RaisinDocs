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

    // --- A5: plain Enter strips only a real hard break, and only one the caret is at or after ---

    private static string Text(DocsCanvas canvas) => canvas.GetText().Replace("\r\n", "\n");

    [StaTheory]
    [InlineData(DocsCanvas.EditMode.Source)]
    [InlineData(DocsCanvas.EditMode.Visual)]
    public void Enter_BeforeTheMarker_LeavesItEndingTheSecondHalf(DocsCanvas.EditMode mode)
    {
        var canvas = CreateCanvas("foo\\\nbar", mode);
        canvas.TestSetCursor(0, 1);

        canvas.TestHandleEnter();

        Text(canvas).Should().Be("f\n\noo\\\nbar");
    }

    [StaTheory]
    [InlineData(DocsCanvas.EditMode.Source, 4)]
    [InlineData(DocsCanvas.EditMode.Visual, 3)]
    public void Enter_AtTheMarker_StripsIt(DocsCanvas.EditMode mode, int caret)
    {
        // Source mode puts the caret after the visible "\", visual mode before the hidden one.
        var canvas = CreateCanvas("foo\\\nbar", mode);
        canvas.TestSetCursor(0, caret);

        canvas.TestHandleEnter();

        Text(canvas).Should().Be("foo\n\n\nbar");
    }

    [StaTheory]
    [InlineData(DocsCanvas.EditMode.Source)]
    [InlineData(DocsCanvas.EditMode.Visual)]
    public void Enter_InFencedCode_KeepsTrailingBackslash(DocsCanvas.EditMode mode)
    {
        var canvas = CreateCanvas("```\nC:\\dir\\\n```", mode);
        canvas.TestSetCursor(1, 7);

        canvas.TestHandleEnter();

        canvas.TestGetBlockText(1).Should().Be("C:\\dir\\");
    }

    [StaTheory]
    [InlineData(DocsCanvas.EditMode.Source)]
    [InlineData(DocsCanvas.EditMode.Visual)]
    public void Enter_AfterHeadingEndingInBackslash_KeepsIt(DocsCanvas.EditMode mode)
    {
        // A heading cannot hold a hard break, so its "\" is text.
        var canvas = CreateCanvas("# C:\\", mode);
        canvas.TestSetCursor(0, 5);

        canvas.TestHandleEnter();

        canvas.TestGetBlockText(0).Should().Be("# C:\\");
    }

    [StaTheory]
    [InlineData(DocsCanvas.EditMode.Source)]
    [InlineData(DocsCanvas.EditMode.Visual)]
    public void Enter_AfterEscapedBackslash_KeepsBoth(DocsCanvas.EditMode mode)
    {
        // "C:\\" is an escaped backslash, not a hard break.
        var canvas = CreateCanvas("C:\\\\", mode);
        canvas.TestSetCursor(0, 4);

        canvas.TestHandleEnter();

        canvas.TestGetBlockText(0).Should().Be("C:\\\\");
    }

    // --- A6: Shift+Enter adds a marker only where a break can go, and only when one is missing ---

    [StaTheory]
    [InlineData(DocsCanvas.EditMode.Source)]
    [InlineData(DocsCanvas.EditMode.Visual)]
    public void ShiftEnter_InFencedCode_EndsTheLineWithoutMarker(DocsCanvas.EditMode mode)
    {
        var canvas = CreateCanvas("```\ncode\n```", mode);
        canvas.TestSetCursor(1, 4);

        canvas.TestHandleEnter(shift: true);

        Text(canvas).Should().Be("```\ncode\n\n```");
    }

    [StaTheory]
    [InlineData(DocsCanvas.EditMode.Source)]
    [InlineData(DocsCanvas.EditMode.Visual)]
    public void ShiftEnter_InIndentedCode_EndsTheLineWithoutMarker(DocsCanvas.EditMode mode)
    {
        var canvas = CreateCanvas("    code", mode);
        canvas.TestSetCursor(0, 8);

        canvas.TestHandleEnter(shift: true);

        canvas.TestGetBlockText(0).Should().Be("    code");
    }

    [StaTheory]
    [InlineData(DocsCanvas.EditMode.Source)]
    [InlineData(DocsCanvas.EditMode.Visual)]
    public void ShiftEnter_AfterEscapedBackslash_AddsTheMarker(DocsCanvas.EditMode mode)
    {
        // "C:\\" ends in an escaped backslash, not a hard break.
        var canvas = CreateCanvas("C:\\\\", mode);
        canvas.TestSetCursor(0, 4);

        canvas.TestHandleEnter(shift: true);

        canvas.TestGetBlockText(0).Should().Be("C:\\\\\\");
    }

    [StaFact]
    public void ShiftEnter_AfterHardBreak_AddsNoSecondMarker()
    {
        var canvas = CreateCanvas("foo\\", DocsCanvas.EditMode.Source);
        canvas.TestSetCursor(0, 4);

        canvas.TestHandleEnter(shift: true);

        canvas.TestGetBlockText(0).Should().Be("foo\\");
    }

    [StaFact]
    public void ShiftEnter_AfterBreakInTheOtherStyle_AddsNoSecondMarker()
    {
        // Two trailing spaces are already a break when the style is the backslash.
        var canvas = CreateCanvas("foo  ", DocsCanvas.EditMode.Source);
        canvas.TestSetCursor(0, 5);

        canvas.TestHandleEnter(shift: true);

        canvas.TestGetBlockText(0).Should().Be("foo  ");
    }

    // --- A3: reflow keeps lines apart at a hard break, wherever its marker sits ---

    [StaTheory]
    [InlineData("<!--@fg:red-->hello\\<!--/@fg-->")]
    [InlineData("a <!--@fg:red-->hello\\<!--/@fg-->")]
    [InlineData("a <!--@fg:red-->hello  <!--/@fg-->")]
    public void Reflow_BreakBeforeColourClose_KeepsTheLinesApart(string line)
    {
        var canvas = CreateCanvas(line + "\nbar", DocsCanvas.EditMode.Source);

        canvas.ReflowAll();

        Text(canvas).Should().EndWith("<!--/@fg-->\nbar");
    }

    // --- B4: HTML paste writes its breaks in the document's style ---

    [StaTheory]
    [InlineData(DocsCanvas.HardBreakStyle.Backslash, "a\\\nb")]
    [InlineData(DocsCanvas.HardBreakStyle.TrailingSpaces, "a  \nb")]
    public void PastedHtml_UsesTheHardBreakSetting(DocsCanvas.HardBreakStyle style, string expected)
    {
        var canvas = CreateCanvas("");
        canvas.SetHardBreak(style);

        string? markdown = canvas.ConvertPastedHtml("<p>a<br>b</p>");

        markdown!.Replace("\r\n", "\n").TrimEnd('\n').Should().Be(expected);
    }

    // --- A2: "Convert to hard breaks" breaks the lines of paragraphs, and nothing else ---

    [StaTheory]
    [InlineData("a\nb\nc", "a\\\nb\\\nc")]
    [InlineData("- one\ntwo\nthree", "- one\\\ntwo\\\nthree")]
    [InlineData("foo\\\\\nbar", "foo\\\\\\\nbar")]
    [InlineData("# T\na\nb\n\n| a |\n|---|\n- x\n- y\n\n---", "# T\na\\\nb\n\n| a |\n|---|\n- x\n- y\n\n---")]
    [InlineData("```\na\nb\n```", "```\na\nb\n```")]
    public void ConvertToHardBreaks_BreaksOnlyParagraphLines(string text, string expected)
    {
        var canvas = CreateCanvas(text, DocsCanvas.EditMode.Source);

        canvas.ConvertToHardBreaks();

        Text(canvas).Should().Be(expected);
    }

    [StaFact]
    public void ConvertToHardBreaks_UsesTheHardBreakSetting()
    {
        var canvas = CreateCanvas("a\nb", DocsCanvas.EditMode.Source);
        canvas.SetHardBreak(DocsCanvas.HardBreakStyle.TrailingSpaces);

        canvas.ConvertToHardBreaks();

        Text(canvas).Should().Be("a  \nb");
    }

    [StaTheory]
    [InlineData("a\nb", true)]
    [InlineData("- one\n- two", false)]
    [InlineData("<!--@fg:red-->foo\\<!--/@fg-->\nbar", false)]
    [InlineData("# T\n\npara", false)]
    public void CanConvertToHardBreaks_OnlyWhereASoftBreakIs(string text, bool expected)
    {
        // An ordinary paragraph is one merged block; the command used to look only between blocks.
        CreateCanvas(text, DocsCanvas.EditMode.Source).CanConvertToHardBreaks.Should().Be(expected);
    }

    [StaFact]
    public void ConvertToHardBreaks_KeepsTheCaretOnItsCharacter()
    {
        var canvas = CreateCanvas("ab\ncd", DocsCanvas.EditMode.Source);
        canvas.TestSetCursor(0, 4); // between "c" and "d" of the merged block

        canvas.ConvertToHardBreaks();
        canvas.TestComputeLayout();

        Text(canvas).Should().Be("ab\\\ncd");
        string line = canvas.TestGetBlockText(canvas.TestCursorBlock);
        line[..canvas.TestCursorOffset].Should().EndWith("c");
    }

    // --- B2: visual mode hides a "\" only where it breaks the line ---

    [StaTheory]
    [InlineData("# Title\\", 0, 7)]                         // 1. ATX heading
    [InlineData("Title\\\n===", 0, 5)]                      // 2. setext heading
    [InlineData("foo\\\n# Next", 0, 3)]                     // 4. before a block that interrupts
    [InlineData("foo\\", 0, 3)]                             // 5. the document's last line
    [InlineData("- one\\\n- two", 0, 5)]                    // 6. before the next item
    [InlineData("- one\\", 0, 5)]                           // 7. the list's last line
    [InlineData("> quote\\", 0, 7)]                         // 8. the quote's last line
    [InlineData("| a | b |\n|---|---|\n| c | d\\", 2, 7)]   // 9. a table row's last cell
    [InlineData("> a\\\n> # h", 0, 3)]                      // a quote line before a heading in it
    public void BackslashWithNoLineToBreakBefore_IsShown(string text, int block, int offset)
    {
        var canvas = CreateCanvas(text);

        canvas.TestGetBlockText(block)[offset].Should().Be('\\');
        canvas.TestIsHiddenInVisual(block, offset).Should().BeFalse();
    }

    [StaTheory]
    [InlineData("foo\\\nbar", 0, 3)]
    [InlineData("- one\\\n  two", 0, 5)]
    [InlineData("- one\\\nlazy", 0, 5)]
    [InlineData("> a\\\n> b", 0, 3)]
    [InlineData("foo\\\n\nbar", 0, 3)]   // 3. before a blank line: hidden, as after Shift+Enter
    [InlineData("> a\\\n>", 0, 3)]
    public void BackslashThatBreaks_IsHidden(string text, int block, int offset)
    {
        var canvas = CreateCanvas(text);

        canvas.TestGetBlockText(block)[offset].Should().Be('\\');
        canvas.TestIsHiddenInVisual(block, offset).Should().BeTrue();
    }

    [StaFact]
    public void ShiftEnter_AtTheEndOfAParagraph_ShowsNoBackslash()
    {
        var canvas = CreateCanvas("foo");
        canvas.TestSetCursor(0, 3);

        canvas.TestHandleEnter(shift: true);
        canvas.TestComputeLayout();

        canvas.TestGetBlockText(0).Should().Be("foo\\");
        canvas.TestIsHiddenInVisual(0, 3).Should().BeTrue();
    }

    [StaFact]
    public void TrailingSpacesInAHeading_StayHidden()
    {
        // Spaces that break nothing render as nothing, unlike a "\".
        var canvas = CreateCanvas("# Title  ");

        canvas.TestIsHiddenInVisual(0, 7).Should().BeTrue();
        canvas.TestIsHiddenInVisual(0, 8).Should().BeTrue();
    }

    [StaFact]
    public void Backspace_AfterAShownBackslash_KeepsIt()
    {
        // The "\" ending the heading is text the user sees, not a break to delete with the join.
        var canvas = CreateCanvas("# T\\\nbar");
        canvas.TestSetCursor(1, 0);

        canvas.TestNavigate(Key.Back);

        canvas.TestGetBlockText(0).Should().Be("# T\\bar");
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
