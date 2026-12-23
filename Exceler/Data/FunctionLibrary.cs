namespace Exceler;

/// <summary>
/// The shared function library. A table called <c>Library</c> defines functions for <em>every</em> table of the database:
/// each row is one function, with its name in the <c>Function</c> column and its definition (<c>x, y =&gt; expression</c>) in
/// the <c>Definition</c> column. Any other columns are for the reader's benefit (a description, an example...).
/// <para>
/// It is an ordinary table, saved and edited like any other, so the library needs no storage of its own and can be changed in
/// the grid. A table's own <c>[functions]</c> still take precedence over a library function of the same name.
/// </para>
/// </summary>
internal static class FunctionLibrary
{
    public const string TableName = "Library";
    public const string NameColumn = "Function";
    public const string DefinitionColumn = "Definition";

    public static bool IsLibrary(string tableName) =>
        string.Equals(tableName.Trim(), TableName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The functions a library table defines: rows with both a name and a definition.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Read(GridModel library)
    {
        int nameColumn = FindColumn(library, NameColumn);
        int definitionColumn = FindColumn(library, DefinitionColumn);
        if (nameColumn < 0 || definitionColumn < 0) return Array.Empty<KeyValuePair<string, string>>();

        var definitions = new List<KeyValuePair<string, string>>();
        for (int row = 0; row < library.RowCount; row++)
        {
            string name = library.GetSource(row, nameColumn).Trim();
            string definition = library.GetSource(row, definitionColumn);
            if (name.Length == 0 || definition.Trim().Length == 0) continue;
            definitions.Add(new KeyValuePair<string, string>(name, definition));
        }
        return definitions;
    }

    /// <summary>
    /// Makes the library's functions available in every table (including the library table itself, so its examples can use
    /// them). With no library table, the shared set is empty. Cheap to call often: a table is only recalculated when the
    /// library really changed.
    /// </summary>
    public static void Apply(IEnumerable<TableEntry> tables)
    {
        var all = tables.ToList();
        var library = all.FirstOrDefault(t => IsLibrary(t.Name));
        var definitions = library == null ? Array.Empty<KeyValuePair<string, string>>() : Read(library.Model);
        foreach (var table in all)
        {
            table.Model.TableName = table.Name; // links between tables go by name
            table.Model.SetSharedFunctionDefinitions(definitions);
        }
    }

    private static int FindColumn(GridModel model, string header)
    {
        for (int c = 0; c < model.ColumnCount; c++)
            if (string.Equals(model.Columns[c].Header.Trim(), header, StringComparison.OrdinalIgnoreCase))
                return c;
        return -1;
    }
}
