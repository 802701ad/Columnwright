namespace Columnwright;

// Link cells: choosing the rows they list, and drawing those as chips.
public sealed partial class GridEditor
{
    /// <summary>Link cells are chosen from a list; one that holds a formula is edited as text like any other.</summary>
    private bool PicksLink =>
        _curRow < _model.RowCount && _curCol < _model.ColumnCount && _model.IsChips(_curCol) &&
        !_model.IsFormula(_curRow, _curCol) && _model.ListedTable(_curCol) != null;

    private void OpenPicker(string typed)
    {
        var model = _model;
        int row = _curRow, col = _curCol;
        EnsureCellVisible(row, col);
        var choices = model.LinkChoices(col, row);
        var cell = CellRect(row, col);
        bool several = model.TakesSeveral(col);
        var picker = new LinkPicker(model.ListedTable(col)!.TableName, choices,
            model.LinkItems(row, col).Select(i => i.Id), several,
            model.CanAddLinked(col) ? name => AddLinkedRow(model, row, col, name) : null,
            typed, cell.Width);
        picker.Chosen += (id, wanted) =>
        {
            if (model != _model || row >= model.RowCount) return;
            var ids = several ? model.LinkItems(row, col).Select(i => i.Id).ToList() : new List<string>();
            ids.RemoveAll(i => string.Equals(i, id, StringComparison.OrdinalIgnoreCase));
            if (wanted && id.Length > 0) ids.Add(id);
            ApplyLinks(row, col, ids);
        };
        picker.MoveOn += () => SelectCell(row, col + 1);
        picker.Closed += (_, _) => BeginInvoke(() =>
        {
            picker.Dispose();
            Focus();
        });
        picker.Show(this, new Point(cell.Left, cell.Bottom));
    }

    /// <summary>
    /// Adds a row to the table that a link cell chooses from. The link to it is made next, and undone together with it.
    /// </summary>
    private string? AddLinkedRow(GridModel model, int row, int col, string name)
    {
        if (model != _model || model.ListedTable(col) is not { } table) return null;
        int at = table.UsedRowCount;
        bool appended = at == table.RowCount;
        var before = appended ? Array.Empty<string>()
            : Enumerable.Range(0, table.ColumnCount).Select(c => table.GetSource(at, c)).ToArray();
        if (model.AddLinkedRow(col, name) is not { } id) return null;

        var cells = Enumerable.Range(0, table.ColumnCount)
            .Select(c => new RemoteEdit(table, at, c, c < before.Length ? before[c] : string.Empty, table.GetSource(at, c)))
            .Where(e => e.Old != e.New).ToArray();
        Record(new Step(row, col, Array.Empty<CellEdit>(), null, Remote: cells, AppendedTo: appended ? table : null));
        _linkedRowAdded = true;
        return id;
    }

    private bool _linkedRowAdded; // the last step added a row that is about to be linked to

    /// <summary>Makes a link cell list these rows, as one undoable step even where that changes other rows.</summary>
    private void ApplyLinks(int row, int col, IReadOnlyList<string> ids)
    {
        bool chained = _linkedRowAdded;
        _linkedRowAdded = false;
        bool unused = _model.IsBlankRow(row);
        var done = new List<RemoteEdit>();
        foreach (var write in _model.PlanLinks(row, col, ids))
        {
            string old = write.Table.GetSource(write.Row, write.Column);
            write.Table.SetCell(write.Row, write.Column, write.Value);
            string now = write.Table.GetSource(write.Row, write.Column);
            if (now != old) done.Add(new RemoteEdit(write.Table, write.Row, write.Column, old, now));
        }
        if (unused && !_model.IsBlankRow(row))
            done.AddRange(_model.ApplyDefaults(row).Select(d => new RemoteEdit(_model, row, d.Column, string.Empty, d.Value)));
        if (done.Count == 0) return;

        Record(new Step(row, col, Array.Empty<CellEdit>(), null, Remote: done.ToArray(), Chained: chained));
        _looseRow = row;
        Invalidate();
    }

    /// <summary>Raised to show a row of another table (or this one).</summary>
    public event Action<string, int>? GoToRequested;

    /// <summary>Goes to a row that a link cell lists.</summary>
    internal void Follow(LinkItem item)
    {
        if (item.Table is { } table && item.Row >= 0) GoToRequested?.Invoke(table.TableName, item.Row);
    }

    // ── chips ───────────────────────────────────────────────────────────

    private const int ChipPad = 4, ChipGap = 3;

    /// <summary>Where the chips of a link cell go, on one line, and how many did not fit.</summary>
    private List<(Rectangle Box, LinkItem Item)> LayOutChips(List<LinkItem> items, Rectangle cell, out int hidden)
    {
        var chips = new List<(Rectangle, LinkItem)>();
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

    private void DrawChips(Graphics g, List<LinkItem> items, Rectangle cell, int limitRight)
    {
        var chips = LayOutChips(items, cell, out int hidden);
        using var back = new SolidBrush(Theme.ChipBack);
        using var brokenBack = new SolidBrush(Theme.BrokenLinkBack);
        foreach (var (box, item) in chips)
        {
            int width = Math.Min(box.Width, limitRight - box.X);
            if (width <= 0) return;
            bool broken = item.Problem != null;
            g.FillRectangle(broken ? brokenBack : back, box.X, box.Y, width, box.Height);
            TextRenderer.DrawText(g, item.Text, Font,
                new Rectangle(box.X + ChipPad, box.Y, Math.Max(0, width - 2 * ChipPad), box.Height),
                broken ? Theme.ErrorText : Theme.LinkText, TopEllipsis);
        }
        if (hidden == 0 || chips.Count == 0) return;
        int x = chips[^1].Box.Right + ChipGap;
        if (x + 2 * _charW < limitRight)
            TextRenderer.DrawText(g, "+" + hidden, Font, new Rectangle(x, cell.Y + 2, limitRight - x, _lineH),
                Theme.LinkText, TopClipped);
    }

    /// <summary>The chip under a point of the given cell, if any.</summary>
    private LinkItem? ChipAt(int row, int col, Point point)
    {
        if (!_model.IsChips(col)) return null;
        foreach (var (box, item) in LayOutChips(_model.LinkItems(row, col), CellRect(row, col), out _))
            if (box.Contains(point)) return item;
        return null;
    }
}
