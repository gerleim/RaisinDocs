using System.Text;

namespace RaisinDocs;

public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";
}

public readonly record struct ColorSpan(int Start, int Length, RgbColor? Foreground, RgbColor? Background);

public readonly record struct BlockColor(RgbColor? Foreground, RgbColor? Background);

public enum InlineStyle
{
    Normal,
    Bold,
    Italic,
    BoldItalic,
    Code,
    Strikethrough,
    Image,
    Link,
}

public readonly record struct StyledRun(int Start, int Length, InlineStyle Style);

public readonly record struct InlineImage(int Start, int Length, string AltText, string Url, string? Title);

public readonly record struct InlineLink(int Start, int Length, string Text, string Url, string? Title, string? RefLabel = null, bool IsAngleBracket = false);

public enum BlockKind
{
    Paragraph,
    Heading1,
    Heading2,
    Heading3,
    Heading4,
    Heading5,
    Heading6,
    UnorderedListItem,
    OrderedListItem,
    TaskListItemUnchecked,
    TaskListItemChecked,
    FencedCodeLine,
    Blockquote,
    TableHeaderRow,
    TableSeparatorRow,
    TableDataRow,
    LinkDefinition,
    ThemeDefinition,
    ColorDivOpen,
    ColorDivClose,
    ThematicBreak,
    SetextUnderline,
    IndentedCodeLine,
    HtmlBlock,
    PageBreak,
}

public enum ColumnAlignment { Left, Center, Right }

public readonly record struct TableCellInfo(int Start, int Length)
{
    public (int Start, int End) TrimContent(string blockText)
    {
        int s = Start, e = Start + Length;
        while (s < e && blockText[s] == ' ') s++;
        while (e > s && blockText[e - 1] == ' ') e--;
        return (s, e);
    }
}

public class TableRowInfo
{
    public required IReadOnlyList<TableCellInfo> Cells { get; init; }
}

public class TableInfo
{
    public required int ColumnCount { get; init; }
    public required IReadOnlyList<ColumnAlignment> Alignments { get; init; }
}

public readonly record struct EmphasisMarker(int Start, int Length);

public record class ParsedBlock
{
    public required BlockKind Kind { get; init; }
    public required IReadOnlyList<StyledRun> Runs { get; init; }
    public bool IsFenceDelimiter { get; init; }
    public bool IsTableSeparator { get; init; }
    public bool IsSkippedInVisual => IsFenceDelimiter || IsTableSeparator || Kind == BlockKind.LinkDefinition
        || Kind == BlockKind.ThemeDefinition || Kind == BlockKind.ColorDivOpen || Kind == BlockKind.ColorDivClose
        || Kind == BlockKind.SetextUnderline || Kind == BlockKind.PageBreak;
    public IReadOnlyList<InlineImage>? Images { get; init; }
    public IReadOnlyList<InlineLink>? Links { get; init; }
    /// <summary>
    /// Emphasis and strikethrough delimiters, in pairs: each opener is immediately followed by
    /// the closer it matched. <see cref="VisualSelection"/> relies on that order.
    /// </summary>
    public IReadOnlyList<EmphasisMarker>? EmphasisMarkers { get; init; }
    public IReadOnlyList<ColorSpan>? ColorSpans { get; init; }
    public BlockColor? BlockColor { get; init; }
    public BlockColor? DivOpenColor { get; init; }
    public bool HasDivClose { get; init; }
    public TableRowInfo? TableRow { get; init; }
    public TableInfo? Table { get; init; }
    public int LeadingSpaces { get; init; }
    public int ContentColumn { get; init; }
    public int ListNestingLevel { get; init; }
    public string? CodeLanguage { get; init; }
    public IReadOnlyList<SyntaxToken>? SyntaxTokens { get; init; }
    public IReadOnlyList<SpellingError>? SpellingErrors { get; init; }
    public bool CreateVisualSeparation { get; init; }
    public IReadOnlyList<ParsedBlock>? Children { get; init; }

    public bool HasStyleAt(int offset, InlineStyle targetStyle)
    {
        foreach (var run in Runs)
        {
            if (offset >= run.Start && offset < run.Start + run.Length)
            {
                if (run.Style != targetStyle &&
                    !(run.Style == InlineStyle.BoldItalic &&
                      (targetStyle == InlineStyle.Bold || targetStyle == InlineStyle.Italic)))
                    return false;

                if (EmphasisMarkers != null)
                {
                    foreach (var m in EmphasisMarkers)
                        if (offset >= m.Start && offset < m.Start + m.Length)
                            return false;
                }
                return true;
            }
        }
        return false;
    }
}

public static class MarkdownParser
{
    public static List<ParsedBlock> Parse(Func<int, string> getBlockText, int blockCount)
        => Parse(getBlockText, blockCount, null);

    public static List<ParsedBlock> Parse(Func<int, string> getBlockText, int blockCount,
        out Dictionary<string, (string Url, string? Title)>? linkDefinitions)
        => Parse(getBlockText, blockCount, null, out linkDefinitions);

    public static ParsedBlock ParseInlineContent(string text, Dictionary<string, (string Url, string? Title)>? defs = null)
    {
        var runs = ParseInlines(text, out var images, out var links, out var emphMarkers, defs);
        return new ParsedBlock { Kind = BlockKind.Paragraph, Runs = runs, Images = images, Links = links, EmphasisMarkers = emphMarkers };
    }

    internal static List<ParsedBlock> Parse(Func<int, string> getBlockText, int blockCount,
        SyntaxHighlighter? highlighter)
        => Parse(getBlockText, blockCount, highlighter, out _);

    internal static List<ParsedBlock> Parse(Func<int, string> getBlockText, int blockCount,
        SyntaxHighlighter? highlighter, out Dictionary<string, (string Url, string? Title)>? linkDefinitions)
    {
        var (defs, theme) = CollectDefinitions(getBlockText, blockCount);
        linkDefinitions = defs;

        var result = new List<ParsedBlock>(blockCount);
        int fenceLen = 0;
        char fenceChar = '\0';
        string? fenceLanguage = null;
        int htmlBlockType = 0;

        for (int i = 0; i < blockCount; i++)
        {
            string text = getBlockText(i);
            var fenceInfo = GetFenceInfo(text);

            bool suppressFence = false;
            if (fenceLen == 0 && fenceInfo.Count > 0 && htmlBlockType == 0)
            {
                var (_, fwsCols) = MeasureLeadingWhitespace(text);
                if (fwsCols > 0 && fwsCols < 4)
                {
                    for (int k = i - 1; k >= 0; k--)
                    {
                        string kt = getBlockText(k);
                        if (string.IsNullOrWhiteSpace(kt)) continue;
                        if (IsContainerBlock(result[k].Kind) && result[k].Kind != BlockKind.Blockquote)
                        { suppressFence = true; break; }
                        var (_, kCols) = MeasureLeadingWhitespace(kt);
                        if (kCols > 0) continue;
                        break;
                    }
                }
            }
            if (fenceLen == 0 && fenceInfo.Count > 0 && htmlBlockType == 0 && !suppressFence)
            {
                fenceLen = fenceInfo.Count;
                fenceChar = fenceInfo.Char;
                fenceLanguage = fenceInfo.Language;
                result.Add(new ParsedBlock
                {
                    Kind = BlockKind.FencedCodeLine,
                    Runs = [new StyledRun(0, text.Length, InlineStyle.Normal)],
                    IsFenceDelimiter = true,
                    CodeLanguage = fenceLanguage,
                });
                continue;
            }

            if (fenceLen > 0)
            {
                bool isClosing = fenceInfo.Count >= fenceLen && fenceInfo.Char == fenceChar && fenceInfo.Language == null;
                if (isClosing)
                    fenceLen = 0;
                result.Add(new ParsedBlock
                {
                    Kind = BlockKind.FencedCodeLine,
                    Runs = [new StyledRun(0, text.Length, InlineStyle.Normal)],
                    IsFenceDelimiter = isClosing,
                    CodeLanguage = fenceLanguage,
                });
                if (isClosing)
                    fenceLanguage = null;
                continue;
            }

            // HTML block continuation
            if (htmlBlockType > 0)
            {
                if (htmlBlockType >= 6 && string.IsNullOrWhiteSpace(text))
                {
                    htmlBlockType = 0;
                    // blank line terminates type 6/7 but is not part of the block
                }
                else
                {
                    result.Add(new ParsedBlock
                    {
                        Kind = BlockKind.HtmlBlock,
                        Runs = [new StyledRun(0, text.Length, InlineStyle.Normal)],
                    });
                    if (IsHtmlBlockEnd(text, htmlBlockType))
                        htmlBlockType = 0;
                    continue;
                }
            }

            if (IsThemeBlock(text))
            {
                result.Add(new ParsedBlock
                {
                    Kind = BlockKind.ThemeDefinition,
                    Runs = [new StyledRun(0, text.Length, InlineStyle.Normal)],
                });
                continue;
            }

            if (IsThemeBlockStart(text))
            {
                result.Add(new ParsedBlock
                {
                    Kind = BlockKind.ThemeDefinition,
                    Runs = [new StyledRun(0, text.Length, InlineStyle.Normal)],
                });
                for (int j = i + 1; j < blockCount; j++)
                {
                    string inner = getBlockText(j);
                    result.Add(new ParsedBlock
                    {
                        Kind = BlockKind.ThemeDefinition,
                        Runs = [new StyledRun(0, inner.Length, InlineStyle.Normal)],
                    });
                    i = j;
                    if (inner.TrimEnd().EndsWith(CommentClose))
                        break;
                }
                continue;
            }

            if (IsPageBreak(text))
            {
                result.Add(new ParsedBlock
                {
                    Kind = BlockKind.PageBreak,
                    Runs = [new StyledRun(0, text.Length, InlineStyle.Normal)],
                });
                continue;
            }

            bool hasDivOpen = TryExtractDivOpen(text, out int divOpenTagEnd);
            bool hasDivClose = TryExtractDivClose(text, out int divCloseTagStart);

            if (hasDivOpen || hasDivClose)
            {
                int contentStart = hasDivOpen ? divOpenTagEnd : 0;
                int contentEnd = hasDivClose ? divCloseTagStart : text.Length;
                bool hasContent = contentEnd > contentStart
                                  && text.AsSpan()[contentStart..contentEnd].Trim().Length > 0;

                if (!hasContent)
                {
                    if (hasDivOpen && !hasDivClose)
                    {
                        result.Add(new ParsedBlock
                        {
                            Kind = BlockKind.ColorDivOpen,
                            Runs = [new StyledRun(0, text.Length, InlineStyle.Normal)],
                            BlockColor = ParseDivProperties(text, theme),
                        });
                        continue;
                    }

                    if (hasDivClose && !hasDivOpen)
                    {
                        result.Add(new ParsedBlock
                        {
                            Kind = BlockKind.ColorDivClose,
                            Runs = [new StyledRun(0, text.Length, InlineStyle.Normal)],
                        });
                        continue;
                    }
                }
            }

            BlockColor? divOpenColor = hasDivOpen ? ParseDivProperties(text[..divOpenTagEnd], theme) : null;
            bool blockHasDivClose = hasDivClose;

            // HTML block start (after custom comment checks)
            int hbType = GetHtmlBlockType(text);
            // Type 7 cannot interrupt a paragraph (blank lines break paragraphs)
            if (hbType == 7 && result.Count > 0 && result[^1].Kind == BlockKind.Paragraph
                && !string.IsNullOrWhiteSpace(getBlockText(i - 1)))
                hbType = 0;
            if (hbType > 0)
            {
                result.Add(new ParsedBlock
                {
                    Kind = BlockKind.HtmlBlock,
                    Runs = [new StyledRun(0, text.Length, InlineStyle.Normal)],
                });
                if (!IsHtmlBlockEnd(text, hbType))
                    htmlBlockType = hbType;
                continue;
            }

            bool prevIsParagraph = result.Count > 0 && result[^1].Kind == BlockKind.Paragraph
                                   && !string.IsNullOrWhiteSpace(getBlockText(i - 1));
            if (!prevIsParagraph && TryParseLinkDefinition(text, out _, out _, out _))
            {
                result.Add(new ParsedBlock
                {
                    Kind = BlockKind.LinkDefinition,
                    Runs = [new StyledRun(0, text.Length, InlineStyle.Normal)],
                });
                continue;
            }

            var kind = ClassifyBlock(text, out int leadingSpaces, out int leadingColumns);
            List<InlineImage>? images = null;
            List<InlineLink>? links = null;
            List<EmphasisMarker>? emphasisMarkers = null;
            bool isCode = kind is BlockKind.FencedCodeLine or BlockKind.IndentedCodeLine;
            var runs = isCode
                ? [new StyledRun(0, text.Length, InlineStyle.Normal)]
                : ParseInlines(text, out images, out links, out emphasisMarkers, defs);

            var colorSpans = isCode ? null : ParseInlineColorTags(text, theme);

            result.Add(new ParsedBlock
            {
                Kind = kind,
                Runs = runs,
                Images = images,
                Links = links,
                EmphasisMarkers = emphasisMarkers,
                ColorSpans = colorSpans,
                DivOpenColor = divOpenColor,
                HasDivClose = blockHasDivClose,
                LeadingSpaces = leadingSpaces,
                ContentColumn = GetContentColumn(kind, text, leadingSpaces, leadingColumns),
            });
        }

        DetectBareMarkerContinuations(result, getBlockText);
        DetectSetextHeadings(result, getBlockText);
        DetectTables(result, getBlockText);
        DetectListNesting(result, getBlockText, defs, theme);
        BuildHierarchy(result, getBlockText);
        MergeParagraphContinuations(result, getBlockText);
        DetectIndentedCode(result, getBlockText, defs);
        ApplyBlockDivColors(result);
        ApplySyntaxHighlighting(result, getBlockText, highlighter);
        DetectHtmlCommentSeparations(result);

        // Validate hierarchy consistency in debug builds
        ValidateHierarchy(result);

        return result;
    }

    private static (Dictionary<string, (string Url, string? Title)>? Defs, Dictionary<string, RgbColor>? Theme)
        CollectDefinitions(Func<int, string> getBlockText, int blockCount)
    {
        Dictionary<string, (string Url, string? Title)>? defs = null;
        Dictionary<string, RgbColor>? theme = null;
        int fenceLen = 0;
        char fenceC = '\0';
        bool prevIsParagraph = false;
        for (int i = 0; i < blockCount; i++)
        {
            string text = getBlockText(i);
            var fi = GetFenceInfo(text);
            if (fenceLen == 0 && fi.Count > 0) { fenceLen = fi.Count; fenceC = fi.Char; prevIsParagraph = false; continue; }
            if (fenceLen > 0) { if (fi.Count >= fenceLen && fi.Char == fenceC && fi.Language == null) fenceLen = 0; prevIsParagraph = false; continue; }

            if (!prevIsParagraph && TryParseLinkDefinition(text, out string? label, out string? url, out string? title))
            {
                defs ??= new(StringComparer.OrdinalIgnoreCase);
                defs.TryAdd(CaseFoldLabel(label!), (url!, title));
                prevIsParagraph = false;
            }
            else if (string.IsNullOrWhiteSpace(text))
            {
                prevIsParagraph = false;
            }
            else
            {
                var bk = ClassifyBlock(text);
                prevIsParagraph = bk == BlockKind.Paragraph;
            }

            string? themeText = null;
            if (IsThemeBlock(text))
            {
                themeText = text;
            }
            else if (IsThemeBlockStart(text))
            {
                var joined = new StringBuilder(text);
                int j = i + 1;
                while (j < blockCount)
                {
                    joined.Append('\n').Append(getBlockText(j));
                    if (getBlockText(j).TrimEnd().EndsWith(CommentClose))
                        break;
                    j++;
                }
                if (j < blockCount)
                {
                    themeText = joined.ToString();
                    i = j;
                }
            }

            if (themeText != null)
            {
                var parsed = ParseThemeBlock(themeText);
                if (parsed.Count > 0)
                {
                    theme ??= new(StringComparer.OrdinalIgnoreCase);
                    foreach (var kvp in parsed)
                        theme[kvp.Key] = kvp.Value;
                }
            }
        }
        return (defs, theme);
    }

    private static void ApplySyntaxHighlighting(List<ParsedBlock> blocks,
        Func<int, string> getBlockText, SyntaxHighlighter? highlighter)
    {
        if (highlighter == null) return;

        int i = 0;
        while (i < blocks.Count)
        {
            if (blocks[i].Kind != BlockKind.FencedCodeLine || !blocks[i].IsFenceDelimiter)
            {
                i++;
                continue;
            }

            string? language = blocks[i].CodeLanguage;
            int fenceStart = i;
            i++;

            int contentStart = i;
            while (i < blocks.Count && blocks[i].Kind == BlockKind.FencedCodeLine && !blocks[i].IsFenceDelimiter)
                i++;
            int contentEnd = i;

            if (i < blocks.Count && blocks[i].IsFenceDelimiter)
                i++;

            if (language == null || contentEnd <= contentStart)
                continue;

            var lines = new List<string>(contentEnd - contentStart);
            for (int j = contentStart; j < contentEnd; j++)
                lines.Add(getBlockText(j));

            var tokenized = highlighter.Tokenize(language, lines);
            if (tokenized == null) continue;

            for (int j = 0; j < tokenized.Length; j++)
            {
                int blockIdx = contentStart + j;
                if (tokenized[j].Count > 0)
                    blocks[blockIdx] = blocks[blockIdx] with { SyntaxTokens = tokenized[j] };
            }
        }
    }

    private static void ApplyBlockDivColors(List<ParsedBlock> blocks)
    {
        var divStack = new Stack<BlockColor>();

        for (int i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];

            if (block.Kind == BlockKind.ColorDivOpen && block.BlockColor != null)
            {
                divStack.Push(block.BlockColor.Value);
                continue;
            }

            if (block.Kind == BlockKind.ColorDivClose)
            {
                if (divStack.Count > 0) divStack.Pop();
                continue;
            }

            if (block.DivOpenColor != null)
                divStack.Push(block.DivOpenColor.Value);

            if (divStack.Count > 0 && block.Kind != BlockKind.ThemeDefinition)
            {
                var merged = MergeBlockColors(divStack);
                blocks[i] = block with { BlockColor = merged };
            }

            if (block.HasDivClose && divStack.Count > 0)
                divStack.Pop();
        }
    }

    private static BlockColor MergeBlockColors(Stack<BlockColor> stack)
    {
        RgbColor? fg = null, bg = null;
        foreach (var bc in stack)
        {
            fg ??= bc.Foreground;
            bg ??= bc.Background;
            if (fg != null && bg != null) break;
        }
        return new BlockColor(fg, bg);
    }


    internal static bool TryParseLinkDefinition(string text, out string? label, out string? url, out string? title)
    {
        label = null; url = null; title = null;

        int i = 0;
        while (i < text.Length && i < 3 && text[i] == ' ') i++;
        if (i >= text.Length || text[i] != '[') return false;

        int labelStart = i + 1;
        int bracketClose = FindUnescapedBracketClose(text, labelStart);
        if (bracketClose < 0 || bracketClose == labelStart) return false;
        if (bracketClose + 1 >= text.Length || text[bracketClose + 1] != ':') return false;

        label = text[labelStart..bracketClose];
        if (LabelContainsUnescapedBracket(label)) return false;
        int afterColon = bracketClose + 2;

        while (afterColon < text.Length && text[afterColon] == ' ') afterColon++;
        if (afterColon >= text.Length) return false;

        int urlStart;
        if (text[afterColon] == '<')
        {
            urlStart = afterColon + 1;
            int angleClose = text.IndexOf('>', urlStart);
            if (angleClose < 0) return false;
            url = text[urlStart..angleClose];
            afterColon = angleClose + 1;
        }
        else
        {
            urlStart = afterColon;
            while (afterColon < text.Length && text[afterColon] != ' ') afterColon++;
            url = text[urlStart..afterColon];
        }

        if (url == null) return false;
        if (url.Length == 0 && text[afterColon - 1] != '>') return false;

        int beforeTitle = afterColon;
        while (afterColon < text.Length && text[afterColon] is ' ' or '\t') afterColon++;
        if (afterColon >= text.Length) return true;
        if (afterColon == beforeTitle) return false;

        char q = text[afterColon];
        char qClose = q == '"' ? '"' : q == '\'' ? '\'' : q == '(' ? ')' : '\0';
        if (qClose == '\0') return false;

        int titleStart = afterColon + 1;
        int titleEnd = titleStart;
        while (titleEnd < text.Length && text[titleEnd] != qClose)
        {
            if (text[titleEnd] == '\\' && titleEnd + 1 < text.Length) titleEnd++;
            titleEnd++;
        }
        if (titleEnd >= text.Length) return false;
        title = text[titleStart..titleEnd];

        int afterTitle = titleEnd + 1;
        while (afterTitle < text.Length && text[afterTitle] is ' ' or '\t') afterTitle++;
        if (afterTitle < text.Length) return false;

        return true;
    }

    private static void DetectTables(List<ParsedBlock> blocks, Func<int, string> getBlockText)
    {
        int i = 0;
        while (i < blocks.Count - 1)
        {
            if (blocks[i].Kind != BlockKind.Paragraph || !ContainsUnescapedPipe(getBlockText(i)))
            {
                i++;
                continue;
            }

            string sepText = getBlockText(i + 1);
            if (blocks[i + 1].Kind != BlockKind.Paragraph || !IsSeparatorRow(sepText, out var alignments))
            {
                i++;
                continue;
            }

            var headerCells = ParseTableCells(getBlockText(i));
            if (headerCells.Count != alignments.Count)
            {
                i++;
                continue;
            }

            var tableInfo = new TableInfo { ColumnCount = alignments.Count, Alignments = alignments };
            var headerRow = new TableRowInfo { Cells = headerCells };

            blocks[i] = blocks[i] with
            {
                Kind = BlockKind.TableHeaderRow,
                TableRow = headerRow,
                Table = tableInfo,
            };

            var sepCells = ParseTableCells(sepText);
            blocks[i + 1] = blocks[i + 1] with
            {
                Kind = BlockKind.TableSeparatorRow,
                IsTableSeparator = true,
                TableRow = new TableRowInfo { Cells = sepCells },
                Table = tableInfo,
            };

            int j = i + 2;
            while (j < blocks.Count && blocks[j].Kind == BlockKind.Paragraph
                   && !string.IsNullOrWhiteSpace(getBlockText(j)))
            {
                var lineText = getBlockText(j);
                var dataCells = ContainsUnescapedPipe(lineText)
                    ? ParseTableCells(lineText)
                    : [new TableCellInfo(0, lineText.Length)];
                blocks[j] = blocks[j] with
                {
                    Kind = BlockKind.TableDataRow,
                    TableRow = new TableRowInfo { Cells = dataCells },
                    Table = tableInfo,
                };
                j++;
            }

            i = j;
        }
    }

    private static void DetectSetextHeadings(List<ParsedBlock> blocks, Func<int, string> getBlockText)
    {
        bool containerInRun = false;
        for (int i = 0; i < blocks.Count - 1; i++)
        {
            var kind = blocks[i].Kind;
            var text = getBlockText(i);

            if (kind != BlockKind.Paragraph || text.Length == 0)
            {
                if (string.IsNullOrWhiteSpace(text) || !IsContainerBlock(kind))
                    containerInRun = false;
                else
                    containerInRun = true;
                continue;
            }

            if (containerInRun)
                continue;

            var nextKind = blocks[i + 1].Kind;
            string nextText = getBlockText(i + 1);

            BlockKind? headingKind = null;
            if (nextKind is BlockKind.Paragraph or BlockKind.ThematicBreak or BlockKind.UnorderedListItem
                && IsSetextUnderline(nextText, out char underlineChar))
            {
                headingKind = underlineChar == '=' ? BlockKind.Heading1 : BlockKind.Heading2;
            }

            if (headingKind == null)
                continue;

            blocks[i] = blocks[i] with { Kind = headingKind.Value };
            blocks[i + 1] = blocks[i + 1] with { Kind = BlockKind.SetextUnderline };
            containerInRun = false;
            i++;
        }
    }

    private static void DetectBareMarkerContinuations(List<ParsedBlock> blocks, Func<int, string> getBlockText)
    {
        // Reclassify bare markers (*, +, -) that follow paragraphs as paragraph continuations
        // This handles cases like "*foo bar\n*\n" where the second * should not be a bullet point
        for (int i = 1; i < blocks.Count; i++)
        {
            if (blocks[i - 1].Kind != BlockKind.Paragraph)
                continue;

            if (blocks[i].Kind != BlockKind.UnorderedListItem)
                continue;

            string text = getBlockText(i);
            string stripped = text.TrimStart();

            // Check if this is just a bare marker with no space after it
            if (stripped.Length == 1 && stripped[0] is '-' or '*' or '+')
            {
                // Unless the paragraph before it is a list item's own content, in which case this
                // marker opens the next item rather than continuing that paragraph.
                if (ParagraphIsListItemContent(blocks, getBlockText, i - 1))
                    continue;

                // This is a bare marker following a paragraph - treat as continuation, not as list item
                blocks[i] = blocks[i] with { Kind = BlockKind.Paragraph };
            }
        }
    }

    /// <summary>
    /// Whether the paragraph at <paramref name="paragraphIndex"/> is the content of a list item
    /// that opened above it, rather than a paragraph in its own right.
    /// </summary>
    /// <remarks>
    /// Covers the item written with its text on the following line:
    /// <code>
    /// -
    ///   foo
    /// </code>
    /// where "foo" is indented to the bare marker's content column and so belongs to the item.
    /// This runs before the hierarchy is built, so the relationship has to be read off the
    /// indentation directly.
    /// </remarks>
    private static bool ParagraphIsListItemContent(
        List<ParsedBlock> blocks, Func<int, string> getBlockText, int paragraphIndex)
    {
        // Back up over the run of paragraph lines to whatever opened it.
        int opener = paragraphIndex;
        while (opener > 0 && blocks[opener].Kind == BlockKind.Paragraph)
            opener--;

        if (blocks[opener].Kind is not (BlockKind.UnorderedListItem or BlockKind.OrderedListItem
            or BlockKind.TaskListItemUnchecked or BlockKind.TaskListItemChecked))
            return false;

        var (_, columns) = MeasureLeadingWhitespace(getBlockText(paragraphIndex));
        return columns >= blocks[opener].ContentColumn;
    }

    internal static bool IsSetextUnderline(string text, out char underlineChar)
    {
        underlineChar = '\0';
        int i = 0;
        while (i < text.Length && i < 3 && text[i] == ' ') i++;
        if (i >= text.Length) return false;
        char ch = text[i];
        if (ch is not '=' and not '-') return false;
        int j = i;
        while (j < text.Length && text[j] == ch) j++;
        if (j == i) return false;
        while (j < text.Length && text[j] is ' ' or '\t') j++;
        if (j < text.Length) return false;
        underlineChar = ch;
        return true;
    }

    private static bool IsTableRow(BlockKind kind) =>
        kind is BlockKind.TableHeaderRow or BlockKind.TableSeparatorRow or BlockKind.TableDataRow;

    private static bool IsContainerBlock(BlockKind kind) => kind is
        BlockKind.UnorderedListItem or BlockKind.OrderedListItem
        or BlockKind.TaskListItemUnchecked or BlockKind.TaskListItemChecked
        or BlockKind.Blockquote;

    static string CaseFoldLabel(string label)
    {
        var s = label.ToLowerInvariant();
        if (s.Contains('ß'))
            s = s.Replace("ß", "ss");
        return s;
    }

    internal static int CountLeadingSpaces(string text)
    {
        int count = 0;
        while (count < text.Length && text[count] == ' ')
            count++;
        return count;
    }

    internal static (int chars, int columns) MeasureLeadingWhitespace(string text)
    {
        int col = 0, i = 0;
        while (i < text.Length)
        {
            if (text[i] == ' ') { col++; i++; }
            else if (text[i] == '\t') { col = ((col / 4) + 1) * 4; i++; }
            else break;
        }
        return (i, col);
    }

    internal static int CharsForColumns(string text, int targetColumns)
    {
        int col = 0, i = 0;
        while (i < text.Length && col < targetColumns)
        {
            if (text[i] == '\t') col = ((col / 4) + 1) * 4;
            else if (text[i] == ' ') col++;
            else break;
            i++;
        }
        return i;
    }

    private static void DetectListNesting(List<ParsedBlock> blocks, Func<int, string> getBlockText,
        Dictionary<string, (string Url, string? Title)>? defs, Dictionary<string, RgbColor>? theme)
    {
        // Stack tracks (contentColumn, blockIndex) for each active nesting level.
        var stack = new List<int>();
        bool prevWasListOrContinuation = false;

        for (int i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            string text = getBlockText(i);

            if (block.Kind is BlockKind.UnorderedListItem or BlockKind.OrderedListItem
                or BlockKind.TaskListItemUnchecked or BlockKind.TaskListItemChecked)
            {
                int markerCol = block.LeadingSpaces;
                while (stack.Count > 0 && stack[^1] > markerCol)
                    stack.RemoveAt(stack.Count - 1);
                blocks[i] = block with { ListNestingLevel = stack.Count };
                stack.Add(block.ContentColumn);
                prevWasListOrContinuation = true;
            }
            else if (block.Kind == BlockKind.IndentedCodeLine && stack.Count > 0)
            {
                var (chars, cols) = MeasureLeadingWhitespace(text);
                if (cols >= stack[^1])
                {
                    string stripped = chars < text.Length ? text[chars..] : "";
                    var innerKind = ClassifyBlockContent(stripped);
                    if (innerKind is BlockKind.UnorderedListItem or BlockKind.OrderedListItem
                        or BlockKind.TaskListItemUnchecked or BlockKind.TaskListItemChecked)
                    {
                        var (innerChars, innerCols) = MeasureLeadingWhitespace(stripped);
                        int totalLeading = chars + innerChars;
                        int contentCol = cols + GetContentColumn(innerKind, stripped, innerChars, innerCols);

                        while (stack.Count > 0 && stack[^1] > cols)
                            stack.RemoveAt(stack.Count - 1);

                        var runs = ParseInlines(text, out var imgs, out var lnks, out var emph, defs);
                        var colorSpans = ParseInlineColorTags(text, theme);
                        blocks[i] = new ParsedBlock
                        {
                            Kind = innerKind,
                            Runs = runs,
                            Images = imgs,
                            Links = lnks,
                            EmphasisMarkers = emph,
                            ColorSpans = colorSpans,
                            LeadingSpaces = totalLeading,
                            ContentColumn = contentCol,
                            ListNestingLevel = stack.Count,
                        };
                        stack.Add(contentCol);
                        prevWasListOrContinuation = true;
                    }
                }
            }
            else if (string.IsNullOrWhiteSpace(text))
            {
                // Blank lines don't break list context but end lazy continuation runs
                prevWasListOrContinuation = false;
            }
            else
            {
                if (block.Kind == BlockKind.Paragraph && stack.Count > 0)
                {
                    if (!prevWasListOrContinuation)
                    {
                        var (_, cols) = MeasureLeadingWhitespace(text);
                        if (cols < stack[^1])
                            stack.Clear();
                    }
                    // prevWasListOrContinuation stays true for chained lazy continuations
                }
                else if (block.Kind is not BlockKind.Blockquote)
                {
                    stack.Clear();
                    prevWasListOrContinuation = false;
                }
            }
        }
    }

    /// <summary>
    /// Whether a line's indentation means something, so trimming it would change the document: a
    /// nested list item's, or a table row's - a table inside a list item is indented to the
    /// item's text, and trimmed out it would leave the item.
    /// </summary>
    internal static bool HasIndentedContent(string text)
    {
        var (chars, _) = MeasureLeadingWhitespace(text);
        if (chars == 0) return false;
        string stripped = text[chars..];
        if (stripped.StartsWith('|')) return true;
        var kind = ClassifyBlockContent(stripped);
        return kind is not BlockKind.Paragraph;
    }

    private static BlockKind ClassifyBlockContent(string text)
    {
        if (text.Length >= 1 && text[0] is '-' or '*' or '+' &&
            (text.Length == 1 || text[1] is ' ' or '\t'))
        {
            if (text.Length >= 6 && text[2] == '[' && text[4] == ']' && text[5] == ' ')
            {
                if (text[3] == ' ') return BlockKind.TaskListItemUnchecked;
                if (text[3] is 'x' or 'X') return BlockKind.TaskListItemChecked;
            }
            return BlockKind.UnorderedListItem;
        }
        if (GetOrderedListPrefixLength(text) > 0)
            return BlockKind.OrderedListItem;
        return BlockKind.Paragraph;
    }

    private static void DetectIndentedCode(List<ParsedBlock> blocks, Func<int, string> getBlockText,
        Dictionary<string, (string Url, string? Title)>? defs)
    {
        // Build map of which blocks are children of containers and their parents
        var blockToParent = new Dictionary<int, int>();
        for (int i = 0; i < blocks.Count; i++)
        {
            if (blocks[i].Children is { } children)
            {
                foreach (var child in children)
                {
                    for (int ci = 0; ci < blocks.Count; ci++)
                    {
                        if (blocks[ci] == child)
                        {
                            blockToParent[ci] = i;
                            break;
                        }
                    }
                }
            }
        }

        for (int i = 0; i < blocks.Count; i++)
        {
            if (blocks[i].Kind != BlockKind.IndentedCodeLine)
                continue;

            // Skip if this block is a child of a container
            if (blockToParent.ContainsKey(i))
                continue;

            string text = getBlockText(i);
            if (text.Length == 0)
                continue;

            bool canStart = true;
            if (i > 0)
            {
                string prevText = getBlockText(i - 1);
                if (prevText.Length > 0 && blocks[i - 1].Kind == BlockKind.Paragraph)
                    canStart = false;
            }

            if (!canStart)
            {
                blocks[i] = ReclassifyAsParagraph(blocks[i], text, defs);
                continue;
            }

            int lastCodeLine = i;
            int j = i + 1;
            while (j < blocks.Count)
            {
                string jText = getBlockText(j);
                if (string.IsNullOrWhiteSpace(jText))
                {
                    j++;
                    continue;
                }

                if (blocks[j].Kind != BlockKind.IndentedCodeLine)
                    break;

                // Skip if this block is a child of a container
                if (blockToParent.ContainsKey(j))
                    break;

                for (int k = lastCodeLine + 1; k < j; k++)
                    blocks[k] = blocks[k] with { Kind = BlockKind.IndentedCodeLine };

                lastCodeLine = j;
                j++;
            }

            i = j - 1;
        }

        // Handle children that are IndentedCodeLine but insufficient indentation for code block
        // These need to be reclassified as paragraphs
        foreach (var kvp in blockToParent)
        {
            int childIdx = kvp.Key;
            int parentIdx = kvp.Value;

            if (blocks[childIdx].Kind != BlockKind.IndentedCodeLine)
                continue;

            // Check if indentation is insufficient for code block within container
            int parentCC = blocks[parentIdx].ContentColumn;
            int indent = MeasureLeadingWhitespace(getBlockText(childIdx)).columns;

            // Indented continuations need >= parentCC + 4 spaces to be code
            if (indent < parentCC + 4)
            {
                var oldChild = blocks[childIdx];
                var newChild = ReclassifyAsParagraph(oldChild, getBlockText(childIdx), defs);

                // Use centralized helper to ensure parent references are updated
                ReclassifyBlockAndUpdateParents(blocks, childIdx, newChild, blockToParent);
            }
        }
    }

    private static void DetectHtmlCommentSeparations(List<ParsedBlock> blocks)
    {
        for (int i = 0; i < blocks.Count; i++)
        {
            if (blocks[i].Kind != BlockKind.HtmlBlock)
                continue;

            // Check if this is an HTML comment that separates lists
            bool isSeparator = IsListSeparatorComment(blocks, i);
            if (isSeparator)
            {
                blocks[i] = blocks[i] with { CreateVisualSeparation = true };
            }
        }
    }

    private static bool IsListSeparatorComment(List<ParsedBlock> blocks, int htmlBlockIndex)
    {
        // Per CommonMark spec: empty HTML comment separates consecutive lists of same type
        // or separates a list from an indented code block

        int prevBlockIndex = htmlBlockIndex - 1;
        int nextBlockIndex = htmlBlockIndex + 1;

        // Find previous non-empty block (skip visual markers and empty paragraphs)
        while (prevBlockIndex >= 0 && (blocks[prevBlockIndex].IsSkippedInVisual || blocks[prevBlockIndex].Kind == BlockKind.Paragraph))
            prevBlockIndex--;

        // Find next non-empty block (skip visual markers and empty paragraphs)
        while (nextBlockIndex < blocks.Count && (blocks[nextBlockIndex].IsSkippedInVisual || blocks[nextBlockIndex].Kind == BlockKind.Paragraph))
            nextBlockIndex++;

        if (prevBlockIndex < 0 || nextBlockIndex >= blocks.Count)
            return false;

        var prevKind = blocks[prevBlockIndex].Kind;
        var nextKind = blocks[nextBlockIndex].Kind;

        // Check: consecutive lists of same type
        bool isList(BlockKind k) => k is BlockKind.UnorderedListItem or BlockKind.OrderedListItem
            or BlockKind.TaskListItemUnchecked or BlockKind.TaskListItemChecked;

        if (isList(prevKind) && isList(nextKind))
        {
            // Same type of list?
            bool prevIsUnordered = prevKind is BlockKind.UnorderedListItem or BlockKind.TaskListItemUnchecked or BlockKind.TaskListItemChecked;
            bool nextIsUnordered = nextKind is BlockKind.UnorderedListItem or BlockKind.TaskListItemUnchecked or BlockKind.TaskListItemChecked;
            if (prevIsUnordered == nextIsUnordered)
                return true;
        }

        // Check: list followed by code block
        if (isList(prevKind) && nextKind is BlockKind.IndentedCodeLine)
            return true;

        return false;
    }

    /// <summary>
    /// Whether <paramref name="lines"/> - the lines of a block the merge already folded together -
    /// would still parse as one paragraph and its lazy continuations.
    /// </summary>
    /// <remarks>
    /// The merge is physical: <see cref="Document.MergeParagraphContinuations"/> joins the lines
    /// into one block and drops the rest. Editing a continuation into a list item, heading or
    /// quote therefore leaves the parser looking at one paragraph whose text happens to contain
    /// newlines, and the new block never appears. Document asks this before every parse so a
    /// merge that no longer holds can be undone.
    ///
    /// The answer has to come from a parse rather than from classifying each line on its own:
    /// a bare marker after a paragraph is a continuation, not a list item, and only the parse
    /// knows that. Callers pre-filter on the cheap test so this runs on suspects only.
    /// </remarks>
    internal static bool MergeStillHolds(IReadOnlyList<string> lines)
    {
        if (lines.Count < 2) return true;

        var parsed = Parse(i => lines[i], lines.Count);
        if (parsed[0].Kind != BlockKind.Paragraph) return false;
        return parsed[0].Children?.Count == lines.Count - 1;
    }

    private static void MergeParagraphContinuations(List<ParsedBlock> blocks, Func<int, string> getBlockText)
    {
        // Mark paragraph lazy continuations in hierarchy
        // Keep all blocks in place (don't remove) so indices stay aligned with Document
        // Rendering will recognize merged blocks via Children
        for (int i = 0; i < blocks.Count; i++)
        {
            if (blocks[i].Kind != BlockKind.Paragraph)
                continue;

            string blockText = getBlockText(i);

            // Empty blocks cannot have continuations - they represent paragraph breaks
            if (blockText.Trim().Length == 0)
                continue;

            // Hard break (backslash or trailing spaces) breaks paragraph continuations
            if (IsTrailingHardBreak(blocks[i], blockText))
                continue;

            var continuations = new List<ParsedBlock>();
            var lines = new List<string> { blockText };
            for (int j = i + 1; j < blocks.Count; j++)
            {
                string text = getBlockText(j);
                string trimmed = text.Trim();

                // Blank line breaks paragraph continuations (per CommonMark spec)
                if (trimmed.Length == 0)
                    break;

                // Next paragraph is a lazy continuation
                if (blocks[j].Kind == BlockKind.Paragraph)
                {
                    continuations.Add(blocks[j]);
                    lines.Add(text);
                    continue;
                }

                // Any other block type stops continuations
                break;
            }

            // A hard break has to stay at the end of a block, the only place it is looked for:
            // the line after it starts the next block, as after a first line that ends in one.
            int cut = FirstHardBreakLine(blocks, i, lines);
            if (cut > 0)
                continuations.RemoveRange(cut, continuations.Count - cut);

            if (continuations.Count > 0)
            {
                // Mark this paragraph as having continuations
                blocks[i] = blocks[i] with { Children = continuations };
            }
        }
    }

    /// <summary>
    /// The first of <paramref name="lines"/> - a paragraph's first line and the continuations
    /// after it, at <paramref name="first"/> on - that ends in a hard break, not counting the first
    /// line or the last; -1 if none does. A line cannot tell on its own: a code span opened on an
    /// earlier line makes its "\" or trailing spaces code, not a break, so a line that looks like
    /// one is checked against the paragraph's joined text.
    /// </summary>
    private static int FirstHardBreakLine(List<ParsedBlock> blocks, int first, List<string> lines)
    {
        List<StyledRun>? runs = null;
        int lineStart = lines[0].Length + 1;
        for (int k = 1; k < lines.Count - 1; k++)
        {
            int marker = GetTrailingHardBreakStart(blocks[first + k], lines[k]);
            if (marker >= 0)
            {
                runs ??= ParseInlines(string.Join('\n', lines));
                int pos = lineStart + marker;
                if (!runs.Any(r => r.Style == InlineStyle.Code && pos >= r.Start && pos < r.Start + r.Length))
                    return k;
            }
            lineStart += lines[k].Length + 1;
        }
        return -1;
    }

    private static void BuildHierarchy(List<ParsedBlock> blocks, Func<int, string> getBlockText)
    {
        // Build hierarchy from block types and indentation (replaces DetectContinuations)
        for (int i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            if (!IsContainerBlock(block.Kind))
                continue;

            var children = new List<ParsedBlock>();
            int contentColumn = block.ContentColumn;
            int blankStart = -1;

            for (int j = i + 1; j < blocks.Count; j++)
            {
                string text = getBlockText(j);

                if (text.Length == 0)
                {
                    if (blankStart < 0) blankStart = j;
                    continue;
                }

                // A table row indented to a list item's content belongs to the item, as GFM has it:
                // without this the table, and everything after it, fell out of the item.
                bool indentedTableRow = block.Kind != BlockKind.Blockquote && IsTableRow(blocks[j].Kind)
                    && MeasureLeadingWhitespace(text).columns >= contentColumn;

                // Handle indented content after blank lines
                if (blankStart >= 0)
                {
                    if (indentedTableRow || MeasureLeadingWhitespace(text).columns >= contentColumn
                        && blocks[j].Kind is BlockKind.Paragraph or BlockKind.IndentedCodeLine)
                    {
                        // Blank lines + indented content are children
                        for (int b = blankStart; b < j; b++)
                            children.Add(blocks[b]);
                        children.Add(blocks[j]);
                        blankStart = -1;
                        continue;
                    }
                    break;
                }

                // The rest of a table the item already holds, or one that starts right under its text.
                if (indentedTableRow)
                {
                    children.Add(blocks[j]);
                    continue;
                }

                // Handle lazy continuations
                if (blocks[j].Kind is BlockKind.Paragraph or BlockKind.IndentedCodeLine)
                {
                    if (block.Kind == BlockKind.Blockquote && blocks[j].Kind == BlockKind.IndentedCodeLine)
                        break;
                    children.Add(blocks[j]);
                    continue;
                }

                // Stop at other block types
                break;
            }

            if (children.Count > 0)
            {
                blocks[i] = block with { Children = children };
            }
        }
    }

    private static ParsedBlock ReclassifyAsParagraph(ParsedBlock block, string text,
        Dictionary<string, (string Url, string? Title)>? defs)
    {
        return block with
        {
            Kind = BlockKind.Paragraph,
            Runs = ParseInlines(text, out var imgs, out var lnks, out var emph, defs),
            Images = imgs,
            Links = lnks,
            EmphasisMarkers = emph,
        };
    }

    private static bool ContainsUnescapedPipe(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\') { i++; continue; }
            if (text[i] == '|') return true;
        }
        return false;
    }

    internal static bool IsSeparatorRow(string text, out List<ColumnAlignment> alignments)
    {
        alignments = [];
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return false;

        int start = 0;
        int end = trimmed.Length;
        if (trimmed[0] == '|') start = 1;
        if (end > start && trimmed[end - 1] == '|') end--;

        if (start >= end) return false;

        var inner = trimmed.Substring(start, end - start);
        int cellStart = 0;
        for (int ci = 0; ci <= inner.Length; ci++)
        {
            bool atPipe = ci < inner.Length && inner[ci] == '|';
            if (ci < inner.Length && inner[ci] == '\\') { ci++; continue; }
            if (!atPipe && ci < inner.Length) continue;

            var cell = inner.Substring(cellStart, ci - cellStart).Trim();
            if (cell.Length == 0) return false;

            bool leftColon = cell[0] == ':';
            bool rightColon = cell[cell.Length - 1] == ':';

            int dashS = leftColon ? 1 : 0;
            int dashE = rightColon ? cell.Length - 1 : cell.Length;
            if (dashE <= dashS) return false;

            for (int k = dashS; k < dashE; k++)
            {
                if (cell[k] != '-') return false;
            }

            if (leftColon && rightColon) alignments.Add(ColumnAlignment.Center);
            else if (rightColon) alignments.Add(ColumnAlignment.Right);
            else alignments.Add(ColumnAlignment.Left);

            cellStart = ci + 1;
        }

        return alignments.Count > 0;
    }

    internal static List<TableCellInfo> ParseTableCells(string text)
    {
        var cells = new List<TableCellInfo>();
        int pos = 0;

        // skip the leading pipe, and any indentation before it (a table nested in a list item)
        int indent = 0;
        while (indent < text.Length && text[indent] is ' ' or '\t') indent++;
        if (indent < text.Length && text[indent] == '|') pos = indent + 1;

        while (pos < text.Length)
        {
            int cellStart = pos;
            while (pos < text.Length)
            {
                if (text[pos] == '\\' && pos + 1 < text.Length) { pos += 2; continue; }
                if (text[pos] == '|') break;
                pos++;
            }

            // check if this is the trailing pipe (nothing after it or only whitespace)
            if (pos < text.Length && text[pos] == '|')
            {
                bool isTrailing = true;
                for (int k = pos + 1; k < text.Length; k++)
                {
                    if (text[k] != ' ' && text[k] != '\t') { isTrailing = false; break; }
                }

                if (isTrailing && cells.Count > 0)
                {
                    // include this last segment as a cell, then stop
                    cells.Add(new TableCellInfo(cellStart, pos - cellStart));
                    break;
                }

                cells.Add(new TableCellInfo(cellStart, pos - cellStart));
                pos++; // skip pipe
            }
            else
            {
                // end of text without pipe
                if (pos > cellStart || cells.Count > 0)
                    cells.Add(new TableCellInfo(cellStart, pos - cellStart));
                break;
            }
        }

        return cells;
    }

    public static bool IsFenceLine(string text) => GetFenceInfo(text).Count > 0;

    public static int GetFenceBacktickCount(string text) => GetFenceInfo(text).Count;

    internal static (int Count, string? Language, char Char) GetFenceInfo(string text)
    {
        var (chars, cols) = MeasureLeadingWhitespace(text);
        if (cols >= 4) return (0, null, '\0');
        var trimmed = chars > 0 ? text[chars..] : text;

        char fenceChar;
        if (trimmed.StartsWith("```")) fenceChar = '`';
        else if (trimmed.StartsWith("~~~")) fenceChar = '~';
        else return (0, null, '\0');

        int count = 0;
        while (count < trimmed.Length && trimmed[count] == fenceChar) count++;
        var infoString = trimmed[count..];
        if (fenceChar == '`' && infoString.Contains('`')) return (0, null, '\0');
        var lang = infoString.Trim().Split(' ', 2)[0];
        return (count, lang.Length > 0 ? lang : null, fenceChar);
    }

    internal static BlockKind ClassifyBlock(string text) => ClassifyBlock(text, out _, out _);

    internal static BlockKind ClassifyBlock(string text, out int leadingSpaces) =>
        ClassifyBlock(text, out leadingSpaces, out _);

    internal static BlockKind ClassifyBlock(string text, out int leadingSpaces, out int leadingColumns)
    {
        var (chars, cols) = MeasureLeadingWhitespace(text);
        if (cols >= 4) { leadingSpaces = 0; leadingColumns = 0; return BlockKind.IndentedCodeLine; }
        leadingSpaces = chars;
        leadingColumns = cols;
        if (chars > 0) text = text[chars..];

        if (text.StartsWith("######") && (text.Length == 6 || text[6] is ' ' or '\t'))
            return BlockKind.Heading6;
        if (text.StartsWith("#####") && !text.StartsWith("######") && (text.Length == 5 || text[5] is ' ' or '\t'))
            return BlockKind.Heading5;
        if (text.StartsWith("####") && !text.StartsWith("#####") && (text.Length == 4 || text[4] is ' ' or '\t'))
            return BlockKind.Heading4;
        if (text.StartsWith("###") && !text.StartsWith("####") && (text.Length == 3 || text[3] is ' ' or '\t'))
            return BlockKind.Heading3;
        if (text.StartsWith("##") && !text.StartsWith("###") && (text.Length == 2 || text[2] is ' ' or '\t'))
            return BlockKind.Heading2;
        if (text.StartsWith("#") && !text.StartsWith("##") && (text.Length == 1 || text[1] is ' ' or '\t'))
            return BlockKind.Heading1;

        if (IsThematicBreak(text))
            return BlockKind.ThematicBreak;

        if (text.Length >= 1 && text[0] is '-' or '*' or '+' &&
            (text.Length == 1 || text[1] is ' ' or '\t'))
        {
            if (text.Length >= 6 && text[2] == '[' && text[4] == ']' && text[5] == ' ')
            {
                if (text[3] == ' ') return BlockKind.TaskListItemUnchecked;
                if (text[3] is 'x' or 'X') return BlockKind.TaskListItemChecked;
            }
            return BlockKind.UnorderedListItem;
        }

        if (GetOrderedListPrefixLength(text) > 0)
            return BlockKind.OrderedListItem;

        if (text.StartsWith(">"))
            return BlockKind.Blockquote;

        leadingSpaces = 0;
        leadingColumns = 0;
        return BlockKind.Paragraph;
    }

    internal static int GetContentColumn(BlockKind kind, string text, int leadingChars = 0, int leadingColumns = 0)
    {
        if (kind == BlockKind.Blockquote)
            return leadingColumns + 2;

        int rawMarkerWidth = kind switch
        {
            BlockKind.UnorderedListItem
                or BlockKind.TaskListItemUnchecked
                or BlockKind.TaskListItemChecked => 1,
            BlockKind.OrderedListItem =>
                GetOrderedListPrefixLength(leadingChars > 0 ? text[leadingChars..] : text) - 1,
            _ => 0,
        };
        if (rawMarkerWidth <= 0) return 0;

        int markerEndCol = leadingColumns + rawMarkerWidth;
        int i = leadingChars + rawMarkerWidth;
        int col = markerEndCol;
        while (i < text.Length && (text[i] == ' ' || text[i] == '\t'))
        {
            if (text[i] == '\t')
                col = ((col / 4) + 1) * 4;
            else
                col++;
            i++;
        }

        if (col - markerEndCol > 4)
            return markerEndCol + 4;  // 5+ spaces: preserve extra indentation as code

        if (i >= text.Length)
            return markerEndCol + 1;

        return col;
    }

    internal static bool IsThematicBreak(string text)
    {
        int i = 0;
        while (i < text.Length && text[i] == ' ') i++;
        if (i >= text.Length) return false;
        char marker = text[i];
        if (marker is not '-' and not '*' and not '_') return false;
        int count = 0;
        for (int j = i; j < text.Length; j++)
        {
            if (text[j] == marker) count++;
            else if (text[j] is ' ' or '\t') continue;
            else return false;
        }
        return count >= 3;
    }

    internal static int GetOrderedListPrefixLength(string text)
    {
        int i = 0;
        while (i < text.Length && i < 9 && text[i] >= '0' && text[i] <= '9')
            i++;
        if (i == 0 || i > 9) return 0;
        if (i < text.Length && text[i] is '.' or ')')
        {
            if (i + 1 >= text.Length)
                return i + 1;
            if (text[i + 1] == ' ')
                return i + 2;
        }
        return 0;
    }

    internal static int GetContentEnd(string text)
    {
        int end = text.Length;
        while (true)
        {
            var span = text.AsSpan(0, end);
            if (span.EndsWith("<!--/@fg-->".AsSpan(), StringComparison.Ordinal))
                end -= 11;
            else if (span.EndsWith("<!--/@bg-->".AsSpan(), StringComparison.Ordinal))
                end -= 11;
            else if (span.EndsWith("<!--/@-->".AsSpan(), StringComparison.Ordinal))
                end -= 9;
            else
                break;
        }
        return end;
    }

    public static bool IsTrailingHardBreak(ParsedBlock parsed, string blockText)
    {
        if (parsed.Kind is BlockKind.FencedCodeLine or BlockKind.IndentedCodeLine) return false;

        int end = GetContentEnd(blockText);
        if (end == 0) return false;

        // Check for two or more trailing spaces (CommonMark hard break)
        if (end >= 2 && blockText[end - 1] == ' ' && blockText[end - 2] == ' ')
            return true;

        // Check for backslash hard break
        if (blockText[end - 1] != '\\') return false;

        int count = 0;
        for (int i = end - 1; i >= 0 && blockText[i] == '\\'; i--)
            count++;
        if (count % 2 == 0) return false;

        int backslashPos = end - 1;
        foreach (var run in parsed.Runs)
        {
            if (run.Style == InlineStyle.Code &&
                backslashPos >= run.Start &&
                backslashPos < run.Start + run.Length)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Whether the line after block <paramref name="index"/> continues its paragraph, so that a
    /// hard break ending the block breaks before it. A heading, a table row, a line before a block
    /// that interrupts the paragraph, or the document's last line has nothing to break before:
    /// CommonMark shows a <c>\</c> there as text. An empty next line counts as continuing, because
    /// Shift+Enter leaves one while the new line is still to be typed, and the editor cannot tell
    /// it from a blank line in the file.
    /// </summary>
    public static bool NextLineContinues(IReadOnlyList<ParsedBlock> blocks, int index, Func<int, string> getBlockText)
    {
        if (index + 1 >= blocks.Count) return false;
        var kind = blocks[index].Kind;
        if (kind is not (BlockKind.Paragraph or BlockKind.UnorderedListItem or BlockKind.OrderedListItem
            or BlockKind.TaskListItemUnchecked or BlockKind.TaskListItemChecked or BlockKind.Blockquote))
            return false;

        // A continuation line, lazy or not, parses as a paragraph of its own.
        var next = blocks[index + 1];
        if (next.Kind == BlockKind.Paragraph) return true;

        string nextText = getBlockText(index + 1);
        if (string.IsNullOrWhiteSpace(nextText)) return true;

        // Inside a quote, the next quote line continues the paragraph unless it starts a block.
        if (kind == BlockKind.Blockquote && next.Kind == BlockKind.Blockquote)
        {
            string inner = nextText.TrimStart(' ');
            inner = inner.Length > 1 && inner[1] == ' ' ? inner[2..] : inner[1..];
            return string.IsNullOrWhiteSpace(inner) || ClassifyBlock(inner) == BlockKind.Paragraph;
        }
        return false;
    }

    /// <summary>
    /// Offset where the block's trailing hard-break marker (<c>\</c> or the trailing spaces)
    /// begins, or -1 when the block does not end in a hard break.
    /// </summary>
    public static int GetTrailingHardBreakStart(ParsedBlock parsed, string blockText)
    {
        if (!IsTrailingHardBreak(parsed, blockText)) return -1;

        int end = GetContentEnd(blockText);
        if (blockText[end - 1] == '\\') return end - 1;

        int start = end;
        while (start > 0 && blockText[start - 1] == ' ') start--;
        return start;
    }

    internal static List<StyledRun> ParseInlines(string text)
    {
        return ParseInlines(text, out _);
    }

    internal static List<StyledRun> ParseInlines(string text, out List<InlineImage>? images)
    {
        return ParseInlines(text, out images, out _);
    }

    internal static List<StyledRun> ParseInlines(string text, out List<InlineImage>? images, out List<InlineLink>? links,
        Dictionary<string, (string Url, string? Title)>? defs = null)
    {
        return ParseInlines(text, out images, out links, out _, defs);
    }

    internal static List<StyledRun> ParseInlines(string text, out List<InlineImage>? images, out List<InlineLink>? links,
        out List<EmphasisMarker>? emphasisMarkers, Dictionary<string, (string Url, string? Title)>? defs = null)
    {
        images = null;
        links = null;
        emphasisMarkers = null;
        if (text.Length == 0)
            return [new StyledRun(0, 0, InlineStyle.Normal)];

        var styles = new InlineStyle[text.Length];

        MarkCodeSpansAndHtml(text, styles);
        MarkBackslashEscapes(text, styles);
        links = MarkAngleBracketAutolinks(text, styles);
        images = MarkImages(text, styles, defs);
        links = MarkLinks(text, styles, defs, links);
        links = MarkAutolinks(text, styles, links);
        links?.Sort((a, b) => a.Start.CompareTo(b.Start));
        MarkStrikethrough(text, styles, out emphasisMarkers);
        MarkEmphasis(text, styles, ref emphasisMarkers);

        return BuildRuns(styles);
    }

    private static void MarkBackslashEscapes(string text, InlineStyle[] styles)
    {
        for (int i = 0; i < text.Length - 1; i++)
        {
            if (styles[i] != InlineStyle.Normal) continue;
            if (text[i] == '\\' && IsAsciiPunctuation(text[i + 1]))
            {
                styles[i] = InlineStyle.Bold; // backslash: hidden in emitter
                styles[i + 1] = InlineStyle.Image; // escaped char: skipped by subsequent parsers, shown as Normal
                i++;
            }
        }
    }

    private static bool IsEmailLocalChar(char c) =>
        char.IsAsciiLetterOrDigit(c) || c is '.' or '!' or '#' or '$' or '%' or '&' or '\''
        or '*' or '+' or '/' or '=' or '?' or '^' or '_' or '`' or '{' or '|' or '}' or '~' or '-';

    private static bool IsAsciiPunctuation(char c) =>
        c is '!' or '"' or '#' or '$' or '%' or '&' or '\'' or '(' or ')' or '*' or '+' or ','
        or '-' or '.' or '/' or ':' or ';' or '<' or '=' or '>' or '?' or '@' or '[' or '\\'
        or ']' or '^' or '_' or '`' or '{' or '|' or '}' or '~';

    private static bool IsUnicodePunctuation(char c) =>
        IsAsciiPunctuation(c) || char.GetUnicodeCategory(c) is
            System.Globalization.UnicodeCategory.ConnectorPunctuation or
            System.Globalization.UnicodeCategory.DashPunctuation or
            System.Globalization.UnicodeCategory.ClosePunctuation or
            System.Globalization.UnicodeCategory.FinalQuotePunctuation or
            System.Globalization.UnicodeCategory.InitialQuotePunctuation or
            System.Globalization.UnicodeCategory.OtherPunctuation or
            System.Globalization.UnicodeCategory.OpenPunctuation or
            System.Globalization.UnicodeCategory.CurrencySymbol or
            System.Globalization.UnicodeCategory.MathSymbol or
            System.Globalization.UnicodeCategory.ModifierSymbol or
            System.Globalization.UnicodeCategory.OtherSymbol;

    private static void MarkRawHtmlInline(string text, InlineStyle[] styles)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (styles[i] != InlineStyle.Normal || text[i] != '<') continue;
            int end = TryMatchInlineHtmlTag(text, i);
            if (end < 0) continue;
            for (int j = i; j < end; j++)
                styles[j] = InlineStyle.Link;
            i = end - 1;
        }
    }

    private static int TryMatchInlineHtmlTag(string text, int start)
    {
        int i = start + 1;
        if (i >= text.Length) return -1;

        if (text[i] == '/')
        {
            i++;
            if (i >= text.Length || !char.IsAsciiLetter(text[i])) return -1;
            while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '-'))
                i++;
            while (i < text.Length && text[i] is ' ' or '\t') i++;
            if (i < text.Length && text[i] == '>') return i + 1;
            return -1;
        }

        if (text[i] == '!' && i + 1 < text.Length)
        {
            if (text[i + 1] == '-' && i + 2 < text.Length && text[i + 2] == '-')
            {
                int closeIdx = text.IndexOf("-->", i + 3, StringComparison.Ordinal);
                return closeIdx >= 0 ? closeIdx + 3 : -1;
            }
            if (char.IsAsciiLetterUpper(text[i + 1]))
            {
                int close = text.IndexOf('>', i + 2);
                return close >= 0 ? close + 1 : -1;
            }
            if (text[i + 1] == '[' && i + 8 < text.Length && text.AsSpan(i + 2, 6).SequenceEqual("CDATA["))
            {
                int close = text.IndexOf("]]>", i + 8, StringComparison.Ordinal);
                return close >= 0 ? close + 3 : -1;
            }
            return -1;
        }

        if (text[i] == '?')
        {
            int close = text.IndexOf("?>", i + 1, StringComparison.Ordinal);
            return close >= 0 ? close + 2 : -1;
        }

        if (!char.IsAsciiLetter(text[i])) return -1;
        i++;
        while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '-'))
            i++;
        while (i < text.Length && text[i] is ' ' or '\t' or '\n') i++;

        while (i < text.Length && (char.IsAsciiLetter(text[i]) || text[i] == '_' || text[i] == ':'))
        {
            i++;
            while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '-' or '.' or '_' or ':'))
                i++;
            while (i < text.Length && text[i] is ' ' or '\t' or '\n') i++;
            if (i < text.Length && text[i] == '=')
            {
                i++;
                while (i < text.Length && text[i] is ' ' or '\t' or '\n') i++;
                if (i >= text.Length) return -1;
                if (text[i] == '\'' || text[i] == '"')
                {
                    char q = text[i]; i++;
                    while (i < text.Length && text[i] != q) i++;
                    if (i >= text.Length) return -1;
                    i++;
                }
                else
                {
                    while (i < text.Length && text[i] != ' ' && text[i] != '\t' && text[i] != '\n' &&
                           text[i] != '"' && text[i] != '\'' && text[i] != '=' &&
                           text[i] != '<' && text[i] != '>' && text[i] != '`')
                        i++;
                }
            }
            while (i < text.Length && text[i] is ' ' or '\t' or '\n') i++;
        }

        if (i < text.Length && text[i] == '/') i++;
        if (i < text.Length && text[i] == '>') return i + 1;
        return -1;
    }

    private static void MarkCodeSpansAndHtml(string text, InlineStyle[] styles)
    {
        int i = 0;
        while (i < text.Length)
        {
            // Backslash escape: skip escaped character (prevents it starting a code span or HTML tag)
            if (text[i] == '\\' && i + 1 < text.Length && IsAsciiPunctuation(text[i + 1]))
            {
                i += 2;
                continue;
            }

            if (text[i] == '<' && styles[i] == InlineStyle.Normal)
            {
                int end = TryMatchInlineHtmlTag(text, i);
                if (end > 0)
                {
                    for (int j = i; j < end; j++)
                        styles[j] = InlineStyle.Link;
                    i = end;
                    continue;
                }
                int abEnd = TryMatchAngleBracketAutolink(text, i);
                if (abEnd > 0)
                {
                    i = abEnd;
                    continue;
                }
            }

            if (text[i] == '`')
            {
                int start = i;
                int backtickCount = 0;
                while (i < text.Length && text[i] == '`') { backtickCount++; i++; }

                int closeStart = FindClosingBackticks(text, i, backtickCount);
                if (closeStart >= 0)
                {
                    for (int j = start; j < closeStart + backtickCount; j++)
                        styles[j] = InlineStyle.Code;
                    i = closeStart + backtickCount;
                }
            }
            else
            {
                i++;
            }
        }
    }

    private static int TryMatchAngleBracketAutolink(string text, int start)
    {
        int closeAngle = text.IndexOf('>', start + 1);
        if (closeAngle < 0 || closeAngle == start + 1) return -1;
        for (int j = start + 1; j < closeAngle; j++)
        {
            char c = text[j];
            if (c == '<' || c == ' ' || c == '\t') return -1;
        }
        var inner = text.AsSpan(start + 1, closeAngle - start - 1);
        int colonPos = inner.IndexOf(':');
        if (colonPos >= 2 && colonPos <= 32)
        {
            bool schemeValid = char.IsAsciiLetter(inner[0]);
            for (int j = 1; j < colonPos && schemeValid; j++)
            {
                char sc = inner[j];
                if (!char.IsAsciiLetterOrDigit(sc) && sc != '+' && sc != '-' && sc != '.') schemeValid = false;
            }
            if (schemeValid && inner.Length > colonPos + 1)
                return closeAngle + 1;
        }
        if (IsEmailAutolink(inner))
            return closeAngle + 1;
        return -1;
    }

    private static int FindClosingBackticks(string text, int searchFrom, int count)
    {
        for (int i = searchFrom; i <= text.Length - count; i++)
        {
            if (text[i] == '`')
            {
                int run = 0;
                int start = i;
                while (i < text.Length && text[i] == '`') { run++; i++; }
                if (run == count) return start;
            }
        }
        return -1;
    }

    private static List<InlineImage>? MarkImages(string text, InlineStyle[] styles,
        Dictionary<string, (string Url, string? Title)>? defs = null)
    {
        List<InlineImage>? images = null;
        int i = 0;
        while (i <= text.Length - 4) // minimum: ![x] (shortcut reference)
        {
            if (text[i] != '!' || styles[i] != InlineStyle.Normal ||
                i + 1 >= text.Length || text[i + 1] != '[')
            {
                i++;
                continue;
            }

            int altStart = i + 2;
            int bracketClose = FindMatchingBracket(text, altStart, styles);
            if (bracketClose < 0)
            {
                i++;
                continue;
            }

            string altText = text[altStart..bracketClose];
            string url;
            string? title;
            int end;

            if (bracketClose + 1 < text.Length && text[bracketClose + 1] == '(')
            {
                int parenOpen = bracketClose + 2;
                int parenClose = ParseDestinationAndTitle(text, parenOpen, out url, out title);
                if (parenClose < 0) { i++; continue; }
                end = parenClose + 1;
            }
            else if (TryResolveReference(text, bracketClose, altText, defs, out url!, out title, out end, out _))
            {
                // resolved reference image
            }
            else { i++; continue; }

            int totalLength = end - i;
            images ??= [];
            images.Add(new InlineImage(i, totalLength, altText, url, title));

            for (int j = i; j < end; j++)
                styles[j] = InlineStyle.Image;

            i = end;
        }
        return images;
    }

    private static List<InlineLink>? MarkLinks(string text, InlineStyle[] styles,
        Dictionary<string, (string Url, string? Title)>? defs = null, List<InlineLink>? links = null)
    {

        // Collect opener positions ([ characters with Normal style, not preceded by image !)
        var openers = new List<int>();
        var active = new List<bool>();
        for (int k = 0; k < text.Length; k++)
        {
            if (text[k] == '[' && styles[k] == InlineStyle.Normal)
            {
                openers.Add(k);
                active.Add(true);
            }
        }

        // Scan for ] closers left-to-right; match with nearest active opener
        for (int ci = 0; ci < text.Length; ci++)
        {
            if (text[ci] != ']' || styles[ci] != InlineStyle.Normal) continue;

            // Find nearest active opener before this ]
            int openerIdx = -1;
            for (int oi = openers.Count - 1; oi >= 0; oi--)
            {
                if (openers[oi] >= ci) continue;
                if (!active[oi]) continue;
                openerIdx = oi;
                break;
            }
            if (openerIdx < 0) continue;

            int openPos = openers[openerIdx];
            int bracketClose = ci;
            string linkText = text[(openPos + 1)..bracketClose];
            string url;
            string? title;
            int end;
            string? refLabel = null;
            bool matched = false;

            if (bracketClose + 1 < text.Length && text[bracketClose + 1] == '(')
            {
                int parenOpen = bracketClose + 2;
                int parenClose = ParseDestinationAndTitle(text, parenOpen, out url, out title);
                if (parenClose >= 0)
                {
                    end = parenClose + 1;
                    matched = true;
                }
                else if (TryResolveReference(text, bracketClose, linkText, defs, out url!, out title, out end, out var rl2))
                {
                    refLabel = rl2;
                    matched = true;
                }
                else { url = ""; end = 0; }
            }
            else if (TryResolveReference(text, bracketClose, linkText, defs, out url!, out title, out end, out var rl))
            {
                refLabel = rl;
                matched = true;
            }
            else { url = ""; end = 0; }

            if (!matched)
            {
                active[openerIdx] = false;
                continue;
            }

            int totalLength = end - openPos;
            links ??= [];
            links.Add(new InlineLink(openPos, totalLength, linkText, url, title, refLabel));

            for (int j = openPos; j < end; j++)
                styles[j] = InlineStyle.Link;

            // Deactivate all openers between this opener and the closer (links can't nest)
            for (int oi = openerIdx; oi < openers.Count; oi++)
            {
                if (openers[oi] >= openPos && openers[oi] < end)
                    active[oi] = false;
            }

            // Also deactivate all openers BEFORE this one (they can't form links containing this one)
            for (int oi = 0; oi < openerIdx; oi++)
                active[oi] = false;

            ci = end - 1;
        }
        return links;
    }

    private static List<InlineLink>? MarkAngleBracketAutolinks(string text, InlineStyle[] styles)
    {
        List<InlineLink>? links = null;
        for (int i = 0; i < text.Length; i++)
        {
            if (styles[i] != InlineStyle.Normal || text[i] != '<') continue;
            links = TryAngleBracketAutolink(text, styles, links, i, out int abEnd);
            if (abEnd > i) { i = abEnd - 1; }
        }
        return links;
    }

    private static readonly string[] _autolinkPrefixes = ["https://", "http://", "ftp://", "www."];

    private static List<InlineLink>? MarkAutolinks(string text, InlineStyle[] styles, List<InlineLink>? links)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (styles[i] != InlineStyle.Normal) continue;

            if (text[i] == '<')
            {
                links = TryAngleBracketAutolink(text, styles, links, i, out int abEnd);
                if (abEnd > i) { i = abEnd - 1; continue; }
            }

            string? matchedPrefix = null;
            foreach (var prefix in _autolinkPrefixes)
            {
                if (i + prefix.Length < text.Length &&
                    text.AsSpan(i, prefix.Length).Equals(prefix.AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    matchedPrefix = prefix;
                    break;
                }
            }
            if (matchedPrefix == null) continue;

            if (i > 0 && !char.IsWhiteSpace(text[i - 1]) && text[i - 1] != '(' && text[i - 1] != '"' && text[i - 1] != '\'')
                continue;

            int urlEnd = i + matchedPrefix.Length;
            if (urlEnd >= text.Length || char.IsWhiteSpace(text[urlEnd])) continue;

            while (urlEnd < text.Length && text[urlEnd] != '<' && !char.IsWhiteSpace(text[urlEnd]))
                urlEnd++;

            urlEnd = TrimAutolinkTrailing(text, i, urlEnd);

            int length = urlEnd - i;
            if (length <= matchedPrefix.Length) continue;

            string urlText = text[i..urlEnd];
            string url = matchedPrefix == "www."
                ? "http://" + urlText
                : urlText;

            links ??= [];
            links.Add(new InlineLink(i, length, urlText, url, null));

            for (int j = i; j < urlEnd; j++)
                styles[j] = InlineStyle.Link;

            i = urlEnd - 1;
        }

        // Email autolinks (GFM extension)
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '@' || styles[i] != InlineStyle.Normal) continue;

            // Scan backwards for local part: [a-zA-Z0-9.!#$%&'*+/=?^_`{|}~-]+
            int localStart = i;
            while (localStart > 0 && IsEmailLocalChar(text[localStart - 1])
                   && styles[localStart - 1] == InlineStyle.Normal)
                localStart--;
            if (localStart == i) continue;

            // Scan forwards for domain: label(.label)+ where label = [a-zA-Z0-9]([a-zA-Z0-9-]*[a-zA-Z0-9])?
            int domainEnd = i + 1;
            bool hasDot = false;
            while (domainEnd < text.Length)
            {
                int labelStart = domainEnd;
                if (!char.IsAsciiLetterOrDigit(text[labelStart])) break;
                domainEnd = labelStart + 1;
                while (domainEnd < text.Length && (char.IsAsciiLetterOrDigit(text[domainEnd]) || text[domainEnd] == '-'))
                    domainEnd++;
                // Label must not end with hyphen
                if (text[domainEnd - 1] == '-') { domainEnd--; while (domainEnd > labelStart && text[domainEnd - 1] == '-') domainEnd--; break; }
                if (domainEnd < text.Length && text[domainEnd] == '.') { hasDot = true; domainEnd++; }
                else break;
            }
            if (!hasDot || domainEnd <= i + 1) continue;
            // Trim trailing dot from domain
            if (text[domainEnd - 1] == '.') domainEnd--;
            // Last char of domain must not be - or _
            if (text[domainEnd - 1] is '-' or '_') continue;
            // If next char after domain is - or _, the email is invalid
            if (domainEnd < text.Length && text[domainEnd] is '-' or '_') continue;

            string emailText = text[localStart..domainEnd];
            links ??= [];
            links.Add(new InlineLink(localStart, domainEnd - localStart, emailText, "mailto:" + emailText, null));
            for (int j = localStart; j < domainEnd; j++)
                styles[j] = InlineStyle.Link;
            i = domainEnd - 1;
        }

        return links;
    }

    private static int TrimAutolinkTrailing(string text, int start, int end)
    {
        while (end > start)
        {
            char c = text[end - 1];
            // GFM: if URL ends with ;, check for entity-like &name;
            if (c == ';')
            {
                int amp = end - 2;
                while (amp >= start && char.IsAsciiLetterOrDigit(text[amp])) amp--;
                if (amp >= start && text[amp] == '&' && amp < end - 2)
                {
                    end = amp;
                    continue;
                }
                end--;
                continue;
            }
            if (c == '?' || c == '!' || c == '.' || c == ',' || c == ':' || c == '*' || c == '_' || c == '~' || c == '\'' || c == '"')
            {
                end--;
                continue;
            }
            if (c == ')')
            {
                int open = 0, close = 0;
                for (int j = start; j < end; j++)
                {
                    if (text[j] == '(') open++;
                    else if (text[j] == ')') close++;
                }
                if (close > open) { end--; continue; }
            }
            break;
        }
        return end;
    }

    private static List<InlineLink>? TryAngleBracketAutolink(string text, InlineStyle[] styles,
        List<InlineLink>? links, int start, out int end)
    {
        end = start;
        int closeAngle = text.IndexOf('>', start + 1);
        if (closeAngle < 0 || closeAngle == start + 1) return links;

        for (int j = start + 1; j < closeAngle; j++)
        {
            char c = text[j];
            if (c == '<' || c == ' ' || c == '\t') return links;
        }

        var inner = text.AsSpan(start + 1, closeAngle - start - 1);

        int colonPos = inner.IndexOf(':');
        if (colonPos >= 2 && colonPos <= 32)
        {
            bool schemeValid = char.IsAsciiLetter(inner[0]);
            for (int j = 1; j < colonPos && schemeValid; j++)
            {
                char sc = inner[j];
                if (!char.IsAsciiLetterOrDigit(sc) && sc != '+' && sc != '-' && sc != '.') schemeValid = false;
            }
            if (schemeValid && inner.Length > colonPos + 1)
            {
                int totalLength = closeAngle - start + 1;
                string innerStr = inner.ToString();
                links ??= [];
                links.Add(new InlineLink(start, totalLength, innerStr, innerStr, null, IsAngleBracket: true));
                for (int j = start; j <= closeAngle; j++)
                    styles[j] = InlineStyle.Link;
                end = closeAngle + 1;
                return links;
            }
        }

        if (IsEmailAutolink(inner))
        {
            int totalLength = closeAngle - start + 1;
            string innerStr = inner.ToString();
            links ??= [];
            links.Add(new InlineLink(start, totalLength, innerStr, "mailto:" + innerStr, null, IsAngleBracket: true));
            for (int j = start; j <= closeAngle; j++)
                styles[j] = InlineStyle.Link;
            end = closeAngle + 1;
            return links;
        }

        return links;
    }

    private static bool IsEmailAutolink(ReadOnlySpan<char> s)
    {
        int at = s.IndexOf('@');
        if (at < 1 || at == s.Length - 1) return false;

        for (int i = 0; i < at; i++)
        {
            char c = s[i];
            if (char.IsAsciiLetterOrDigit(c)) continue;
            if (".!#$%&'*+/=?^_`{|}~-".Contains(c)) continue;
            return false;
        }

        int domainStart = at + 1;
        if (s[domainStart] == '-' || s[domainStart] == '.') return false;
        if (s[^1] == '-' || s[^1] == '.') return false;

        bool hasDot = false;
        for (int i = domainStart; i < s.Length; i++)
        {
            char c = s[i];
            if (char.IsAsciiLetterOrDigit(c)) continue;
            if (c == '-') continue;
            if (c == '.')
            {
                if (i + 1 < s.Length && (s[i + 1] == '.' || s[i + 1] == '-')) return false;
                hasDot = true;
                continue;
            }
            return false;
        }

        return hasDot;
    }

    private static bool TryResolveReference(string text, int bracketClose, string fallbackLabel,
        Dictionary<string, (string Url, string? Title)>? defs, out string url, out string? title, out int end, out string refLabel)
    {
        url = ""; title = null; end = 0; refLabel = "";
        if (defs == null) return false;

        // Full reference [text][ref] or collapsed reference [text][]
        if (bracketClose + 1 < text.Length && text[bracketClose + 1] == '[')
        {
            int refStart = bracketClose + 2;
            string label;

            if (refStart < text.Length && text[refStart] == ']')
            {
                label = fallbackLabel;
                end = refStart + 1;
            }
            else
            {
                int refClose = text.IndexOf(']', refStart);
                if (refClose < 0) return false;
                label = text[refStart..refClose];
                if (LabelContainsUnescapedBracket(label)) return false;
                end = refClose + 1;
            }

            if (!defs.TryGetValue(CaseFoldLabel(label), out var def)) return false;
            url = def.Url;
            title = def.Title;
            refLabel = label;
            return true;
        }

        // Shortcut reference [text]
        if (defs.TryGetValue(CaseFoldLabel(fallbackLabel), out var shortcutDef))
        {
            url = shortcutDef.Url;
            title = shortcutDef.Title;
            end = bracketClose + 1;
            refLabel = fallbackLabel;
            return true;
        }

        return false;
    }

    private static int FindMatchingBracket(string text, int from, InlineStyle[]? styles = null)
    {
        int depth = 1;
        for (int i = from; i < text.Length; i++)
        {
            if (styles != null && styles[i] != InlineStyle.Normal) continue;
            if (text[i] == '\\' && i + 1 < text.Length) { i++; continue; }
            if (text[i] == '[') depth++;
            else if (text[i] == ']') { depth--; if (depth == 0) return i; }
        }
        return -1;
    }

    private static int FindUnescapedBracketClose(string text, int from)
    {
        for (int i = from; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length) { i++; continue; }
            if (text[i] == ']') return i;
        }
        return -1;
    }

    private static bool LabelContainsUnescapedBracket(string label)
    {
        for (int i = 0; i < label.Length; i++)
        {
            if (label[i] == '\\' && i + 1 < label.Length) { i++; continue; }
            if (label[i] == '[') return true;
        }
        return false;
    }

    private static int ParseDestinationAndTitle(string text, int from, out string url, out string? title)
    {
        url = "";
        title = null;
        int i = from;

        // skip leading whitespace
        while (i < text.Length && text[i] == ' ') i++;
        if (i >= text.Length) return -1;

        // parse destination
        int urlStart;
        if (text[i] == '<')
        {
            // angle-bracket destination
            urlStart = i + 1;
            i++;
            while (i < text.Length && text[i] != '>' && text[i] != '\n')
            {
                if (text[i] == '\\' && i + 1 < text.Length) i++;
                i++;
            }
            if (i >= text.Length || text[i] != '>') return -1;
            url = text[urlStart..i];
            i++; // past '>'
        }
        else
        {
            // bare destination — balanced parens allowed
            urlStart = i;
            int parenDepth = 0;
            while (i < text.Length)
            {
                if (text[i] == '\\' && i + 1 < text.Length) { i += 2; continue; }
                if (text[i] == ' ' || text[i] == '\n') break;
                if (text[i] == '(') { parenDepth++; i++; continue; }
                if (text[i] == ')') { if (parenDepth == 0) break; parenDepth--; i++; continue; }
                i++;
            }
            url = text[urlStart..i];
        }

        // skip whitespace between destination and title (newlines allowed)
        while (i < text.Length && (text[i] == ' ' || text[i] == '\n')) i++;
        if (i >= text.Length) return -1;

        // check for closing paren (no title)
        if (text[i] == ')')
            return i;

        // parse optional title
        char titleOpen = text[i];
        char titleClose;
        if (titleOpen == '"') titleClose = '"';
        else if (titleOpen == '\'') titleClose = '\'';
        else if (titleOpen == '(') titleClose = ')';
        else return -1;

        i++; // past opening quote
        int titleStart = i;
        while (i < text.Length && text[i] != titleClose)
        {
            if (text[i] == '\\' && i + 1 < text.Length) i++;
            i++;
        }
        if (i >= text.Length) return -1;
        title = text[titleStart..i];
        i++; // past closing quote

        // skip whitespace, expect closing paren
        while (i < text.Length && (text[i] == ' ' || text[i] == '\n')) i++;
        if (i >= text.Length || text[i] != ')') return -1;
        return i;
    }

    private static void MarkStrikethrough(string text, InlineStyle[] styles, out List<EmphasisMarker>? markers)
    {
        markers = null;
        int i = 0;
        while (i <= text.Length - 4)
        {
            if (styles[i] != InlineStyle.Normal || text[i] != '~' || text[i + 1] != '~')
            {
                i++;
                continue;
            }

            int openStart = i;
            i += 2;

            int closeStart = FindClosingDelimiter(text, styles, i, 2, '~');
            if (closeStart >= 0)
            {
                for (int k = openStart; k < closeStart + 2; k++)
                    styles[k] = InlineStyle.Strikethrough;
                markers ??= new();
                markers.Add(new EmphasisMarker(openStart, 2));
                markers.Add(new EmphasisMarker(closeStart, 2));
                i = closeStart + 2;
            }
        }
    }

    private static void MarkEmphasis(string text, InlineStyle[] styles, ref List<EmphasisMarker>? markers)
    {

        var delimiters = new List<(int Pos, int Count, bool CanOpen, bool CanClose, char Char)>();
        int i = 0;
        while (i < text.Length)
        {
            if (styles[i] != InlineStyle.Normal || (text[i] != '*' && text[i] != '_')) { i++; continue; }

            char dc = text[i];
            int start = i;
            while (i < text.Length && text[i] == dc && styles[i] == InlineStyle.Normal) i++;
            int count = i - start;

            char before = start > 0 ? text[start - 1] : ' ';
            char after = i < text.Length ? text[i] : ' ';
            bool leftFlanking = !char.IsWhiteSpace(after)
                && (!IsUnicodePunctuation(after) || char.IsWhiteSpace(before) || IsUnicodePunctuation(before));
            bool rightFlanking = !char.IsWhiteSpace(before)
                && (!IsUnicodePunctuation(before) || char.IsWhiteSpace(after) || IsUnicodePunctuation(after));

            bool canOpen, canClose;
            if (dc == '*')
            {
                canOpen = leftFlanking;
                canClose = rightFlanking;
            }
            else // '_'
            {
                canOpen = leftFlanking && (!rightFlanking || IsUnicodePunctuation(before));
                canClose = rightFlanking && (!leftFlanking || IsUnicodePunctuation(after));
            }

            delimiters.Add((start, count, canOpen, canClose, dc));
        }

        for (int ci = 0; ci < delimiters.Count; ci++)
        {
            var closer = delimiters[ci];
            if (!closer.CanClose || closer.Count == 0) continue;

            for (int oi = ci - 1; oi >= 0; oi--)
            {
                var opener = delimiters[oi];
                if (!opener.CanOpen || opener.Count == 0) continue;
                if (opener.Char != closer.Char) continue;

                if ((opener.CanClose || closer.CanOpen) && (opener.Count + closer.Count) % 3 == 0
                    && opener.Count % 3 != 0 && closer.Count % 3 != 0)
                    continue;

                int consume = (opener.Count >= 2 && closer.Count >= 2) ? 2 : 1;
                var emphStyle = consume == 2 ? InlineStyle.Bold : InlineStyle.Italic;

                int markerOpenStart = opener.Pos + opener.Count - consume;
                int markerCloseStart = closer.Pos;

                for (int j = markerOpenStart; j < markerCloseStart + consume; j++)
                {
                    if (styles[j] == InlineStyle.Normal)
                        styles[j] = emphStyle;
                    else if ((styles[j] == InlineStyle.Bold && emphStyle == InlineStyle.Italic)
                          || (styles[j] == InlineStyle.Italic && emphStyle == InlineStyle.Bold))
                        styles[j] = InlineStyle.BoldItalic;
                }

                markers ??= new();
                markers.Add(new EmphasisMarker(markerOpenStart, consume));
                markers.Add(new EmphasisMarker(markerCloseStart, consume));

                opener = opener with { Count = opener.Count - consume };
                closer = closer with { Count = closer.Count - consume, Pos = closer.Pos + consume };
                delimiters[oi] = opener;
                delimiters[ci] = closer;

                for (int ri = oi + 1; ri < ci; ri++)
                    delimiters[ri] = delimiters[ri] with { Count = 0 };

                if (closer.Count > 0) ci--;
                break;
            }
        }
    }

    public static int GetMarkerLength(InlineStyle style) => style switch
    {
        InlineStyle.Bold => 2,
        InlineStyle.Italic => 1,
        InlineStyle.BoldItalic => 3,
        InlineStyle.Strikethrough => 2,
        _ => 0,
    };

    private static readonly string[] _inlineMarkers = ["**", "~~", "*", "`"];

    public static string NormalizeAdjacentMarkers(string text)
    {
        text = CollapseAdjacentColorTags(text);
        foreach (var marker in _inlineMarkers)
            text = CollapseAdjacentMarker(text, marker);
        return text;
    }

    public static bool HasAdjacentMarkers(string text)
    {
        if (HasAdjacentColorTags(text))
            return true;
        foreach (var marker in _inlineMarkers)
        {
            if (FindAdjacentMarker(text, marker) >= 0)
                return true;
        }
        return false;
    }

    private static bool HasAdjacentColorTags(string text)
    {
        if (!text.Contains("--><!--@"))
            return false;
        int pos = 0;
        while (FindNextColorTag(text, ref pos, out _, out int tagEnd, out bool isOpener, out _, out _))
        {
            if (!isOpener && tagEnd < text.Length && text[tagEnd] == '<')
            {
                int nextPos = tagEnd;
                if (FindNextColorTag(text, ref nextPos, out int nextStart, out _, out bool nextIsOpener, out _, out _)
                    && nextIsOpener && nextStart == tagEnd)
                    return true;
            }
        }
        return false;
    }

    private static string CollapseAdjacentColorTags(string text)
    {
        if (!text.Contains("--><!--@"))
            return text;

        var tags = new List<(int start, int end, bool isOpener)>();
        int scanPos = 0;
        while (FindNextColorTag(text, ref scanPos, out int tagStart, out int tagEnd, out bool isOpener, out _, out _))
            tags.Add((tagStart, tagEnd, isOpener));

        if (tags.Count < 3) return text;

        var removeRanges = new List<(int start, int end)>();
        var openerStack = new Stack<string>();

        int i = 0;
        while (i < tags.Count)
        {
            if (tags[i].isOpener)
            {
                openerStack.Push(text[tags[i].start..tags[i].end]);
                i++;
            }
            else
            {
                string activeOpener = openerStack.Count > 0 ? openerStack.Pop() : "";

                if (i + 1 < tags.Count
                    && tags[i + 1].isOpener
                    && tags[i + 1].start == tags[i].end
                    && text[tags[i + 1].start..tags[i + 1].end] == activeOpener)
                {
                    removeRanges.Add((tags[i].start, tags[i + 1].end));
                    openerStack.Push(activeOpener);
                    i += 2;
                }
                else
                {
                    i++;
                }
            }
        }

        if (removeRanges.Count == 0) return text;

        var sb = new StringBuilder(text.Length);
        int lastCopy = 0;
        foreach (var (start, end) in removeRanges)
        {
            sb.Append(text, lastCopy, start - lastCopy);
            lastCopy = end;
        }
        sb.Append(text, lastCopy, text.Length - lastCopy);
        return sb.ToString();
    }

    private static int FindAdjacentMarker(string text, string marker)
    {
        char mc = marker[0];
        int mlen = marker.Length;
        int minLen = mlen * 2 + 1;
        if (text.Length < minLen) return -1;

        for (int i = 0; i <= text.Length - minLen; i++)
        {
            if (i > 0 && text[i - 1] == mc) continue;
            if (!IsExactMarker(text, i, mc, mlen)) continue;

            int ws = i + mlen;
            while (ws < text.Length && text[ws] == ' ') ws++;
            if (ws == i + mlen) continue;

            if (ws + mlen > text.Length) continue;
            if (!IsExactMarker(text, ws, mc, mlen)) continue;

            return i;
        }
        return -1;
    }

    private static string CollapseAdjacentMarker(string text, string marker)
    {
        char mc = marker[0];
        int mlen = marker.Length;
        int minLen = mlen * 2 + 1;
        if (text.Length < minLen) return text;

        StringBuilder? sb = null;
        int lastCopy = 0;

        for (int i = 0; i <= text.Length - minLen; i++)
        {
            if (i > 0 && text[i - 1] == mc) continue;
            if (!IsExactMarker(text, i, mc, mlen)) continue;

            int ws = i + mlen;
            while (ws < text.Length && text[ws] == ' ') ws++;
            if (ws == i + mlen) continue;

            if (ws + mlen > text.Length) continue;
            if (!IsExactMarker(text, ws, mc, mlen)) continue;

            sb ??= new StringBuilder(text.Length);
            sb.Append(text, lastCopy, i - lastCopy);
            sb.Append(' ');
            lastCopy = ws + mlen;
            i = lastCopy - 1;
        }

        if (sb == null) return text;
        sb.Append(text, lastCopy, text.Length - lastCopy);
        return sb.ToString();
    }

    private static bool IsExactMarker(string text, int pos, char mc, int mlen)
    {
        for (int j = 0; j < mlen; j++)
            if (text[pos + j] != mc) return false;
        return pos + mlen >= text.Length || text[pos + mlen] != mc;
    }

    private static int FindClosingDelimiter(string text, InlineStyle[] styles, int searchFrom, int count, char delimiter)
    {
        for (int i = searchFrom; i <= text.Length - count; i++)
        {
            if (styles[i] != InlineStyle.Normal) continue;
            if (text[i] != delimiter) continue;

            int run = 0;
            int start = i;
            while (i < text.Length && text[i] == delimiter && styles[i] == InlineStyle.Normal)
            {
                run++;
                i++;
            }

            if (run >= count) return start;
            i = start;
        }
        return -1;
    }

    private static List<StyledRun> BuildRuns(InlineStyle[] styles)
    {
        var runs = new List<StyledRun>();
        if (styles.Length == 0)
        {
            runs.Add(new StyledRun(0, 0, InlineStyle.Normal));
            return runs;
        }

        int start = 0;
        var current = styles[0];
        for (int i = 1; i < styles.Length; i++)
        {
            if (styles[i] != current)
            {
                runs.Add(new StyledRun(start, i - start, current));
                start = i;
                current = styles[i];
            }
        }
        runs.Add(new StyledRun(start, styles.Length - start, current));
        return runs;
    }

    // ---- Comment-based extensions (<!--@...-->) ----

    private const string ThemeOpen = "<!--@theme";
    private const string CommentClose = "-->";
    private const string DivOpen = "<!--@div ";
    private const string DivClose = "<!--/@div-->";
    private const string PageBreakTag = "<!--@pagebreak-->";

    internal static bool IsPageBreak(string text) =>
        text.AsSpan().Trim().Equals(PageBreakTag, StringComparison.OrdinalIgnoreCase);

    internal static bool IsThemeBlock(string text)
    {
        var trimmed = text.AsSpan().Trim();
        return trimmed.StartsWith(ThemeOpen.AsSpan(), StringComparison.OrdinalIgnoreCase)
               && trimmed.EndsWith(CommentClose.AsSpan(), StringComparison.Ordinal);
    }

    internal static bool IsThemeBlockStart(string text)
    {
        var trimmed = text.AsSpan().Trim();
        return trimmed.StartsWith(ThemeOpen.AsSpan(), StringComparison.OrdinalIgnoreCase)
               && !trimmed.EndsWith(CommentClose.AsSpan(), StringComparison.Ordinal);
    }

    private static readonly string[] _htmlBlockType1Tags = ["pre", "script", "style", "textarea"];

    private static readonly string[] _htmlBlockType6Tags =
    [
        "address", "article", "aside", "base", "basefont", "blockquote", "body",
        "caption", "center", "col", "colgroup", "dd", "details", "dialog", "dir",
        "div", "dl", "dt", "fieldset", "figcaption", "figure", "footer", "form",
        "frame", "frameset", "h1", "h2", "h3", "h4", "h5", "h6", "head", "header",
        "hr", "html", "iframe", "legend", "li", "link", "main", "menu", "menuitem",
        "nav", "noframes", "ol", "optgroup", "option", "p", "param", "search",
        "section", "summary", "table", "tbody", "td", "tfoot", "th", "thead",
        "title", "tr", "track", "ul"
    ];

    internal static int GetHtmlBlockType(string text)
    {
        // Up to 3 spaces of indentation allowed
        int indent = 0;
        while (indent < text.Length && indent < 3 && text[indent] == ' ') indent++;
        if (indent >= text.Length || text[indent] != '<') return 0;

        var line = text.AsSpan(indent);

        // Type 2: <!-- (but not our custom <!--@ extensions)
        if (line.StartsWith("<!--".AsSpan()) && !line.StartsWith("<!--@".AsSpan())) return 2;
        // Type 3: <?
        if (line.StartsWith("<?".AsSpan())) return 3;
        // Type 4: <! + uppercase letter
        if (line.Length >= 3 && line[1] == '!' && char.IsAsciiLetterUpper(line[2])) return 4;
        // Type 5: <![CDATA[
        if (line.StartsWith("<![CDATA[".AsSpan())) return 5;

        // Type 1: <pre, <script, <style, <textarea (case-insensitive)
        foreach (var tag in _htmlBlockType1Tags)
        {
            if (line.Length >= tag.Length + 1
                && line[1..].StartsWith(tag.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                int afterTag = 1 + tag.Length;
                if (afterTag >= line.Length || line[afterTag] == ' ' || line[afterTag] == '\t'
                    || line[afterTag] == '>' || line[afterTag] == '\n')
                    return 1;
                // self-closing e.g. <script/>
                if (line[afterTag] == '/' && afterTag + 1 < line.Length && line[afterTag + 1] == '>')
                    return 1;
            }
        }

        // Type 6: open or closing tag of block-level element
        bool isClosing = line.Length > 2 && line[1] == '/';
        int tagStart = isClosing ? 2 : 1;
        int tagEnd = tagStart;
        while (tagEnd < line.Length && char.IsAsciiLetterOrDigit(line[tagEnd])) tagEnd++;
        if (tagEnd > tagStart)
        {
            var tagName = line[tagStart..tagEnd].ToString().ToLowerInvariant();
            if (Array.IndexOf(_htmlBlockType6Tags, tagName) >= 0)
            {
                if (tagEnd >= line.Length) return 6;
                char after = line[tagEnd];
                if (after == ' ' || after == '\t' || after == '>' || after == '\n' || after == '/')
                    return 6;
                if (isClosing && after == '>') return 6;
            }
        }

        // Type 7: complete open tag (not type 6) or closing tag, alone on line
        if (IsCompleteHtmlBlockTag(line))
            return 7;

        return 0;
    }

    private static bool IsCompleteHtmlBlockTag(ReadOnlySpan<char> line)
    {
        if (line.Length < 3 || line[0] != '<') return false;

        bool isClosing = line[1] == '/';
        int p = isClosing ? 2 : 1;
        if (p >= line.Length || !char.IsAsciiLetter(line[p])) return false;
        int tagStart = p;
        p++;
        while (p < line.Length && (char.IsAsciiLetterOrDigit(line[p]) || line[p] == '-')) p++;
        int tagEnd = p;

        // Check it's not a type 6 tag
        var tagName = line[tagStart..tagEnd].ToString().ToLowerInvariant();
        if (Array.IndexOf(_htmlBlockType6Tags, tagName) >= 0) return false;

        if (isClosing)
        {
            while (p < line.Length && (line[p] == ' ' || line[p] == '\t')) p++;
            if (p >= line.Length || line[p] != '>') return false;
            p++;
        }
        else
        {
            // Consume attributes
            while (p < line.Length)
            {
                // Skip whitespace
                int ws = p;
                while (p < line.Length && (line[p] == ' ' || line[p] == '\t')) p++;
                if (p >= line.Length) return false;
                if (line[p] == '>') { p++; break; }
                if (line[p] == '/' && p + 1 < line.Length && line[p + 1] == '>') { p += 2; break; }
                if (p == ws) return false;
                // Attribute name
                if (!char.IsAsciiLetter(line[p]) && line[p] != '_' && line[p] != ':') return false;
                p++;
                while (p < line.Length && (char.IsAsciiLetterOrDigit(line[p]) || line[p] == '_' || line[p] == '.' || line[p] == ':' || line[p] == '-')) p++;
                // Optional value
                int beforeEq = p;
                while (p < line.Length && (line[p] == ' ' || line[p] == '\t')) p++;
                if (p < line.Length && line[p] == '=')
                {
                    p++;
                    while (p < line.Length && (line[p] == ' ' || line[p] == '\t')) p++;
                    if (p >= line.Length) return false;
                    if (line[p] == '"') { p++; while (p < line.Length && line[p] != '"') p++; if (p >= line.Length) return false; p++; }
                    else if (line[p] == '\'') { p++; while (p < line.Length && line[p] != '\'') p++; if (p >= line.Length) return false; p++; }
                    else { while (p < line.Length && line[p] != ' ' && line[p] != '\t' && line[p] != '"' && line[p] != '\'' && line[p] != '=' && line[p] != '<' && line[p] != '>' && line[p] != '`') p++; }
                }
                else { p = beforeEq; }
            }
            if (p == 0 || (line[p - 1] != '>' && !(p >= 2 && line[p - 2] == '/' && line[p - 1] == '>')))
                return false;
        }

        // Rest of line must be blank
        while (p < line.Length && (line[p] == ' ' || line[p] == '\t')) p++;
        return p >= line.Length;
    }

    internal static bool IsHtmlBlockEnd(string text, int type)
    {
        return type switch
        {
            1 => text.Contains("</pre>", StringComparison.OrdinalIgnoreCase)
                 || text.Contains("</script>", StringComparison.OrdinalIgnoreCase)
                 || text.Contains("</style>", StringComparison.OrdinalIgnoreCase)
                 || text.Contains("</textarea>", StringComparison.OrdinalIgnoreCase),
            2 => text.Contains("-->"),
            3 => text.Contains("?>"),
            4 => text.Contains('>'),
            5 => text.Contains("]]>"),
            6 => string.IsNullOrWhiteSpace(text),
            7 => string.IsNullOrWhiteSpace(text),
            _ => false
        };
    }

    internal static bool IsColorDivOpen(string text) => TryExtractDivOpen(text, out _);

    internal static bool IsColorDivClose(string text) => TryExtractDivClose(text, out _);

    internal static bool TryExtractDivOpen(string text, out int tagEnd)
    {
        tagEnd = 0;
        var span = text.AsSpan();
        int leading = span.Length - span.TrimStart().Length;
        var after = span[leading..];
        if (!after.StartsWith(DivOpen.AsSpan(), StringComparison.OrdinalIgnoreCase))
            return false;
        int closeIdx = text.IndexOf(CommentClose, leading + DivOpen.Length, StringComparison.Ordinal);
        if (closeIdx < 0) return false;
        tagEnd = closeIdx + CommentClose.Length;
        return true;
    }

    internal static bool TryExtractDivClose(string text, out int tagStart)
    {
        tagStart = 0;
        var span = text.AsSpan();
        var trimmedEnd = span.TrimEnd();
        if (!trimmedEnd.EndsWith(DivClose.AsSpan(), StringComparison.OrdinalIgnoreCase))
            return false;
        tagStart = trimmedEnd.Length - DivClose.Length;
        return true;
    }

    internal static int FindInlineColorOpenEnd(string text)
    {
        if (!text.StartsWith("<!--@", StringComparison.Ordinal))
            return -1;
        if (text.Length > 5 && text[5] == '/')
            return -1;
        int close = text.IndexOf("-->", 5, StringComparison.Ordinal);
        if (close < 0) return -1;
        return close + 3;
    }

    internal static int FindInlineColorCloseStart(string text)
    {
        int idx = text.LastIndexOf("<!--/@", StringComparison.Ordinal);
        if (idx < 0) return -1;
        int close = text.IndexOf("-->", idx + 6, StringComparison.Ordinal);
        if (close < 0) return -1;
        if (close + 3 != text.Length) return -1;
        return idx;
    }

    internal static string InlineOpenToDivOpen(string tag)
    {
        var body = tag.AsSpan()[5..^3].Trim();
        return $"{DivOpen}{body}{CommentClose}";
    }

    internal static Dictionary<string, RgbColor> ParseThemeBlock(string text)
    {
        var result = new Dictionary<string, RgbColor>(StringComparer.OrdinalIgnoreCase);
        var trimmed = text.AsSpan().Trim();
        if (!trimmed.StartsWith(ThemeOpen.AsSpan(), StringComparison.OrdinalIgnoreCase)
            || !trimmed.EndsWith(CommentClose.AsSpan(), StringComparison.Ordinal))
            return result;

        var body = trimmed[ThemeOpen.Length..^CommentClose.Length].ToString();
        var entries = body.Contains('\n')
            ? SplitLines(body)
            : new List<string>(body.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        foreach (var rawLine in entries)
        {
            var line = rawLine.AsSpan().Trim();
            if (line.IsEmpty) continue;

            int eq = line.IndexOf('=');
            if (eq < 0) continue;

            var name = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (name.IsEmpty || value.IsEmpty) continue;

            if (TryParseColor(value, out var color))
                result[name.ToString()] = color;
        }
        return result;
    }

    internal static BlockColor? ParseDivProperties(string text, Dictionary<string, RgbColor>? theme)
    {
        var trimmed = text.AsSpan().Trim();
        if (!trimmed.StartsWith(DivOpen.AsSpan(), StringComparison.OrdinalIgnoreCase)
            || !trimmed.EndsWith(CommentClose.AsSpan(), StringComparison.Ordinal))
            return null;

        var props = trimmed[DivOpen.Length..^CommentClose.Length].Trim();
        return ParseColorProperties(props, theme);
    }

    private static BlockColor? ParseColorProperties(ReadOnlySpan<char> props, Dictionary<string, RgbColor>? theme)
    {
        RgbColor? fg = null, bg = null;

        while (!props.IsEmpty)
        {
            while (!props.IsEmpty && props[0] == ' ') props = props[1..];
            if (props.IsEmpty) break;

            int space = props.IndexOf(' ');
            var token = space >= 0 ? props[..space] : props;
            props = space >= 0 ? props[(space + 1)..] : ReadOnlySpan<char>.Empty;

            if (token.StartsWith("fg:".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                if (ResolveColor(token[3..], theme, out var c)) fg = c;
            }
            else if (token.StartsWith("bg:".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                if (ResolveColor(token[3..], theme, out var c)) bg = c;
            }
        }

        if (fg == null && bg == null) return null;
        return new BlockColor(fg, bg);
    }

    internal static bool FindNextColorTag(string text, ref int pos,
        out int tagStart, out int tagEnd, out bool isOpener, out int bodyStart, out int bodyEnd)
    {
        tagStart = tagEnd = bodyStart = bodyEnd = 0;
        isOpener = false;

        while (pos < text.Length - 6)
        {
            if (text[pos] != '<' || pos + 4 >= text.Length
                || text[pos + 1] != '!' || text[pos + 2] != '-' || text[pos + 3] != '-')
            {
                pos++;
                continue;
            }

            if (text[pos + 4] == '@')
            {
                int closeIdx = text.IndexOf("-->", pos + 5, StringComparison.Ordinal);
                if (closeIdx < 0) { pos++; continue; }
                tagStart = pos;
                tagEnd = closeIdx + 3;
                isOpener = true;
                bodyStart = pos + 5;
                bodyEnd = closeIdx;
                pos = tagEnd;
                return true;
            }

            if (pos + 5 < text.Length && text[pos + 4] == '/' && text[pos + 5] == '@')
            {
                int closeIdx = text.IndexOf("-->", pos + 6, StringComparison.Ordinal);
                if (closeIdx < 0) { pos++; continue; }
                tagStart = pos;
                tagEnd = closeIdx + 3;
                isOpener = false;
                bodyStart = pos + 6;
                bodyEnd = closeIdx;
                pos = tagEnd;
                return true;
            }

            pos++;
        }
        return false;
    }

    internal static List<ColorSpan>? ParseInlineColorTags(string text, Dictionary<string, RgbColor>? theme)
    {
        List<ColorSpan>? spans = null;
        var openFg = new Stack<(int tagEnd, RgbColor color)>();
        var openBg = new Stack<(int tagEnd, RgbColor color)>();

        int pos = 0;
        while (FindNextColorTag(text, ref pos, out int tagStart, out int tagEnd, out bool isOpener,
                   out int bodyStart, out int bodyEnd))
        {
            var body = text.AsSpan()[bodyStart..bodyEnd].Trim();

            if (isOpener)
            {
                if (body.StartsWith("fg:".AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    int spaceInBody = body.IndexOf(' ');
                    var fgToken = spaceInBody >= 0 ? body[3..spaceInBody] : body[3..];
                    if (ResolveColor(fgToken, theme, out var fgColor))
                        openFg.Push((tagEnd, fgColor));

                    if (spaceInBody >= 0)
                    {
                        var rest = body[(spaceInBody + 1)..].Trim();
                        if (rest.StartsWith("bg:".AsSpan(), StringComparison.OrdinalIgnoreCase)
                            && ResolveColor(rest[3..], theme, out var bgColor))
                            openBg.Push((tagEnd, bgColor));
                    }
                }
                else if (body.StartsWith("bg:".AsSpan(), StringComparison.OrdinalIgnoreCase))
                {
                    int spaceInBody = body.IndexOf(' ');
                    var bgToken = spaceInBody >= 0 ? body[3..spaceInBody] : body[3..];
                    if (ResolveColor(bgToken, theme, out var bgColor))
                        openBg.Push((tagEnd, bgColor));

                    if (spaceInBody >= 0)
                    {
                        var rest = body[(spaceInBody + 1)..].Trim();
                        if (rest.StartsWith("fg:".AsSpan(), StringComparison.OrdinalIgnoreCase)
                            && ResolveColor(rest[3..], theme, out var fgColor))
                            openFg.Push((tagEnd, fgColor));
                    }
                }
            }
            else
            {
                bool closeFg = body.Equals("fg".AsSpan(), StringComparison.OrdinalIgnoreCase)
                               || body.IsEmpty;
                bool closeBg = body.Equals("bg".AsSpan(), StringComparison.OrdinalIgnoreCase)
                               || body.IsEmpty;

                if (closeFg && openFg.Count > 0)
                {
                    var (start, color) = openFg.Pop();
                    if (start < tagStart)
                    {
                        spans ??= [];
                        AddOrMergeColorSpan(ref spans, start, tagStart - start, color, null);
                    }
                }
                if (closeBg && openBg.Count > 0)
                {
                    var (start, color) = openBg.Pop();
                    if (start < tagStart)
                    {
                        spans ??= [];
                        AddOrMergeColorSpan(ref spans, start, tagStart - start, null, color);
                    }
                }
            }
        }

        while (openFg.Count > 0)
        {
            var (start, color) = openFg.Pop();
            if (start < text.Length)
            {
                spans ??= [];
                AddOrMergeColorSpan(ref spans, start, text.Length - start, color, null);
            }
        }
        while (openBg.Count > 0)
        {
            var (start, color) = openBg.Pop();
            if (start < text.Length)
            {
                spans ??= [];
                AddOrMergeColorSpan(ref spans, start, text.Length - start, null, color);
            }
        }

        spans?.Sort((a, b) =>
        {
            int cmp = a.Start.CompareTo(b.Start);
            return cmp != 0 ? cmp : b.Length.CompareTo(a.Length);
        });

        return spans;
    }

    internal static List<HiddenRange>? FindInlineColorTagRanges(string text)
    {
        List<HiddenRange>? ranges = null;
        int pos = 0;
        while (FindNextColorTag(text, ref pos, out int tagStart, out int tagEnd, out _, out _, out _))
        {
            ranges ??= [];
            ranges.Add(new HiddenRange(tagStart, tagEnd - tagStart));
        }
        return ranges;
    }

    internal static List<HiddenRange>? FindHtmlCommentRanges(string text)
    {
        List<HiddenRange>? ranges = null;
        int pos = 0;
        while (true)
        {
            int start = text.IndexOf("<!--", pos);
            if (start < 0) break;
            int end = text.IndexOf("-->", start);
            if (end < 0) break;

            // Skip color tags (they are also HTML comments but handled separately by FindInlineColorTagRanges)
            // Color tags start with <!--@ or <!--/@ so we skip those
            if (start + 4 < text.Length && text[start + 4] == '@')
            {
                pos = end + 3;
                continue;
            }

            end += 3;  // Include the closing -->
            ranges ??= [];
            ranges.Add(new HiddenRange(start, end - start));
            pos = end;
        }
        return ranges;
    }

    private static void AddOrMergeColorSpan(ref List<ColorSpan> spans, int start, int length,
        RgbColor? fg, RgbColor? bg)
    {
        for (int i = 0; i < spans.Count; i++)
        {
            var existing = spans[i];
            if (existing.Start == start && existing.Length == length)
            {
                spans[i] = new ColorSpan(start, length,
                    fg ?? existing.Foreground, bg ?? existing.Background);
                return;
            }
        }
        spans.Add(new ColorSpan(start, length, fg, bg));
    }

    internal static bool TryParseColor(ReadOnlySpan<char> value, out RgbColor color)
    {
        color = default;
        if (value.IsEmpty) return false;

        if (value[0] == '#')
        {
            var hex = value[1..];
            if (hex.Length == 6
                && byte.TryParse(hex[..2], System.Globalization.NumberStyles.HexNumber, null, out byte r6)
                && byte.TryParse(hex[2..4], System.Globalization.NumberStyles.HexNumber, null, out byte g6)
                && byte.TryParse(hex[4..6], System.Globalization.NumberStyles.HexNumber, null, out byte b6))
            {
                color = new RgbColor(r6, g6, b6);
                return true;
            }
            if (hex.Length == 3
                && byte.TryParse(stackalloc char[] { hex[0], hex[0] }, System.Globalization.NumberStyles.HexNumber, null, out byte r3)
                && byte.TryParse(stackalloc char[] { hex[1], hex[1] }, System.Globalization.NumberStyles.HexNumber, null, out byte g3)
                && byte.TryParse(stackalloc char[] { hex[2], hex[2] }, System.Globalization.NumberStyles.HexNumber, null, out byte b3))
            {
                color = new RgbColor(r3, g3, b3);
                return true;
            }
            return false;
        }

        return TryGetNamedColor(value, out color);
    }

    private static bool ResolveColor(ReadOnlySpan<char> name, Dictionary<string, RgbColor>? theme, out RgbColor color)
    {
        color = default;
        if (name.IsEmpty) return false;

        if (name[0] == '#')
            return TryParseColor(name, out color);

        var nameStr = name.ToString();
        if (theme != null && theme.TryGetValue(nameStr, out color))
            return true;

        return TryGetNamedColor(name, out color);
    }

    private static List<string> SplitLines(string str)
    {
        var lines = new List<string>();
        int start = 0;
        for (int i = 0; i < str.Length; i++)
        {
            if (str[i] == '\n')
            {
                lines.Add(str[start..i]);
                start = i + 1;
            }
        }
        if (start <= str.Length)
            lines.Add(str[start..]);
        return lines;
    }

    internal static string? TryGetColorName(RgbColor color)
    {
        RgbToName ??= BuildRgbToName();
        return RgbToName.GetValueOrDefault(color);
    }

    private static Dictionary<RgbColor, string>? RgbToName;

    private static Dictionary<RgbColor, string> BuildRgbToName()
    {
        var map = new Dictionary<RgbColor, string>();
        foreach (var (name, rgb) in CssNamedColors)
            map.TryAdd(rgb, name);
        return map;
    }

    internal static bool TryGetNamedColor(ReadOnlySpan<char> name, out RgbColor color)
    {
        color = default;
        var key = name.ToString();
        if (CssNamedColors.TryGetValue(key, out color))
            return true;
        return false;
    }

    private static readonly Dictionary<string, RgbColor> CssNamedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["aliceblue"] = new(240, 248, 255),
        ["antiquewhite"] = new(250, 235, 215),
        ["aqua"] = new(0, 255, 255),
        ["aquamarine"] = new(127, 255, 212),
        ["azure"] = new(240, 255, 255),
        ["beige"] = new(245, 245, 220),
        ["bisque"] = new(255, 228, 196),
        ["black"] = new(0, 0, 0),
        ["blanchedalmond"] = new(255, 235, 205),
        ["blue"] = new(0, 0, 255),
        ["blueviolet"] = new(138, 43, 226),
        ["brown"] = new(165, 42, 42),
        ["burlywood"] = new(222, 184, 135),
        ["cadetblue"] = new(95, 158, 160),
        ["chartreuse"] = new(127, 255, 0),
        ["chocolate"] = new(210, 105, 30),
        ["coral"] = new(255, 127, 80),
        ["cornflowerblue"] = new(100, 149, 237),
        ["cornsilk"] = new(255, 248, 220),
        ["crimson"] = new(220, 20, 60),
        ["cyan"] = new(0, 255, 255),
        ["darkblue"] = new(0, 0, 139),
        ["darkcyan"] = new(0, 139, 139),
        ["darkgoldenrod"] = new(184, 134, 11),
        ["darkgray"] = new(169, 169, 169),
        ["darkgreen"] = new(0, 100, 0),
        ["darkgrey"] = new(169, 169, 169),
        ["darkkhaki"] = new(189, 183, 107),
        ["darkmagenta"] = new(139, 0, 139),
        ["darkolivegreen"] = new(85, 107, 47),
        ["darkorange"] = new(255, 140, 0),
        ["darkorchid"] = new(153, 50, 204),
        ["darkred"] = new(139, 0, 0),
        ["darksalmon"] = new(233, 150, 122),
        ["darkseagreen"] = new(143, 188, 143),
        ["darkslateblue"] = new(72, 61, 139),
        ["darkslategray"] = new(47, 79, 79),
        ["darkslategrey"] = new(47, 79, 79),
        ["darkturquoise"] = new(0, 206, 209),
        ["darkviolet"] = new(148, 0, 211),
        ["deeppink"] = new(255, 20, 147),
        ["deepskyblue"] = new(0, 191, 255),
        ["dimgray"] = new(105, 105, 105),
        ["dimgrey"] = new(105, 105, 105),
        ["dodgerblue"] = new(30, 144, 255),
        ["firebrick"] = new(178, 34, 34),
        ["floralwhite"] = new(255, 250, 240),
        ["forestgreen"] = new(34, 139, 34),
        ["fuchsia"] = new(255, 0, 255),
        ["gainsboro"] = new(220, 220, 220),
        ["ghostwhite"] = new(248, 248, 255),
        ["gold"] = new(255, 215, 0),
        ["goldenrod"] = new(218, 165, 32),
        ["gray"] = new(128, 128, 128),
        ["green"] = new(0, 128, 0),
        ["greenyellow"] = new(173, 255, 47),
        ["grey"] = new(128, 128, 128),
        ["honeydew"] = new(240, 255, 240),
        ["hotpink"] = new(255, 105, 180),
        ["indianred"] = new(205, 92, 92),
        ["indigo"] = new(75, 0, 130),
        ["ivory"] = new(255, 255, 240),
        ["khaki"] = new(240, 230, 140),
        ["lavender"] = new(230, 230, 250),
        ["lavenderblush"] = new(255, 240, 245),
        ["lawngreen"] = new(124, 252, 0),
        ["lemonchiffon"] = new(255, 250, 205),
        ["lightblue"] = new(173, 216, 230),
        ["lightcoral"] = new(240, 128, 128),
        ["lightcyan"] = new(224, 255, 255),
        ["lightgoldenrodyellow"] = new(250, 250, 210),
        ["lightgray"] = new(211, 211, 211),
        ["lightgreen"] = new(144, 238, 144),
        ["lightgrey"] = new(211, 211, 211),
        ["lightpink"] = new(255, 182, 193),
        ["lightsalmon"] = new(255, 160, 122),
        ["lightseagreen"] = new(32, 178, 170),
        ["lightskyblue"] = new(135, 206, 250),
        ["lightslategray"] = new(119, 136, 153),
        ["lightslategrey"] = new(119, 136, 153),
        ["lightsteelblue"] = new(176, 196, 222),
        ["lightyellow"] = new(255, 255, 224),
        ["lime"] = new(0, 255, 0),
        ["limegreen"] = new(50, 205, 50),
        ["linen"] = new(250, 240, 230),
        ["magenta"] = new(255, 0, 255),
        ["maroon"] = new(128, 0, 0),
        ["mediumaquamarine"] = new(102, 205, 170),
        ["mediumblue"] = new(0, 0, 205),
        ["mediumorchid"] = new(186, 85, 211),
        ["mediumpurple"] = new(147, 111, 219),
        ["mediumseagreen"] = new(60, 179, 113),
        ["mediumslateblue"] = new(123, 104, 238),
        ["mediumspringgreen"] = new(0, 250, 154),
        ["mediumturquoise"] = new(72, 209, 204),
        ["mediumvioletred"] = new(199, 21, 133),
        ["midnightblue"] = new(25, 25, 112),
        ["mintcream"] = new(245, 255, 250),
        ["mistyrose"] = new(255, 228, 225),
        ["moccasin"] = new(255, 228, 181),
        ["navajowhite"] = new(255, 222, 173),
        ["navy"] = new(0, 0, 128),
        ["oldlace"] = new(253, 245, 230),
        ["olive"] = new(128, 128, 0),
        ["olivedrab"] = new(107, 142, 35),
        ["orange"] = new(255, 165, 0),
        ["orangered"] = new(255, 69, 0),
        ["orchid"] = new(218, 112, 214),
        ["palegoldenrod"] = new(238, 232, 170),
        ["palegreen"] = new(152, 251, 152),
        ["paleturquoise"] = new(175, 238, 238),
        ["palevioletred"] = new(219, 112, 147),
        ["papayawhip"] = new(255, 239, 213),
        ["peachpuff"] = new(255, 218, 185),
        ["peru"] = new(205, 133, 63),
        ["pink"] = new(255, 192, 203),
        ["plum"] = new(221, 160, 221),
        ["powderblue"] = new(176, 224, 230),
        ["purple"] = new(128, 0, 128),
        ["rebeccapurple"] = new(102, 51, 153),
        ["red"] = new(255, 0, 0),
        ["rosybrown"] = new(188, 143, 143),
        ["royalblue"] = new(65, 105, 225),
        ["saddlebrown"] = new(139, 69, 19),
        ["salmon"] = new(250, 128, 114),
        ["sandybrown"] = new(244, 164, 96),
        ["seagreen"] = new(46, 139, 87),
        ["seashell"] = new(255, 245, 238),
        ["sienna"] = new(160, 82, 45),
        ["silver"] = new(192, 192, 192),
        ["skyblue"] = new(135, 206, 235),
        ["slateblue"] = new(106, 90, 205),
        ["slategray"] = new(112, 128, 144),
        ["slategrey"] = new(112, 128, 144),
        ["snow"] = new(255, 250, 250),
        ["springgreen"] = new(0, 255, 127),
        ["steelblue"] = new(70, 130, 180),
        ["tan"] = new(210, 180, 140),
        ["teal"] = new(0, 128, 128),
        ["thistle"] = new(216, 191, 216),
        ["tomato"] = new(255, 99, 71),
        ["turquoise"] = new(64, 224, 208),
        ["violet"] = new(238, 130, 238),
        ["wheat"] = new(245, 222, 179),
        ["white"] = new(255, 255, 255),
        ["whitesmoke"] = new(245, 245, 245),
        ["yellow"] = new(255, 255, 0),
        ["yellowgreen"] = new(154, 205, 50),
    };

    private static readonly HashSet<BlockKind> _nonCheckableBlocks = new()
    {
        BlockKind.FencedCodeLine,
        BlockKind.IndentedCodeLine,
        BlockKind.HtmlBlock,
        BlockKind.LinkDefinition,
        BlockKind.ThemeDefinition,
        BlockKind.ColorDivOpen,
        BlockKind.ColorDivClose,
        BlockKind.ThematicBreak,
        BlockKind.SetextUnderline,
        BlockKind.TableSeparatorRow,
        BlockKind.PageBreak,
    };

    internal static List<(int Offset, string Word)> ExtractCheckableWords(string text, ParsedBlock parsed)
    {
        if (_nonCheckableBlocks.Contains(parsed.Kind))
            return [];

        var skipRanges = BuildSkipRanges(text, parsed);
        var words = new List<(int Offset, string Word)>();
        int i = 0;

        while (i < text.Length)
        {
            if (!IsWordChar(text[i]))
            {
                i++;
                continue;
            }

            int start = i;
            while (i < text.Length && IsWordChar(text[i]))
                i++;

            if (IsInSkipRange(start, i - start, skipRanges))
                continue;

            while (start < i && text[start] is '\'' or '’')
                start++;
            while (i > start && text[i - 1] is '\'' or '’')
                i--;
            if (start >= i)
                continue;

            var word = text[start..i];

            if (ShouldSkipWord(word))
                continue;

            words.Add((start, word));
        }

        return words;
    }

    private static List<(int Start, int End)> BuildSkipRanges(string text, ParsedBlock parsed)
    {
        var ranges = new List<(int Start, int End)>();

        foreach (var run in parsed.Runs)
        {
            if (run.Style is InlineStyle.Code or InlineStyle.Image or InlineStyle.Link)
                ranges.Add((run.Start, run.Start + run.Length));
        }

        SkipHtmlComments(text, ranges);
        SkipBlockPrefix(text, parsed, ranges);

        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        return ranges;
    }

    private static void SkipHtmlComments(string text, List<(int Start, int End)> ranges)
    {
        int i = 0;
        while (i < text.Length - 3)
        {
            int start = text.IndexOf("<!--", i, StringComparison.Ordinal);
            if (start < 0) break;
            int end = text.IndexOf("-->", start + 4, StringComparison.Ordinal);
            if (end < 0) break;
            end += 3;
            ranges.Add((start, end));
            i = end;
        }
    }

    private static void SkipBlockPrefix(string text, ParsedBlock parsed, List<(int Start, int End)> ranges)
    {
        switch (parsed.Kind)
        {
            case BlockKind.Heading1:
            case BlockKind.Heading2:
            case BlockKind.Heading3:
            case BlockKind.Heading4:
            case BlockKind.Heading5:
            case BlockKind.Heading6:
                int h = 0;
                while (h < text.Length && text[h] == '#') h++;
                while (h < text.Length && text[h] == ' ') h++;
                if (h > 0) ranges.Add((0, h));
                break;

            case BlockKind.Blockquote:
                int q = 0;
                while (q < text.Length && (text[q] == '>' || text[q] == ' ')) q++;
                if (q > 0) ranges.Add((0, q));
                break;

            case BlockKind.UnorderedListItem:
            case BlockKind.OrderedListItem:
            case BlockKind.TaskListItemChecked:
            case BlockKind.TaskListItemUnchecked:
                if (parsed.ContentColumn > 0)
                    ranges.Add((0, Math.Min(parsed.ContentColumn, text.Length)));
                break;
        }
    }

    private static bool IsInSkipRange(int start, int length, List<(int Start, int End)> ranges)
    {
        foreach (var (rs, re) in ranges)
        {
            if (start >= rs && start + length <= re)
                return true;
        }
        return false;
    }

    private static bool IsWordChar(char c) =>
        char.IsLetterOrDigit(c) || c == '\'' || c == '’';

    private static bool ShouldSkipWord(string word)
    {
        if (word.Length <= 1)
            return true;

        bool allCaps = true;
        bool hasDigit = false;
        bool hasLetter = false;

        foreach (var c in word)
        {
            if (char.IsDigit(c)) hasDigit = true;
            else if (char.IsLetter(c))
            {
                hasLetter = true;
                if (!char.IsUpper(c)) allCaps = false;
            }
        }

        if (hasDigit)
            return true;

        if (!hasLetter)
            return true;

        if (allCaps && word.Length <= 5)
            return true;

        return false;
    }

    /// <summary>
    /// Reclassify a block and update all parent references to the new instance.
    ///
    /// CRITICAL: This must be used by ANY transformation that reclassifies blocks AFTER BuildHierarchy runs.
    /// When a block is reclassified (replaced with a new ParsedBlock instance), any parent block that has
    /// it as a child must be updated to reference the new instance, not the old one.
    ///
    /// Usage:
    /// - Only call AFTER BuildHierarchy (where parent-child relationships are established)
    /// - DetectListNesting runs BEFORE BuildHierarchy, so doesn't need this helper
    /// - DetectIndentedCode runs AFTER BuildHierarchy, so MUST use this helper
    ///
    /// If a future transformation reclassifies blocks, use this helper to prevent stale references.
    /// </summary>
    private static void ReclassifyBlockAndUpdateParents(
        List<ParsedBlock> blocks,
        int blockIndex,
        ParsedBlock newBlock,
        Dictionary<int, int> blockToParent)
    {
        var oldBlock = blocks[blockIndex];
        blocks[blockIndex] = newBlock;

        // If this block is a child of another block, update the parent's Children list
        if (blockToParent.TryGetValue(blockIndex, out int parentIndex))
        {
            var parent = blocks[parentIndex];
            if (parent.Children != null)
            {
                var updatedChildren = parent.Children
                    .Select(c => ReferenceEquals(c, oldBlock) ? newBlock : c)
                    .ToList();
                blocks[parentIndex] = parent with { Children = updatedChildren };
            }
        }
    }

    // Hierarchy validation: ensure parent-child references are consistent
    private static void ValidateHierarchy(List<ParsedBlock> blocks)
    {
        var blockSet = new HashSet<ParsedBlock>(blocks);
        int staleRefCount = 0;
        foreach (var block in blocks)
        {
            if (block.Children != null)
            {
                foreach (var child in block.Children)
                {
                    if (!blockSet.Contains(child))
                    {
                        staleRefCount++;
                        System.Diagnostics.Debug.WriteLine($"WARNING: Stale child reference in block {block.Kind}");
                    }
                }
            }
        }
        if (staleRefCount > 0)
        {
            System.Diagnostics.Debug.WriteLine($"WARNING: Found {staleRefCount} stale child references after Parse()");
        }
    }
}
