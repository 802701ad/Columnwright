namespace Columnwright;

// The tip that explains a formula cell, a link or a column header after a pause over it.
public sealed partial class GridEditor
{
    /// <summary>Follows the pointer: when it rests on a formula cell or a column of formulas, a tip appears after a short pause.</summary>
    private void UpdateHover(Point p)
    {
        int row = -1, col = -1;
        if (!_editing)
        {
            int headerCol = HitTestColumnHeader(p);
            if (headerCol >= 0)
            {
                if (_model.GetFormulaCount(headerCol) > 0 || _model.Columns[headerCol].Formula != null ||
                    headerCol == _model.NameColumn || _model.IsLink(headerCol) || _model.IsBacklinks(headerCol)) col = headerCol;
            }
            else if (HitTestCell(p, out int r, out int c) && (_model.IsFormula(r, c) || _model.IsException(r, c) || _model.IsLink(c) || _model.IsBacklinks(c)))
            {
                row = r;
                col = c;
            }
        }

        if (col < 0) { ResetHover(); return; }

        _hoverPoint = p;
        if (row == _hoverRow && col == _hoverCol) return; // still on the same thing: keep waiting, or keep showing

        ResetHover();
        _hoverRow = row;
        _hoverCol = col;
        _hoverTimer.Start();
    }

    private void ResetHover()
    {
        _hoverTimer.Stop();
        if (_hoverShown)
        {
            _hoverTip.Hide(this);
            _hoverShown = false;
        }
        _hoverRow = _hoverCol = -1;
    }

    private void OnHoverTick(object? sender, EventArgs e)
    {
        _hoverTimer.Stop();
        if (_editing || _hoverCol < 0) return;

        string? text = HoverText();
        if (text == null) return;

        _hoverTip.Show(text, this, _hoverPoint.X + 14, _hoverPoint.Y + 22);
        _hoverShown = true;
    }

    /// <summary>What to say about the cell or column under the pointer, or null if it no longer has anything to say.</summary>
    private string? HoverText()
    {
        if (_hoverCol >= _model.ColumnCount) return null;

        if (_hoverRow < 0) // a column header
        {
            int n = _model.GetFormulaCount(_hoverCol);
            if (_model.IsBacklinks(_hoverCol))
            {
                var (table, column) = _model.Columns[_hoverCol].Format!.BacklinkParts;
                return $"Rows of {table} whose {column} includes this row. Changing it changes theirs.";
            }
            if (_model.IsMutual(_hoverCol))
                return "The same from both ends: adding someone here adds this row to theirs.";
            if (_model.IsLink(_hoverCol))
                return $"Links to {(_model.IsMultiLink(_hoverCol) ? "rows of " : "a row of ")}{_model.Columns[_hoverCol].Format!.Format}, shown by Name.";
            if (_hoverCol == _model.NameColumn && _model.Columns[_hoverCol].Formula == null)
                return "Name (reserved): what a row of this table is called where other tables link to it.";
            if (_model.Columns[_hoverCol].Formula is { } columnFormula)
            {
                int differ = _model.CountExceptions(_hoverCol, null);
                return $"\u0192  Column formula:  {Shorten(columnFormula)}\n" + (differ == 0
                    ? "No cell differs from it."
                    : differ == 1 ? "1 cell differs from it." : $"{differ:N0} cells differ from it.");
            }
            if (n == 0) return null;
            return n == _model.RowCount
                ? $"\u0192  Every cell in this column is a formula ({n:N0})."
                : $"\u0192  {n:N0} of {_model.RowCount:N0} cells in this column are formulas.";
        }

        if (_hoverRow >= _model.RowCount) return null;
        if (_model.IsChips(_hoverCol) && !_model.IsFormula(_hoverRow, _hoverCol))
        {
            if (_model.IsBacklinks(_hoverCol) && _model.FindBacklinks(_hoverRow, _hoverCol).Problem is { } lost) return lost;
            var items = _model.LinkItems(_hoverRow, _hoverCol);
            if (items.Count == 0) return null;
            var lines = items.Take(12).Select(i => i.Problem == null ? i.Text : "Broken link. " + i.Problem).ToList();
            if (items.Count > lines.Count) lines.Add($"and {items.Count - lines.Count:N0} more");
            if (items.Any(i => i.Row >= 0)) lines.Add("Double-click a name to go to it.");
            return string.Join("\n", lines);
        }
        string? differs = _model.IsException(_hoverRow, _hoverCol)
            ? $"Differs from the column formula:  {Shorten(_model.Columns[_hoverCol].Formula!)}"
            : null;
        if (!_model.IsFormula(_hoverRow, _hoverCol)) return differs;

        string formula = Shorten(_model.GetEffectiveSource(_hoverRow, _hoverCol));
        string result = Shorten(_model.GetDisplay(_hoverRow, _hoverCol));
        string? error = _model.GetCellError(_hoverRow, _hoverCol);
        string tip = error == null
            ? $"Formula:  {formula}\nResult:    {result}"
            : $"Formula:  {formula}\n{result}  {error}";
        return differs == null ? tip : $"{tip}\n{differs}";
    }

    /// <summary>Keeps a tip to a sensible size: a few lines, a few hundred characters.</summary>
    private static string Shorten(string text)
    {
        const int maxLines = 6, maxChars = 400;
        string[] lines = text.Split('\n');
        if (lines.Length > maxLines) text = string.Join("\n", lines.Take(maxLines)) + "\n...";
        return text.Length > maxChars ? text.Substring(0, maxChars) + "..." : text;
    }
}
