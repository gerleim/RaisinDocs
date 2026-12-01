# List Item Indentation

Status: done 2026-12-01 (decided with the user the same day). Tests: `Tests/RaisinDocs.Tests.UI/ListItemIndentationTests.cs`,
and the three "table inside a list item" tests at the end of `MarkdownParserTests.cs`.

Found in `Fallhigh/design/TRACK-ELEMENTS.md`, "Why" section: in visual mode a bullet's content was drawn
at the left margin instead of on the bullet's text column, in two ways.

## 1. A bullet's multi-line continuation is drawn at the margin

```markdown
- **The shape comes from a formula.** A good loop is a teardrop: ... gentle
  low down where the train is fast, ...
  from `AppendClothoidLoop` ...
```

Two or more continuation lines are merged into one block (`Document.MergeParagraphContinuations`), and a
block holding a newline is drawn as a joined paragraph group (the `¶` path). A single continuation line
stays a plain block and is indented correctly.

The group path ignored nesting:
- `LayoutEngine.ProcessBlockAndChildren` hands the group to `WrapSegmentJoined` without the nesting, so its
  lines wrap against the full width.
- `RenderingContext.DrawJoinedLine` draws every group line from the margin.
- `CursorNavigationEngine.XInVisualLine` (caret, selection, search, spelling) measures a group line from 0,
  and `HitTestInJoinedLine` hit-tests from 0.

The right X is already known: `VisualLineSpacings` gives the line the bullet's text column, because the
block's own visual map marks it as continuing the bullet. Top-level paragraphs get the margin from the
same lookup, so they do not move.

**Fix:** wrap a group against the width left after its text column, and start every group-line X
(drawing, caret, hit test, highlights) at that column instead of at the margin.

## 2. A table inside a list item is drawn at the margin

```markdown
- **The points must be right to about 2 cm.** ...

  | Off by | Curvature added | ... |
  |---|---|---|
  | 10 cm | 0.022 /m | ... |

  The editor's finest step is 10 cm ...
```

`MarkdownParser.BuildHierarchy` only lets a `Paragraph` or `IndentedCodeLine` rejoin a list item after a
blank line, so table rows stop the scan: the table and everything after it fall out of the item. The
paragraph after the table then shows its two leading spaces instead of aligning with the bullet text.
CommonMark/GFM put both inside the item, and GitHub draws the table indented under the bullet.

**Fix:** let table rows indented to the item's content column be the item's children, and draw a nested
table from the item's text column: column widths, drawing, hit testing and the caret all start there.

As built:
- `BuildHierarchy` takes a table row indented to a list item's content as a child, after a blank line or
  right under the item's text. Not for blockquotes, and not for a table at the margin, which still ends
  the item.
- `LayoutEngine.TableIndent` reads the indent off the header row's visual map (the item's prefix, as a
  continuation paragraph has it) and hands it to `TableRenderer.ComputeAllTableColumnWidths`, which fits
  the columns to the width left after it and keeps it per table (`TableRenderer.TableIndent`).
- Everything that placed a table at the margin adds it: the row tint, the borders, the cells, the caret,
  highlights, hit tests, and the rectangular selection.
- `ProcessBlockAndChildren` skips the separator row, which now reaches it as a child.
- Print draws its own table tint and borders, and now adds the same indent so they stay around the cells
  it draws through the shared `DrawTableRow`. Nothing else in print changed.
- The minimap still draws a nested table from its left edge. It is a thumbnail; not changed.

Before any of this, an indented row was not a table at all: `ParseTableCells` took the indentation before
the first `|` for an empty first cell, so the header had one cell more than the separator. A concurrent
session fixed that (skip the indentation before the leading pipe, test `Table_IndentedUnderListItem`); it
was reviewed and committed together with this fix, which depends on it.

Making the indented rows tables exposed two Reformat bugs, fixed here too:
- Reflow (`IsMergeableParagraph`) kept rows out of paragraph joining only when the `|` was the first
  character, so it joined a nested table's rows into one line.
- Its whitespace trim (`MarkdownParser.HasIndentedContent`) counted only a nested list marker's indent as
  significant, so it un-indented the rows, which moved the table out of the item.

## Not changed

A bullet with two continuation lines flows them as one paragraph with `¶` marks, while one with a single
continuation line keeps it on its own line. That difference stays; this plan only fixes where the lines
start.
