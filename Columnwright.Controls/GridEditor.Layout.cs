namespace Columnwright;

// Where the rows and columns are, the scroll bars, and what is under a point.
public partial class GridEditor
{
    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        UpdateFontMetrics();
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateScrollBars();
        Invalidate();
    }

    private void UpdateFontMetrics()
    {
        _headerFont?.Dispose();
        _headerFont = new Font(Font, FontStyle.Bold);

        // GDI advances are whole pixels for a fixed-pitch font, so measuring 10 glyphs is exact.
        const TextFormatFlags measure =
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        Size size = TextRenderer.MeasureText("MMMMMMMMMM", Font,
                        new Size(int.MaxValue, int.MaxValue), measure);

        _charW = Math.Max(1, size.Width / 10);
        _lineH = Math.Max(Font.Height, size.Height);
        _rowH = _lineH + 2 * TopPad;
        _headerH = _rowH;

        RecalcAll();
    }

    private void RecalcAll()
    {
        RecalcColumns();
        _rowCount = 0;
        RecalcRows(0);
        UpdateScrollBars();
    }

    private void RecalcColumns()
    {
        int n = _source.ColumnCount;
        if (_colLeft.Length != n + 1) _colLeft = new int[n + 1];

        int x = 0;
        for (int c = 0; c < n; c++)
        {
            _colLeft[c] = x;
            x += ColumnWidthPx(_source.GetColumnWidth(c));
        }
        _colLeft[n] = x;
        _contentW = x;
    }

    // The source counts in characters and lines. Only here do they become pixels, and back while a border is dragged.
    private int ColumnWidthPx(int characters) => characters * _charW + 2 * CellPad + 1;
    private int CharactersIn(int width) => Math.Max(1, (int)Math.Round((width - 2 * CellPad - 1) / (double)_charW));
    private int RowHeightPxOf(int lines) => lines * _lineH + 2 * TopPad;
    private int LinesIn(int height) => Math.Max(1, (int)Math.Round((height - 2 * TopPad) / (double)_lineH));

    /// <summary>Recomputes row positions from <paramref name="fromRow"/> to the end.</summary>
    private void RecalcRows(int fromRow)
    {
        int n = _source.ShownCount;
        if (_rowTop.Length < n + 1)
            Array.Resize(ref _rowTop, Math.Max(n + 1, _rowTop.Length * 2));

        for (int r = Math.Min(fromRow, _rowCount); r < n; r++)
            _rowTop[r + 1] = _rowTop[r] + RowHeightPx(RowShownAt(r));

        _rowCount = n;
        _contentH = _rowTop[n];
    }

    /// <summary>How far a row grows by itself, so that one long text doesn't push the rows around it out of sight.</summary>
    private const int MaxAutoLines = 12;

    /// <summary>Height in pixels a row should have right now.</summary>
    private int RowHeightPx(int row)
    {
        int fixedLines = _source.GetRowHeight(row);
        if (fixedLines > 0) return RowHeightPxOf(fixedLines);

        int lines = _source.GetRowLines(row);
        if (_editing && row == _curRow)
            lines = Math.Max(_editOtherLines, _edit.LineCount); // grows and shrinks while typing

        return RowHeightPxOf(Math.Min(lines, MaxAutoLines));
    }

    /// <summary>Re-lays out the rows from this one down if its height no longer matches.</summary>
    private void RefreshRowHeight(int row)
    {
        int position = PositionOf(row);
        if (position < 0 || position >= _rowCount) return;
        if (_rowTop[position + 1] - _rowTop[position] == RowHeightPx(row)) return;

        RecalcRows(position);
        UpdateScrollBars();
        Invalidate();
    }

    /// <summary>Decides which scroll bars are needed and sets their ranges and positions.</summary>
    private void UpdateScrollBars()
    {
        _rowHeaderW = Math.Max(2, _source.RowCount.ToString().Length) * _charW + 2 * CellPad;

        int barW = SystemInformation.VerticalScrollBarWidth;
        int barH = SystemInformation.HorizontalScrollBarHeight;
        int availW = ClientSize.Width - _rowHeaderW;
        int availH = ClientSize.Height - _headerH;

        // Each scroll bar eats space the other one may need, so iterate until stable.
        bool needV = false, needH = false;
        for (int pass = 0; pass < 2; pass++)
        {
            needV = _contentH > availH - (needH ? barH : 0);
            needH = _contentW > availW - (needV ? barW : 0);
        }
        _showV = needV;
        _showH = needH;
        _viewW = Math.Max(0, availW - (needV ? barW : 0));
        _viewH = Math.Max(0, availH - (needH ? barH : 0));

        ConfigureBar(_vBar, needV,
            new Rectangle(ClientSize.Width - barW, _headerH, barW, _viewH),
            _contentH, _viewH, _rowH);
        ConfigureBar(_hBar, needH,
            new Rectangle(_rowHeaderW, ClientSize.Height - barH, _viewW, barH),
            _contentW, _viewW, _charW * 4);
    }

    // For a WinForms ScrollBar the largest reachable Value is Maximum - LargeChange + 1,
    // so Maximum = content - 1 and LargeChange = viewport gives Value in [0, content - viewport].
    private static void ConfigureBar(ScrollBar bar, bool show, Rectangle bounds, int content, int view, int smallChange)
    {
        if (!show)
        {
            bar.Visible = false;
            bar.Value = 0;
            return;
        }

        bar.SetBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        bar.Minimum = 0;
        bar.Maximum = Math.Max(0, content - 1);
        bar.LargeChange = Math.Max(1, view);
        bar.SmallChange = Math.Max(1, smallChange);
        bar.Visible = true;
        SetScroll(bar, true, bar.Value); // re-clamp
    }

    private static void SetScroll(ScrollBar bar, bool active, int value)
    {
        if (!active) return;
        int max = Math.Max(0, bar.Maximum - bar.LargeChange + 1);
        bar.Value = Math.Clamp(value, 0, max);
    }

    private int ScrollX => _showH ? _hBar.Value : 0;
    private int ScrollY => _showV ? _vBar.Value : 0;

    private void ScrollBy(int dx, int dy)
    {
        if (dx != 0) SetScroll(_hBar, _showH, _hBar.Value + dx);
        if (dy != 0) SetScroll(_vBar, _showV, _vBar.Value + dy);
    }

    private void EnsureCellVisible(int row, int col, bool sideways = true, bool upright = true)
    {
        int position = PositionOf(row);
        if (_viewW <= 0 || _viewH <= 0 || col + 1 >= _colLeft.Length || position < 0 || position >= _rowCount) return;

        int left = _colLeft[col], right = _colLeft[col + 1];
        int sx = ScrollX;
        if (right > sx + _viewW) sx = right - _viewW;
        if (left < sx) sx = left; // if the column is wider than the view, show its left edge
        if (sideways) SetScroll(_hBar, _showH, sx);
        if (!upright) return;

        int top = _rowTop[position], bottom = _rowTop[position + 1];
        int sy = ScrollY;
        if (bottom > sy + _viewH) sy = bottom - _viewH;
        if (top < sy) sy = top; // if the row is taller than the view, show its top edge
        SetScroll(_vBar, _showV, sy);
    }

    /// <summary>Index of the interval [edges[i], edges[i+1]) containing value, or -1.</summary>
    private static int FindEdge(int[] edges, int count, int value)
    {
        if (count <= 0 || value < 0 || value >= edges[count]) return -1;
        int lo = 0, hi = count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (edges[mid] <= value) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    private int ColumnAt(int x) => FindEdge(_colLeft, _colLeft.Length - 1, x);
    private int RowAt(int y) => FindEdge(_rowTop, _rowCount, y);

    private int HitTestColumnHeader(Point p)
    {
        if (p.Y < 0 || p.Y >= _headerH || p.X < _rowHeaderW || p.X >= _rowHeaderW + _viewW)
            return -1;
        return ColumnAt(p.X - _rowHeaderW + ScrollX);
    }

    /// <summary>The row whose number is at the point, or -1.</summary>
    private int HitTestRowHeader(Point p)
    {
        if (p.X < 0 || p.X >= _rowHeaderW || p.Y < _headerH || p.Y >= _headerH + _viewH)
            return -1;
        int position = RowAt(p.Y - _headerH + ScrollY);
        return position < 0 ? -1 : RowShownAt(position);
    }

    private bool HitTestCell(Point p, out int row, out int col)
    {
        row = col = -1;
        if (p.X < _rowHeaderW || p.Y < _headerH ||
            p.X >= _rowHeaderW + _viewW || p.Y >= _headerH + _viewH)
            return false;

        int c = ColumnAt(p.X - _rowHeaderW + ScrollX);
        int r = RowAt(p.Y - _headerH + ScrollY);
        if (c < 0 || r < 0) return false;

        row = RowShownAt(r);
        col = c;
        return true;
    }

    /// <summary>
    /// Is the point on a column border (in the column-header strip) or a row border
    /// (in the row-number strip)? Returns the index of the column / row that the border resizes.
    /// </summary>
    private bool HitTestBorder(Point p, out bool isColumn, out int index)
    {
        isColumn = false;
        index = -1;

        if (p.Y >= 0 && p.Y < _headerH && p.X >= _rowHeaderW && p.X < _rowHeaderW + _viewW)
        {
            int cx = p.X - _rowHeaderW + ScrollX;
            int c = ColumnAt(cx);
            if (c < 0) return false;

            if (_colLeft[c + 1] - cx <= BorderGrab) { isColumn = true; index = c; return true; }
            if (c > 0 && cx - _colLeft[c] <= BorderGrab) { isColumn = true; index = c - 1; return true; }
            return false;
        }

        if (p.X >= 0 && p.X < _rowHeaderW && p.Y >= _headerH && p.Y < _headerH + _viewH)
        {
            int cy = p.Y - _headerH + ScrollY;
            int r = RowAt(cy);
            if (r < 0) return false;

            if (_rowTop[r + 1] - cy <= BorderGrab) { index = RowShownAt(r); return true; }
            if (r > 0 && cy - _rowTop[r] <= BorderGrab) { index = RowShownAt(r - 1); return true; }
        }
        return false;
    }

    /// <summary>Cell rectangle in client coordinates (includes the grid-line pixel).</summary>
    private Rectangle CellRect(int row, int col)
    {
        int position = PositionOf(row);
        return new(_rowHeaderW + _colLeft[col] - ScrollX,
            _headerH + _rowTop[position] - ScrollY,
            _colLeft[col + 1] - _colLeft[col],
            _rowTop[position + 1] - _rowTop[position]);
    }
}
