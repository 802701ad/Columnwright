using System.Globalization;

namespace Columnwright;

// What the grid asks while a cell is entered: writing it, choosing linked rows, naming cells in a formula, and tips.
internal sealed partial class TableGridSource
{
    /// <summary>Writes a value to the model and records it for undo.</summary>
    public override void Write(int row, int column, string text)
    {
        if (_model.IsBacklinks(column) || _model.IsMutual(column))
        {
            if (!FormulaSyntax.IsFormula(text)) ApplyLinks(row, column, _model.ParseLinks(column, text));
            return;
        }
        string old = _model.GetSource(row, column);
        if (old == text) return;

        // Typed or pasted into a date column, a local date is stored as ISO.
        if (_model.Columns[column].Format is { } format)
        {
            text = format.ToStored(text, CultureInfo.CurrentCulture);
            if (old == text) return;
        }
        text = _model.ResolveLinkInput(column, text); // a name typed or pasted into a link column becomes its ID
        text = _model.NormalizeCell(row, column, text); // the column's own formula is stored as blank
        if (old == text) return;

        bool unused = _model.IsBlankRow(row);
        _model.SetCell(row, column, text);

        var changes = new List<CellEdit> { new(column, old, text) };
        if (unused && !_model.IsBlankRow(row))
            changes.AddRange(_model.ApplyDefaults(row).Select(d => new CellEdit(d.Column, string.Empty, d.Value)));
        Record(new EditStep(row, column, changes.ToArray()));
        _looseRow = row;
    }

    // ── link cells ──────────────────────────────────────────────────────

    public override bool ShowsResultOnly(int column) => _model.IsBacklinks(column);

    /// <summary>Link cells are chosen from a list; one that holds a formula is edited as text like any other.</summary>
    public override bool PicksFromList(int row, int column) =>
        row < _model.RowCount && column < _model.ColumnCount && _model.IsChips(column) &&
        !_model.IsFormula(row, column) && _model.ListedTable(column) != null;

    public override GridPickList? GetPickList(int row, int column)
    {
        var model = _model;
        if (model.ListedTable(column) is not { } table) return null;
        var choices = model.LinkChoices(column, row).Select(c => new GridChoice(c.Id, c.Name, c.Detail)).ToList();
        bool several = model.TakesSeveral(column);
        return new GridPickList(table.TableName, choices,
            model.LinkItems(row, column).Select(i => i.Id).ToList(), several,
            model.CanAddLinked(column) ? name => AddLinkedRow(model, row, column, name) : null,
            (id, wanted) =>
            {
                if (model != _model || row >= model.RowCount) return;
                var ids = several ? model.LinkItems(row, column).Select(i => i.Id).ToList() : new List<string>();
                ids.RemoveAll(i => string.Equals(i, id, StringComparison.OrdinalIgnoreCase));
                if (wanted && id.Length > 0) ids.Add(id);
                ApplyLinks(row, column, ids);
            });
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
            .Select(c => new CellChange(table, at, c, c < before.Length ? before[c] : string.Empty, table.GetSource(at, c)))
            .Where(e => e.Old != e.New).ToArray();
        Record(new EditStep(row, col, Linked: cells, AppendedTo: appended ? table : null));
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
        var done = new List<CellChange>();
        foreach (var write in _model.PlanLinks(row, col, ids))
        {
            string old = write.Table.GetSource(write.Row, write.Column);
            write.Table.SetCell(write.Row, write.Column, write.Value);
            string now = write.Table.GetSource(write.Row, write.Column);
            if (now != old) done.Add(new CellChange(write.Table, write.Row, write.Column, old, now));
        }
        if (unused && !_model.IsBlankRow(row))
            done.AddRange(_model.ApplyDefaults(row).Select(d => new CellChange(_model, row, d.Column, string.Empty, d.Value)));
        if (done.Count == 0) return;

        Record(new EditStep(row, col, Linked: done.ToArray(), Chained: chained));
        _looseRow = row;
    }

    // ── naming cells in a formula ───────────────────────────────────────

    public override bool? FindPick(string text, int start, int end) => FormulaHelp.FindPick(text, start, end);

    public override GridPick Pick(int from, int row, int column, bool columnOnly)
    {
        var pick = _model.PickFor(from, row, column, columnOnly);
        return new GridPick(pick.Text, pick.Note);
    }

    public override bool NeedsSpaceAfter(char before) => FormulaSyntax.IsIdentifierPart(before);

    // ── tips ────────────────────────────────────────────────────────────

    public override bool HasTip(int row, int column) => row < 0
        ? HasFormulaMark(column) || column == _model.NameColumn || _model.IsLink(column) || _model.IsBacklinks(column)
        : _model.IsFormula(row, column) || _model.IsException(row, column) || _model.IsLink(column) || _model.IsBacklinks(column);

    public override string? GetTip(int row, int column)
    {
        if (column >= _model.ColumnCount) return null;

        if (row < 0) // a column header
        {
            int n = _model.GetFormulaCount(column);
            if (_model.IsBacklinks(column))
            {
                var (table, listed) = _model.Columns[column].Format!.BacklinkParts;
                return $"Rows of {table} whose {listed} includes this row. Changing it changes theirs.";
            }
            if (_model.IsMutual(column))
                return "The same from both ends: adding someone here adds this row to theirs.";
            if (_model.IsLink(column))
                return $"Links to {(_model.IsMultiLink(column) ? "rows of " : "a row of ")}{_model.Columns[column].Format!.Format}, shown by Name.";
            if (column == _model.NameColumn && _model.Columns[column].Formula == null)
                return "Name (reserved): what a row of this table is called where other tables link to it.";
            if (_model.Columns[column].Formula is { } columnFormula)
            {
                int differ = _model.CountExceptions(column, null);
                return $"\u0192  Column formula:  {Shorten(columnFormula)}\n" + (differ == 0
                    ? "No cell differs from it."
                    : differ == 1 ? "1 cell differs from it." : $"{differ:N0} cells differ from it.");
            }
            if (n == 0) return null;
            return n == _model.RowCount
                ? $"\u0192  Every cell in this column is a formula ({n:N0})."
                : $"\u0192  {n:N0} of {_model.RowCount:N0} cells in this column are formulas.";
        }

        if (row >= _model.RowCount) return null;
        if (_model.IsChips(column) && !_model.IsFormula(row, column))
        {
            if (_model.IsBacklinks(column) && _model.FindBacklinks(row, column).Problem is { } lost) return lost;
            var items = _model.LinkItems(row, column);
            if (items.Count == 0) return null;
            var lines = items.Take(12).Select(i => i.Problem == null ? i.Text : "Broken link. " + i.Problem).ToList();
            if (items.Count > lines.Count) lines.Add($"and {items.Count - lines.Count:N0} more");
            if (items.Any(i => i.Row >= 0)) lines.Add("Double-click a name to go to it.");
            return string.Join("\n", lines);
        }
        string? differs = _model.IsException(row, column)
            ? $"Differs from the column formula:  {Shorten(_model.Columns[column].Formula!)}"
            : null;
        if (!_model.IsFormula(row, column)) return differs;

        string formula = Shorten(_model.GetEffectiveSource(row, column));
        string result = Shorten(_model.GetDisplay(row, column));
        string? error = _model.GetCellError(row, column);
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
