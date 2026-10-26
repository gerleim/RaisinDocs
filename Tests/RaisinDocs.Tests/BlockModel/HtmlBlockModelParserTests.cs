using FluentAssertions;
using Xunit;
using System.Text;

namespace RaisinDocs.Tests.BlockModel;

public class HtmlBlockModelParserTests
{
    // --- Block Structure Tests ---

    [Fact]
    public void ParseBlockStructure_SimpleHeader_CreatesHeaderBlock()
    {
        var html = "<h3>Title</h3>";
        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);

        blocks.Should().HaveCount(1);
        blocks[0].Kind.Should().Be(BlockKind.Heading3);
        blocks[0].Content.Should().HaveCount(1);
        blocks[0].Content[0].Text.Should().Be("Title");
    }

    [Fact]
    public void ParseBlockStructure_AllHeaderLevels_CreateCorrectKinds()
    {
        for (int level = 1; level <= 6; level++)
        {
            var html = $"<h{level}>Heading {level}</h{level}>";
            var blocks = HtmlBlockModelParser.ParseBlockStructure(html);

            blocks.Should().HaveCount(1);
            var expectedKind = level switch
            {
                1 => BlockKind.Heading1,
                2 => BlockKind.Heading2,
                3 => BlockKind.Heading3,
                4 => BlockKind.Heading4,
                5 => BlockKind.Heading5,
                6 => BlockKind.Heading6,
                _ => throw new ArgumentOutOfRangeException(nameof(level)),
            };
            blocks[0].Kind.Should().Be(expectedKind);
        }
    }

    [Fact]
    public void ParseBlockStructure_SimpleParagraph_CreatesParagraphBlock()
    {
        var html = "<p>Hello world</p>";
        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);

        blocks.Should().HaveCount(1);
        blocks[0].Kind.Should().Be(BlockKind.Paragraph);
        blocks[0].Content.Should().HaveCount(1);
        blocks[0].Content[0].Text.Should().Be("Hello world");
    }

    [Fact]
    public void ParseBlockStructure_MultipleParagraphs_CreatesMultipleBlocks()
    {
        var html = "<p>Para 1</p><p>Para 2</p>";
        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);

        blocks.Should().HaveCount(2);
        blocks[0].Kind.Should().Be(BlockKind.Paragraph);
        blocks[1].Kind.Should().Be(BlockKind.Paragraph);
        blocks[0].Content[0].Text.Should().Be("Para 1");
        blocks[1].Content[0].Text.Should().Be("Para 2");
    }

    [Fact]
    public void ParseBlockStructure_HeaderFollowedByParagraph_CreatesSeparateBlocks()
    {
        var html = "<h3>RPG.net</h3><p>Nothing substantial.</p>";
        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);

        blocks.Should().HaveCount(2);
        blocks[0].Kind.Should().Be(BlockKind.Heading3);
        blocks[0].Content[0].Text.Should().Be("RPG.net");
        blocks[1].Kind.Should().Be(BlockKind.Paragraph);
        blocks[1].Content[0].Text.Should().Be("Nothing substantial.");
    }

    // --- Inline Content Tests ---

    [Fact]
    public void ParseInlineContent_PlainText_CreatesSimpleSegment()
    {
        var html = "Simple text";
        var inline = HtmlBlockModelParser.ParseInlineContent(html, BlockKind.Paragraph);

        inline.Should().HaveCount(1);
        inline[0].Text.Should().Be("Simple text");
        inline[0].Format.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void ParseInlineContent_StrongTag_SetsBoldFormat()
    {
        var html = "<strong>bold text</strong>";
        var inline = HtmlBlockModelParser.ParseInlineContent(html, BlockKind.Paragraph);

        inline.Should().HaveCount(1);
        inline[0].Text.Should().Be("bold text");
        inline[0].Format.Bold.Should().BeTrue();
    }

    [Fact]
    public void ParseInlineContent_BTag_SetsBoldFormat()
    {
        var html = "<b>bold text</b>";
        var inline = HtmlBlockModelParser.ParseInlineContent(html, BlockKind.Paragraph);

        inline.Should().HaveCount(1);
        inline[0].Text.Should().Be("bold text");
        inline[0].Format.Bold.Should().BeTrue();
    }

    [Fact]
    public void ParseInlineContent_EmTag_SetsItalicFormat()
    {
        var html = "<em>italic text</em>";
        var inline = HtmlBlockModelParser.ParseInlineContent(html, BlockKind.Paragraph);

        inline.Should().HaveCount(1);
        inline[0].Text.Should().Be("italic text");
        inline[0].Format.Italic.Should().BeTrue();
    }

    [Fact]
    public void ParseInlineContent_ITag_SetsItalicFormat()
    {
        var html = "<i>italic text</i>";
        var inline = HtmlBlockModelParser.ParseInlineContent(html, BlockKind.Paragraph);

        inline.Should().HaveCount(1);
        inline[0].Text.Should().Be("italic text");
        inline[0].Format.Italic.Should().BeTrue();
    }

    [Fact]
    public void ParseInlineContent_SpanWithColorStyle_ExtractsColorCorrectly()
    {
        var html = "<span style='color:red'>colored text</span>";
        var inline = HtmlBlockModelParser.ParseInlineContent(html, BlockKind.Paragraph);

        inline.Should().HaveCount(1);
        inline[0].Text.Should().Be("colored text");
        inline[0].Format.ForegroundColor.Should().NotBeNull();
        inline[0].Format.ForegroundColor?.R.Should().Be(255);
        inline[0].Format.ForegroundColor?.G.Should().Be(0);
        inline[0].Format.ForegroundColor?.B.Should().Be(0);
    }

    [Fact]
    public void ParseInlineContent_SpanWithHexColor_ExtractsColorCorrectly()
    {
        var html = "<span style='color:#FF0000'>red text</span>";
        var inline = HtmlBlockModelParser.ParseInlineContent(html, BlockKind.Paragraph);

        inline.Should().HaveCount(1);
        inline[0].Text.Should().Be("red text");
        inline[0].Format.ForegroundColor?.R.Should().Be(255);
        inline[0].Format.ForegroundColor?.G.Should().Be(0);
        inline[0].Format.ForegroundColor?.B.Should().Be(0);
    }

    [Fact]
    public void ParseInlineContent_BrTag_MarksHardBreak()
    {
        var html = "Line 1<br>Line 2";
        var inline = HtmlBlockModelParser.ParseInlineContent(html, BlockKind.Paragraph);

        inline.Should().HaveCount(2);
        inline[0].Text.Should().Be("Line 1");
        inline[0].FollowedByHardBreak.Should().BeTrue();
        inline[1].Text.Should().Be("Line 2");
        inline[1].FollowedByHardBreak.Should().BeFalse();
    }

    [Fact]
    public void ParseInlineContent_BrTagSelfClosing_MarksHardBreak()
    {
        var html = "Line 1<br/>Line 2";
        var inline = HtmlBlockModelParser.ParseInlineContent(html, BlockKind.Paragraph);

        inline.Should().HaveCount(2);
        inline[0].FollowedByHardBreak.Should().BeTrue();
    }

    [Fact]
    public void ParseInlineContent_MixedFormatting_PreservesAllStyles()
    {
        var html = "Text with <strong>bold</strong> and <em>italic</em>";
        var inline = HtmlBlockModelParser.ParseInlineContent(html, BlockKind.Paragraph);

        // Parser creates separate segments at each tag boundary
        inline.Should().HaveCountGreaterThanOrEqualTo(3);

        // Find the bold segment
        var boldSegment = inline.FirstOrDefault(s => s.Format.Bold);
        boldSegment.Should().NotBeNull();
        boldSegment!.Text.Should().Be("bold");

        // Find the italic segment
        var italicSegment = inline.FirstOrDefault(s => s.Format.Italic);
        italicSegment.Should().NotBeNull();
        italicSegment!.Text.Should().Contain("italic");
    }

    [Fact]
    public void ParseInlineContent_WhitespaceCollapse_NormalizesMultipleSpaces()
    {
        var html = "Text   with    multiple     spaces";
        var inline = HtmlBlockModelParser.ParseInlineContent(html, BlockKind.Paragraph);

        inline.Should().HaveCount(1);
        inline[0].Text.Should().Be("Text with multiple spaces");
    }

    // --- Markdown Conversion Tests ---

    [Fact]
    public void ConvertToMarkdown_SimpleHeader_FormatsWithHashes()
    {
        var blocks = new List<BlockElement>
        {
            new BlockElement
            {
                Kind = BlockKind.Heading3,
                Content = new List<InlineContent>
                {
                    new InlineContent { Text = "Title" }
                }
            }
        };

        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        markdown.Should().Contain("### Title");
    }

    [Fact]
    public void ConvertToMarkdown_Paragraph_FormatsAsText()
    {
        var blocks = new List<BlockElement>
        {
            new BlockElement
            {
                Kind = BlockKind.Paragraph,
                Content = new List<InlineContent>
                {
                    new InlineContent { Text = "Simple paragraph" }
                }
            }
        };

        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        markdown.Should().Contain("Simple paragraph");
    }

    [Fact]
    public void ConvertToMarkdown_HeaderThenParagraph_StaysAdjacent()
    {
        var blocks = new List<BlockElement>
        {
            new BlockElement
            {
                Kind = BlockKind.Heading3,
                Content = new List<InlineContent>
                {
                    new InlineContent { Text = "Title" }
                }
            },
            new BlockElement
            {
                Kind = BlockKind.Paragraph,
                Content = new List<InlineContent>
                {
                    new InlineContent { Text = "Content" }
                }
            }
        };

        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        // No blank line, on purpose. A heading is a leaf block, so the paragraph after it cannot
        // become a lazy continuation the way one after a list item or another paragraph can - it
        // renders at the margin either way. Blocks are kept adjacent unless the separator changes
        // what is rendered, so pasted content is not padded with lines it never had.
        markdown.Should().Be("### Title\nContent");
    }

    [Fact]
    public void ConvertToMarkdown_ParagraphWithBold_AppliesBoldFormatting()
    {
        var blocks = new List<BlockElement>
        {
            new BlockElement
            {
                Kind = BlockKind.Paragraph,
                Content = new List<InlineContent>
                {
                    new InlineContent
                    {
                        Text = "important",
                        Format = new InlineFormat { Bold = true }
                    }
                }
            }
        };

        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        markdown.Should().Contain("**important**");
    }

    [Fact]
    public void ConvertToMarkdown_ParagraphWithColor_PreservesColorTag()
    {
        var blocks = new List<BlockElement>
        {
            new BlockElement
            {
                Kind = BlockKind.Paragraph,
                Content = new List<InlineContent>
                {
                    new InlineContent
                    {
                        Text = "red text",
                        Format = new InlineFormat { ForegroundColor = new RgbColor(255, 0, 0) }
                    }
                }
            }
        };

        var settings = new MarkdownOutputSettings { PreserveColors = true };
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks, settings);

        markdown.Should().Contain("<!--@fg:red-->");
        markdown.Should().Contain("red text");
        markdown.Should().Contain("<!--/@fg-->");
    }

    [Fact]
    public void ConvertToMarkdown_ParagraphWithHardBreak_UsesBackslashByDefault()
    {
        var blocks = new List<BlockElement>
        {
            new BlockElement
            {
                Kind = BlockKind.Paragraph,
                Content = new List<InlineContent>
                {
                    new InlineContent { Text = "Line 1", FollowedByHardBreak = true },
                    new InlineContent { Text = "Line 2" }
                }
            }
        };

        var settings = new MarkdownOutputSettings { HardBreak = DocsCanvas.HardBreakStyle.Backslash };
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks, settings);

        markdown.Should().Contain("Line 1\\");
        var lines = markdown.Split('\n');
        lines.Should().HaveCountGreaterThanOrEqualTo(2);
    }

    [Fact]
    public void ConvertToMarkdown_ParagraphWithHardBreak_UsesTrailingSpaces()
    {
        var blocks = new List<BlockElement>
        {
            new BlockElement
            {
                Kind = BlockKind.Paragraph,
                Content = new List<InlineContent>
                {
                    new InlineContent { Text = "Line 1", FollowedByHardBreak = true },
                    new InlineContent { Text = "Line 2" }
                }
            }
        };

        var settings = new MarkdownOutputSettings { HardBreak = DocsCanvas.HardBreakStyle.TrailingSpaces };
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks, settings);

        // Line 1 should have trailing spaces before the newline
        markdown.Should().Contain("Line 1  ");
    }

    // --- Integration Tests ---

    [Fact]
    public void FullPipeline_HeaderFollowedByParagraph_KeepsSeparate()
    {
        var html = "<h3>RPG.net</h3><p>Nothing substantial.</p>";

        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        var lines = markdown.Split('\n').Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        lines.Should().HaveCountGreaterThanOrEqualTo(2);
        lines[0].Should().Contain("### RPG.net");
        lines[1].Should().Contain("Nothing substantial.");
    }

    [Fact]
    public void FullPipeline_HeaderWithFormattedParagraph_PreservesFormatting()
    {
        var html = "<h2>Title</h2><p>Text with <strong>bold</strong> and <em>italic</em></p>";

        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        markdown.Should().Contain("## Title");
        markdown.Should().Contain("**bold**");
        markdown.Should().Contain("*italic*");
    }

    [Fact]
    public void FullPipeline_ParagraphWithColor_PreservesColorAndStructure()
    {
        var html = "<p><span style='color:#FF0000'>Red</span> and normal</p>";

        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);
        var settings = new MarkdownOutputSettings { PreserveColors = true };
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks, settings);

        // Color is converted to color name if available ("red" instead of "#FF0000")
        markdown.Should().Contain("<!--@fg:");
        markdown.Should().Contain("-->Red<!--/@fg-->");
        markdown.Should().Contain("and normal");
    }

    // --- Phase 2: Lists Tests ---

    [Fact]
    public void ParseBlockStructure_SimpleUnorderedList_CreatesListBlock()
    {
        var html = "<ul><li>Item 1</li><li>Item 2</li></ul>";
        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);

        blocks.Should().HaveCount(1);
        blocks[0].Kind.Should().Be(BlockKind.UnorderedListItem);
        blocks[0].NestedBlocks.Should().HaveCount(2);
        blocks[0].NestedBlocks![0].Content[0].Text.Should().Be("Item 1");
        blocks[0].NestedBlocks![1].Content[0].Text.Should().Be("Item 2");
    }

    [Fact]
    public void ParseBlockStructure_SimpleOrderedList_CreatesOrderedListBlock()
    {
        var html = "<ol><li>First</li><li>Second</li></ol>";
        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);

        blocks.Should().HaveCount(1);
        blocks[0].Kind.Should().Be(BlockKind.OrderedListItem);
        blocks[0].NestedBlocks.Should().HaveCount(2);
        blocks[0].NestedBlocks![0].Content[0].Text.Should().Be("First");
        blocks[0].NestedBlocks![1].Content[0].Text.Should().Be("Second");
    }

    [Fact]
    public void ParseBlockStructure_SimpleBlockquote_CreatesBlockquoteBlock()
    {
        var html = "<blockquote>A wise quote</blockquote>";
        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);

        blocks.Should().HaveCount(1);
        blocks[0].Kind.Should().Be(BlockKind.Blockquote);
        blocks[0].Content.Should().HaveCount(1);
        blocks[0].Content[0].Text.Should().Be("A wise quote");
    }

    [Fact]
    public void ParseBlockStructure_ListWithFormattedItems_PreservesFormatting()
    {
        var html = "<ul><li>Item with <strong>bold</strong></li></ul>";
        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);

        blocks.Should().HaveCount(1);
        blocks[0].NestedBlocks.Should().HaveCount(1);
        var item = blocks[0].NestedBlocks![0];

        // Should have multiple segments: "Item with ", "bold"
        item.Content.Should().HaveCountGreaterThanOrEqualTo(1);
        var boldSegment = item.Content.FirstOrDefault(s => s.Format.Bold);
        boldSegment.Should().NotBeNull();
        boldSegment!.Text.Should().Be("bold");
    }

    [Fact]
    public void ConvertToMarkdown_UnorderedList_FormatsWithDashes()
    {
        var blocks = new List<BlockElement>
        {
            new BlockElement
            {
                Kind = BlockKind.UnorderedListItem,
                NestedBlocks = new List<BlockElement>
                {
                    new BlockElement
                    {
                        Kind = BlockKind.UnorderedListItem,
                        Content = new List<InlineContent>
                        {
                            new InlineContent { Text = "Item 1" }
                        }
                    },
                    new BlockElement
                    {
                        Kind = BlockKind.UnorderedListItem,
                        Content = new List<InlineContent>
                        {
                            new InlineContent { Text = "Item 2" }
                        }
                    }
                }
            }
        };

        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        markdown.Should().Contain("- Item 1");
        markdown.Should().Contain("- Item 2");
    }

    [Fact]
    public void ConvertToMarkdown_OrderedList_FormatsWithNumbers()
    {
        var blocks = new List<BlockElement>
        {
            new BlockElement
            {
                Kind = BlockKind.OrderedListItem,
                NestedBlocks = new List<BlockElement>
                {
                    new BlockElement
                    {
                        Kind = BlockKind.OrderedListItem,
                        Content = new List<InlineContent>
                        {
                            new InlineContent { Text = "First" }
                        }
                    },
                    new BlockElement
                    {
                        Kind = BlockKind.OrderedListItem,
                        Content = new List<InlineContent>
                        {
                            new InlineContent { Text = "Second" }
                        }
                    }
                }
            }
        };

        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        markdown.Should().Contain("1. First");
        markdown.Should().Contain("2. Second");
    }

    [Fact]
    public void ConvertToMarkdown_Blockquote_FormatsWithGreaterThan()
    {
        var blocks = new List<BlockElement>
        {
            new BlockElement
            {
                Kind = BlockKind.Blockquote,
                Content = new List<InlineContent>
                {
                    new InlineContent { Text = "A famous quote" }
                }
            }
        };

        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        markdown.Should().Contain("> A famous quote");
    }

    [Fact]
    public void FullPipeline_NestedList_ThreeLevels_IndentsEachLevel()
    {
        // A list nested inside an <li> used to be flattened into that item's own inline text,
        // so all three levels came out concatenated on one line as "- Level 1Level 2Level 3".
        var html = "<ul><li>Level 1<ul><li>Level 2<ul><li>Level 3</li></ul></li></ul></li></ul>";
        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        markdown.Should().Be("- Level 1\n  - Level 2\n    - Level 3");
    }

    [Fact]
    public void FullPipeline_NestedList_SiblingsResumeAtOuterLevel()
    {
        var html = "<ul><li>A<ul><li>A1</li><li>A2</li></ul></li><li>B</li></ul>";
        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        markdown.Should().Be("- A\n  - A1\n  - A2\n- B");
    }

    [Fact]
    public void FullPipeline_NestedOrderedList_NumbersEachLevelIndependently()
    {
        // The outer list resumes at 2 after the nested one, rather than counting its lines.
        var html = "<ol><li>One<ol><li>One.a</li></ol></li><li>Two</li></ol>";
        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        markdown.Should().Be("1. One\n  1. One.a\n2. Two");
    }

    [Fact]
    public void FullPipeline_NestedList_OrderedInsideUnordered_KeepsEachMarker()
    {
        var html = "<ul><li>Bullet<ol><li>Num</li></ol></li></ul>";
        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        markdown.Should().Be("- Bullet\n  1. Num");
    }

    [Fact]
    public void FullPipeline_ListFollowedByParagraph_HasBlankLineSoItIsNotAContinuation()
    {
        // Without the blank line "after" is a lazy continuation of the list item, and visual mode
        // draws it indented at the item's content column - it reads as part of the bullet rather
        // than as the separate paragraph the HTML said it was.
        var html = "<ul><li>A</li></ul><p>after</p>";
        var markdown = HtmlBlockModelParser.ConvertHtmlToMarkdown(html);

        markdown.Should().Be("- A\n\nafter");
    }

    [Fact]
    public void FullPipeline_ListFollowedByHeading_StaysAdjacent()
    {
        // Only paragraphs get absorbed. A heading interrupts a list item on its own, so no blank
        // line is added - see ConvertToMarkdown_ListThenHrThenHeading_NoEmptyLinesBetweenBlocks.
        var html = "<ul><li>A</li></ul><h2>Title</h2>";
        var markdown = HtmlBlockModelParser.ConvertHtmlToMarkdown(html);

        markdown.Should().Be("- A\n## Title");
    }

    [Fact]
    public void FullPipeline_ListFollowedByParagraph_SeparatesBlocks()
    {
        var html = "<ul><li>Item</li></ul><p>After list</p>";
        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        var lines = markdown.Split('\n').Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        lines.Should().HaveCountGreaterThanOrEqualTo(2);
        lines[0].Should().Contain("- Item");
        lines.Should().ContainSingle(l => l.Contains("After list"));
    }

    [Fact]
    public void FullPipeline_HeaderBlockquoteParagraph_AllSeparated()
    {
        var html = "<h2>Title</h2><blockquote>Quote</blockquote><p>Text</p>";
        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        markdown.Should().Contain("## Title");
        markdown.Should().Contain("> Quote");
        markdown.Should().Contain("Text");

        var lines = markdown.Split('\n').Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        lines.Should().HaveCountGreaterThanOrEqualTo(3);
    }

    [Fact]
    public void FullPipeline_BlockquoteWithTwoParagraphs_KeepsThemApart()
    {
        // Parsed as one run of inline content, the two paragraphs came out as "> Line oneLine two".
        var html = "<blockquote><p>Line one</p><p>Line two</p></blockquote>";
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(HtmlBlockModelParser.ParseBlockStructure(html));

        markdown.Should().Be("> Line one\n>\n> Line two");
    }

    [Fact]
    public void FullPipeline_BlockquoteWithOneParagraph_IsASingleLine()
    {
        var html = "<blockquote>\n<p>Only <strong>one</strong></p>\n</blockquote>";
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(HtmlBlockModelParser.ParseBlockStructure(html));

        markdown.Should().Be("> Only **one**");
    }

    [Fact]
    public void FullPipeline_BlockquoteLooseTextThenParagraph_BothKept()
    {
        var html = "<blockquote>Intro<p>Body</p></blockquote>";
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(HtmlBlockModelParser.ParseBlockStructure(html));

        markdown.Should().Be("> Intro\n>\n> Body");
    }

    [Fact]
    public void FullPipeline_BlockquoteParagraphs_ParseBackAsOneQuote()
    {
        var html = "<blockquote><p>Line one</p><p>Line two</p></blockquote>";
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(HtmlBlockModelParser.ParseBlockStructure(html));

        var doc = new Document();
        doc.Paste(markdown);
        var kinds = MarkdownParser.Parse(doc.GetBlockText, doc.BlockCount).Select(b => b.Kind);

        doc.BlockCount.Should().Be(3);
        kinds.Should().AllBeEquivalentTo(BlockKind.Blockquote);
    }

    [Fact]
    public void FullPipeline_ListWithFormattedItems_PreservesFormatting()
    {
        var html = "<ul><li>Item with <strong>bold</strong> text</li></ul>";
        var blocks = HtmlBlockModelParser.ParseBlockStructure(html);
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        markdown.Should().Contain("- Item with");
        markdown.Should().Contain("**bold**");
        markdown.Should().Contain("text");
    }

    [Fact]
    public void RealWorldContent_LegWrackAnalysis_ParsesCorrectly()
    {
        // This test uses real clipboard content from a web page (leg-wrack-analysis.html)
        // to verify the parser handles real-world HTML structure
        string htmlFragment = File.ReadAllText(
            Path.Combine(Path.GetDirectoryName(typeof(HtmlBlockModelParserTests).Assembly.Location) ?? "",
                "../../../BlockModel/leg_wrack_test.html"));

        if (string.IsNullOrEmpty(htmlFragment))
        {
            // Skip test if file not found
            return;
        }

        var blocks = HtmlBlockModelParser.ParseBlockStructure(htmlFragment);
        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        // Basic sanity checks
        blocks.Should().NotBeEmpty("Should parse blocks from HTML");
        markdown.Should().NotBeNullOrEmpty("Should generate markdown");
        markdown.Length.Should().BeGreaterThan(100, "Should produce substantial output");

        // Verify it contains expected elements
        markdown.Should().ContainAny("# ", "## ", "### ", "- ", "1. ", "> ")
            .And.Subject.Should().Contain("Effects");

        // Save markdown output for inspection
        string outFile = Path.Combine(
            Path.GetDirectoryName(typeof(HtmlBlockModelParserTests).Assembly.Location) ?? "",
            "../../../BlockModel/leg_wrack_output.md");
        File.WriteAllText(outFile, markdown);
    }

    [Fact]
    public void ConvertToMarkdown_ListThenHrThenHeading_NoEmptyLinesBetweenBlocks()
    {
        // This tests the specific case from leg-wrack-analysis where we have:
        // <ul><li>...</li></ul>
        // <hr>
        // <h2>...</h2>
        //
        // The markdown should NOT have empty lines between these blocks
        // because browsers don't display them anyway.

        var html = @"
<ul>
<li><strong>Physical rolls that require movement are reduced to a chance die.</strong></li>
</ul>
<hr>
<h2>Knocked Down Tilt</h2>";

        var markdown = HtmlBlockModelParser.ConvertHtmlToMarkdown(html);

        markdown.Should().NotBeNull("Should parse HTML to markdown");

        // Split into lines
        var lines = markdown!.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

        // Find the list item line
        var listItemLine = lines.FirstOrDefault(l => l.StartsWith("- "));
        listItemLine.Should().NotBeNull("Should have list item");

        // Find the HR line
        var hrLine = lines.FirstOrDefault(l => l == "---");
        hrLine.Should().NotBeNull("Should have horizontal rule");

        // Find the heading line
        var headingLine = lines.FirstOrDefault(l => l.StartsWith("## "));
        headingLine.Should().NotBeNull("Should have heading");

        // Get indices
        int listIdx = Array.IndexOf(lines, listItemLine);
        int hrIdx = Array.IndexOf(lines, hrLine);
        int headingIdx = Array.IndexOf(lines, headingLine);

        // Verify they're in order
        listIdx.Should().BeLessThan(hrIdx, "List should come before HR");
        hrIdx.Should().BeLessThan(headingIdx, "HR should come before heading");

        // Verify no empty lines between them
        // Between list and HR: should be adjacent (hrIdx == listIdx + 1)
        (hrIdx - listIdx).Should().Be(1, "HR should immediately follow list (no empty lines)");

        // Between HR and heading: should be adjacent (headingIdx == hrIdx + 1)
        (headingIdx - hrIdx).Should().Be(1, "Heading should immediately follow HR (no empty lines)");
    }

    [Fact]
    public void ConvertToMarkdown_TwoConsecutiveParagraphs_BlankLineBetween()
    {
        // Paragraphs SHOULD be separated by blank lines (CommonMark spec)
        var blocks = new List<BlockElement>
        {
            new BlockElement
            {
                Kind = BlockKind.Paragraph,
                Content = new() { new InlineContent { Text = "First paragraph" } }
            },
            new BlockElement
            {
                Kind = BlockKind.Paragraph,
                Content = new() { new InlineContent { Text = "Second paragraph" } }
            }
        };

        var markdown = HtmlBlockModelParser.ConvertToMarkdown(blocks);

        var lines = markdown.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

        // Should have: "First paragraph", "", "Second paragraph"
        lines.Should().HaveCount(3, "Should have 3 lines: para1, blank, para2");
        lines[0].Should().Be("First paragraph");
        lines[1].Should().Be("", "Should have blank line between paragraphs");
        lines[2].Should().Be("Second paragraph");
    }

    [Fact]
    public void Integration_Document_Paste_ActualClipboardContent_NoEmptyLines()
    {
        // This test uses the ACTUAL clipboard content from Chrome (CF_HTML format)
        var cfHtml = @"Version:0.9
StartHTML:0000000185
EndHTML:0000001903
StartFragment:0000000221
EndFragment:0000001867
SourceURL:file:///D:/Sources/Raisin/RaisinDocs/design/leg-wrack-analysis2.html
<html>
<body>
<!--StartFragment--><ul style=""color: rgb(0, 0, 0); font-family: &quot;Times New Roman&quot;;""><li data-section-id=""1ylqh14"" data-start=""509"" data-end=""580""><strong data-start=""511"" data-end=""580"">Physical rolls that require movement are reduced to a chance die.</strong></li></ul><hr data-start=""582"" data-end=""585"" style=""font-family: &quot;Times New Roman&quot;;""><h2 data-section-id=""dlj78x"" data-start=""587"" data-end=""607"" style=""color: rgb(0, 0, 0);"">Knocked Down Tilt</h2><!--EndFragment-->
</body>
</html>";

        // Convert HTML to markdown using the new parser
        var settings = new MarkdownOutputSettings { PreserveColors = true };
        var markdown = HtmlBlockModelParser.ConvertHtmlToMarkdown(cfHtml, settings);

        // Verify the conversion is correct
        markdown.Should().NotBeNullOrEmpty();

        // Parse into document and verify structure
        var doc = new Document();
        doc.Paste(markdown!);

        // Verify we have exactly 3 blocks (no empty lines added)
        doc.BlockCount.Should().Be(3);

        // Verify each block is what we expect
        doc.GetBlockText(0).Should().Be("- Physical rolls that require movement are reduced to a chance die.");
        doc.GetBlockText(1).Should().Be("---");
        doc.GetBlockText(2).Should().Be("## Knocked Down Tilt");
    }

    [Fact]
    public void Integration_Document_Paste_ListThenHrThenHeading_NoEmptyLines()
    {
        // Integration test: HTML → ConvertHtmlToMarkdown → Document.Paste() → check document contents
        var html = @"<ul><li><strong>Physical rolls that require movement are reduced to a chance die.</strong></li></ul><hr><h2>Knocked Down Tilt</h2>";

        // Step 1: Convert HTML to markdown
        var markdown = HtmlBlockModelParser.ConvertHtmlToMarkdown(html);
        markdown.Should().NotBeNull("Should convert HTML to markdown");

        // Verify parser output has no empty lines (sanity check)
        var parserLines = markdown!.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        var nonEmptyParserLines = parserLines.Where(l => !string.IsNullOrEmpty(l)).ToList();
        nonEmptyParserLines.Should().HaveCount(3, "Parser should produce 3 non-empty lines");

        // Step 2: Paste into document
        var doc = new Document();
        doc.Paste(markdown);

        // Step 3: Get all lines from document
        var docLines = new List<string>();
        for (int i = 0; i < doc.BlockCount; i++)
        {
            docLines.Add(doc.GetBlockText(i));
        }

        // Step 4: Check if Document.Paste added empty lines
        var nonEmptyDocLines = docLines.Where(l => !string.IsNullOrEmpty(l.Trim())).ToList();

        // If Document.Paste is adding empty lines, we'll see more lines here than in parser output
        nonEmptyDocLines.Should().HaveCount(3, $"Document should have 3 non-empty lines after paste, but has: {string.Join(", ", nonEmptyDocLines.Select((l, i) => $"[{i}]='{l}'"))}");
    }

    // --- <br> where markdown can and cannot break a line ---

    private static string Convert(string html) =>
        HtmlBlockModelParser.ConvertHtmlToMarkdown(html)!.Replace("\r\n", "\n");

    [Theory]
    [InlineData("<p>Line<br></p>", "Line")]
    [InlineData("<p>a<br>b<br></p>", "a\\\nb")]
    [InlineData("<p>a<br><br></p>", "a")]
    [InlineData("<p>a<br>b</p>", "a\\\nb")]
    public void BreakEndingAParagraph_IsDropped(string html, string expected)
    {
        // A break with nothing after it renders as a literal "\" at the paragraph's end.
        Convert(html).Should().Be(expected);
    }

    [Theory]
    [InlineData("<ul><li>one<br>two</li></ul>", "- one\\\n  two")]
    [InlineData("<ol><li>one<br>two</li></ol>", "1. one\\\n   two")]
    [InlineData("<ul><li>one<br></li></ul>", "- one")]
    public void BreakInAListItem_ContinuesTheItem(string html, string expected)
    {
        Convert(html).Should().Be(expected);
    }

    [Fact]
    public void BreakInAHeading_BecomesASpace()
    {
        // A heading is one line: it cannot hold a break.
        Convert("<h2>one<br>two</h2>").Should().Be("## one two");
    }
}
