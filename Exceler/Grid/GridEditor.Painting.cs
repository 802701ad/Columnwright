namespace Exceler;

// Drawing the cells, the headers and the cell being edited.
public sealed partial class GridEditor
{
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);

        int rows = _rowCount;
        int cols = _colLeft.Length - 1;
        int sx = ScrollX, sy = ScrollY;
        var data = new Rectangle(_rowHeaderW, _headerH, _viewW, _viewH);

        // Which rows and columns intersect the viewport?
        bool anyCols = cols > 0 && _viewW > 0;
        int c0 = 0, c1 = -1;
        if (anyCols)
        {
            c0 = ColumnAt(sx);
            c1 = ColumnAt(Math.Min(sx + _viewW - 1, _contentW - 1));
            anyCols = c0 >= 0 && c1 >= 0;
        }

        bool any = rows > 0 && anyCols && _viewH > 0;
        int r0 = 0, r1 = -1;
        if (any)
        {
            r0 = RowAt(sy);
            r1 = RowAt(Math.Min(sy + _viewH - 1, _contentH - 1));
            any = r0 >= 0 && r1 >= 0;
        }

        // Paint order matters: data first, then the frozen headers on top of it. Cells that are
        // partly scrolled under a header are simply covered, so no clipping is needed.

        // ── data area ──────────────────────────────────────────────────
        var selected = Selected;
        if (any)
        {
            using var selectedBack = new SolidBrush(BlockTint);
            using var foundBack = new SolidBrush(Theme.FoundBack);
            int gridRight = Math.Min(data.Right, _rowHeaderW + _contentW - sx);
            int gridBottom = Math.Min(data.Bottom, _headerH + _contentH - sy);

            using (var gridPen = new Pen(GridLineColor))
            {
                for (int r = r0; r <= r1; r++)
                {
                    int y = _headerH + _rowTop[r + 1] - sy - 1;
                    g.DrawLine(gridPen, data.Left, y, gridRight, y);
                }
                for (int c = c0; c <= c1; c++)
                {
                    int x = _rowHeaderW + _colLeft[c + 1] - sx - 1;
                    g.DrawLine(gridPen, x, data.Top, x, gridBottom);
                }
            }

            for (int v = r0; v <= r1; v++)
            {
                int y = _headerH + _rowTop[v] - sy;
                int h = _rowTop[v + 1] - _rowTop[v];
                int r = RowShownAt(v);
                for (int c = c0; c <= c1; c++)
                {
                    if (_editing && r == _curRow && c == _curCol) continue; // drawn by DrawEditor
                    if (c == _model.NameColumn)
                        using (var nameBack = new SolidBrush(Theme.NameBack))
                            g.FillRectangle(nameBack, _rowHeaderW + _colLeft[c] - sx, y, _colLeft[c + 1] - _colLeft[c] - 1, h - 1);
                    // A cell that does not follow its column's formula is tinted and cornered, so it can't go unnoticed.
                    if (_model.IsException(r, c))
                        DrawException(g, new Rectangle(_rowHeaderW + _colLeft[c] - sx, y, _colLeft[c + 1] - _colLeft[c] - 1, h - 1));
                    if (_highlighted.Length > 0 && Finder.Matches(_model, r, c, _highlighted))
                        g.FillRectangle(foundBack, _rowHeaderW + _colLeft[c] - sx, y, _colLeft[c + 1] - _colLeft[c] - 1 - (_model.IsException(r, c) ? ExceptionMarkSize : 0), h - 1);
                    if (InBlock(v, c) && (r != _curRow || c != _curCol)) // the current one stays white: it is what typing goes into
                        g.FillRectangle(selectedBack, _rowHeaderW + _colLeft[c] - sx, y, _colLeft[c + 1] - _colLeft[c] - 1, h - 1);
                    if (_model.IsChips(c) && _model.LinkItems(r, c) is { Count: > 0 } items)
                    {
                        DrawChips(g, items,
                            new Rectangle(_rowHeaderW + _colLeft[c] - sx, y, _colLeft[c + 1] - _colLeft[c] - 1, h - 1), data.Right);
                        continue;
                    }
                    string text = _model.GetDisplay(r, c);
                    if (text.Length == 0) continue;
                    int x = _rowHeaderW + _colLeft[c] - sx;
                    if (_model.ShowsNumber(r, c))
                        DrawNumber(g, text, new Rectangle(x, y, _colLeft[c + 1] - _colLeft[c], h - 1), data, CellTextColor(r, c));
                    else
                        DrawCellLines(g, text, x, y, _colLeft[c + 1] - _colLeft[c], h - 1, data.Right, CellTextColor(r, c));
                }
            }

            int current = PositionOf(_curRow);
            if (current >= r0 && current <= r1 && _curCol >= c0 && _curCol <= c1)
            {
                var cell = CellRect(_curRow, _curCol);
                if (_editing) DrawEditor(g, cell);
                if (_editing || !_hasBlock) DrawSelection(g, cell);
            }
            if (_hasBlock) DrawSelection(g, BlockRect(selected));
            if (_editing && _picked is { } picked) DrawPicked(g, picked.Row, picked.Col, gridBottom);
            if (!_editing && !_hasBlock) // where the current cell gets its values, which needn't be the row above it
                foreach (var source in _model.SourcesOf(_curRow, _curCol)) DrawPicked(g, source.Row, source.Column, gridBottom);

            DrawFill(g);
        }

        // ── frozen headers ─────────────────────────────────────────────
        using var headerBack = new SolidBrush(HeaderBackColor);
        using var activeBack = new SolidBrush(HeaderActiveColor);
        using var linePen = new Pen(GridLineColor);
        var headerFont = _headerFont ?? Font;
        var headerBand = new Rectangle(_rowHeaderW, 0, _viewW, _headerH);

        // column headers
        g.FillRectangle(headerBack, 0, 0, ClientSize.Width, _headerH);
        if (anyCols)
        {
            for (int c = c0; c <= c1; c++)
            {
                int x = _rowHeaderW + _colLeft[c] - sx;
                int w = _colLeft[c + 1] - _colLeft[c];
                if (c == _curCol || (c >= selected.Left && c <= selected.Right))
                {
                    var active = Rectangle.Intersect(new Rectangle(x, 0, w - 1, _headerH - 1), headerBand);
                    if (active.Width > 0 && active.Height > 0) g.FillRectangle(activeBack, active);
                }
                // A column that holds formulas is marked with an f, so calculated columns stand out at a glance.
                bool marked = w >= FormulaMarkMinWidth && (_model.GetFormulaCount(c) > 0 || _model.Columns[c].Formula != null);
                string header = ViewMark(c) + _model.Columns[c].Header;
                if (c == _model.NameColumn)
                    DrawNameHeader(g, header, headerFont, x, w, marked ? w - FormulaMarkWidth : w, _headerH - 1, headerBand);
                else
                    DrawHeaderText(g, (_model.IsBacklinks(c) ? "\u2190 " : string.Empty) + header, headerFont, x, marked ? w - FormulaMarkWidth : w, _headerH - 1, data.Right);
                if (marked) DrawFormulaMark(g, headerFont, x + w - FormulaMarkWidth - 1, _headerH - 1, data.Right,
                    c == _model.NameColumn ? Color.White : Theme.FormulaText);
                if (x + w - 1 < data.Right) g.DrawLine(linePen, x + w - 1, 0, x + w - 1, _headerH - 1);
            }
        }
        g.DrawLine(linePen, 0, _headerH - 1, ClientSize.Width, _headerH - 1);

        // row headers (row numbers)
        g.FillRectangle(headerBack, 0, _headerH, _rowHeaderW, Math.Max(0, ClientSize.Height - _headerH));
        if (any)
        {
            var failing = _model.GetValidationReport().FailingRows; // rows that break a validation
            using var failBack = new SolidBrush(Theme.ValidationBack);
            for (int v = r0; v <= r1; v++)
            {
                int y = _headerH + _rowTop[v] - sy;
                int h = _rowTop[v + 1] - _rowTop[v];
                int r = RowShownAt(v);
                bool failed = failing.Contains(r);
                if (failed) g.FillRectangle(failBack, 0, y, _rowHeaderW - 1, h - 1);
                else if (r == _curRow || (v >= selected.Top && v <= selected.Bottom)) g.FillRectangle(activeBack, 0, y, _rowHeaderW - 1, h - 1);
                TextRenderer.DrawText(g, (r + 1).ToString(), headerFont,
                    new Rectangle(0, y + TopPad, _rowHeaderW - 1, _lineH), failed ? Color.White : _model.View.IsActive ? Theme.ViewRowNumber : HeaderTextColor, RowNumberText);
                g.DrawLine(linePen, 0, y + h - 1, _rowHeaderW - 1, y + h - 1);
            }
        }
        g.DrawLine(linePen, _rowHeaderW - 1, _headerH, _rowHeaderW - 1, ClientSize.Height);

        // top-left corner (covers any row-number text that scrolled up into it)
        g.FillRectangle(headerBack, 0, 0, _rowHeaderW, _headerH);
        g.DrawLine(linePen, 0, _headerH - 1, _rowHeaderW, _headerH - 1);
        g.DrawLine(linePen, _rowHeaderW - 1, 0, _rowHeaderW - 1, _headerH);

        // strip under the data area (hides overflow text, fills the corners beside the scroll bar)
        int stripH = ClientSize.Height - data.Bottom;
        if (_showH && stripH > 0)
        {
            using var chrome = new SolidBrush(SystemColors.Control);
            g.FillRectangle(chrome, 0, data.Bottom, ClientSize.Width, stripH);
        }

        base.OnPaint(e);
    }

    /// <summary>What goes before a column's name to say it is sorted by or filtered.</summary>
    private string ViewMark(int column) =>
        string.Concat(_model.View.Sorts.Where(s => s.Column == column).Select(s => s.Descending ? "\u25BC " : "\u25B2 ")) +
        (_model.View.IsColumnFiltered(column) ? "\u25BD " : string.Empty);

    private const int ExceptionMarkSize = 8;

    private static void DrawException(Graphics g, Rectangle cell)
    {
        using var back = new SolidBrush(Theme.ExceptionBack);
        g.FillRectangle(back, cell);
        using var mark = new SolidBrush(Theme.ExceptionMark);
        const int size = ExceptionMarkSize;
        g.FillPolygon(mark, new[]
        {
            new Point(cell.Right - size, cell.Top), new Point(cell.Right, cell.Top), new Point(cell.Right, cell.Top + size)
        });
    }

    /// <summary>
    /// Draws a (possibly multi-line) cell value, one line at a time so the line pitch matches the
    /// editor exactly. The right edge is limited to the viewport so text never bleeds into the
    /// scroll-bar column; the ellipsis is only used when the whole cell width is visible.
    /// </summary>
    private void DrawCellLines(Graphics g, string text, int cellX, int cellY, int cellW, int cellH, int limitRight, Color color)
    {
        int left = cellX + CellPad;
        int right = cellX + cellW - CellPad - 1;
        bool clipped = right > limitRight;
        if (clipped) right = limitRight;
        if (right <= left) return;
        var flags = clipped ? TopClipped : TopEllipsis;

        int y = cellY + TopPad;
        int bottom = cellY + cellH;
        int start = 0;
        while (start <= text.Length)
        {
            int h = Math.Min(_lineH, bottom - y); // a line cut off by a short row is clipped, not skipped
            if (h <= 0) break;

            int nl = text.IndexOf('\n', start);
            int end = nl < 0 ? text.Length : nl;
            bool last = nl >= 0 && bottom - (y + _lineH) < _lineH / 3; // no room for the next: say that there is more
            if (end > start || last)
            {
                string line = (start == 0 && nl < 0) ? text : text.Substring(start, end - start);
                if (last) line += line.Length == 0 ? "\u2026" : " \u2026";
                TextRenderer.DrawText(g, line, Font, new Rectangle(left, y, right - left, h), color, flags);
            }

            if (nl < 0 || last) break;
            start = nl + 1;
            y += _lineH;
        }
    }

    /// <summary>Draws a number against the right edge of its cell, where digits line up. Nothing is drawn outside the data area.</summary>
    private void DrawNumber(Graphics g, string text, Rectangle cell, Rectangle data, Color color)
    {
        var place = new Rectangle(cell.X + CellPad, cell.Y + TopPad, cell.Width - 2 * CellPad - 1, Math.Min(_lineH, cell.Height - TopPad));
        if (place.Width <= 0 || place.Height <= 0) return;
        if (place.Right <= data.Right)
        {
            TextRenderer.DrawText(g, text, Font, place, color, TopEllipsis | TextFormatFlags.Right);
            return;
        }

        var before = g.Save();
        g.IntersectClip(data);
        TextRenderer.DrawText(g, text, Font, place, color, TopEllipsis | TextFormatFlags.Right | TextFormatFlags.PreserveGraphicsClipping);
        g.Restore(before);
    }

    /// <summary>Ordinary text, a formula's result, or a formula's error.</summary>
    private Color CellTextColor(int row, int col)
    {
        if (_model.IsBacklinks(col)) return Theme.LinkText;
        if (_model.IsLink(col) && _model.GetCellError(row, col) == null)
            return _model.DescribeLink(row, col).State == LinkState.Broken ? Theme.ErrorText : Theme.LinkText;
        if (!_model.IsFormula(row, col)) return ForeColor;
        if (_model.IsWaiting(row, col)) return Theme.WaitingText;
        return _model.GetCellError(row, col) != null ? Theme.ErrorText : Theme.FormulaText;
    }

    /// <summary>Where a block of cells is, cut off a little way out of sight: a whole column can be a million pixels high.</summary>
    private Rectangle BlockRect(Block block)
    {
        int left = Math.Max(_rowHeaderW + _colLeft[block.Left] - ScrollX, -10);
        int right = Math.Min(_rowHeaderW + _colLeft[block.Right + 1] - ScrollX, ClientSize.Width + 10);
        int top = Math.Max(_headerH + _rowTop[block.Top] - ScrollY, -10);
        int bottom = Math.Min(_headerH + _rowTop[block.Bottom + 1] - ScrollY, ClientSize.Height + 10);
        return Rectangle.FromLTRB(left, top, Math.Max(left, right), Math.Max(top, bottom));
    }

    private void DrawSelection(Graphics g, Rectangle cells)
    {
        if (cells.Width < 4 || cells.Height < 4) return; // scrolled out of sight
        using var border = new Pen(Focused ? AccentColor : Color.Gray, 2f);
        g.DrawRectangle(border, cells.X + 1, cells.Y + 1, cells.Width - 3, cells.Height - 3);
    }

    /// <summary>The fill handle on the selection and, while it is dragged, an outline of the cells to be filled.</summary>
    private void DrawFill(Graphics g)
    {
        if (!ShowsFillHandle) return;

        var source = Selected;
        if (_filling && PositionOf(_fillRow) is var to && to >= 0 && (to < source.Top || to > source.Bottom))
        {
            var box = BlockRect(source with { Top = Math.Min(source.Top, to), Bottom = Math.Max(source.Bottom, to) });
            using var dashed = new Pen(AccentColor, 2f) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
            if (box.Width > 3 && box.Height > 3) g.DrawRectangle(dashed, box.X + 1, box.Y + 1, box.Width - 3, box.Height - 3);
        }

        var handle = FillHandleRect();
        using var fill = new SolidBrush(Focused ? AccentColor : Color.Gray);
        using var rim = new Pen(BackColor);
        g.FillRectangle(fill, handle);
        g.DrawRectangle(rim, handle.X - 1, handle.Y - 1, handle.Width + 1, handle.Height + 1);
    }

    private static void DrawFormulaMark(Graphics g, Font font, int left, int height, int limitRight, Color color)
    {
        if (left + FormulaMarkWidth > limitRight) return; // the column is scrolled partly out of view
        TextRenderer.DrawText(g, "\u0192", font, new Rectangle(left, 0, FormulaMarkWidth, height),
                              color, MiddleClipped | TextFormatFlags.HorizontalCenter);
    }

    /// <summary>The reserved Name column has a solid header, so it can't be taken for an ordinary one.</summary>
    private static void DrawNameHeader(
        Graphics g, string text, Font font, int cellX, int cellW, int textW, int cellH, Rectangle band)
    {
        var box = Rectangle.Intersect(new Rectangle(cellX, 0, cellW - 1, cellH), band);
        if (box.Width <= 0) return;
        using (var back = new SolidBrush(Theme.NameHeaderBack)) g.FillRectangle(back, box);

        int left = cellX + CellPad;
        int right = Math.Min(cellX + textW - CellPad - 1, band.Right);
        if (right <= left) return;
        using var bold = new Font(font, FontStyle.Bold);
        TextRenderer.DrawText(g, "\u25C6 " + text, bold, new Rectangle(left, 0, right - left, cellH), Color.White, MiddleEllipsis);
    }

    private static void DrawHeaderText(Graphics g, string text, Font font, int cellX, int cellW, int cellH, int limitRight)
    {
        int left = cellX + CellPad;
        int right = cellX + cellW - CellPad - 1;
        bool clipped = right > limitRight;
        if (clipped) right = limitRight;
        if (right <= left) return;

        TextRenderer.DrawText(g, text, font, new Rectangle(left, 0, right - left, cellH),
                              HeaderTextColor, clipped ? MiddleClipped : MiddleEllipsis);
    }

    /// <summary>Draws the cell being edited: background, selection, lines of text, caret.</summary>
    private void DrawEditor(Graphics g, Rectangle cell)
    {
        var box = new Rectangle(cell.X, cell.Y, cell.Width - 1, cell.Height - 1);
        using (var back = new SolidBrush(BackColor)) g.FillRectangle(back, box);

        int innerX = box.X + CellPad;
        int innerW = Math.Max(1, box.Width - 2 * CellPad);
        int textTop = box.Y + TopPad;
        int capLines = Math.Max(1, (box.Height - TopPad) / _lineH);
        int selStart = SelStart, selEnd = SelEnd;

        string[] lines = _text.Split('\n');
        int lineStart = 0; // index in _text of the first character of the current line
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            int lineEnd = lineStart + line.Length; // index of this line's '\n' (or the end of the text)

            if (i >= _editTopLine && i < _editTopLine + capLines)
            {
                int y = textTop + (i - _editTopLine) * _lineH;

                // selection highlight for this line
                if (selEnd > lineStart && selStart <= lineEnd)
                {
                    int colFrom = Math.Max(selStart, lineStart) - lineStart;
                    int colTo = Math.Min(selEnd, lineEnd) - lineStart;
                    if (selEnd > lineEnd && i < lines.Length - 1) colTo++; // the line break itself is selected
                    int x0 = Math.Max(colFrom - _editScroll, 0) * _charW;
                    int x1 = Math.Min((colTo - _editScroll) * _charW, innerW);
                    if (x1 > x0)
                    {
                        using var sel = new SolidBrush(SelectionColor);
                        g.FillRectangle(sel, innerX + x0, y, x1 - x0, _lineH);
                    }
                }

                // text, scrolled by whole characters and clipped to the cell by the draw rectangle
                if (_editScroll < line.Length)
                    TextRenderer.DrawText(g, line.Substring(_editScroll), Font,
                        new Rectangle(innerX, y, innerW, _lineH), ForeColor, TopClipped);
            }

            lineStart = lineEnd + 1;
        }

        // caret
        if (_caretVisible && Focused && !_editingInBar)
        {
            int caretLine = LineIndexOf(_caret);
            if (caretLine >= _editTopLine && caretLine < _editTopLine + capLines)
            {
                int caretCol = _caret - LineStart(_caret);
                int x = innerX + (caretCol - _editScroll) * _charW;
                int y = textTop + (caretLine - _editTopLine) * _lineH;
                using var pen = new Pen(ForeColor);
                g.DrawLine(pen, x, y + 1, x, y + _lineH - 2);
            }
        }
    }
}
