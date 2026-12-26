using System.Text;

namespace Columnwright;

/// <summary>One spelling found in a column, how often, and the name suggested for its row in the new table.</summary>
internal sealed record ColumnValue(string Text, int Count, string Suggested);

// Turning a column of typed names into a table of its own, linked to.
public sealed partial class GridModel
{
    private static readonly HashSet<string> CompanyEndings = new(StringComparer.Ordinal)
        { "ltd", "limited", "inc", "llc", "co", "corp", "corporation", "company", "gmbh", "plc" };

    /// <summary>Why the column can't be made into a table, or null if it can.</summary>
    internal string? CheckExtractable(int column)
    {
        if (column == IdColumn || column == NameColumn) return "The Name and ID columns can't be made into a table.";
        if (_columns[column].Format != null) return "This column already has a format or a link. Set 'Shown as' to General first.";
        if (_columns[column].Formula != null || GetFormulaCount(column) > 0)
            return "This column holds formulas. Only typed values can be made into a table.";
        if (!Enumerable.Range(0, _rows.Count).Any(r => ValueAt(r, column).Length > 0))
            return "This column is empty.";
        return null;
    }

    private string ValueAt(int row, int column) => FormulaSyntax.LiteralDisplay(_rows[row][column]).Trim();

    /// <summary>
    /// The different values of a column (capitals ignored), in order of first appearance. Spellings that differ only in
    /// punctuation or a company ending (Acme, ACME Ltd.) are given the same suggested name: the most frequent of them.
    /// </summary>
    internal List<ColumnValue> DistinctValues(int column)
    {
        var found = Enumerable.Range(0, _rows.Count)
            .Select(r => ValueAt(r, column))
            .Where(v => v.Length > 0)
            .GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Text: g.GroupBy(v => v, StringComparer.Ordinal).MaxBy(s => s.Count())!.Key, Count: g.Count()))
            .ToList();
        var names = found.GroupBy(v => LooseKey(v.Text), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.MaxBy(v => v.Count).Text, StringComparer.Ordinal);
        return found.Select(v => new ColumnValue(v.Text, v.Count, names[LooseKey(v.Text)])).ToList();
    }

    private static string LooseKey(string text)
    {
        var plain = new StringBuilder();
        foreach (char c in text.ToLowerInvariant())
            plain.Append(char.IsLetterOrDigit(c) ? c : ' ');
        var words = plain.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && CompanyEndings.Contains(words[^1]))
            words.RemoveAt(words.Count - 1);
        // Text that is all punctuation is only the same as itself.
        return words.Count > 0 ? string.Join(' ', words) : text;
    }

    /// <summary>
    /// Makes <paramref name="column"/> of <paramref name="source"/> a link to <paramref name="target"/>: each value's row
    /// there (found by Name, or added) replaces the value. <paramref name="names"/> gives the name wanted for a value; one
    /// not listed keeps its own. The target also gets a column listing the rows that link to it.
    /// </summary>
    internal static void ExtractInto(GridModel source, int column, GridModel target, IReadOnlyDictionary<string, string> names)
    {
        if (source.CheckExtractable(column) is { } problem) throw new InvalidOperationException(problem);
        int name = target.NameColumn;
        if (name < 0) throw new InvalidOperationException($"'{target.TableName}' has no Name column.");

        var wanted = new Dictionary<string, string>(names, StringComparer.OrdinalIgnoreCase);
        string NameFor(string value) =>
            wanted.TryGetValue(value, out string? chosen) && chosen.Trim().Length > 0 ? chosen.Trim() : value;

        RowIds.Ensure(source);
        RowIds.Ensure(target);
        int id = target.IdColumn;

        var rows = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // name -> ID
        for (int r = 0; r < target.RowCount; r++)
        {
            string existing = target.GetCell(r, name).Trim();
            if (existing.Length > 0) rows.TryAdd(existing, target.GetCell(r, id));
        }

        string Link(string value)
        {
            string called = NameFor(value);
            if (rows.TryGetValue(called, out string? found)) return found;

            // Unused rows at the bottom of a sheet are filled before any are appended.
            int row = target.UsedRowCount;
            if (row == target.RowCount) row = target.AddRow();
            target.SetCell(row, name, called.StartsWith('=') ? "=" + called : called);
            target.ApplyDefaults(row);
            RowIds.Ensure(target);
            return rows[called] = target.GetCell(row, id);
        }

        var cells = new List<(int Row, string Value)>();
        for (int r = 0; r < source.RowCount; r++)
        {
            string value = source.ValueAt(r, column);
            if (value.Length > 0) cells.Add((r, Link(value)));
        }
        source.SetColumnCells(column, cells);
        source.SetColumnFormat(column, ColumnFormat.Link(target.TableName));
        if (source._columns[column].Default is { } start && !FormulaSyntax.IsFormula(start))
            source._columns[column] = source._columns[column] with { Default = Link(start.Trim()) };

        string via = source._columns[column].Header;
        if (!target.HasBacklinks(source.TableName, via))
        {
            string header = target.UnusedName(source.TableName);
            int at = target.IdColumn == target.ColumnCount - 1 ? target.IdColumn : target.ColumnCount;
            target.InsertColumn(at, header, Math.Max(200, GridColumn.DefaultWidthFor(header)));
            target.SetColumnFormat(at, ColumnFormat.Backlinks(source.TableName, via));
        }
        target.Links.Changed();
    }

    /// <summary>The name, or the name with a number, that no column or value of this table has yet.</summary>
    internal string UnusedName(string wanted)
    {
        string name = wanted;
        for (int i = 2; ResolveColumn(name) >= 0 || HasValue(name) || IsNameColumn(name); i++)
            name = $"{wanted} {i}";
        return name;
    }

    /// <summary>
    /// Adds a column that counts the rows a list of linked rows holds, or with <paramref name="total"/> adds up that column
    /// of theirs. Returns its position.
    /// </summary>
    internal int AddLinkSummary(int column, string? total)
    {
        string listed = _columns[column].Header;
        string header = UnusedName(total == null ? listed + " count" : "Total " + total);
        string reference = FormulaSyntax.QuoteColumnName(listed);
        int at = column + 1;
        while (at < ColumnCount && _columns[at].Formula?.Contains("ByID(", StringComparison.OrdinalIgnoreCase) == true)
            at++; // after the summaries already there
        InsertColumn(at, header, Math.Max(90, GridColumn.DefaultWidthFor(header)));
        SetColumnRules(at, total == null
            ? $"=CountByID({reference})"
            : $"=SumByID({reference}).{FormulaSyntax.QuoteColumnName(total)}", null);
        return at;
    }

    /// <summary>The columns of the listed rows that hold numbers, and so can be totalled.</summary>
    internal List<string> TotallableColumns(int column)
    {
        if (ListedTable(column) is not { } table) return new List<string>();
        return Enumerable.Range(0, table.ColumnCount)
            .Where(c => c != table.IdColumn && c != table.NameColumn && !table.IsChips(c) && table._columns[c].Format?.IsDate != true)
            .Where(c =>
            {
                var values = Enumerable.Range(0, table.RowCount).Select(r => table.GetCell(r, c)).Where(v => v.Length > 0).ToList();
                return values.Count > 0 && values.All(v => FormulaValue.ParseLiteral(v).Kind == FormulaValue.Kinds.Number);
            })
            .Select(c => table._columns[c].Header)
            .ToList();
    }
}
