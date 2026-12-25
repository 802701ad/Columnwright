namespace Exceler;

/// <summary>A named value of a table as it is shown: its formula, its result and, if that is an error, why.</summary>
internal sealed record ValueResult(string Name, string Formula, string Display, string? Error, string? Warning)
{
    /// <summary>True if a query it depends on has not been run yet, which is not an error.</summary>
    public bool Waiting => Error != null && Display == FormulaErrors.SqlWaiting;
}

// Named values: formulas that belong to the table as a whole rather than to a row (Subtotal = COLUMN_SUM(Amount),
// TaxRate = 0.08). They may use each other, LookupByID, SQL() and totals of columns; row formulas and validations may
// use them by name, where a column of the same name takes precedence.
public sealed partial class GridModel
{
    private IReadOnlyList<KeyValuePair<string, string>> _values = Array.Empty<KeyValuePair<string, string>>();
    private readonly Dictionary<string, string> _valueFormulas = new(StringComparer.OrdinalIgnoreCase); // name -> formula as written
    private readonly Dictionary<string, FormulaValue> _valueCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _valueStack = new();                  // values being calculated, outermost first
    private readonly Dictionary<string, FormulaValue> _valueLoops = new(StringComparer.OrdinalIgnoreCase); // found to be in a loop

    /// <summary>The table's named values as (name, formula) pairs, sorted by name. The leading '=' is optional.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> ValueDefinitions => _values;

    /// <summary>
    /// Replaces the named values. Every one is kept as given; the returned list describes those that are not formulas
    /// or repeat a name. Unknown names show up in the results, since a table's columns can change under a value.
    /// </summary>
    public IReadOnlyList<string> SetValueDefinitions(IEnumerable<KeyValuePair<string, string>> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);

        StoreValues(definitions.Select(d =>
            new KeyValuePair<string, string>(d.Key, TextLines.NormalizeNewlines(d.Value ?? string.Empty))));

        var problems = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, formula) in _values)
        {
            if (!seen.Add(name))
                problems.Add($"Value '{name}' is defined twice (names ignore capitals)");
            else if (_engine.GetFormula(AsFormula(formula)).Error is { } error)
                problems.Add($"Value '{name}': {error}");
        }

        ValuesChanged();
        return problems;
    }

    private void StoreValues(IEnumerable<KeyValuePair<string, string>> definitions)
    {
        _values = definitions
            .OrderBy(d => d.Key, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Key, StringComparer.Ordinal)
            .ToList();
        _valueFormulas.Clear();
        foreach (var (name, formula) in _values)
            _valueFormulas.TryAdd(name, formula);
        _valueCache.Clear();
    }

    private void ValuesChanged()
    {
        RefreshFormulaRows(); // any formula or validation may use a value
        _report = null;
        RaiseStructureChanged(false, 0);
    }

    internal bool HasValue(string name) => _valueFormulas.ContainsKey(name);

    /// <summary>Every named value with its current result.</summary>
    internal IReadOnlyList<ValueResult> GetValueResults() => _values.Select(v =>
    {
        var value = EvaluateValue(v.Key);
        string display = value.ToDisplay();
        string? warning = ResolveColumn(v.Key) < 0 ? null
            : $"A column is also called '{v.Key}', so formulas that use the name get the column";
        return new ValueResult(v.Key, v.Value, display, value.IsError ? value.Detail ?? display : null, warning);
    }).ToList();

    /// <summary>The result of one named value, calculated when first asked for after a change.</summary>
    internal FormulaValue EvaluateValue(string name)
    {
        SyncLookups();
        if (_valueCache.TryGetValue(name, out var cached)) return cached;
        if (!_valueFormulas.TryGetValue(name, out string? formula))
            return FormulaValue.Error(FormulaErrors.Name, $"Unknown value '{name}'");

        int start = _valueStack.FindIndex(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        if (start >= 0)
        {
            var path = _valueStack.Skip(start).Append(_valueStack[start]);
            var loop = FormulaValue.Error(FormulaErrors.Cycle, "Circular reference between values: " + string.Join(" -> ", path));
            // Every value in the loop shows it, whichever was asked for first (even one that catches errors).
            for (int i = start; i < _valueStack.Count; i++)
                _valueLoops[_valueStack[i]] = loop;
            return loop;
        }

        _valueStack.Add(name);
        try
        {
            var parsed = _engine.GetFormula(AsFormula(formula));
            var value = parsed.Root == null
                ? FormulaValue.Error(FormulaErrors.Parse, parsed.Error ?? "The formula is not valid")
                : new ValueScope(this).Evaluate(parsed.Root);

            if (_valueLoops.Remove(name, out var loop))
                value = loop;
            _valueCache[name] = value;
            return value;
        }
        finally
        {
            _valueStack.RemoveAt(_valueStack.Count - 1);
        }
    }

    // ── editing ─────────────────────────────────────────────────────────

    /// <summary>Why <paramref name="name"/> can't be used for a value, or null if it can.</summary>
    internal string? CheckValueName(string name, string? existing)
    {
        if (string.IsNullOrWhiteSpace(name)) return "The name cannot be empty.";
        if (name.Contains('\n') || name.Contains('\r')) return "The name must be on one line.";
        if (ResolveColumn(name) >= 0) return $"\"{name}\" is the name of a column.";
        if (HasValue(name) && !string.Equals(name, existing, StringComparison.OrdinalIgnoreCase))
            return $"A value named \"{name}\" already exists.";
        return null;
    }

    /// <summary>
    /// Adds a value, or replaces the one called <paramref name="existing"/>. When that changes its name, the formulas
    /// and validations that use it are rewritten.
    /// </summary>
    internal void DefineValue(string name, string formula, string? existing = null)
    {
        bool renaming = existing != null && existing != name && HasValue(existing) && ResolveColumn(existing) < 0;
        bool cellsRewritten = renaming && RenameValueReferences(existing!, name);

        var entries = _values
            .Where(v => !string.Equals(v.Key, existing ?? name, StringComparison.OrdinalIgnoreCase))
            .Append(new KeyValuePair<string, string>(name, TextLines.NormalizeNewlines(formula)));
        StoreValues(entries.ToList());

        ValuesChanged();
        if (cellsRewritten) RaiseStructureChanged(false, 0, columnSchema: true); // older undo entries hold the old name
    }

    internal void RemoveValue(string name)
    {
        if (!HasValue(name)) return;
        StoreValues(_values.Where(v => !string.Equals(v.Key, name, StringComparison.OrdinalIgnoreCase)).ToList());
        ValuesChanged();
    }

    /// <summary>Rewrites every use of a value's name. Returns true if a cell formula changed.</summary>
    private bool RenameValueReferences(string oldName, string newName)
    {
        // Only names that are not columns refer to values.
        int Resolve(string n) => ResolveColumn(n) < 0 && string.Equals(n, oldName, StringComparison.OrdinalIgnoreCase) ? 0 : -1;
        string Rewrite(string text)
        {
            string formula = AsFormula(text);
            string updated = FormulaRewriter.RenameColumn(formula, Resolve, 0, newName);
            return updated == formula ? text : formula == text ? updated : updated[1..];
        }

        bool cellsRewritten = false;
        foreach (var cells in _rows)
            for (int c = 0; c < cells.Count; c++)
            {
                if (!FormulaSyntax.IsFormula(cells[c])) continue;
                string updated = Rewrite(cells[c]);
                if (updated == cells[c]) continue;
                cells[c] = updated;
                cellsRewritten = true;
            }

        for (int c = 0; c < _columns.Count; c++)
        {
            var rules = _columns[c];
            string? formula = rules.Formula == null ? null : Rewrite(rules.Formula);
            string? start = rules.Default is { } d && FormulaSyntax.IsFormula(d) ? Rewrite(d) : rules.Default;
            if (formula == rules.Formula && start == rules.Default) continue;
            _columns[c] = rules with { Formula = formula, Default = start };
            cellsRewritten = true;
        }

        StoreValues(_values.Select(v => new KeyValuePair<string, string>(v.Key, Rewrite(v.Value))).ToList());
        _validations = _validations.Select(v => new KeyValuePair<string, string>(v.Key, Rewrite(v.Value))).ToList();
        return cellsRewritten;
    }

    /// <summary>How many formula cells, values and validations use the value; used to warn before deleting it.</summary>
    internal int CountReferencesToValue(string name)
    {
        if (ResolveColumn(name) >= 0) return 0;
        bool Uses(string text) => _engine.GetFormula(AsFormula(text)).References.Contains(name, StringComparer.OrdinalIgnoreCase);

        return _rows.Sum(cells => cells.Count(s => FormulaSyntax.IsFormula(s) && Uses(s)))
            + _columns.Count(c => c.Formula != null && Uses(c.Formula))
            + _values.Count(v => Uses(v.Value))
            + _validations.Count(v => Uses(v.Value));
    }

    /// <summary>How many values refer to the column; used to warn before dropping it.</summary>
    internal int CountValuesReferencing(int column) =>
        _values.Count(v => _engine.GetFormula(AsFormula(v.Value)).References.Any(name => ResolveColumn(name) == column));

    /// <summary>Rewrites the values that name a column about to be renamed. Call while the old name is still in place.</summary>
    private void RenameInValues(int column, string header)
    {
        if (_values.Count == 0) return;

        StoreValues(_values.Select(v =>
        {
            string formula = AsFormula(v.Value);
            string updated = FormulaRewriter.RenameColumn(formula, ResolveColumn, column, header);
            if (updated == formula) return v;
            return new KeyValuePair<string, string>(v.Key, formula == v.Value ? updated : updated[1..]);
        }).ToList());
    }

    /// <summary>Works out which values' LookupByID(...).Column must change when a column of some table is renamed.</summary>
    internal void CollectValueLookupRewrites(GridModel renamed, int column, string newName, bool nameIsElsewhere,
        List<(GridModel Table, string Name, string Formula)> edits)
    {
        foreach (var (name, text) in _values)
        {
            string source = AsFormula(text);
            string updated = source;
            foreach (var lookup in _engine.GetFormula(source).Lookups.OrderByDescending(l => l.ColumnStart))
            {
                if (renamed.ResolveColumn(lookup.Column) != column) continue;

                var target = FindTarget(lookup.Id);
                bool reads = target?.Table is { } table ? table == renamed : !nameIsElsewhere;
                if (reads)
                    updated = updated[..lookup.ColumnStart] + FormulaSyntax.QuoteColumnName(newName) + updated[lookup.ColumnEnd..];
            }
            if (updated != source)
                edits.Add((this, name, source == text ? updated : updated[1..]));
        }

        // The ID may be a value or a constant; inside a total it is a column, so the rows are tried too.
        TableLinks.Target? FindTarget(FormulaNode idExpression)
        {
            var id = new ValueScope(this).Evaluate(idExpression);
            if (!id.IsError && !id.IsBlank) return Links.Find(id.ToDisplay());

            var scope = new RowScope(this);
            for (int r = 0; r < _rows.Count; r++)
            {
                scope.Reset(r);
                id = scope.Evaluate(idExpression);
                if (!id.IsError && !id.IsBlank && Links.Find(id.ToDisplay()) is { } target) return target;
            }
            return null;
        }
    }

    /// <summary>Swaps one value's formula for another; call <see cref="FormulasRewritten"/> afterwards.</summary>
    internal void ReplaceValueFormula(string name, string formula) =>
        StoreValues(_values.Select(v => v.Key == name ? new KeyValuePair<string, string>(name, formula) : v).ToList());

    // ── evaluation ──────────────────────────────────────────────────────

    /// <summary>Evaluates a value's formula: there is no current row, so columns can only be reached through totals.</summary>
    private sealed class ValueScope : IReferenceResolver, IAnalyticHost, ILookupHost, ISqlHost
    {
        private readonly GridModel _model;

        public ValueScope(GridModel model) => _model = model;

        public FormulaValue Evaluate(FormulaNode expression)
        {
            if (_model._links?.IsLookingUp != true && _model._valueStack.Count <= 1) FormulaEvaluator.BeginWork();
            return _model._engine.CreateEvaluator(this, this).Eval(expression);
        }

        public FormulaValue Resolve(string name)
        {
            if (_model.ResolveColumn(name) >= 0)
                return FormulaValue.Error(FormulaErrors.Value,
                    $"'{name}' is a column. A value is for the whole table, so total it, as in COLUMN_SUM({FormulaSyntax.QuoteColumnName(name)})");
            return _model.HasValue(name)
                ? _model.EvaluateValue(name)
                : FormulaValue.Error(FormulaErrors.Name, _model.DescribeUnknownColumn(name));
        }

        public FormulaValue Lookup(string id, string column) => _model.LookupValue(id, column);

        public FormulaValue Query(SqlStatement statement) => _model.Links.Sql.Ask(statement);

        public AnalyticResult Lookup(CallNode call, AnalyticFunction function)
        {
            bool total = function.Kind == AnalyticKind.Column || function.Kind == AnalyticKind.RowCount;
            if (!total || call.By != null)
                return new AnalyticResult(FormulaValue.Error(FormulaErrors.Value,
                    $"{function.Name}{(call.By != null ? " with BY" : "")} gives a different answer on each row. A value can use " +
                    "COLUMN_SUM, COLUMN_AVG, COLUMN_MIN, COLUMN_MAX, COLUMN_COUNT and ROW_COUNT, without BY"), false);

            var vector = _model.GetAnalyticVector(call, function, null);
            if (_model._rows.Count > 0) return vector.At(0);

            // With no rows there is no row to read the answer from: sums and counts are 0, the rest are blank.
            bool zero = function.Kind == AnalyticKind.RowCount || function.Aggregate is AggregateKind.Sum or AggregateKind.Count;
            return new AnalyticResult(zero ? FormulaValue.FromNumber(0) : default, false);
        }
    }
}
