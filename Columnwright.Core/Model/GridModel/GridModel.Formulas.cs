namespace Columnwright;

/// <summary>Where a table can hold a formula.</summary>
internal enum FormulaPlace { Cell, ColumnFormula, ColumnDefault, Value, Validation, Function, Chart }

/// <summary>One formula of a table, and where it is.</summary>
/// <param name="Index">The row of a cell, or the position in the list of values, validations or functions.</param>
/// <param name="Column">The column of a cell or a column's rule; otherwise -1.</param>
/// <param name="Text">The formula as written. For a function, its whole definition.</param>
internal readonly record struct FormulaSite(FormulaPlace Place, int Index, int Column, string Text)
{
    /// <summary>The text to parse: values, validations and chart conditions may be written without the '='.</summary>
    public string Formula => Place is FormulaPlace.Value or FormulaPlace.Validation or FormulaPlace.Chart ? GridModel.AsFormula(Text) : Text;

    /// <summary>What to store for a changed <see cref="Formula"/>: without the '=' if it was written without.</summary>
    public string Written(string changed) => Formula == Text ? changed : changed[1..];
}

/// <summary>How many formulas read a column, by where they are; used to warn before deleting it.</summary>
/// <param name="Cells">Cells with such a formula, their own or their column's.</param>
/// <param name="Rules">Column defaults, and column formulas that no cell follows yet.</param>
/// <param name="OtherTables">All of those in other tables, which look the column up by ID.</param>
internal sealed record ColumnUses(int Cells, int Rules, int Values, int Validations, int Functions, int OtherTables, int Charts = 0)
{
    public bool Any => Cells + Rules + Values + Validations + Functions + OtherTables + Charts > 0;
}

// Everything that has to look at, or rewrite, all the formulas of a table goes through the list here, so that none is
// forgotten: a new place for formulas needs only a new FormulaPlace, and its two cases below.
public sealed partial class GridModel
{
    /// <summary>
    /// Every formula of the table as it is written. A cell that follows its column's formula holds none of its own, and
    /// functions borrowed from the library belong to the library.
    /// </summary>
    private IEnumerable<FormulaSite> Formulas() => Enum.GetValues<FormulaPlace>().SelectMany(FormulasIn);

    private IEnumerable<FormulaSite> FormulasIn(FormulaPlace place)
    {
        IEnumerable<FormulaSite> Named(IReadOnlyList<KeyValuePair<string, string>> definitions) =>
            definitions.Select((d, i) => new FormulaSite(place, i, -1, d.Value));

        return place switch
        {
            FormulaPlace.Cell => FormulasInCells(),
            FormulaPlace.ColumnFormula => _columns.Select((c, i) => new FormulaSite(place, -1, i, c.Formula ?? ""))
                .Where(s => s.Text.Length > 0),
            FormulaPlace.ColumnDefault => _columns.Select((c, i) => new FormulaSite(place, -1, i, c.Default ?? ""))
                .Where(s => FormulaSyntax.IsFormula(s.Text)),
            FormulaPlace.Value => Named(_values),
            FormulaPlace.Validation => Named(_validations),
            FormulaPlace.Function => Named(_functionDefinitions),
            FormulaPlace.Chart => _charts.Select((c, i) => new FormulaSite(place, i, -1, c.Value.Where))
                .Where(s => s.Text.Length > 0),
            _ => throw new ArgumentOutOfRangeException(nameof(place))
        };
    }

    private IEnumerable<FormulaSite> FormulasInCells()
    {
        for (int r = 0; r < _rows.Count; r++)
        {
            if (_formulaCounts[r] == 0) continue;
            var cells = _rows[r];
            for (int c = 0; c < cells.Count; c++)
                if (FormulaSyntax.IsFormula(cells[c]))
                    yield return new FormulaSite(FormulaPlace.Cell, r, c, cells[c]);
        }
    }

    // ── what a formula mentions ─────────────────────────────────────────

    /// <summary>The names of columns and values in a formula. A function has none: the names in it are its parameters.</summary>
    private IReadOnlyList<string> NamesIn(FormulaSite site) =>
        site.Place == FormulaPlace.Function ? Array.Empty<string>() : _engine.GetFormula(site.Formula).References;

    private IReadOnlyList<CallNode> CallsIn(FormulaSite site) =>
        site.Place == FormulaPlace.Function ? FormulaParser.ParseDefinition(site.Text).Calls : _engine.GetFormula(site.Formula).Calls;

    private IReadOnlyList<LookupNode> LookupsIn(FormulaSite site) =>
        site.Place == FormulaPlace.Function ? FormulaParser.ParseDefinition(site.Text).Lookups : _engine.GetFormula(site.Formula).Lookups;

    /// <summary>
    /// The formulas here with a <c>LookupByID(...).Column</c> or <c>SumByID(...).Column</c> that reads a column of
    /// <paramref name="target"/>, each with those lookups. A lookup reads it if its ID leads to a row of that table. When
    /// its ID leads nowhere (a blank row, or the parameter of a function), it does if no other table has a column of the name.
    /// </summary>
    internal IEnumerable<(FormulaSite Site, IReadOnlyList<LookupNode> Lookups)> LookupsReading(GridModel target, int column,
        bool nameIsElsewhere)
    {
        var scope = new RowScope(this);
        foreach (var site in Formulas())
        {
            var lookups = LookupsIn(site);
            if (lookups.Count == 0) continue;
            var reading = lookups
                .Where(l => target.ResolveColumn(l.Column) == column &&
                            (TableRead(l, site) is { } table ? table == target : !nameIsElsewhere))
                .ToList();
            if (reading.Count > 0) yield return (site, reading);
        }

        GridModel? TableRead(LookupNode lookup, FormulaSite site)
        {
            switch (site.Place)
            {
                case FormulaPlace.Cell:
                    return OnRow(site.Index);
                case FormulaPlace.ColumnFormula:
                    return OnRows(Enumerable.Range(0, _rows.Count).Where(r => FollowsColumnFormula(r, site.Column)));
                case FormulaPlace.Function:
                    var names = new List<string>();
                    FormulaAnalysis.Collect(lookup.Id, names, new List<CallNode>());
                    return names.Count > 0 ? null : TableOf(new ValueScope(this).Evaluate(lookup.Id));
                default:
                    // The ID may be a value or a constant. If it is a column, the rows are tried until one leads somewhere.
                    return TableOf(new ValueScope(this).Evaluate(lookup.Id)) ?? OnRows(Enumerable.Range(0, _rows.Count));
            }

            GridModel? OnRows(IEnumerable<int> rows) => rows.Select(OnRow).FirstOrDefault(t => t != null);

            GridModel? OnRow(int row)
            {
                scope.Reset(row);
                return TableOf(scope.Evaluate(lookup.Id));
            }

            GridModel? TableOf(FormulaValue id)
            {
                if (id.IsError || id.IsBlank) return null;
                string text = id.ToDisplay();
                return lookup.Sum
                    ? SplitLinks(text).Select(one => Links.Find(one)?.Table).FirstOrDefault(t => t != null)
                    : Links.Find(text)?.Table;
            }
        }
    }

    // ── counting ────────────────────────────────────────────────────────

    /// <summary>How many formulas, here and in the tables that can look this one up, read the column. Its own are left out.</summary>
    internal ColumnUses CountUsesOf(int column)
    {
        var lookups = Links.LookupsReading(this, column);
        var here = Formulas()
            .Where(s => NamesIn(s).Any(name => ResolveColumn(name) == column))
            .Union(lookups.Where(l => l.Table == this).Select(l => l.Site))
            .Where(s => s.Column != column)
            .ToList();

        int In(FormulaPlace place) => here.Count(s => s.Place == place);
        var columnFormulas = here.Where(s => s.Place == FormulaPlace.ColumnFormula).Select(CountFollowers).ToList();
        return new ColumnUses(
            Cells: In(FormulaPlace.Cell) + columnFormulas.Sum(),
            Rules: In(FormulaPlace.ColumnDefault) + columnFormulas.Count(followers => followers == 0),
            Values: In(FormulaPlace.Value),
            Validations: In(FormulaPlace.Validation),
            Functions: In(FormulaPlace.Function),
            OtherTables: lookups.Where(l => l.Table != this)
                .Sum(l => l.Site.Place == FormulaPlace.ColumnFormula ? Math.Max(1, l.Table.CountFollowers(l.Site)) : 1),
            Charts: CountChartsUsing(column));
    }

    /// <summary>How many cells follow a column formula.</summary>
    private int CountFollowers(FormulaSite site) =>
        Enumerable.Range(0, _rows.Count).Count(r => FollowsColumnFormula(r, site.Column));

    /// <summary>How many formulas use the value; used to warn before deleting it.</summary>
    internal int CountReferencesToValue(string name) =>
        ResolveColumn(name) >= 0 ? 0 : Formulas().Count(s => NamesIn(s).Contains(name, StringComparer.OrdinalIgnoreCase));

    /// <summary>How many formulas and own functions call the function; used to warn before deleting it.</summary>
    internal int CountCallsTo(string name) =>
        Formulas().Count(s => CallsIn(s).Any(call => string.Equals(call.Name, name, StringComparison.OrdinalIgnoreCase)));

    // ── rewriting ───────────────────────────────────────────────────────

    /// <summary>
    /// Writes <paramref name="newName"/> for every name that <paramref name="resolve"/> takes to <paramref name="target"/>,
    /// which has to go by the names as they are before the change. Returns what <see cref="ReplaceFormulas"/> does.
    /// </summary>
    private bool RenameInFormulas(Func<string, int> resolve, int target, string newName)
    {
        var rewrites = new Dictionary<string, string>(StringComparer.Ordinal); // identical formulas are rewritten once
        var edits = new List<(FormulaSite, string)>();
        foreach (var site in Formulas())
        {
            if (site.Place == FormulaPlace.Function) continue; // the names in it are its parameters
            string formula = site.Formula;
            if (!rewrites.TryGetValue(formula, out string? updated))
                rewrites[formula] = updated = FormulaRewriter.RenameColumn(formula, resolve, target, newName);
            if (updated != formula) edits.Add((site, updated));
        }
        return ReplaceFormulas(edits);
    }

    /// <summary>
    /// Swaps formulas for others, telling nobody; the caller recalculates. Returns true if a cell or a column's rule
    /// changed, which makes older undo entries unreliable, as they hold the old text.
    /// </summary>
    internal bool ReplaceFormulas(IEnumerable<(FormulaSite Site, string Formula)> edits)
    {
        bool inColumns = false;
        List<KeyValuePair<string, string>>? values = null, validations = null, functions = null;

        static void Put(ref List<KeyValuePair<string, string>>? list, IReadOnlyList<KeyValuePair<string, string>> from, int index, string text)
        {
            list ??= from.ToList();
            list[index] = new KeyValuePair<string, string>(list[index].Key, text);
        }

        foreach (var (site, formula) in edits)
        {
            string text = site.Written(formula);
            switch (site.Place)
            {
                case FormulaPlace.Cell:
                    _rows[site.Index][site.Column] = text;
                    _results[site.Index] = null;
                    break;
                case FormulaPlace.ColumnFormula:
                    _columns[site.Column] = _columns[site.Column] with { Formula = text };
                    break;
                case FormulaPlace.ColumnDefault:
                    _columns[site.Column] = _columns[site.Column] with { Default = text };
                    break;
                case FormulaPlace.Value: Put(ref values, _values, site.Index, text); break;
                case FormulaPlace.Validation: Put(ref validations, _validations, site.Index, text); break;
                case FormulaPlace.Function: Put(ref functions, _functionDefinitions, site.Index, text); break;
                case FormulaPlace.Chart:
                    var charts = _charts.ToList();
                    charts[site.Index] = new(charts[site.Index].Key, charts[site.Index].Value with { Where = text });
                    _charts = charts;
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(edits));
            }
            inColumns |= site.Column >= 0;
        }

        if (values != null) StoreValues(values);
        if (validations != null)
        {
            _validations = validations;
            _report = null;
        }
        if (functions != null)
        {
            _functionDefinitions = functions;
            RebuildFunctions();
        }
        return inColumns;
    }

    /// <summary>Recalculates after <see cref="ReplaceFormulas"/>, given what it returned, and lets the grid know.</summary>
    internal void FormulasReplaced(bool inColumns)
    {
        RecountAll();
        RaiseStructureChanged(false, RefreshFormulaRows(), columnSchema: inColumns);
    }
}
