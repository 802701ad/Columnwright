using System.Globalization;

namespace Columnwright;

/// <summary>What the X values of a chart are, which decides how they are spaced.</summary>
internal enum ChartAxis { Category, Number, Date }

/// <summary>One place along the bottom of a chart.</summary>
/// <param name="Position">The number or date serial, where the axis is one of those.</param>
internal sealed record ChartCategory(string Label, double Position);

/// <summary>One set of bars or one line: a value per category (null where there is none), and the rows behind each.</summary>
internal sealed record ChartSeries(string Name, IReadOnlyList<double?> Values, IReadOnlyList<IReadOnlyList<int>> Rows);

/// <summary>One dot of a scatter chart.</summary>
internal sealed record ChartPoint(double X, double Y, int Series, int Row);

/// <summary>A chart worked out: what to draw, with nothing left to look up.</summary>
internal sealed record ChartData
{
    public string Title { get; init; } = string.Empty;

    /// <summary>The condition and anything left out or lumped together, so that the chart says what it shows.</summary>
    public string Subtitle { get; init; } = string.Empty;

    public string Type { get; init; } = "column";
    public bool Stacked { get; init; }
    public ChartAxis Axis { get; init; }
    public string XTitle { get; init; } = string.Empty;
    public string YTitle { get; init; } = string.Empty;

    /// <summary>The order the names along the bottom are in: one of <see cref="ChartDefinition.Orders"/> or "calendar".
    /// Null where there is no choice, as with numbers and dates.</summary>
    public string? Order { get; init; }
    public bool HasCalendarNames { get; init; }
    public IReadOnlyList<ChartCategory> Categories { get; init; } = Array.Empty<ChartCategory>();
    public IReadOnlyList<ChartSeries> Series { get; init; } = Array.Empty<ChartSeries>();
    public IReadOnlyList<ChartPoint> Points { get; init; } = Array.Empty<ChartPoint>();

    /// <summary>Why there is nothing to draw, or null.</summary>
    public string? Problem { get; init; }

    public static ChartData Failed(string title, string problem) => new() { Title = title, Problem = problem };
}

/// <summary>A value along the bottom as it comes from a row.</summary>
/// <param name="Label">How it is shown; empty for a blank.</param>
/// <param name="Number">Its value, if it is a number or a date (as a serial).</param>
internal readonly record struct ChartX(string Label, double? Number, bool IsDate)
{
    public static ChartX Of(string value, string label, bool dateColumn = false)
    {
        if (string.IsNullOrWhiteSpace(value)) return new ChartX(string.Empty, null, false);
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number))
            return new ChartX(label, number, dateColumn);
        return FormulaDates.TryParseAnyIso(value, out number) ? new ChartX(label, number, true) : new ChartX(label, null, false);
    }
}

/// <summary>One row to be charted. <paramref name="Y"/> has a value per series name, null where the row has none.</summary>
internal sealed record ChartRow(int Row, ChartX X, string Split, IReadOnlyList<double?> Y);

/// <summary>Turns rows into a chart. A table and a report's result both come here, so that they draw alike.</summary>
internal static class ChartBuilder
{
    public const int MaxSeries = 8, MaxSlices = 25, MaxCategories = 500, MaxPoints = 5000;
    public const string Other = "Other", Blank = "(blank)";

    private struct Cell
    {
        public double Sum;
        public int Count;
        public List<int>? Rows;

        public void Add(double value, int row)
        {
            Sum += value;
            Count++;
            (Rows ??= new List<int>()).Add(row);
        }
    }

    private sealed class Group
    {
        public required string Label;
        public double Position;
        public required Cell[] Cells;
        public double Size;
    }

    /// <param name="spec">The settings. Its columns are only used for titles; the rows already hold the values.</param>
    /// <param name="valueNames">What each entry of <see cref="ChartRow.Y"/> is called; one for a count of rows.</param>
    /// <param name="keepOrder">Keep the categories as the rows come, as a report's query gave them.</param>
    public static ChartData Build(string title, ChartDefinition spec, IReadOnlyList<ChartRow> rows,
        IReadOnlyList<string> valueNames, bool keepOrder, IReadOnlyList<string> notes)
    {
        var said = new List<string>(notes);
        if (rows.Count == 0) return Finish(ChartData.Failed(title, "There are no rows to draw."), said);

        var filled = rows.Where(r => r.X.Label.Length > 0).ToList();
        var axis = filled.Count > 0 && filled.All(r => r.X.IsDate) ? ChartAxis.Date
            : filled.Count > 0 && filled.All(r => r.X.Number != null && !r.X.IsDate) ? ChartAxis.Number
            : ChartAxis.Category;

        return spec.Type == "scatter"
            ? Scatter(title, spec, rows, valueNames, axis, said)
            : Grouped(title, spec, rows, valueNames, axis, keepOrder, said);
    }

    private static ChartData Finish(ChartData data, List<string> said) =>
        data with { Subtitle = string.Join("  ·  ", said) };

    private static ChartData Scatter(string title, ChartDefinition spec, IReadOnlyList<ChartRow> rows,
        IReadOnlyList<string> valueNames, ChartAxis axis, List<string> said)
    {
        if (axis == ChartAxis.Category)
            return Finish(ChartData.Failed(title, $"A scatter chart needs numbers or dates along the bottom, and {spec.X} has other text."), said);

        var splits = rows.Select(r => r.Split).Distinct().Where(s => spec.Split.Length > 0).Take(MaxSeries).ToList();
        var names = spec.Split.Length > 0 ? splits.Select(s => s.Length == 0 ? Blank : s).ToList() : valueNames.ToList();
        var points = new List<ChartPoint>();
        int left = 0;
        foreach (var row in rows)
        {
            if (row.X.Number is not { } x) continue;
            for (int v = 0; v < row.Y.Count; v++)
            {
                if (row.Y[v] is not { } y) continue;
                int series = spec.Split.Length > 0 ? splits.IndexOf(row.Split) : v;
                if (series < 0 || points.Count >= MaxPoints) left++;
                else points.Add(new ChartPoint(x, y, series, row.Row));
            }
        }
        if (left > 0) said.Add($"{left:N0} point(s) not shown");
        if (points.Count == 0) return Finish(ChartData.Failed(title, "There are no numbers to draw."), said);

        return Finish(new ChartData
        {
            Title = title, Type = "scatter", Axis = axis, XTitle = spec.X,
            YTitle = string.Join(", ", valueNames),
            Series = names.Select(n => new ChartSeries(n, Array.Empty<double?>(), Array.Empty<IReadOnlyList<int>>())).ToList(),
            Points = points
        }, said);
    }

    private static ChartData Grouped(string title, ChartDefinition spec, IReadOnlyList<ChartRow> rows,
        IReadOnlyList<string> valueNames, ChartAxis axis, bool keepOrder, List<string> said)
    {
        bool split = spec.Split.Length > 0;
        var names = split
            ? rows.Select(r => r.Split.Length == 0 ? Blank : r.Split).Distinct().ToList()
            : valueNames.ToList();

        // Dates are grouped unless the rows come already grouped, as a query's do.
        string every = axis != ChartAxis.Date ? string.Empty
            : spec.Dates.Length > 0 ? spec.Dates
            : keepOrder ? "day" : ChooseDates(rows);

        var groups = new Dictionary<string, Group>(StringComparer.OrdinalIgnoreCase);
        var inOrder = new List<Group>();
        Group GroupFor(string key, string label, double position)
        {
            if (groups.TryGetValue(key, out var group)) return group;
            group = new Group { Label = label, Position = position, Cells = new Cell[names.Count] };
            groups.Add(key, group);
            inOrder.Add(group);
            return group;
        }

        foreach (var row in rows)
        {
            Group group;
            if (row.X.Label.Length == 0)
            {
                if (axis != ChartAxis.Category) continue; // nowhere to put it on a scale
                group = GroupFor(string.Empty, Blank, 0);
            }
            else if (axis == ChartAxis.Date)
            {
                var (start, label) = Period(row.X.Number!.Value, every, row.X.Label);
                group = GroupFor(start.ToString("R", CultureInfo.InvariantCulture), label, start);
            }
            else if (axis == ChartAxis.Number)
                group = GroupFor(row.X.Number!.Value.ToString("R", CultureInfo.InvariantCulture), row.X.Label, row.X.Number.Value);
            else
                group = GroupFor(row.X.Label, row.X.Label, 0);

            if (split)
            {
                int series = names.IndexOf(row.Split.Length == 0 ? Blank : row.Split);
                if (row.Y[0] is { } value) group.Cells[series].Add(value, row.Row);
            }
            else
                for (int v = 0; v < names.Count; v++)
                    if (row.Y[v] is { } value) group.Cells[v].Add(value, row.Row);
        }

        int blanks = axis == ChartAxis.Category ? 0 : rows.Count(r => r.X.Label.Length == 0);
        if (blanks > 0) said.Add($"{blanks:N0} row(s) without {spec.X} left out");
        if (inOrder.Count == 0) return Finish(ChartData.Failed(title, $"No row has anything in {spec.X}."), said);
        if (axis == ChartAxis.Date && spec.Dates.Length == 0 && every != "day") said.Add("by " + every);

        double Value(Cell cell) => spec.Total == "average" ? cell.Sum / cell.Count
            : spec.Total == "count" ? cell.Count
            : cell.Sum;

        foreach (var group in inOrder)
            group.Size = group.Cells.Where(c => c.Count > 0).Sum(Value);

        bool bars = spec.Type is "column" or "bar";
        string? order = null;
        bool calendar = false;
        int together = 0;
        if (keepOrder) { }
        else if (axis != ChartAxis.Category)
        {
            inOrder.Sort((a, b) => a.Position.CompareTo(b.Position));
            if (axis == ChartAxis.Date && every != "day") inOrder = WithGaps(inOrder, every, names.Count);
        }
        else
        {
            var keys = inOrder.Select(g => g.Label == Blank ? SortKey.Blank : SortKey.Of(g.Label)).ToArray();
            calendar = CalendarNames.Apply(keys);
            order = spec.Order.Length > 0 ? spec.Order : calendar ? "calendar" : bars ? "largest" : "table";
            var byName = inOrder.Zip(keys).ToDictionary(p => p.First, p => p.Second);

            // Too many to tell apart: the smallest go together, whatever order the rest are put in.
            Group? other = null;
            if (bars && !calendar && inOrder.Count > MaxSlices)
            {
                var rest = inOrder.OrderByDescending(g => g.Size).Skip(MaxSlices - 1).ToHashSet();
                inOrder = inOrder.Where(g => !rest.Contains(g)).ToList();
                other = new Group { Label = Other, Cells = new Cell[names.Count] };
                foreach (var group in rest)
                    for (int s = 0; s < names.Count; s++)
                        Merge(ref other.Cells[s], group.Cells[s]);
                together = rest.Count;
            }

            var byText = Comparer<SortKey>.Create((a, b) => SortKey.Compare(a, b, false, CultureInfo.CurrentCulture));
            inOrder = order switch
            {
                "largest" => inOrder.OrderByDescending(g => g.Size).ToList(),
                "smallest" => inOrder.OrderBy(g => g.Size).ToList(),
                "name" or "calendar" => inOrder.OrderBy(g => byName[g], byText).ToList(),
                _ => inOrder
            };
            // "name" means the spelling, so month names too.
            if (order == "name" && calendar) inOrder = inOrder.OrderBy(g => g.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (other != null) inOrder.Add(other);
        }

        if (together > 0) said.Add($"{together:N0} smallest of {spec.X} together as {Other}");
        if (inOrder.Count > MaxCategories)
        {
            said.Add($"first {MaxCategories:N0} of {inOrder.Count:N0} shown");
            inOrder = inOrder.Take(MaxCategories).ToList();
        }

        var columns = Enumerable.Range(0, names.Count)
            .Select(s => (Name: names[s], Cells: inOrder.Select(g => g.Cells[s]).ToArray()))
            .ToList();
        if (columns.Count > MaxSeries)
        {
            var largest = columns.OrderByDescending(c => c.Cells.Sum(cell => Math.Abs(cell.Sum))).Take(MaxSeries - 1)
                .Select(c => c.Name).ToHashSet();
            var other = new Cell[inOrder.Count];
            foreach (var column in columns.Where(c => !largest.Contains(c.Name)))
                for (int i = 0; i < inOrder.Count; i++)
                    Merge(ref other[i], column.Cells[i]);
            said.Add($"{columns.Count - largest.Count:N0} smallest series together as {Other}");
            columns = columns.Where(c => largest.Contains(c.Name)).Append((Other, other)).ToList();
        }

        var made = columns.Select(c => new ChartSeries(c.Name,
            c.Cells.Select(cell => cell.Count == 0 ? (double?)null : Value(cell)).ToList(),
            c.Cells.Select(cell => (IReadOnlyList<int>)(cell.Rows ?? new List<int>())).ToList())).ToList();

        string measured = spec.Y.Count == 0 ? "Rows" : string.Join(", ", spec.Y);
        return Finish(new ChartData
        {
            Title = title,
            Type = spec.Type,
            Stacked = spec.Stacked && bars && made.Count > 1,
            Axis = axis,
            Order = order,
            HasCalendarNames = calendar,
            XTitle = spec.X,
            YTitle = spec.Total == "sum" || spec.Y.Count == 0 ? measured : $"{(spec.Total == "count" ? "Count" : "Average")} of {measured}",
            Categories = inOrder.Select(g => new ChartCategory(g.Label, g.Position)).ToList(),
            Series = made
        }, said);
    }

    private static void Merge(ref Cell into, Cell from)
    {
        if (from.Count == 0) return;
        into.Sum += from.Sum;
        into.Count += from.Count;
        (into.Rows ??= new List<int>()).AddRange(from.Rows!);
    }

    /// <summary>The coarsest grouping that still leaves something to compare.</summary>
    private static string ChooseDates(IReadOnlyList<ChartRow> rows)
    {
        var days = rows.Where(r => r.X.Number != null).Select(r => Math.Floor(r.X.Number!.Value)).Distinct().ToList();
        if (days.Count <= 31) return "day";
        double span = days.Max() - days.Min();
        return span <= 62 ? "day" : span <= 365 * 3 ? "month" : "year";
    }

    private static (double Start, string Label) Period(double serial, string every, string label)
    {
        var date = DateTime.FromOADate(serial);
        var culture = CultureInfo.InvariantCulture;
        switch (every)
        {
            case "month":
                return (new DateTime(date.Year, date.Month, 1).ToOADate(), date.ToString("MMM yyyy", culture));
            case "quarter":
                int quarter = (date.Month - 1) / 3;
                return (new DateTime(date.Year, quarter * 3 + 1, 1).ToOADate(), $"Q{quarter + 1} {date.Year}");
            case "year":
                return (new DateTime(date.Year, 1, 1).ToOADate(), date.Year.ToString(culture));
            default:
                return (Math.Floor(serial), date.ToString("yyyy-MM-dd", culture));
        }
    }

    /// <summary>A month with nothing in it still takes its place.</summary>
    private static List<Group> WithGaps(List<Group> groups, string every, int series)
    {
        int months = every == "month" ? 1 : every == "quarter" ? 3 : 12;
        var all = new List<Group>();
        foreach (var group in groups)
        {
            if (all.Count > 0)
                for (var next = DateTime.FromOADate(all[^1].Position).AddMonths(months);
                     next.ToOADate() < group.Position && all.Count < MaxCategories;
                     next = next.AddMonths(months))
                    all.Add(new Group { Label = Period(next.ToOADate(), every, string.Empty).Label, Position = next.ToOADate(), Cells = new Cell[series] });
            all.Add(group);
        }
        return all;
    }
}
