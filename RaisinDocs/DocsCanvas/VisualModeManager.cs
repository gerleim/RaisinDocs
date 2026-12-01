using System.Collections.Generic;

namespace RaisinDocs;

/// <summary>
/// Manages visual mode specific cursor navigation and key handling.
/// Extracts visual mode cursor logic from DocsCanvas to reduce its size.
/// </summary>
internal class VisualModeManager
{
    private readonly IVisualModeServices _visual;
    private readonly IDocumentServices _doc;
    private readonly IParsedContentServices _content;
    private readonly ILoggingServices _logging;

    public VisualModeManager(IVisualModeServices visual, IDocumentServices doc, IParsedContentServices content, ILoggingServices logging)
    {
        _visual = visual ?? throw new ArgumentNullException(nameof(visual));
        _doc = doc ?? throw new ArgumentNullException(nameof(doc));
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _logging = logging ?? throw new ArgumentNullException(nameof(logging));
    }

    // --- Visual mode: cursor helpers ---

    internal void SkipCursorOverHiddenRanges(bool forward)
    {
        if (_visual.VisualMaps == null) return;
        if (_doc.Document.CursorBlock >= _visual.VisualMaps.Count) return;
        var map = _visual.VisualMaps[_doc.Document.CursorBlock];
        int offset = _doc.Document.CursorOffset;

        if (map.IsHidden(offset))
        {
            if (forward)
            {
                int blockLen = _doc.GetBlockLength(_doc.Document.CursorBlock);
                offset = map.SkipHidden(offset, true);
                while (offset < blockLen && map.IsHidden(offset))
                    offset++;
            }
            else
            {
                offset = map.SkipHidden(offset, false);
                while (offset > 0 && map.IsHidden(offset))
                    offset--;
                if (offset == 0 && map.IsHidden(0))
                {
                    int blockLen = _doc.GetBlockLength(_doc.Document.CursorBlock);
                    offset = map.SkipHidden(0, true);
                    while (offset < blockLen && map.IsHidden(offset))
                        offset++;
                }
            }
        }
        _doc.Document.CursorOffset = offset;
    }

    internal void SkipCursorToVisible(bool forward)
    {
        if (_visual.VisualMaps == null) return;
        if (_doc.Document.CursorBlock >= _visual.VisualMaps.Count) return;
        var map = _visual.VisualMaps[_doc.Document.CursorBlock];
        int offset = _doc.Document.CursorOffset;
        if (forward)
        {
            int blockLen = _doc.GetBlockLength(_doc.Document.CursorBlock);
            while (offset < blockLen && map.IsHidden(offset)) offset++;
        }
        else
        {
            while (offset > 0 && map.IsHidden(offset - 1)) offset--;
        }
        _doc.Document.CursorOffset = offset;
    }

    internal void ClampCursorAwayFromHidden()
    {
        if (_visual.VisualMaps == null) return;
        if (_doc.Document.CursorBlock >= _visual.VisualMaps.Count) return;
        if (_content.ParsedBlocks != null && _doc.Document.CursorBlock < _content.ParsedBlocks.Count
            && IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock])) return;
        var map = _visual.VisualMaps[_doc.Document.CursorBlock];
        int offset = _doc.Document.CursorOffset;

        if (map.IsHidden(offset))
        {
            int minOffset = 0;
            if (map.HiddenRanges.Count > 0 && map.HiddenRanges[0].Start == 0)
                minOffset = map.HiddenRanges[0].Length;
            if (offset < minOffset)
                offset = minOffset;
            else
            {
                while (offset > 0 && map.IsHidden(offset))
                    offset--;
                offset++;
            }
            _doc.Document.CursorOffset = offset;
        }
    }

    internal void ClampCursorBeforeTrailingHidden()
    {
        if (_visual.VisualMaps == null) return;
        if (_doc.Document.CursorBlock >= _visual.VisualMaps.Count) return;
        if (_content.ParsedBlocks != null && _doc.Document.CursorBlock < _content.ParsedBlocks.Count
            && IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock])) return;
        var map = _visual.VisualMaps[_doc.Document.CursorBlock];
        int blockLen = _doc.GetBlockLength(_doc.Document.CursorBlock);
        if (blockLen == 0 || !map.IsHidden(blockLen - 1)) return;
        int offset = _doc.Document.CursorOffset;
        offset = System.Math.Min(offset, blockLen);
        int minOffset = 0;
        if (map.HiddenRanges.Count > 0 && map.HiddenRanges[0].Start == 0)
            minOffset = map.HiddenRanges[0].Length;
        while (offset > minOffset && map.IsHidden(offset - 1))
            offset--;
        _doc.Document.CursorOffset = offset;
    }

    /// <summary>
    /// Whether everything from the caret to the end of its block is hidden markup that ends the
    /// block - a hard break's <c>\</c>, a closing <c>**</c> - so that visually the caret is at the
    /// end of the line.
    /// </summary>
    internal bool IsCursorInTrailingHidden()
    {
        if (_visual.VisualMaps == null) return false;
        int block = _doc.Document.CursorBlock;
        if (block >= _visual.VisualMaps.Count) return false;
        if (_content.ParsedBlocks != null && block < _content.ParsedBlocks.Count
            && IsTableRow(_content.ParsedBlocks[block])) return false;
        var map = _visual.VisualMaps[block];
        int blockLen = _doc.GetBlockLength(block);
        if (blockLen == 0 || !map.IsHidden(blockLen - 1)) return false;
        for (int i = System.Math.Min(_doc.Document.CursorOffset, blockLen); i < blockLen; i++)
            if (!map.IsHidden(i)) return false;
        return true;
    }

    /// <summary>
    /// Puts a caret that is in or after the markup ending its block in front of it. Both look like
    /// the end of the line, but anything inserted after the markup lands outside it: after a hard
    /// break's <c>\</c> the line no longer ends in a hard break. Click, drag, typing and End always
    /// kept the caret there; this is for the arrow and page keys. False when it did nothing.
    /// </summary>
    internal bool ClampCursorOutOfTrailingHidden()
    {
        if (!IsCursorInTrailingHidden()) return false;
        ClampCursorBeforeTrailingHidden();
        return true;
    }

    internal void SkipBackspacePastHiddenVisual()
    {
        if (_visual.VisualMaps == null) return;
        if (_doc.Document.CursorBlock >= _visual.VisualMaps.Count) return;
        var map = _visual.VisualMaps[_doc.Document.CursorBlock];
        int pos = _doc.Document.CursorOffset - 1;
        while (pos >= 0 && map.IsHidden(pos)) pos--;
        if (pos >= 0)
            _doc.Document.CursorOffset = pos + 1;
    }

    internal void SkipDeletePastHiddenVisual()
    {
        if (_visual.VisualMaps == null) return;
        if (_doc.Document.CursorBlock >= _visual.VisualMaps.Count) return;
        var map = _visual.VisualMaps[_doc.Document.CursorBlock];
        int blockLen = _doc.GetBlockLength(_doc.Document.CursorBlock);
        int pos = _doc.Document.CursorOffset;
        while (pos < blockLen && map.IsHidden(pos)) pos++;
        _doc.Document.CursorOffset = pos;
    }

    internal void EnsureCursorOnVisibleBlock(bool? preferForward = null)
    {
        if (_content.ParsedBlocks == null || _doc.Document.CursorBlock >= _content.ParsedBlocks.Count) return;
        if (!_content.ParsedBlocks[_doc.Document.CursorBlock].IsSkippedInVisual) return;

        bool forward = preferForward ?? true;
        int limit = System.Math.Min(_doc.Document.BlockCount, _content.ParsedBlocks.Count);

        if (forward)
        {
            for (int i = _doc.Document.CursorBlock + 1; i < limit; i++)
            {
                if (!_content.ParsedBlocks[i].IsSkippedInVisual)
                {
                    _doc.Document.CursorBlock = i;
                    _doc.Document.CursorOffset = 0;
                    return;
                }
            }
        }
        else
        {
            for (int i = _doc.Document.CursorBlock - 1; i >= 0; i--)
            {
                if (!_content.ParsedBlocks[i].IsSkippedInVisual)
                {
                    _doc.Document.CursorBlock = i;
                    _doc.Document.CursorOffset = _doc.Document.GetBlockLength(i);
                    return;
                }
            }
        }

        if (preferForward != null) return;

        if (forward)
        {
            for (int i = _doc.Document.CursorBlock - 1; i >= 0; i--)
            {
                if (!_content.ParsedBlocks[i].IsSkippedInVisual)
                {
                    _doc.Document.CursorBlock = i;
                    _doc.Document.CursorOffset = _doc.Document.GetBlockLength(i);
                    return;
                }
            }
        }
        else
        {
            for (int i = _doc.Document.CursorBlock + 1; i < limit; i++)
            {
                if (!_content.ParsedBlocks[i].IsSkippedInVisual)
                {
                    _doc.Document.CursorBlock = i;
                    _doc.Document.CursorOffset = 0;
                    return;
                }
            }
        }
    }

    // --- Visual mode: key handlers ---

    internal bool HandleBackVisual()
    {
        if (_content.ParsedBlocks != null && _doc.Document.CursorBlock < _content.ParsedBlocks.Count && IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock]))
        {
            var parsed = _content.ParsedBlocks[_doc.Document.CursorBlock];
            if (parsed.TableRow != null)
            {
                string blockText = _doc.Document.GetBlockText(_doc.Document.CursorBlock);
                foreach (var cell in parsed.TableRow.Cells)
                {
                    var (s, e) = cell.TrimContent(blockText);
                    if (_doc.Document.CursorOffset > s && _doc.Document.CursorOffset <= e)
                        break;
                    if (_doc.Document.CursorOffset <= s)
                        return false;
                }
            }
        }

        SkipBackspacePastHiddenVisual();
        if (_doc.Document.CursorOffset == 0 && _doc.Document.CursorBlock > 0 && _content.ParsedBlocks != null)
        {
            if (_doc.Document.CursorBlock - 1 < _content.ParsedBlocks.Count && _content.ParsedBlocks[_doc.Document.CursorBlock - 1].IsSkippedInVisual)
                return false;
            if (_doc.Document.CursorBlock < _content.ParsedBlocks.Count && (IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock]) || ((_doc.Document.CursorBlock - 1 >= 0) && IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock - 1]))))
                return false;
        }

        bool removedBreak = _doc.Document.CursorOffset == 0 && _doc.Document.CursorBlock > 0
            && RemoveTrailingHardBreak(_doc.Document.CursorBlock - 1);

        int prevBlock = _doc.Document.CursorBlock;
        int prevOffset = _doc.Document.CursorOffset;
        _doc.Document.Backspace();
        bool changed = _doc.Document.CursorBlock != prevBlock || _doc.Document.CursorOffset != prevOffset;
        if (changed) _doc.Document.CollapseSelection();

        EnsureCursorOnVisibleBlock();
        // The maps still describe the line before the join, with the marker hidden where the
        // caret now is: skipping would move it off the end of the visible text.
        if (!removedBreak)
            SkipCursorOverHiddenRanges(forward: false);
        return changed;
    }

    internal bool HandleDeleteVisual()
    {
        if (_content.ParsedBlocks != null && _doc.Document.CursorBlock < _content.ParsedBlocks.Count && IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock]))
        {
            var parsed = _content.ParsedBlocks[_doc.Document.CursorBlock];
            if (parsed.TableRow != null)
            {
                string blockText = _doc.Document.GetBlockText(_doc.Document.CursorBlock);
                bool canDelete = false;
                foreach (var cell in parsed.TableRow.Cells)
                {
                    var (s, e) = cell.TrimContent(blockText);
                    if (_doc.Document.CursorOffset >= s && _doc.Document.CursorOffset < e)
                    { canDelete = true; break; }
                }
                if (!canDelete) return false;
            }
        }

        SkipDeletePastHiddenVisual();
        if (_doc.Document.CursorOffset >= _doc.Document.GetBlockLength(_doc.Document.CursorBlock) &&
            _doc.Document.CursorBlock < _doc.Document.BlockCount - 1 && _content.ParsedBlocks != null)
        {
            if (_doc.Document.CursorBlock + 1 < _content.ParsedBlocks.Count && _content.ParsedBlocks[_doc.Document.CursorBlock + 1].IsSkippedInVisual)
                return false;
            if (_doc.Document.CursorBlock < _content.ParsedBlocks.Count && (IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock]) || ((_doc.Document.CursorBlock + 1 < _content.ParsedBlocks.Count) && IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock + 1]))))
                return false;
        }

        bool removedBreak = _doc.Document.CursorOffset >= _doc.Document.GetBlockLength(_doc.Document.CursorBlock)
            && _doc.Document.CursorBlock < _doc.Document.BlockCount - 1
            && RemoveTrailingHardBreak(_doc.Document.CursorBlock);
        if (removedBreak)
            _doc.Document.CursorOffset = _doc.Document.GetBlockLength(_doc.Document.CursorBlock);

        int prevBlocks = _doc.Document.BlockCount;
        int prevLen = _doc.Document.GetBlockLength(_doc.Document.CursorBlock);
        _doc.Document.Delete();
        bool changed = _doc.Document.BlockCount != prevBlocks ||
                       _doc.Document.GetBlockLength(_doc.Document.CursorBlock) != prevLen;

        EnsureCursorOnVisibleBlock();
        // As in HandleBackVisual: the maps still hide the removed marker where the caret now is.
        if (!removedBreak)
            SkipCursorOverHiddenRanges(forward: true);
        return changed;
    }

    /// <summary>
    /// Removes the hard-break marker ending <paramref name="block"/>, which is about to be joined to
    /// the line after it. In visual mode the hidden marker is the line break the user sees, so
    /// deleting the break deletes it; left behind it would sit mid-line, shown as a literal "\" or
    /// escaping whatever follows. False when the block has no hard break, or one that is shown: a
    /// "\" with no line to break before is text the user can see, and stays.
    /// </summary>
    private bool RemoveTrailingHardBreak(int block)
    {
        if (_content.ParsedBlocks == null || block >= _content.ParsedBlocks.Count) return false;
        string text = _doc.Document.GetBlockText(block);
        int start = MarkdownParser.GetTrailingHardBreakStart(_content.ParsedBlocks[block], text);
        if (start < 0) return false;
        if (_content.VisualMaps is { } maps && block < maps.Count && !maps[block].IsHidden(start)) return false;
        _doc.Document.RemoveTextAt(block, start, MarkdownParser.GetContentEnd(text) - start);
        return true;
    }

    internal void HandleLeftVisual(bool shift)
    {
        if (!shift && _doc.Document.HasSelection)
        {
            var (sb, so, _, _) = _doc.Document.GetOrderedSelection();
            _doc.Document.CursorBlock = sb;
            _doc.Document.CursorOffset = so;
            _doc.Document.CollapseSelection();
            EnsureCursorOnVisibleBlock(preferForward: false);
            if (_content.ParsedBlocks != null && _doc.Document.CursorBlock < _content.ParsedBlocks.Count && IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock]))
                ClampCursorToTableCell();
            else
                SkipCursorOverHiddenRanges(forward: false);
        }
        else if (_content.ParsedBlocks != null && _doc.Document.CursorBlock < _content.ParsedBlocks.Count && HandleTableArrow(_content.ParsedBlocks[_doc.Document.CursorBlock], forward: false))
        {
            if (!shift) _doc.Document.CollapseSelection();
        }
        else
        {
            int origBlock = _doc.Document.CursorBlock;
            int origOffset = _doc.Document.CursorOffset;
            _doc.Document.MoveLeft();
            if (!shift) _doc.Document.CollapseSelection();
            EnsureCursorOnVisibleBlock(preferForward: false);
            if (_content.ParsedBlocks != null && _doc.Document.CursorBlock < _content.ParsedBlocks.Count && _content.ParsedBlocks[_doc.Document.CursorBlock].IsSkippedInVisual)
            {
                _doc.Document.CursorBlock = origBlock;
                _doc.Document.CursorOffset = origOffset;
            }
            if (_content.ParsedBlocks != null && _doc.Document.CursorBlock < _content.ParsedBlocks.Count && IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock]))
                ClampCursorToTableCell();
            else if (!CrossToPreviousBlockFromHiddenStart())
            {
                SkipCursorOverHiddenRanges(forward: false);
                CrossToPreviousBlockIfHiddenStart();
            }
        }
        // Arriving from the next line puts the caret at the very end of this one.
        ClampCursorOutOfTrailingHidden();
    }

    internal void HandleRightVisual(bool shift)
    {
        if (!shift && _doc.Document.HasSelection)
        {
            var (_, _, eb, eo) = _doc.Document.GetOrderedSelection();
            _doc.Document.CursorBlock = eb;
            _doc.Document.CursorOffset = eo;
            _doc.Document.CollapseSelection();
            EnsureCursorOnVisibleBlock(preferForward: true);
            if (_content.ParsedBlocks != null && _doc.Document.CursorBlock < _content.ParsedBlocks.Count && IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock]))
                ClampCursorToTableCell();
            else
                SkipCursorOverHiddenRanges(forward: true);
        }
        else if (_content.ParsedBlocks != null && _doc.Document.CursorBlock < _content.ParsedBlocks.Count && HandleTableArrow(_content.ParsedBlocks[_doc.Document.CursorBlock], forward: true))
        {
            if (!shift) _doc.Document.CollapseSelection();
        }
        else
        {
            int origBlock = _doc.Document.CursorBlock;
            int origOffset = _doc.Document.CursorOffset;
            _doc.Document.MoveRight();
            if (!shift) _doc.Document.CollapseSelection();
            EnsureCursorOnVisibleBlock(preferForward: true);
            if (_content.ParsedBlocks != null && _doc.Document.CursorBlock < _content.ParsedBlocks.Count && _content.ParsedBlocks[_doc.Document.CursorBlock].IsSkippedInVisual)
            {
                _doc.Document.CursorBlock = origBlock;
                _doc.Document.CursorOffset = origOffset;
            }
            if (_content.ParsedBlocks != null && _doc.Document.CursorBlock < _content.ParsedBlocks.Count && IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock]))
                ClampCursorToTableCell();
            else
            {
                SkipCursorOverHiddenRanges(forward: true);
                CrossToNextBlockIfHiddenEnd();
            }
        }
        // On the last line there is no next line to cross to.
        ClampCursorOutOfTrailingHidden();
    }

    internal bool HandleTableArrow(ParsedBlock parsed, bool forward)
    {
        if (parsed.TableRow == null) return false;
        string blockText = _doc.Document.GetBlockText(_doc.Document.CursorBlock);
        var cells = parsed.TableRow.Cells;

        // find the trimmed content range for each cell
        var cellRanges = new List<(int Start, int End)>();
        foreach (var cell in cells)
            cellRanges.Add(cell.TrimContent(blockText));

        int offset = _doc.Document.CursorOffset;

        // Cell content can hold hidden syntax (color tags, emphasis markers), so one press must
        // step over one visible character, not one raw one — otherwise the caret and the
        // selection creep through the invisible tag characters.
        BlockVisualMap? map = (_visual.VisualMaps != null && _doc.Document.CursorBlock < _visual.VisualMaps.Count)
            ? _visual.VisualMaps[_doc.Document.CursorBlock] : null;
        bool IsHiddenAt(int i) => map != null && map.IsHidden(i);

        if (forward)
        {
            // find which cell the cursor is in or between
            for (int c = 0; c < cellRanges.Count; c++)
            {
                var (cs, ce) = cellRanges[c];
                if (offset < ce)
                {
                    int v = System.Math.Max(offset, cs);
                    while (v < ce && IsHiddenAt(v)) v++;
                    if (v < ce)
                    {
                        // step over the visible char, then past any hidden run after it
                        int o = v + 1;
                        while (o < ce && IsHiddenAt(o)) o++;
                        _doc.Document.CursorOffset = o;
                        return true;
                    }
                    // only hidden chars left in this cell — treat as its end
                    offset = ce;
                }
                if (offset == ce)
                {
                    // cursor is at end of this cell — jump to start of next cell
                    if (c + 1 < cellRanges.Count)
                    {
                        _doc.Document.CursorOffset = cellRanges[c + 1].Start;
                        return true;
                    }
                    // at end of last cell — cross to next row or leave table
                    if (MoveToAdjacentTableRow(parsed, forward: true))
                        return true;
                    return MoveOutOfTable(parsed, forward: true);
                }
            }
            // cursor is past all cells — clamp to end of last cell
            if (cellRanges.Count > 0)
                _doc.Document.CursorOffset = cellRanges[^1].End;
            return true;
        }
        else
        {
            for (int c = cellRanges.Count - 1; c >= 0; c--)
            {
                var (cs, ce) = cellRanges[c];
                if (offset > cs)
                {
                    int v = System.Math.Min(offset, ce) - 1;
                    while (v >= cs && IsHiddenAt(v)) v--;
                    if (v >= cs)
                    {
                        // land before the previous visible char
                        _doc.Document.CursorOffset = v;
                        return true;
                    }
                    // only hidden chars before the cursor in this cell — treat as its start
                    offset = cs;
                }
                if (offset == cs)
                {
                    // cursor is at start of this cell — jump to end of previous cell
                    if (c > 0)
                    {
                        _doc.Document.CursorOffset = cellRanges[c - 1].End;
                        return true;
                    }
                    // at start of first cell — cross to previous row or leave table
                    if (MoveToAdjacentTableRow(parsed, forward: false))
                        return true;
                    return MoveOutOfTable(parsed, forward: false);
                }
            }
            // cursor is before all cells — clamp to start of first cell
            if (cellRanges.Count > 0)
                _doc.Document.CursorOffset = cellRanges[0].Start;
            return true;
        }
    }

    /// <summary>
    /// Ctrl+Left/Right in a table cell: when the caret is already at the edge of its cell's text
    /// (only hidden syntax between it and the edge), move to the adjacent cell the way a plain
    /// arrow does. Word movement alone cannot get there — it lands in the gap between cells and
    /// the clamp puts it back where it started.
    /// </summary>
    internal bool TryMoveToAdjacentTableCell(bool forward)
    {
        if (_content.ParsedBlocks == null || _doc.Document.CursorBlock >= _content.ParsedBlocks.Count) return false;
        var parsed = _content.ParsedBlocks[_doc.Document.CursorBlock];
        if (parsed.TableRow == null) return false;

        string blockText = _doc.Document.GetBlockText(_doc.Document.CursorBlock);
        BlockVisualMap? map = (_visual.VisualMaps != null && _doc.Document.CursorBlock < _visual.VisualMaps.Count)
            ? _visual.VisualMaps[_doc.Document.CursorBlock] : null;
        int offset = _doc.Document.CursorOffset;

        foreach (var cell in parsed.TableRow.Cells)
        {
            var (cs, ce) = cell.TrimContent(blockText);
            if (offset < cs || offset > ce) continue;

            int from = forward ? offset : cs;
            int to = forward ? ce : offset;
            for (int i = from; i < to; i++)
                if (map == null || !map.IsHidden(i)) return false;

            return HandleTableArrow(parsed, forward);
        }
        return false;
    }

    private bool MoveToAdjacentTableRow(ParsedBlock parsed, bool forward)
    {
        if (_content.ParsedBlocks == null || parsed.Table == null) return false;

        if (forward)
        {
            for (int b = _doc.Document.CursorBlock + 1; b < _doc.Document.BlockCount; b++)
            {
                var p = _content.ParsedBlocks[b];
                if (p.Table != parsed.Table) break;
                if (p.IsTableSeparator) continue;
                if (p.TableRow != null)
                {
                    _doc.Document.CursorBlock = b;
                    string text = _doc.Document.GetBlockText(b);
                    var firstCell = p.TableRow.Cells[0];
                    int s = firstCell.Start;
                    while (s < firstCell.Start + firstCell.Length && text[s] == ' ') s++;
                    _doc.Document.CursorOffset = s;
                    return true;
                }
            }
        }
        else
        {
            for (int b = _doc.Document.CursorBlock - 1; b >= 0; b--)
            {
                var p = _content.ParsedBlocks[b];
                if (p.Table != parsed.Table) break;
                if (p.IsTableSeparator) continue;
                if (p.TableRow != null)
                {
                    _doc.Document.CursorBlock = b;
                    string text = _doc.Document.GetBlockText(b);
                    var lastCell = p.TableRow.Cells[^1];
                    int e = lastCell.Start + lastCell.Length;
                    while (e > lastCell.Start && text[e - 1] == ' ') e--;
                    _doc.Document.CursorOffset = e;
                    return true;
                }
            }
        }
        return false;
    }

    private bool MoveOutOfTable(ParsedBlock parsed, bool forward)
    {
        if (_content.ParsedBlocks == null || parsed.Table == null) return false;

        if (forward)
        {
            for (int b = _doc.Document.CursorBlock + 1; b < _doc.Document.BlockCount; b++)
            {
                if (_content.ParsedBlocks[b].Table != parsed.Table)
                {
                    _doc.Document.CursorBlock = b;
                    _doc.Document.CursorOffset = 0;
                    SkipCursorOverHiddenRanges(forward: true);
                    return true;
                }
            }
        }
        else
        {
            for (int b = _doc.Document.CursorBlock - 1; b >= 0; b--)
            {
                if (_content.ParsedBlocks[b].Table != parsed.Table)
                {
                    _doc.Document.CursorBlock = b;
                    _doc.Document.CursorOffset = _doc.Document.GetBlockLength(b);
                    SkipCursorOverHiddenRanges(forward: false);
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// Moving left into a block whose leading characters are hidden - a heading's <c>#</c>, a list
    /// marker, an opening <c>**</c> - lands the cursor inside that hidden run. There is nowhere
    /// visible to its left in this block, so it belongs at the end of the previous one.
    /// </summary>
    /// <remarks>
    /// This has to run before <see cref="SkipCursorOverHiddenRanges"/>, which resolves the same
    /// position by bouncing the cursor *forward* to the first visible offset. That bounce is the
    /// right answer only when there is no previous block to cross into; when there is one it
    /// returns the cursor to where it started and Left appears to do nothing.
    /// </remarks>
    /// <returns>True if the cursor crossed, meaning the caller should not skip or cross again.</returns>
    private bool CrossToPreviousBlockFromHiddenStart()
    {
        if (_doc.Document.CursorBlock == 0) return false;
        if (_visual.VisualMaps == null || _doc.Document.CursorBlock >= _visual.VisualMaps.Count) return false;
        if (_content.ParsedBlocks != null && IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock])) return false;

        // Every offset from the block start through the cursor must be hidden, so that there is
        // genuinely no visible position to the cursor's left within this block.
        var map = _visual.VisualMaps[_doc.Document.CursorBlock];
        for (int i = 0; i <= _doc.Document.CursorOffset; i++)
            if (!map.IsHidden(i)) return false;

        _doc.Document.CursorBlock--;
        _doc.Document.CursorOffset = _doc.Document.GetBlockLength(_doc.Document.CursorBlock);
        EnsureCursorOnVisibleBlock(preferForward: false);
        SkipCursorOverHiddenRanges(forward: false);
        return true;
    }

    private void CrossToPreviousBlockIfHiddenStart()
    {
        if (_doc.Document.CursorOffset != 0 || _doc.Document.CursorBlock == 0) return;
        if (_visual.VisualMaps == null || _doc.Document.CursorBlock >= _visual.VisualMaps.Count) return;
        if (!_visual.VisualMaps[_doc.Document.CursorBlock].IsHidden(0)) return;
        if (_content.ParsedBlocks != null && IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock])) return;

        _doc.Document.CursorBlock--;
        _doc.Document.CursorOffset = _doc.Document.GetBlockLength(_doc.Document.CursorBlock);
        EnsureCursorOnVisibleBlock(preferForward: false);
        SkipCursorOverHiddenRanges(forward: false);
    }

    private void CrossToNextBlockIfHiddenEnd()
    {
        int blockLen = _doc.Document.GetBlockLength(_doc.Document.CursorBlock);
        if (_doc.Document.CursorOffset != blockLen || blockLen == 0) return;
        if (_doc.Document.CursorBlock >= _doc.Document.BlockCount - 1) return;
        if (_visual.VisualMaps == null || _doc.Document.CursorBlock >= _visual.VisualMaps.Count) return;
        if (!_visual.VisualMaps[_doc.Document.CursorBlock].IsHidden(blockLen - 1)) return;
        if (_content.ParsedBlocks != null && IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock])) return;

        _doc.Document.CursorBlock++;
        _doc.Document.CursorOffset = 0;
        EnsureCursorOnVisibleBlock(preferForward: true);
        SkipCursorOverHiddenRanges(forward: true);
    }

    internal void HandleHomeVisual()
    {
        EnsureCursorOnVisibleBlock();
        SkipCursorToVisible(forward: true);
    }

    internal void HandleEndVisual()
    {
        EnsureCursorOnVisibleBlock();
        SkipCursorToVisible(forward: false);
    }

    // A goal x past the end of the line hits the start of the markup that ends it. That is
    // already the right place, so it is kept rather than skipped: skipping forward lands after the
    // markup, and skipping backward one character short of the line's end.

    internal void HandleUpVisual()
    {
        EnsureCursorOnVisibleBlock(preferForward: false);
        if (_content.ParsedBlocks != null && _doc.Document.CursorBlock < _content.ParsedBlocks.Count && IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock]))
            ClampCursorToTableCell();
        else if (!ClampCursorOutOfTrailingHidden())
            SkipCursorOverHiddenRanges(forward: false);
    }

    internal void HandleDownVisual()
    {
        EnsureCursorOnVisibleBlock(preferForward: true);
        if (_content.ParsedBlocks != null && _doc.Document.CursorBlock < _content.ParsedBlocks.Count && IsTableRow(_content.ParsedBlocks[_doc.Document.CursorBlock]))
            ClampCursorToTableCell();
        else if (!ClampCursorOutOfTrailingHidden())
            SkipCursorOverHiddenRanges(forward: true);
    }

    internal void ClampCursorToTableCell()
    {
        if (_content.ParsedBlocks == null) return;
        var parsed = _content.ParsedBlocks[_doc.Document.CursorBlock];
        if (parsed.TableRow == null) return;
        string blockText = _doc.Document.GetBlockText(_doc.Document.CursorBlock);
        int offset = _doc.Document.CursorOffset;

        foreach (var cell in parsed.TableRow.Cells)
        {
            var (s, e) = cell.TrimContent(blockText);
            if (offset >= s && offset <= e) return;
        }

        // cursor is in a hidden region — find nearest cell boundary
        int best = 0;
        int bestDist = int.MaxValue;
        foreach (var cell in parsed.TableRow.Cells)
        {
            var (s, e) = cell.TrimContent(blockText);
            if (System.Math.Abs(offset - s) < bestDist) { best = s; bestDist = System.Math.Abs(offset - s); }
            if (System.Math.Abs(offset - e) < bestDist) { best = e; bestDist = System.Math.Abs(offset - e); }
        }
        _doc.Document.CursorOffset = best;
    }

    // --- Helper ---

    private bool IsTableRow(ParsedBlock parsed)
        => parsed.IsTableSeparator || parsed.TableRow != null;
}
