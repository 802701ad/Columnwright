namespace Columnwright;

// Cells chosen from a list, such as links to rows: the list, and drawing what is chosen as chips.
public partial class GridEditor
{
    private bool PicksFromList => _source.PicksFromList(_curRow, _curCol);

    private void OpenPicker(string typed)
    {
        int row = _curRow, col = _curCol;
        EnsureCellVisible(row, col);
        if (_source.GetPickList(row, col) is not { } list) return;
        var cell = CellRect(row, col);
        var picker = new LinkPicker(list.Title, list.Choices, list.Chosen, list.Several, list.Add, typed, cell.Width);
        picker.Chosen += list.Choose;
        picker.MoveOn += () => SelectCell(row, col + 1);
        picker.Closed += (_, _) => BeginInvoke(() =>
        {
            picker.Dispose();
            Focus();
        });
        picker.Show(this, new Point(cell.Left, cell.Bottom));
    }

    /// <summary>Raised to show a row of a table that a chip names.</summary>
    public event Action<string, int>? GoToRequested;

    /// <summary>Goes where a chip leads.</summary>
    public void Follow(GridChip chip)
    {
        if (chip.Table != null && chip.Row >= 0) GoToRequested?.Invoke(chip.Table, chip.Row);
    }
    // ── chips ───────────────────────────────────────────────────────────

    private const int ChipPad = 4, ChipGap = 3;

    /// <summary>Where the chips of a link cell go, on one line, and how many did not fit.</summary>
    private List<(Rectangle Box, GridChip Item)> LayOutChips(IReadOnlyList<GridChip> items, Rectangle cell, out int hidden)
    {
        var chips = new List<(Rectangle, GridChip)>();
        int x = cell.X + 3, right = cell.Right - 3;
        for (int i = 0; i < items.Count; i++)
        {
            int width = items[i].Text.Length * _charW + 2 * ChipPad;
            // Room is kept to say how many more there are.
            int reserve = i < items.Count - 1 ? 4 * _charW : 0;
            if (x + width > right - reserve)
            {
                if (i > 0) break;
                width = Math.Max(0, right - reserve - x);
            }
            chips.Add((new Rectangle(x, cell.Y + 2, width, Math.Min(_lineH, cell.Height - 3)), items[i]));
            x += width + ChipGap;
        }
        hidden = items.Count - chips.Count;
        return chips;
    }

    private void DrawChips(Graphics g, IReadOnlyList<GridChip> items, Rectangle cell, int limitRight)
    {
        var chips = LayOutChips(items, cell, out int hidden);
        using var back = new SolidBrush(_style.ChipBack);
        using var brokenBack = new SolidBrush(_style.BrokenLinkBack);
        foreach (var (box, item) in chips)
        {
            int width = Math.Min(box.Width, limitRight - box.X);
            if (width <= 0) return;
            bool broken = item.Broken;
            g.FillRectangle(broken ? brokenBack : back, box.X, box.Y, width, box.Height);
            TextRenderer.DrawText(g, item.Text, Font,
                new Rectangle(box.X + ChipPad, box.Y, Math.Max(0, width - 2 * ChipPad), box.Height),
                broken ? _style.ErrorText : _style.LinkText, TopEllipsis);
        }
        if (hidden == 0 || chips.Count == 0) return;
        int x = chips[^1].Box.Right + ChipGap;
        if (x + 2 * _charW < limitRight)
            TextRenderer.DrawText(g, "+" + hidden, Font, new Rectangle(x, cell.Y + 2, limitRight - x, _lineH),
                _style.LinkText, TopClipped);
    }

    /// <summary>The chip under a point of the given cell, if any.</summary>
    private GridChip? ChipAt(int row, int col, Point point)
    {
        if (_source.GetChips(row, col) is not { } items) return null;
        foreach (var (box, item) in LayOutChips(items, CellRect(row, col), out _))
            if (box.Contains(point)) return item;
        return null;
    }
}
