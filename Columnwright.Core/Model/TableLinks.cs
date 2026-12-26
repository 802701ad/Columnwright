namespace Columnwright;

/// <summary>
/// The set of tables that can see each other through <c>LookupByID(id).Column</c>. It finds rows by their ID, notices
/// when any of the tables changes (so results that looked elsewhere are recalculated), and catches lookups that go round
/// in a circle.
/// </summary>
internal sealed class TableLinks
{
    /// <summary>A row found by its ID; <see cref="Table"/> is null when more than one row has that ID.</summary>
    internal readonly record struct Target(GridModel? Table, int Row);

    private readonly List<GridModel> _tables = new();
    private readonly HashSet<(GridModel, int, int)> _active = new(); // cells being looked up, to catch cycles
    private Dictionary<string, Target>? _index;
    private int _indexVersion;

    /// <summary>The answers to the SQL() queries of these tables.</summary>
    public SqlResults Sql { get; } = new();

    /// <summary>Bumped by every change to any of the tables.</summary>
    public int Version { get; private set; }

    /// <summary>True while a looked-up cell is being calculated.</summary>
    public bool IsLookingUp => _active.Count > 0;

    public IReadOnlyList<GridModel> Tables => _tables;

    public void Changed() => Version++;

    private readonly Dictionary<(GridModel, int), Dictionary<string, List<int>>> _reverse = new();
    private int _reverseVersion;

    /// <summary>The rows of <paramref name="table"/> whose <paramref name="column"/> holds the ID.</summary>
    public IReadOnlyList<int> RowsLinking(GridModel table, int column, string id)
    {
        if (_reverseVersion != Version)
        {
            _reverse.Clear();
            _reverseVersion = Version;
        }
        if (!_reverse.TryGetValue((table, column), out var index))
        {
            // Entered before it is filled, so that a link column calculated from this list finds it empty and stops.
            _reverse[(table, column)] = index = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            for (int row = 0; row < table.RowCount; row++)
            {
                foreach (string value in GridModel.SplitLinks(table.RecordedLinks(row, column)))
                {
                    if (!index.TryGetValue(value, out var rows)) index[value] = rows = new List<int>();
                    if (rows.Count == 0 || rows[^1] != row) rows.Add(row);
                }
            }
        }
        return index.TryGetValue(id, out var found) ? found : Array.Empty<int>();
    }

    /// <summary>Makes these the tables that see each other. Does nothing if they already are.</summary>
    public void SetTables(IReadOnlyList<GridModel> tables)
    {
        if (_tables.SequenceEqual(tables, ReferenceEqualityComparer.Instance)) return;

        var leaving = _tables.Where(t => !tables.Contains(t)).ToList();
        _tables.Clear();
        _tables.AddRange(tables);
        _index = null;
        Changed();

        // Everyone is told where it stands before anyone recalculates.
        foreach (var table in leaving)
            table.SetLinks(null);
        foreach (var table in _tables)
            table.SetLinks(this);
        foreach (var table in leaving.Concat(_tables))
            table.ForgetResults();
    }

    /// <summary>A set holding only this table, made without telling it anything (it may be mid-calculation).</summary>
    public static TableLinks Alone(GridModel table)
    {
        var links = new TableLinks();
        links._tables.Add(table);
        return links;
    }

    /// <summary>The row with this ID, or null if there is none.</summary>
    public Target? Find(string id)
    {
        if (_index == null || _indexVersion != Version)
        {
            _index = new Dictionary<string, Target>(StringComparer.OrdinalIgnoreCase);
            foreach (var table in _tables)
            {
                int column = table.IdColumn;
                if (column < 0) continue;
                for (int row = 0; row < table.RowCount; row++)
                {
                    string source = table.GetSource(row, column);
                    if (string.IsNullOrWhiteSpace(source) || FormulaSyntax.IsFormula(source)) continue;
                    string key = FormulaSyntax.LiteralDisplay(source).Trim();
                    if (!_index.TryAdd(key, new Target(table, row)))
                        _index[key] = new Target(null, -1);
                }
            }
            _indexVersion = Version;
        }
        return _index.TryGetValue(id.Trim(), out var target) ? target : null;
    }

    public bool Enter(GridModel table, int row, int column) => _active.Add((table, row, column));

    public void Leave(GridModel table, int row, int column) => _active.Remove((table, row, column));

    /// <summary>Every formula, in any table, that looks up a column of <paramref name="target"/> by ID, with the lookups that do.</summary>
    public IReadOnlyList<(GridModel Table, FormulaSite Site, IReadOnlyList<LookupNode> Lookups)> LookupsReading(GridModel target, int column)
    {
        string name = target.Columns[column].Header;
        bool nameIsElsewhere = _tables.Any(t => t != target && t.ResolveColumn(name) >= 0);
        return _tables
            .SelectMany(t => t.LookupsReading(target, column, nameIsElsewhere).Select(found => (t, found.Site, found.Lookups)))
            .ToList();
    }

    /// <summary>
    /// Ahead of a column being renamed: rewrites the <c>.Column</c> of every lookup that reads it, in any table. The other
    /// tables are recalculated; that is left to the caller for the renamed one. Returns true if a cell or a column's rule
    /// of the renamed table itself was rewritten.
    /// </summary>
    public bool RewriteLookups(GridModel renamed, int column, string newName)
    {
        string Rewritten(FormulaSite site, IEnumerable<LookupNode> lookups)
        {
            string formula = site.Formula;
            // Right to left, so the positions still to be used stay correct.
            foreach (var lookup in lookups.OrderByDescending(l => l.ColumnStart))
                formula = formula[..lookup.ColumnStart] + FormulaSyntax.QuoteColumnName(newName) + formula[lookup.ColumnEnd..];
            return formula;
        }

        // All the decisions are made before anything changes, since working out an ID may itself use a lookup.
        var edits = LookupsReading(renamed, column)
            .Select(l => (l.Table, Edit: (l.Site, Rewritten(l.Site, l.Lookups))))
            .ToLookup(e => e.Table, e => e.Edit);
        var inColumns = edits.ToDictionary(table => table.Key, table => table.Key.ReplaceFormulas(table));
        foreach (var (table, changed) in inColumns)
            if (table != renamed) table.FormulasReplaced(changed);
        return inColumns.GetValueOrDefault(renamed);
    }
}
