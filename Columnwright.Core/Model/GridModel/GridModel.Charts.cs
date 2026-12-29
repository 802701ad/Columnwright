using System.Globalization;

namespace Columnwright;

// Charts: named pictures of the table. A chart names its columns and may have a condition on the rows, so that rows added
// later are in it without anyone saying so. Renaming a column or a value carries over to it, as to a formula.
public sealed partial class GridModel
{
    private IReadOnlyList<KeyValuePair<string, ChartDefinition>> _charts = Array.Empty<KeyValuePair<string, ChartDefinition>>();

    /// <summary>The table's charts, sorted by name. The list is replaced, never changed.</summary>
    internal IReadOnlyList<KeyValuePair<string, ChartDefinition>> ChartDefinitions => _charts;

    /// <summary>Replaces the charts. Every one is kept as given; the returned list says what is wrong with any.</summary>
    internal IReadOnlyList<string> SetChartDefinitions(IEnumerable<KeyValuePair<string, ChartDefinition>> definitions)
    {
        _charts = definitions
            .OrderBy(d => d.Key, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Key, StringComparer.Ordinal)
            .ToList();

        var problems = new List<string>();
        foreach (var (name, chart) in _charts)
        {
            string? problem = chart.Check();
            if (problem == null && chart.Where.Length > 0) problem = _engine.GetFormula(AsFormula(chart.Where)).Error;
            if (problem != null) problems.Add($"Chart '{name}': {problem}");
        }
        return problems;
    }

    /// <summary>Adds a chart, or replaces the one called <paramref name="existing"/>.</summary>
    internal void DefineChart(string name, ChartDefinition chart, string? existing = null) =>
        SetChartDefinitions(_charts
            .Where(c => !string.Equals(c.Key, existing ?? name, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(c.Key, name, StringComparison.OrdinalIgnoreCase))
            .Append(new KeyValuePair<string, ChartDefinition>(name, chart))
            .ToList());

    internal void RemoveChart(string name) =>
        SetChartDefinitions(_charts.Where(c => !string.Equals(c.Key, name, StringComparison.OrdinalIgnoreCase)).ToList());

    /// <summary>Carries a column's new name into the charts; their conditions are formulas, and are renamed with those.</summary>
    private void RenameInCharts(int column, string header)
    {
        if (_charts.Count == 0) return;
        string Renamed(string name) => name.Length > 0 && ResolveColumn(name) == column ? header : name;
        _charts = _charts.Select(c => new KeyValuePair<string, ChartDefinition>(c.Key, c.Value with
        {
            X = Renamed(c.Value.X),
            Y = c.Value.Y.Select(Renamed).ToList(),
            Split = Renamed(c.Value.Split),
            Only = c.Value.Only.Select(f => f with { Column = Renamed(f.Column) }).ToList()
        })).ToList();
    }

    /// <summary>How many charts draw the column or go by it in their condition.</summary>
    internal int CountChartsUsing(int column) => _charts.Count(c =>
        c.Value.Y.Append(c.Value.X).Append(c.Value.Split).Concat(c.Value.Only.Select(f => f.Column)).Any(name => name.Length > 0 && ResolveColumn(name) == column) ||
        (c.Value.Where.Length > 0 &&
         _engine.GetFormula(AsFormula(c.Value.Where)).References.Any(name => ResolveColumn(name) == column)));

    /// <summary>The chart as it is now: its rows chosen and added up.</summary>
    internal ChartData BuildChart(string title, ChartDefinition chart)
    {
        if (chart.Check() is { } wrong) return ChartData.Failed(title, wrong);

        int x = ResolveColumn(chart.X);
        if (x < 0) return ChartData.Failed(title, $"There is no column called {chart.X}.");
        int split = -1;
        if (chart.Split.Length > 0 && (split = ResolveColumn(chart.Split)) < 0)
            return ChartData.Failed(title, $"There is no column called {chart.Split}.");
        var values = new List<int>();
        foreach (string name in chart.Y)
        {
            int column = ResolveColumn(name);
            if (column < 0) return ChartData.Failed(title, $"There is no column called {name}.");
            values.Add(column);
        }
        if (split >= 0 && values.Count > 1)
            return ChartData.Failed(title, "A chart split by a column can draw only one column of values.");

        var only = new List<(int Column, HashSet<string> Kept)>();
        foreach (var filter in chart.Only)
        {
            int column = ResolveColumn(filter.Column);
            if (column < 0) return ChartData.Failed(title, $"There is no column called {filter.Column}.");
            only.Add((column, new HashSet<string>(filter.Values, StringComparer.OrdinalIgnoreCase)));
        }

        SyncLookups();
        var notes = new List<string>();
        foreach (var (column, kept) in only) notes.Add(DescribeFilter(column, kept));
        FormulaNode? condition = null;
        if (chart.Where.Length > 0)
        {
            var parsed = _engine.GetFormula(AsFormula(chart.Where));
            if (parsed.Root == null) return ChartData.Failed(title, "Where: " + parsed.Error);
            condition = parsed.Root;
            notes.Add("Where " + chart.Where.ReplaceLineEndings(" "));
        }

        var scope = new RowScope(this);
        var rows = new List<ChartRow>();
        int unsure = 0, unread = 0;
        for (int r = 0; r < _rows.Count; r++)
        {
            if (!HasData(r)) continue;
            if (!only.All(f => f.Kept.Contains(GetCell(r, f.Column)))) continue;
            if (condition != null)
            {
                scope.Reset(r);
                var met = scope.Evaluate(condition);
                if (met.IsError)
                {
                    if (met.ToDisplay() == FormulaErrors.Name) return ChartData.Failed(title, "Where: " + met.Detail);
                    unsure++;
                    continue;
                }
                if (!met.TryGetNumber(out double yes) || yes == 0) continue;
            }

            var numbers = new double?[Math.Max(1, values.Count)];
            if (values.Count == 0) numbers[0] = 1; // counting rows
            for (int v = 0; v < values.Count; v++)
            {
                string text = IsBacklinks(values[v]) ? string.Empty : GetCell(r, values[v]);
                if (text.Length == 0) continue;
                if (chart.Total == "count") numbers[v] = 1;
                else if (FormulaValue.ParseLiteral(text).Kind == FormulaValue.Kinds.Number &&
                         double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                    numbers[v] = number;
                else unread++;
            }

            rows.Add(new ChartRow(r, ChartXOf(r, x), split < 0 ? string.Empty : GetDisplay(r, split), numbers));
        }
        if (unsure > 0) notes.Add($"{unsure:N0} row(s) left out: their condition gives an error");
        if (unread > 0) notes.Add($"{unread:N0} value(s) that aren't numbers left out");

        var names = values.Count == 0 ? new List<string> { "Rows" } : values.Select(c => _columns[c].Header).ToList();
        return ChartBuilder.Build(title, chart, rows, names, keepOrder: false, notes);
    }

    private ChartX ChartXOf(int row, int column)
    {
        string shown = GetDisplay(row, column);
        if (_columns[column].Format is { IsLink: true }) return new ChartX(shown, null, false);
        return ChartX.Of(GetCell(row, column), shown, _columns[column].Format?.IsDate == true);
    }

    /// <summary>The grid's filters, as a chart's: the values each filtered column is showing.</summary>
    internal IReadOnlyList<ChartFilter> FiltersFromGrid() =>
        Enumerable.Range(0, _columns.Count)
            .Where(c => View.IsColumnFiltered(c) && !IsBacklinks(c))
            .Select(c => new ChartFilter(_columns[c].Header, Enumerable.Range(0, _rows.Count)
                .Where(r => HasData(r) && View.Keeps(c, GetDisplay(r, c)))
                .Select(r => GetCell(r, c))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList()))
            .ToList();

    /// <summary>
    /// The values a chart's filter on a column offers, as shown and in order, and whether each is kept. Cells that show
    /// the same (two linked rows with one name) are offered once.
    /// </summary>
    internal IReadOnlyList<(string Shown, bool Kept)> ChartFilterChoices(ChartDefinition chart, int column)
    {
        SyncLookups();
        var filter = chart.Only.FirstOrDefault(f => ResolveColumn(f.Column) == column);
        var kept = filter == null ? null : new HashSet<string>(filter.Values, StringComparer.OrdinalIgnoreCase);
        bool link = IsLink(column);

        return Enumerable.Range(0, _rows.Count)
            .Where(HasData)
            .GroupBy(r => GetDisplay(r, column), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Shown: g.Key, Raw: link ? g.Key : GetCell(g.First(), column),
                Kept: kept == null || g.Any(r => kept.Contains(GetCell(r, column)))))
            .OrderBy(v => double.TryParse(v.Raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : double.MaxValue)
            .ThenBy(v => v.Raw, StringComparer.CurrentCultureIgnoreCase)
            .Select(v => (v.Shown, v.Kept))
            .ToList();
    }

    /// <summary>The chart with a column kept to the values shown as these; null takes the column's filter away.</summary>
    internal ChartDefinition FilterChart(ChartDefinition chart, int column, IReadOnlyList<string>? shown)
    {
        var others = chart.Only.Where(f => ResolveColumn(f.Column) != column);
        if (shown == null) return chart with { Only = others.ToList() };

        var wanted = new HashSet<string>(shown, StringComparer.OrdinalIgnoreCase);
        var values = Enumerable.Range(0, _rows.Count)
            .Where(r => HasData(r) && wanted.Contains(GetDisplay(r, column)))
            .Select(r => GetCell(r, column))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return chart with { Only = others.Append(new ChartFilter(_columns[column].Header, values)).ToList() };
    }

    /// <summary>"Region: East, West", or how many values where there are too many to say.</summary>
    private string DescribeFilter(int column, HashSet<string> kept)
    {
        var shown = Enumerable.Range(0, _rows.Count)
            .Where(r => HasData(r) && kept.Contains(GetCell(r, column)))
            .Select(r => GetDisplay(r, column))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        string what = shown.Count is > 0 and <= 3
            ? string.Join(", ", shown.Select(v => v.Length == 0 ? "(blank)" : v.ReplaceLineEndings(" ")))
            : $"{shown.Count:N0} values";
        return $"{_columns[column].Header}: {what}";
    }

    // ── a chart to begin with ───────────────────────────────────────────

    /// <summary>
    /// A chart that is likely to say something about the columns picked: the numbers among them drawn against the first
    /// other one, or against dates or names found elsewhere in the table.
    /// </summary>
    internal ChartDefinition SuggestChart(IReadOnlyList<int> picked)
    {
        var used = Enumerable.Range(0, _rows.Count).Where(HasData).Take(500).ToList();
        bool Usable(int c) => c != IdColumn && !IsBacklinks(c);
        int Filled(int c) => used.Count(r => GetCell(r, c).Length > 0 && GetCellError(r, c) == null); // errors say nothing of the kind
        bool Dates(int c) => Usable(c) && used.Count > 0 && Filled(c) > 0 && used.All(r =>
            GetCell(r, c) is var text && (text.Length == 0 || ChartXOf(r, c).IsDate));
        bool Numbers(int c) => Usable(c) && !IsLink(c) && !Dates(c) && Filled(c) > 0 && used.Count(r =>
            FormulaValue.ParseLiteral(GetCell(r, c)).Kind == FormulaValue.Kinds.Number) * 5 >= Filled(c) * 4;

        var all = Enumerable.Range(0, _columns.Count).Where(Usable).ToList();
        var wanted = picked.Where(c => c >= 0 && c < _columns.Count && Usable(c)).ToList();
        var numbers = wanted.Where(Numbers).ToList();
        var others = wanted.Except(numbers).ToList();

        // Two columns of numbers and nothing else: is one related to the other?
        if (numbers.Count == 2 && others.Count == 0)
            return new ChartDefinition { Type = "scatter", X = Header(numbers[0]), Y = new[] { Header(numbers[1]) } };

        if (numbers.Count == 0 && others.Count == 0) // nothing picked
            numbers = all.Where(Numbers).Take(1).ToList();

        int x = others.Count > 0 ? others[0]
            : all.Where(c => Dates(c)).Concat(NameColumn >= 0 ? new[] { NameColumn } : Array.Empty<int>())
                .Concat(all.Where(c => !Numbers(c) && Filled(c) > 0))
                .Concat(all.Where(c => !numbers.Contains(c)))
                .Concat(all)
                .DefaultIfEmpty(0).First();
        numbers.Remove(x);

        var chart = new ChartDefinition { X = Header(x), Y = numbers.Select(Header).ToList() };
        if (numbers.Count == 0) chart = chart with { Total = "count" };
        if (!Dates(x))
        {
            var labels = used.Select(r => GetDisplay(r, x)).Distinct().ToList();
            if (labels.Count > 12 || labels.Any(l => l.Length > 14)) chart = chart with { Type = "bar" };
        }
        return chart;

        string Header(int c) => _columns[c].Header;
    }

    /// <summary>The first of "Amount by Region", "Amount by Region 2"... that no chart has.</summary>
    internal string SuggestChartName(ChartDefinition chart)
    {
        string name = $"{(chart.Y.Count == 0 ? "Rows" : string.Join(", ", chart.Y))} by {chart.X}".ReplaceLineEndings(" ");
        string unused = name;
        for (int i = 2; _charts.Any(c => string.Equals(c.Key, unused, StringComparison.OrdinalIgnoreCase)); i++)
            unused = $"{name} {i}";
        return unused;
    }
}
