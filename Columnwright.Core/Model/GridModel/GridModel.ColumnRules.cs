using System.Globalization;

namespace Columnwright;

// Column formulas and default values.
//
// A column formula is not copied into the cells: a cell stored as blank follows it, so changing the formula changes every
// such cell. A cell that holds text of its own is an exception. A row with nothing in it (apart from its ID) follows
// nothing, so the unused rows of a sheet stay empty.
//
// A default value is the opposite: it is worked out once, when a blank row first gets something typed into it, and is then
// an ordinary cell.
public sealed partial class GridModel
{
    /// <summary>What the cell calculates from: its own source, or the column's formula for a blank cell that follows it.</summary>
    public string GetEffectiveSource(int row, int column)
    {
        string source = _rows[row][column];
        if (source.Length > 0) return source;
        return _columns[column].Formula is { } formula && HasData(row) ? formula : source;
    }

    /// <summary>True when the cell shows its column's formula because it has nothing of its own.</summary>
    public bool FollowsColumnFormula(int row, int column) =>
        _rows[row][column].Length == 0 && _columns[column].Formula != null && HasData(row);

    /// <summary>True when the column has a formula and this cell holds something else instead.</summary>
    public bool IsException(int row, int column) =>
        _columns[column].Formula != null && _rows[row][column].Length > 0;

    /// <summary>A column formula as stored: with its leading '=', or null when there is none.</summary>
    internal static string? NormalizeColumnFormula(string? formula)
    {
        if (string.IsNullOrWhiteSpace(formula)) return null;
        formula = TextLines.NormalizeNewlines(formula.Trim());
        return FormulaSyntax.IsFormula(formula) ? formula : "=" + formula.TrimStart('=');
    }

    /// <summary>Why the text can't be used as a column formula, or null if it can.</summary>
    internal string? CheckColumnFormula(string formula)
    {
        if (NormalizeColumnFormula(formula) is not { } source) return "Enter a formula.";
        var parsed = _engine.GetFormula(source);
        return parsed.Root == null ? parsed.Error ?? "The formula is not valid" : null;
    }

    /// <summary>How many cells hold something other than <paramref name="formula"/>, and so would not follow it.</summary>
    internal int CountExceptions(int column, string? formula)
    {
        formula = NormalizeColumnFormula(formula);
        int count = 0;
        for (int r = 0; r < _rows.Count; r++)
        {
            string source = _rows[r][column];
            if (source.Length > 0 && source != formula) count++;
        }
        return count;
    }

    /// <summary>The formula most cells of the column already hold, if at least two do; a starting point for its formula.</summary>
    internal string? CommonFormula(int column) =>
        _rows.Select(cells => cells[column])
            .Where(FormulaSyntax.IsFormula)
            .GroupBy(source => source, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .OrderByDescending(group => group.Count())
            .Select(group => group.Key)
            .FirstOrDefault();

    /// <summary>
    /// Sets the column's formula and default value (either may be null). Cells that hold the new formula are blanked so
    /// that they follow it; other cells are kept as exceptions unless <paramref name="keepExceptions"/> is false. When the
    /// formula is removed, <paramref name="writeIntoFollowers"/> puts it into the cells that were following it.
    /// </summary>
    public void SetColumnRules(int column, string? formula, string? defaultValue,
        bool keepExceptions = true, bool writeIntoFollowers = true)
    {
        formula = NormalizeColumnFormula(formula);
        defaultValue = string.IsNullOrEmpty(defaultValue) ? null : TextLines.NormalizeNewlines(defaultValue);
        if (formula != null) defaultValue = null; // a blank cell follows the formula, so there is nothing to default
        if (column == IdColumn && (formula != null || (defaultValue != null && !FormulaSyntax.IsFormula(defaultValue))))
            throw new InvalidOperationException(
                "The ID column can start with a formula (worked out once), but can't follow one or start with fixed text.");

        if (IsSharedList(column)) (formula, defaultValue) = (null, null);

        var current = _columns[column];
        if (current.Formula == formula && current.Default == defaultValue && (formula == null || keepExceptions)) return;

        if (formula == null && current.Formula is { } old && writeIntoFollowers)
        {
            var followers = Enumerable.Range(0, _rows.Count).Where(r => FollowsColumnFormula(r, column)).ToList();
            foreach (int r in followers)
                _rows[r][column] = old;
        }

        _columns[column] = current with { Formula = formula, Default = defaultValue };

        if (formula != null)
            for (int r = 0; r < _rows.Count; r++)
            {
                string source = _rows[r][column];
                if (source.Length == 0 || (keepExceptions && source != formula)) continue;
                // A row whose only content is this cell would become an unused row, and show nothing.
                if (HasDataBesides(r, column)) _rows[r][column] = string.Empty;
            }

        RecountAll();
        RefreshFormulaRows();
        RaiseStructureChanged(true, 0, columnSchema: true);
    }

    /// <summary>Text on its way into a cell: the column's own formula is stored as blank, so the cell goes on following it.</summary>
    internal string NormalizeCell(int row, int column, string value) =>
        _columns[column].Formula == value && HasDataBesides(row, column) ? string.Empty : value;

    private bool HasDataBesides(int row, int column)
    {
        int id = IdColumn;
        var cells = _rows[row];
        for (int c = 0; c < cells.Count; c++)
            if (c != id && c != column && !string.IsNullOrWhiteSpace(cells[c]))
                return true;
        return false;
    }

    /// <summary>
    /// Fills the blank cells of a row with their columns' default values; call when a row that was unused gets its first
    /// content. Returns what changed, so that it can be undone. The row is numbered too, if the table's order needs that;
    /// leave it out with <paramref name="number"/> when adding many, which <see cref="ArrangeRows"/> then does at once.
    /// </summary>
    internal List<(int Column, string Value)> ApplyDefaults(int row, bool number = true)
    {
        var applied = new List<(int, string)>();
        for (int c = 0; c < _columns.Count; c++)
        {
            // An ID's formula waits until IDs are given out, when the row's other cells have been filled in.
            if (c == IdColumn || _columns[c].Default is not { } text || _rows[row][c].Length > 0) continue;
            string value = EvaluateDefault(row, c, text);
            if (value.Length == 0) continue;
            SetCell(row, c, value);
            applied.Add((c, value));
        }

        if (number && RowNumberColumn is var at && at >= 0 && string.IsNullOrWhiteSpace(_rows[row][at]))
        {
            string next = RowNumberFor(row, at, LastRowNumber(at));
            SetCell(row, at, next);
            applied.Add((at, next));
        }
        return applied;
    }

    /// <summary>What a default puts into a cell of the row: text as written, or the current result of a formula.</summary>
    internal string EvaluateDefault(int row, int column, string text)
    {
        var format = _columns[column].Format;
        if (!FormulaSyntax.IsFormula(text))
            return format?.IsLink == true ? ResolveLinkInput(column, text)
                : format?.ToStored(text, CultureInfo.CurrentCulture) ?? text;

        var parsed = _engine.GetFormula(text);
        if (parsed.Root == null) return text; // kept as a formula, so the cell says what is wrong with it

        var scope = new RowScope(this);
        scope.Reset(row);
        var value = scope.Evaluate(parsed.Root);
        if (value.IsError) return text;

        string result = value.ToDisplay();
        if (format?.IsDate == true && value.Kind == FormulaValue.Kinds.Number && value.TryGetNumber(out double serial))
            result = ColumnFormat.Date(ColumnFormat.IsoDate).ShowNumber(serial, result, CultureInfo.InvariantCulture);
        return result.StartsWith('=') ? "=" + result : result;
    }

    /// <summary>
    /// What <paramref name="formula"/> gives on the first row that has something in it, for showing before it is applied.
    /// Null when there is no such row or the formula doesn't parse.
    /// </summary>
    internal string? PreviewFormula(string formula)
    {
        if (NormalizeColumnFormula(formula) is not { } source) return null;
        var parsed = _engine.GetFormula(source);
        if (parsed.Root == null) return null;

        for (int r = 0; r < _rows.Count; r++)
        {
            if (!HasData(r)) continue;
            var scope = new RowScope(this);
            scope.Reset(r);
            var value = scope.Evaluate(parsed.Root);
            Touch(); // nothing computed for the preview is to be reused
            return value.IsError ? $"{value.ToDisplay()}  {value.Detail}" : value.ToDisplay();
        }
        return null;
    }

    /// <summary>Takes a row's formulas out of the counts; call before changing its cells, then <see cref="Count"/>.</summary>
    private void Uncount(int row)
    {
        if (_formulaCounts[row] == 0) return;
        for (int c = 0; c < _columns.Count; c++)
            if (FormulaSyntax.IsFormula(GetEffectiveSource(row, c))) _columnFormulaCounts[c]--;
        _formulaCounts[row] = 0;
    }

    /// <summary>Counts the formulas of a row just changed (or added), and measures it if it has none.</summary>
    private void Count(int row)
    {
        int formulas = 0;
        for (int c = 0; c < _columns.Count; c++)
            if (FormulaSyntax.IsFormula(GetEffectiveSource(row, c)))
            {
                formulas++;
                _columnFormulaCounts[c]++;
            }
        _formulaCounts[row] = formulas;
        _results[row] = null;
        if (formulas == 0) _rowLines[row] = CountSourceLines(row);
    }

    private void RecountAll()
    {
        for (int c = 0; c < _columnFormulaCounts.Count; c++)
            _columnFormulaCounts[c] = 0;
        for (int r = 0; r < _rows.Count; r++)
            Count(r);
    }
}
