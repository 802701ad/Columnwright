namespace Columnwright;

/// <summary>
/// The line above the column headers with the current cell's column and what the cell holds: its formula rather than the
/// result, or the text as typed. It is a second view of the grid's own editing, not an editor: a click puts the caret here,
/// and the keyboard stays with the grid, so that every key, and picking cells for a formula, works as in the cell.
/// </summary>
internal sealed class FormulaBar : Control
{
    private const int ExpandedRows = 5;
    private const TextFormatFlags LabelFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                                               TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
    private const TextFormatFlags TextFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                                              TextFormatFlags.Left | TextFormatFlags.Top;

    private static readonly Color Quiet = Color.FromArgb(104, 109, 114);

    private readonly GridEditor _grid;
    private readonly LinkLabel _link = new()
    {
        AutoSize = true, TabStop = false, UseMnemonic = false, Visible = false, LinkColor = Quiet, VisitedLinkColor = Quiet,
        ActiveLinkColor = Theme.Accent, LinkBehavior = LinkBehavior.AlwaysUnderline, BackColor = Color.White
    };
    private readonly ToolTip _toolTip = new();

    private string _name = string.Empty, _text = string.Empty;
    private bool _isFormula, _expanded, _overArrow, _selecting;
    private List<TextWrap.Line> _lines = TextWrap.Wrap(string.Empty, 1);
    private (int Row, int Column) _cell;
    private int _top;           // the first line in sight
    private int _caretSeen;     // where the caret was when the lines last followed it
    private int _steppedTo = -1, _wantedColumn; // for going up and down through short lines
    private Rectangle _textBox, _arrow;

    public FormulaBar(GridEditor grid)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        _grid = grid;
        Font = new Font("Segoe UI", 9f);
        BackColor = Color.White;
        AccessibleName = "Formula bar";
        AccessibleRole = AccessibleRole.Text;
        Visible = false;
        Controls.Add(_link);

        _link.MouseEnter += (_, _) => _link.LinkColor = Theme.Accent;
        _link.MouseLeave += (_, _) => _link.LinkColor = Quiet;
        _link.LinkClicked += (_, _) => ColumnFormulaClicked?.Invoke();
        _grid.CaretBlinked += () =>
        {
            if (_grid.EditingInBar) Invalidate(_textBox);
        };
        _grid.StepInBar = StepLine;
        FitHeight();
    }

    /// <summary>The link about the column's formula was clicked.</summary>
    public event Action? ColumnFormulaClicked;

    /// <summary>Several lines tall, for long formulas.</summary>
    public bool IsExpanded => _expanded;

    public void ToggleExpanded()
    {
        _expanded = !_expanded;
        FitHeight();
        _caretSeen = -1;
        Follow();
        _toolTip.SetToolTip(this, null);
        Invalidate();
    }

    private int Rows => _expanded ? ExpandedRows : 1;
    private int Scaled(int pixels) => pixels * DeviceDpi / 96;
    private void FitHeight() => Height = Rows * _grid.LineHeight + Scaled(9);

    /// <summary>Shows what the grid's current cell holds, or what is being typed into it.</summary>
    /// <param name="link">What the link about the column's formula says; blank for none.</param>
    public void ShowCell(string link)
    {
        var model = _grid.Model;
        bool any = model.RowCount > 0 && _grid.CurrentColumn < model.ColumnCount;
        var cell = (_grid.CurrentRow, _grid.CurrentColumn);
        string name = _grid.CurrentColumn < model.ColumnCount ? model.Columns[_grid.CurrentColumn].Header : string.Empty;
        string text = any ? _grid.TextInBar : string.Empty;
        bool formula = any && FormulaSyntax.IsFormula(text);

        if (cell != _cell) _top = 0;
        bool relink = _link.Text != link;
        if (relink)
        {
            _link.Text = link;
            _link.Visible = link.Length > 0;
            PerformLayout();
        }
        if (relink || text != _text || name != _name || formula != _isFormula || cell != _cell || _grid.IsEditing || _caretSeen >= 0)
            Invalidate();
        bool rewrap = text != _text;
        (_cell, _name, _text, _isFormula) = (cell, name, text, formula);
        AccessibleDescription = $"{name}: {text}";
        if (rewrap) Wrap();
        Follow();
    }

    private void Wrap()
    {
        // One column is left for the caret at the end of a full line.
        _lines = TextWrap.Wrap(_text, _textBox.Width / Math.Max(1, _grid.CharWidth) - 1);
        _top = Math.Clamp(_top, 0, Math.Max(0, _lines.Count - Rows));
    }

    /// <summary>Scrolls to the caret if it has moved, or back to the start once nothing is being edited.</summary>
    private void Follow()
    {
        if (!_grid.IsEditing)
        {
            if (_caretSeen >= 0) _top = 0;
            _caretSeen = -1;
        }
        else if (_grid.EditCaret != _caretSeen)
        {
            _caretSeen = _grid.EditCaret;
            int line = TextWrap.LineOf(_lines, _caretSeen);
            _top = Math.Clamp(_top, Math.Max(0, line - Rows + 1), line);
        }
    }

    /// <summary>Where the caret goes a line up or down; it stays in the first or last one.</summary>
    private int StepLine(int by)
    {
        int caret = _grid.EditCaret, line = TextWrap.LineOf(_lines, caret);
        if (caret != _steppedTo) _wantedColumn = caret - _lines[line].Start;
        if (line + by < 0 || line + by >= _lines.Count) return caret;
        return _steppedTo = TextWrap.IndexAt(_lines, line + by, _wantedColumn);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int gap = Scaled(8), side = _grid.LineHeight;
        int left = Scaled(118);
        _arrow = new Rectangle(ClientSize.Width - side - Scaled(4), Scaled(4), side, side);
        int right = _arrow.Left - gap;
        if (_link.Text.Length > 0)
        {
            int width = _link.PreferredSize.Width;
            bool fits = right - width - gap - left >= Scaled(150); // the text comes first
            _link.Visible = fits;
            _link.Location = new Point(right - width, Scaled(4) + (side - _link.PreferredSize.Height) / 2);
            if (fits) right -= width + gap;
        }
        _textBox = new Rectangle(left, Scaled(4), Math.Max(1, right - left), Rows * _grid.LineHeight);
        Wrap();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        int lineH = _grid.LineHeight, charW = _grid.CharWidth;
        using var border = new Pen(Theme.Border);
        int divider = _textBox.Left - Scaled(8);
        using (var back = new SolidBrush(Theme.ChromeBack)) g.FillRectangle(back, 0, 0, divider, Height);
        g.DrawLine(border, divider, 0, divider, Height);
        g.DrawLine(border, 0, 0, Width, 0);
        g.DrawLine(border, 0, Height - 1, Width, Height - 1);
        TextRenderer.DrawText(g, _name, Font, new Rectangle(Scaled(10), _textBox.Top, divider - Scaled(14), lineH), Theme.MutedText, LabelFlags);

        bool editing = _grid.IsEditing;
        var (from, to) = editing ? _grid.EditSelection : (0, 0);
        var color = _isFormula && !editing ? Theme.FormulaText : Theme.Text;
        for (int i = _top; i < Math.Min(_lines.Count, _top + Rows); i++)
        {
            var line = _lines[i];
            int y = _textBox.Top + (i - _top) * lineH;
            int selectedFrom = Math.Max(from, line.Start), selectedTo = Math.Min(to, line.End);
            if (selectedTo > selectedFrom)
                using (var selected = new SolidBrush(GridEditor.SelectionColor))
                    g.FillRectangle(selected, _textBox.Left + (selectedFrom - line.Start) * charW, y, (selectedTo - selectedFrom) * charW, lineH);

            string shown = _text.Substring(line.Start, line.Length).Replace('\t', ' ');
            bool more = !editing && i == _top + Rows - 1 && i < _lines.Count - 1;
            if (more) shown = shown.TrimEnd() + "\u2026";
            TextRenderer.DrawText(g, shown, _grid.Font, new Rectangle(_textBox.Left, y, _textBox.Width + charW, lineH), color, TextFlags);
        }

        if (editing && _grid.EditingInBar && _grid.CaretShows)
        {
            int line = TextWrap.LineOf(_lines, _grid.EditCaret);
            if (line >= _top && line < _top + Rows)
            {
                int x = _textBox.Left + (_grid.EditCaret - _lines[line].Start) * charW, y = _textBox.Top + (line - _top) * lineH;
                using var caret = new Pen(Theme.Text);
                g.DrawLine(caret, x, y + 1, x, y + lineH - 2);
            }
        }

        if (_overArrow)
            using (var hover = new SolidBrush(Theme.ChromeBack)) g.FillRectangle(hover, _arrow);
        TextRenderer.DrawText(g, _expanded ? "\u25B4" : "\u25BE", Font, _arrow, _overArrow ? Theme.Text : Quiet,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private int IndexFrom(Point p)
    {
        int line = _top + (int)Math.Floor((p.Y - _textBox.Top) / (double)_grid.LineHeight);
        // Dragging above or below brings the next line in, and no more.
        line = Math.Clamp(line, _top - 1, _top + Rows);
        return TextWrap.IndexAt(_lines, line, (int)Math.Floor((p.X - _textBox.Left) / (double)_grid.CharWidth + 0.5));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (_arrow.Contains(e.Location))
        {
            ToggleExpanded();
            return;
        }
        if (e.X < _textBox.Left) return;

        int index = IndexFrom(e.Location); // before editing starts, which may scroll to the end
        if (!_grid.EditInBar()) return;
        if (e.Clicks == 2) _grid.SelectWord(index);
        else
        {
            _grid.PlaceCaret(index, (ModifierKeys & Keys.Shift) == Keys.Shift);
            _selecting = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_selecting && _grid.IsEditing && e.Button == MouseButtons.Left)
        {
            _grid.PlaceCaret(IndexFrom(e.Location), extend: true);
            return;
        }
        bool over = _arrow.Contains(e.Location);
        Cursor = !over && e.X >= _textBox.Left ? Cursors.IBeam : Cursors.Default;
        if (over == _overArrow) return;
        _overArrow = over;
        _toolTip.SetToolTip(this, over ? (_expanded ? "One line" : "More lines") + " (Ctrl+Shift+U)" : null);
        Invalidate(_arrow);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _selecting = false;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_overArrow) return;
        _overArrow = false;
        Invalidate(_arrow);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int top = Math.Clamp(_top - Math.Sign(e.Delta), 0, Math.Max(0, _lines.Count - Rows));
        if (top == _top) return;
        _top = top;
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _toolTip.Dispose();
            Font.Dispose();
        }
        base.Dispose(disposing);
    }
}