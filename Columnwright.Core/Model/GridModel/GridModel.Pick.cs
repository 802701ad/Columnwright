namespace Columnwright;

/// <summary>What picking a cell writes into a formula.</summary>
/// <param name="Text">The name or call; null when no formula in this row can say it.</param>
/// <param name="Note">A sentence that says what it means, or why there is nothing to write.</param>
internal readonly record struct Pick(string? Text, string Note);

// Picking a cell while a formula is typed, as in a spreadsheet. Formulas have no addresses, so what is written is what
// the cell is to the row being typed in: a column of the same row, or of the row so many places before or after.
public sealed partial class GridModel
{
    /// <summary>What a cell is called in a formula of the row <paramref name="from"/>.</summary>
    /// <param name="row">The row of the cell picked, or -1 for a whole column.</param>
    /// <param name="columnOnly">The formula goes through all rows by itself there, as in <c>COLUMN_SUM(</c>: only the name is wanted.</param>
    internal Pick PickFor(int from, int row, int column, bool columnOnly)
    {
        string header = _columns[column].Header, name = FormulaSyntax.QuoteColumnName(header);
        if (columnOnly) return new Pick(name, $"The column {header}.");
        if (row < 0) return new Pick(name, $"{header} of the same row. COLUMN_SUM({name}) is the total of the column.");
        if (row == from) return new Pick(name, $"{header} of the same row.");

        var order = OrderForPicking();
        if (RowsBetween(order, from, row) is not { } distance)
            return new Pick(null, $"That row belongs to another {string.Join(" and ", order!.Separate)}, where the rows start over. A formula here can't look at it.");

        int places = Math.Abs(distance);
        string function = distance < 0 ? "LAG" : "LEAD", side = distance < 0 ? "before" : "after";
        string by = order == null ? string.Empty : $" by {string.Join(" and ", order.By)}";
        return places == 1
            ? new Pick($"{function}({name})",
                $"{header} of {DescribeRow(row)}, the row {side} this one{by}. Every other row reads its own row {side}.")
            : new Pick($"{function}({name}, {places})",
                $"{header} of {DescribeRow(row)}, {places:N0} rows {side} this one{by}. For one fixed cell, use a named value instead (F4).");
    }

    /// <summary>The order that "before" goes by: the one declared, or the one that the bar suggests if it is plain to see.</summary>
    private TableOrder? OrderForPicking() =>
        _rowOrder ?? (GuessRowOrder() is { Sure: true } guess && CheckRowOrder(guess.Order) == null ? guess.Order : null);

    /// <summary>
    /// How far one row is from another as LAG and LEAD count: negative when it comes before, null when they can't get
    /// there because the order starts over in between.
    /// </summary>
    private int? RowsBetween(TableOrder? order, int from, int to)
    {
        if (order == null) return to - from; // as they are stored, unused rows and all

        var keys = OrderKeys(order);
        int n = order.By.Count;
        bool HasBlank(int row) => Enumerable.Range(0, n).Any(k => keys[row * n + k].IsBlank);

        // A row whose key is still to be typed says nothing about its place. One at the end is new, so it comes after all
        // the others, as its blank key has it. Any other is taken to belong where it was put.
        bool isNew = HasBlank(from) && !Enumerable.Range(from + 1, _rows.Count - from - 1).Any(HasData);
        if (HasBlank(to) || HasBlank(from) && !isNew)
        {
            int between = 0;
            for (int r = Math.Min(from, to) + 1; r < Math.Max(from, to); r++)
                if (HasData(r)) between++;
            return to < from != order.LastFirst ? -between - 1 : between + 1;
        }

        var separate = order.Separate.Select(ResolveColumn).Where(c => c >= 0).ToArray();
        bool SameGroup(int a, int b) =>
            separate.All(c => SortKey.Compare(OrderKey(a, c), OrderKey(b, c), false, System.Globalization.CultureInfo.InvariantCulture) == 0);
        bool undecided = isNew && separate.Any(c => OrderKey(from, c).IsBlank);
        if (!undecided && !SameGroup(from, to)) return null;

        var counted = order with { LastFirst = false }; // however it is shown, "before" is earlier
        bool before = CompareRows(counted, keys, to, from) < 0;
        int first = before ? to : from, last = before ? from : to, places = 1;
        for (int r = 0; r < _rows.Count; r++)
            if (r != from && r != to && HasData(r) && SameGroup(r, to)
                && CompareRows(counted, keys, first, r) < 0 && CompareRows(counted, keys, r, last) < 0) places++;
        return before ? -places : places;
    }
}
