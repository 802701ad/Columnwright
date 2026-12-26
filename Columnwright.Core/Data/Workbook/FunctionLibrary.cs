namespace Columnwright;

/// <summary>A function as a table sees it.</summary>
/// <param name="Shared">From the library, so it works in every table.</param>
/// <param name="Replaced">A shared function that this table's own function of the same name takes the place of.</param>
internal sealed record KnownFunction(string Name, string Definition, bool Shared, string? Error, bool Replaced);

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

    /// <summary>Whether a table has the columns library functions need.</summary>
    public static bool CanHold(GridModel model) => FindColumn(model, NameColumn) >= 0 && FindColumn(model, DefinitionColumn) >= 0;

    /// <summary>An empty library table, for a file that has none yet.</summary>
    public static GridModel CreateTable()
    {
        var model = new GridModel();
        model.AddColumn(NameColumn, 160);
        model.AddColumn(DefinitionColumn, 420);
        model.AddColumn("Description", 300);
        return model;
    }

    /// <summary>
    /// Writes a function into a library for which <see cref="CanHold"/> is true: over the one called
    /// <paramref name="existing"/> if there is one, else in the first unused row, else in a new row.
    /// </summary>
    public static void Define(GridModel library, string name, string definition, string? existing = null)
    {
        int row = FindRow(library, existing ?? name);
        for (int r = 0; row < 0 && r < library.RowCount; r++)
            if (library.IsBlankRow(r)) row = r;
        if (row < 0) row = library.AddRow();

        library.SetCell(row, FindColumn(library, NameColumn), name);
        library.SetCell(row, FindColumn(library, DefinitionColumn), definition);
    }

    /// <summary>Removes the row that defines the function.</summary>
    public static void Remove(GridModel library, string name)
    {
        int row = FindRow(library, name);
        if (row >= 0) library.RemoveRow(row);
    }

    /// <summary>
    /// The functions a table knows about: its own, then the shared ones, including those its own replace.
    /// </summary>
    public static IReadOnlyList<KnownFunction> Describe(GridModel table, GridModel? library)
    {
        var own = table.FunctionDefinitions
            .Select(d => new KnownFunction(d.Key, d.Value, Shared: false, table.FunctionProblem(d.Key), Replaced: false))
            .ToList();
        var names = new HashSet<string>(own.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
        var shared = (library == null ? Array.Empty<KeyValuePair<string, string>>() : Read(library))
            .OrderBy(d => d.Key, StringComparer.OrdinalIgnoreCase)
            .Select(d => names.Contains(d.Key)
                ? new KnownFunction(d.Key, d.Value, Shared: true, Error: null, Replaced: true)
                : new KnownFunction(d.Key, d.Value, Shared: true, table.FunctionProblem(d.Key), Replaced: false));
        return own.Concat(shared).ToList();
    }

    private static int FindRow(GridModel library, string name)
    {
        int nameColumn = FindColumn(library, NameColumn);
        int definitionColumn = FindColumn(library, DefinitionColumn);
        for (int row = 0; row < library.RowCount; row++)
            if (string.Equals(library.GetSource(row, nameColumn).Trim(), name, StringComparison.OrdinalIgnoreCase)
                && library.GetSource(row, definitionColumn).Trim().Length > 0)
                return row;
        return -1;
    }

    private static int FindColumn(GridModel model, string header)
    {
        for (int c = 0; c < model.ColumnCount; c++)
            if (string.Equals(model.Columns[c].Header.Trim(), header, StringComparison.OrdinalIgnoreCase))
                return c;
        return -1;
    }
}
