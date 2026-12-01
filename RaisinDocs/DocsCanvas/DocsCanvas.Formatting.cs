namespace RaisinDocs;

public partial class DocsCanvas
{
    // --- Public formatting API ---

    public void ToggleBold()
    {
        SealAndStopTimer();
        ToggleInlineStyle("**", InlineStyle.Bold);
        InvalidateLayout();
        EnsureCursorVisible();
        RaiseFormattingChanged();
    }

    public void ToggleItalic()
    {
        SealAndStopTimer();
        ToggleInlineStyle("*", InlineStyle.Italic);
        InvalidateLayout();
        EnsureCursorVisible();
        RaiseFormattingChanged();
    }

    public void ToggleCodeSpan()
    {
        SealAndStopTimer();
        ToggleInlineStyle("`", InlineStyle.Code);
        InvalidateLayout();
        EnsureCursorVisible();
        RaiseFormattingChanged();
    }

    public void ToggleStrikethrough()
    {
        SealAndStopTimer();
        ToggleInlineStyle("~~", InlineStyle.Strikethrough);
        InvalidateLayout();
        EnsureCursorVisible();
        RaiseFormattingChanged();
    }

    public void ToggleHeading(int level)
    {
        if (level < 1 || level > 6) return;
        ToggleBlockPrefixForSelection(new string('#', level) + " ");
    }

    public void ToggleBulletList()
    {
        ToggleBlockPrefixForSelection("- ");
    }

    public void ToggleOrderedList()
    {
        SealAndStopTimer();
        bool hadSelection = _doc.HasSelection;
        var (sb, _, eb, _) = hadSelection
            ? _doc.GetOrderedSelection()
            : (_doc.CursorBlock, 0, _doc.CursorBlock, 0);

        bool allOrdered = true;
        for (int b = sb; b <= eb; b++)
        {
            var kind = MarkdownParser.ClassifyBlock(_doc.GetBlockText(b));
            if (kind != BlockKind.OrderedListItem)
            {
                allOrdered = false;
                break;
            }
        }

        _doc.BeginUndoGroup();
        for (int b = sb; b <= eb; b++)
        {
            if (allOrdered)
            {
                string text = _doc.GetBlockText(b);
                var prefix = Document.GetBlockPrefix(text);
                if (prefix != null)
                    _doc.ToggleBlockPrefix(b, prefix);
            }
            else
            {
                string text = _doc.GetBlockText(b);
                if (MarkdownParser.ClassifyBlock(text) != BlockKind.OrderedListItem)
                    _doc.ToggleBlockPrefix(b, (b - sb + 1) + ". ");
            }
        }
        if (hadSelection)
        {
            _doc.AnchorBlock = sb;
            _doc.AnchorOffset = 0;
            _doc.CursorBlock = eb;
            _doc.CursorOffset = _doc.GetBlockLength(eb);
        }

        _doc.SealUndoGroup();
        InvalidateLayout();
        EnsureCursorVisible();
        RaiseFormattingChanged();
    }

    public void ToggleTaskList()
    {
        ToggleBlockPrefixForSelection("- [ ] ");
    }

    public void ToggleBlockquote()
    {
        ToggleBlockPrefixForSelection("> ");
    }

    public void Reflow()
    {
        if (!_doc.HasSelection)
            return;
        SealAndStopTimer();
        var sel = _doc.GetOrderedSelection();
        int sb = sel.startBlock;
        int eb = sel.endBlock;
        _doc.BeginUndoGroup();
        bool changed = _doc.SplitInlineColorDivs(sb, ref eb,
            MarkdownParser.FindInlineColorOpenEnd,
            MarkdownParser.FindInlineColorCloseStart,
            MarkdownParser.InlineOpenToDivOpen);
        changed |= _doc.Reflow(sb, eb, IsMergeableParagraph, MarkdownParser.GetFenceBacktickCount);
        eb = Math.Min(eb, _doc.BlockCount - 1);
        changed |= _doc.NormalizeAdjacentMarkers(sb, eb, MarkdownParser.NormalizeAdjacentMarkers, MarkdownParser.GetFenceBacktickCount);
        changed |= _doc.RenumberOrderedLists(sb, eb, MarkdownParser.GetOrderedListPrefixLength, MarkdownParser.GetFenceBacktickCount);
        if (!changed)
            _doc.TrimWhitespace(sb, eb, MarkdownParser.GetFenceBacktickCount, MarkdownParser.HasIndentedContent);
        _doc.SealUndoGroup();
        InvalidateLayout();
        EnsureCursorVisible();
        RaiseFormattingChanged();
    }

    public ReformatActions GetReformatActions()
    {
        if (!_doc.HasSelection)
            return ReformatActions.None;
        var sel = _doc.GetOrderedSelection();
        return GetReformatActionsForRange(sel.startBlock, sel.endBlock);
    }

    public bool CanReformat => GetReformatActions() != ReformatActions.None;

    public void ReflowAll()
    {
        if (_doc.BlockCount == 0) return;
        SealAndStopTimer();
        int sb = 0, eb = _doc.BlockCount - 1;
        _doc.BeginUndoGroup();
        bool changed = _doc.SplitInlineColorDivs(sb, ref eb,
            MarkdownParser.FindInlineColorOpenEnd,
            MarkdownParser.FindInlineColorCloseStart,
            MarkdownParser.InlineOpenToDivOpen);
        changed |= _doc.Reflow(sb, eb, IsMergeableParagraph, MarkdownParser.GetFenceBacktickCount);
        eb = Math.Min(eb, _doc.BlockCount - 1);
        changed |= _doc.NormalizeAdjacentMarkers(sb, eb, MarkdownParser.NormalizeAdjacentMarkers, MarkdownParser.GetFenceBacktickCount);
        changed |= _doc.RenumberOrderedLists(sb, eb, MarkdownParser.GetOrderedListPrefixLength, MarkdownParser.GetFenceBacktickCount);
        if (!changed)
            _doc.TrimWhitespace(sb, eb, MarkdownParser.GetFenceBacktickCount, MarkdownParser.HasIndentedContent);
        _doc.SealUndoGroup();
        InvalidateLayout();
        EnsureCursorVisible();
        RaiseFormattingChanged();
    }

    internal bool CanReformatAll
    {
        get
        {
            if (_doc.BlockCount == 0) return false;
            int sb = 0, eb = _doc.BlockCount - 1;
            return GetReformatActionsForRange(sb, eb) != ReformatActions.None;
        }
    }

    private ReformatActions GetReformatActionsForRange(int sb, int eb)
    {
        var actions = ReformatActions.None;
        if (_doc.HasBoxDrawingTable(sb, eb))
            actions |= ReformatActions.ConvertBoxTable;
        if (_doc.HasMergeableParagraphs(sb, eb, IsMergeableParagraph, MarkdownParser.GetFenceBacktickCount))
            actions |= ReformatActions.MergeParagraphs;
        if (_doc.HasConsecutiveBlankLines(sb, eb, MarkdownParser.GetFenceBacktickCount))
            actions |= ReformatActions.CollapseBlankLines;
        if (_doc.HasAdjacentMarkers(sb, eb, MarkdownParser.HasAdjacentMarkers, MarkdownParser.GetFenceBacktickCount))
            actions |= ReformatActions.NormalizeMarkers;
        if (_doc.HasTrimmableWhitespace(sb, eb, MarkdownParser.GetFenceBacktickCount, MarkdownParser.HasIndentedContent))
            actions |= ReformatActions.TrimWhitespace;
        if (_doc.HasMisnumberedOrderedList(sb, eb, MarkdownParser.GetOrderedListPrefixLength, MarkdownParser.GetFenceBacktickCount))
            actions |= ReformatActions.RenumberOrderedList;
        return actions;
    }

    // The hard-break check reads past a trailing colour close tag, and knows an escaped "\\" and
    // a "\" in a code span for text. A table row is no paragraph line, indented or not: a table
    // inside a list item is indented to the item's text.
    private static bool IsMergeableParagraph(string text) =>
        text.Length > 0
        && MarkdownParser.ClassifyBlock(text) == BlockKind.Paragraph
        && !text.TrimStart(' ', '\t').StartsWith('|')
        && !MarkdownParser.IsTrailingHardBreak(MarkdownParser.ParseInlineContent(text), text)
        && !MarkdownParser.TryExtractDivOpen(text, out _)
        && !MarkdownParser.TryExtractDivClose(text, out _)
        && !MarkdownParser.IsThemeBlock(text)
        && !MarkdownParser.IsThemeBlockStart(text)
        && !MarkdownParser.TryParseLinkDefinition(text, out _, out _, out _);

    public void ConvertToHardBreaks()
    {
        SealAndStopTimer();
        var softBreaks = FindSoftBreaks();
        string marker = _hardBreak == HardBreakStyle.Backslash ? "\\" : "  ";
        _doc.BeginUndoGroup();
        _doc.InsertAt(softBreaks, marker);
        _doc.SealUndoGroup();
        InvalidateLayout();
        EnsureCursorVisible();
        RaiseFormattingChanged();
    }

    public bool CanConvertToHardBreaks => FindSoftBreaks().Count > 0;

    /// <summary>
    /// The ends of lines that a soft break joins to the next line of the same paragraph, in the
    /// selected blocks or, with no selection, the whole document. A merged paragraph holds its
    /// soft breaks as newlines inside the block. A list item or blockquote line never merges
    /// with the lazy continuation line after it, so that join is between two blocks.
    /// </summary>
    private List<(int Block, int Offset)> FindSoftBreaks()
    {
        var result = new List<(int Block, int Offset)>();
        if (_doc.BlockCount == 0) return result;
        ComputeLayout();
        if (_parsedBlocks == null) return result;

        int sb = 0, eb = _doc.BlockCount - 1;
        if (_doc.HasSelection)
            (sb, _, eb, _) = _doc.GetOrderedSelection();
        eb = Math.Min(eb, _parsedBlocks.Count - 1);

        for (int i = sb; i <= eb; i++)
        {
            var parsed = _parsedBlocks[i];
            string text = _doc.GetBlockText(i);
            if (text.Length == 0) continue;

            if (parsed.Kind == BlockKind.Paragraph)
            {
                for (int nl = text.IndexOf('\n'); nl >= 0; nl = text.IndexOf('\n', nl + 1))
                {
                    if (!MarkdownParser.IsTrailingHardBreak(parsed, text[..nl]))
                        result.Add((i, nl));
                }
            }

            if (i < eb
                && parsed.Kind is BlockKind.Paragraph or BlockKind.UnorderedListItem or BlockKind.OrderedListItem
                    or BlockKind.TaskListItemUnchecked or BlockKind.TaskListItemChecked or BlockKind.Blockquote
                && _parsedBlocks[i + 1].Kind == BlockKind.Paragraph
                && _doc.GetBlockText(i + 1).Length > 0
                && !MarkdownParser.IsTrailingHardBreak(parsed, text))
            {
                result.Add((i, text.Length));
            }
        }
        return result;
    }

    public void InsertLink()
    {
        if (_linkPopup.IsOpen)
        {
            _linkPopup.Cancel();
            return;
        }

        SealAndStopTimer();
        ComputeLayout();

        var existingLink = _linkHandler.GetLinkAtCursor();
        string? selText = null;
        int selStart = 0, selEnd = 0;
        if (existingLink == null && GetLinkSelection() is { } sel)
            (selStart, selEnd, selText) = sel;

        _linkPopup.Show(existingLink, selText, selStart, selEnd);
        _linkPopup.ApplyTheme(_palette.Background, _palette.Foreground, _palette.Syntax, _palette.CodeBackground);

        int vli = CursorToVisualLineIndex();
        double effectiveScroll = _scroll.EffectiveOffset;
        double lineY = _lineYPositions[vli] - effectiveScroll;
        var (_, caretTop, caretHeight) = CaretBox(vli);
        _linkPopup.SetPopupPosition(_padding, lineY + caretTop + caretHeight + 4);
    }

    public void InsertFgColor(string colorName)
    {
        _colorFormatter.InsertFgColor(colorName);
    }

    public void InsertBgColor(string colorName)
    {
        _colorFormatter.InsertBgColor(colorName);
    }

    internal bool SelectionHasBackground()
    {
        return _colorFormatter.SelectionHasBackground();
    }

    internal bool CursorHasBackground()
    {
        return _colorFormatter.CursorHasBackground();
    }

    public void RemoveBackgroundAtCursor()
    {
        _colorFormatter.RemoveBackgroundAtCursor();
    }

    public void RemoveBackgroundFromSelection()
    {
        _colorFormatter.RemoveBackgroundFromSelection();
    }


    /// <summary>
    /// The single-block selection a new link is made from, or null. Its end stops before a
    /// trailing hard break: <c>[foo\](url)</c> escapes the bracket, leaving neither a link nor a break.
    /// </summary>
    private (int Start, int End, string Text)? GetLinkSelection()
    {
        if (!_doc.HasSelection) return null;
        var (sb, so, eb, eo) = _doc.GetOrderedSelection();
        if (sb != eb) return null;
        eo = Math.Max(so, ClampBeforeHardBreak(sb, eo));
        return (so, eo, _doc.GetBlockText(sb).Substring(so, eo - so));
    }

    internal (int Start, int End, string Text)? TestLinkSelection()
    {
        ComputeLayout();
        return GetLinkSelection();
    }

    public void ToggleFencedCode()
    {
        SealAndStopTimer();
        var (sb, _, eb, _) = _doc.HasSelection
            ? _doc.GetOrderedSelection()
            : (_doc.CursorBlock, 0, _doc.CursorBlock, 0);

        ComputeLayout();

        bool allFenced = true;
        for (int b = sb; b <= eb; b++)
        {
            if (_parsedBlocks![b].Kind != BlockKind.FencedCodeLine)
            {
                allFenced = false;
                break;
            }
        }

        _doc.BeginUndoGroup();

        if (allFenced)
        {
            int openDelim = -1;
            for (int b = sb; b >= 0; b--)
            {
                if (_parsedBlocks![b].IsFenceDelimiter) { openDelim = b; break; }
            }
            int closeDelim = -1;
            for (int b = eb; b < _doc.BlockCount; b++)
            {
                if (_parsedBlocks![b].IsFenceDelimiter) { closeDelim = b; break; }
            }

            if (openDelim >= 0 && closeDelim >= 0)
            {
                _doc.RemoveBlockAt(closeDelim);
                _doc.RemoveBlockAt(openDelim);
            }
        }
        else
        {
            _doc.InsertBlockAt(eb + 1, "```");
            _doc.InsertBlockAt(sb, "```");
        }

        _doc.SealUndoGroup();
        InvalidateLayout();
        EnsureCursorVisible();
        RaiseFormattingChanged();
    }

    public void InsertTable(int columns, int rows)
    {
        SealAndStopTimer();
        _doc.BeginUndoGroup();
        if (_doc.HasSelection) DeleteSelectedContent();

        string header = "| " + string.Join(" | ", Enumerable.Range(1, columns).Select(c => $"Header {c}")) + " |";
        string separator = "| " + string.Join(" | ", Enumerable.Repeat("---", columns)) + " |";
        var lines = new List<string> { header, separator };
        for (int r = 0; r < rows; r++)
            lines.Add("|" + string.Concat(Enumerable.Repeat("  |", columns)));

        if (_doc.CursorOffset > 0)
            _doc.InsertParagraphBreak();

        _doc.Paste(string.Join("\n", lines));
        _doc.CursorBlock -= lines.Count - 1;
        _doc.CursorOffset = 2;
        _doc.CollapseSelection();
        _doc.SealUndoGroup();
        InvalidateLayout();
        InvalidateVisual();
        EnsureCursorVisible();
    }

    private void ToggleBlockPrefixForSelection(string prefix)
    {
        SealAndStopTimer();
        bool hadSelection = _doc.HasSelection;
        var (sb, _, eb, _) = hadSelection
            ? _doc.GetOrderedSelection()
            : (_doc.CursorBlock, 0, _doc.CursorBlock, 0);

        bool allHavePrefix = true;
        for (int b = sb; b <= eb; b++)
        {
            if (!_doc.GetBlockText(b).StartsWith(prefix))
            {
                allHavePrefix = false;
                break;
            }
        }

        _doc.BeginUndoGroup();

        if (allHavePrefix)
        {
            for (int b = sb; b <= eb; b++)
                _doc.ToggleBlockPrefix(b, prefix);
        }
        else
        {
            for (int b = sb; b <= eb; b++)
            {
                if (!_doc.GetBlockText(b).StartsWith(prefix))
                    _doc.ToggleBlockPrefix(b, prefix);
            }
        }

        if (hadSelection)
        {
            _doc.AnchorBlock = sb;
            _doc.AnchorOffset = 0;
            _doc.CursorBlock = eb;
            _doc.CursorOffset = _doc.GetBlockLength(eb);
        }

        _doc.SealUndoGroup();
        InvalidateLayout();
        EnsureCursorVisible();
        RaiseFormattingChanged();
    }

    // --- Formatting query properties ---

    public BlockKind CurrentBlockKind
    {
        get
        {
            if (!_measure.IsMeasured) return BlockKind.Paragraph;
            ComputeLayout();
            return _parsedBlocks![_doc.CursorBlock].Kind;
        }
    }

    internal bool IsInFencedCode => CurrentBlockKind is BlockKind.FencedCodeLine or BlockKind.IndentedCodeLine;

    public bool SelectionIsBold => SelectionHasStyle(InlineStyle.Bold);
    public bool SelectionIsItalic => SelectionHasStyle(InlineStyle.Italic);
    public bool SelectionIsCode => SelectionHasStyle(InlineStyle.Code);
    public bool SelectionIsStrikethrough => SelectionHasStyle(InlineStyle.Strikethrough);

    private bool SelectionHasStyle(InlineStyle targetStyle)
    {
        if (!_measure.IsMeasured) return false;
        if (!_doc.HasSelection)
        {
            if (_pendingStyleOff?.Style == targetStyle)
                return false;
            ComputeLayout();
            return _parsedBlocks![_doc.CursorBlock].HasStyleAt(_doc.CursorOffset, targetStyle);
        }
        var (sb, so, eb, eo) = _doc.GetOrderedSelection();
        so = Math.Min(so, _doc.GetBlockLength(sb));
        eo = Math.Min(eo, _doc.GetBlockLength(eb));

        ComputeLayout();

        bool anyRunChecked = false;
        for (int b = sb; b <= eb; b++)
        {
            int blockSelStart = (b == sb) ? so : 0;
            int blockSelEnd = ClampBeforeHardBreak(b, (b == eb) ? eo : _doc.GetBlockLength(b));
            if (blockSelStart >= blockSelEnd) continue;

            var parsed = _parsedBlocks![b];
            foreach (var run in parsed.Runs)
            {
                int runEnd = run.Start + run.Length;
                if (runEnd <= blockSelStart || run.Start >= blockSelEnd) continue;
                anyRunChecked = true;
                if (run.Style != targetStyle && run.Style != InlineStyle.BoldItalic)
                    return false;
                if (run.Style == InlineStyle.BoldItalic &&
                    targetStyle != InlineStyle.Bold && targetStyle != InlineStyle.Italic)
                    return false;
            }
        }
        return anyRunChecked;
    }

    /// <summary>
    /// Pulls a selection end back to the start of the block's trailing hard-break marker, so
    /// inline style toggles treat the marker as a line ending rather than as selected text.
    /// </summary>
    private int ClampBeforeHardBreak(int block, int offset)
    {
        int hardBreak = MarkdownParser.GetTrailingHardBreakStart(_parsedBlocks![block], _doc.GetBlockText(block));
        return hardBreak >= 0 ? Math.Min(offset, hardBreak) : offset;
    }

    internal void RaiseFormattingChanged()
    {
        FormattingChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ToggleInlineStyle(string marker, InlineStyle targetStyle)
    {
        if (!_doc.HasSelection)
        {
            ComputeLayout();
            bool insideStyle = _parsedBlocks![_doc.CursorBlock]
                .HasStyleAt(_doc.CursorOffset, targetStyle);

            if (insideStyle)
            {
                if (_pendingStyleOff?.Style == targetStyle)
                    _pendingStyleOff = null;
                else
                    _pendingStyleOff = (marker, targetStyle);
                return;
            }

            _pendingStyleOff = null;
            int block = _doc.CursorBlock;
            int offset = _doc.CursorOffset;
            _doc.BeginUndoGroup();
            _doc.InsertTextAt(block, offset, marker + marker);
            _doc.CursorOffset = offset + marker.Length;
            _doc.AnchorBlock = block;
            _doc.AnchorOffset = _doc.CursorOffset;
            _doc.SealUndoGroup();
            return;
        }

        var (sb, so, eb, eo) = _doc.GetOrderedSelection();
        so = Math.Min(so, _doc.GetBlockLength(sb));
        eo = Math.Min(eo, _doc.GetBlockLength(eb));

        ComputeLayout();

        int markerLen = marker.Length;
        int styleMarkerLen = MarkdownParser.GetMarkerLength(targetStyle);

        bool allStyled = true;
        for (int b = sb; b <= eb; b++)
        {
            int bStart = (b == sb) ? so : 0;
            int bEnd = ClampBeforeHardBreak(b, (b == eb) ? eo : _doc.GetBlockLength(b));
            if (bStart >= bEnd) continue;

            var parsed = _parsedBlocks![b];
            foreach (var run in parsed.Runs)
            {
                int runEnd = run.Start + run.Length;
                if (runEnd <= bStart || run.Start >= bEnd) continue;

                int contentStart = run.Start + styleMarkerLen;
                int contentEnd = runEnd - styleMarkerLen;
                int overlapStart = Math.Max(bStart, contentStart);
                int overlapEnd = Math.Min(bEnd, contentEnd);
                bool hasTargetStyle = run.Style == targetStyle
                    || (run.Style == InlineStyle.BoldItalic
                        && (targetStyle == InlineStyle.Bold || targetStyle == InlineStyle.Italic));
                if (overlapStart < overlapEnd && hasTargetStyle) continue;

                allStyled = false;
                break;
            }
            if (!allStyled) break;
        }

        _doc.BeginUndoGroup();

        int newSo = so, newEo = eo;

        for (int b = eb; b >= sb; b--)
        {
            int bStart = (b == sb) ? so : 0;
            int bEnd = ClampBeforeHardBreak(b, (b == eb) ? eo : _doc.GetBlockLength(b));
            if (bStart >= bEnd) continue;

            if (allStyled)
            {
                var parsed = _parsedBlocks![b];
                foreach (var run in parsed.Runs)
                {
                    int runEnd = run.Start + run.Length;
                    if (runEnd <= bStart || run.Start >= bEnd) continue;
                    if (run.Style != targetStyle
                        && !(run.Style == InlineStyle.BoldItalic
                            && (targetStyle == InlineStyle.Bold || targetStyle == InlineStyle.Italic)))
                        continue;

                    _doc.RemoveTextAt(b, runEnd - markerLen, markerLen);
                    _doc.RemoveTextAt(b, run.Start, markerLen);

                    // Shift each end by only the marker chars removed before it: a selection
                    // that starts on the opening marker must not move before the run.
                    int RemovedBefore(int p) =>
                        Math.Clamp(p - run.Start, 0, markerLen)
                        + Math.Clamp(p - (runEnd - markerLen), 0, markerLen);
                    if (b == eb)
                        newEo = eo - RemovedBefore(eo);
                    if (b == sb)
                        newSo = so - RemovedBefore(so);
                    break;
                }
            }
            else
            {
                _doc.InsertTextAt(b, bEnd, marker);
                _doc.InsertTextAt(b, bStart, marker);
                if (b == sb) newSo = so + markerLen;
                // An end past bEnd sat on the hard-break marker, which the closing marker now precedes
                if (b == eb) newEo = eo + (eo > bEnd ? 2 * markerLen : markerLen);
            }
        }

        _doc.AnchorBlock = sb;
        _doc.AnchorOffset = newSo;
        _doc.CursorBlock = eb;
        _doc.CursorOffset = newEo;
        _doc.SealUndoGroup();
    }
}
