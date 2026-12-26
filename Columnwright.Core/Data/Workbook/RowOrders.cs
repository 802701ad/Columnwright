namespace Columnwright;

/// <summary>Keeps the tables of a workbook in the orders declared for them.</summary>
internal static class RowOrders
{
    /// <summary>
    /// Puts the rows of every table in its declared order. Call once all of them are there: a row may go by the name of
    /// the row it links to, or by a formula that uses the Library. Returns true if any row moved.
    /// </summary>
    public static bool ArrangeAll(IReadOnlyList<TableEntry> tables)
    {
        if (!tables.Any(t => t.Model.RowOrder != null)) return false;

        FunctionLibrary.Apply(tables);
        tables[0].Model.Links.SetTables(tables.Select(t => t.Model).ToList());
        bool moved = false;
        foreach (var table in tables) moved |= table.Model.ArrangeRows();
        return moved;
    }
}