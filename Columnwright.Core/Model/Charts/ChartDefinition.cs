using System.Text;

namespace Columnwright;

/// <summary>A chart of one table: which columns it draws, how, and of which rows. Columns go by name, never by place.</summary>
internal sealed record ChartDefinition
{
    public static readonly string[] Types = { "column", "bar", "line", "scatter" };
    public static readonly string[] Totals = { "sum", "average", "count" };
    public static readonly string[] DateGroups = { "day", "month", "quarter", "year" };

    /// <summary>The orders names along the bottom can be put in. Numbers and dates always run from least to most.</summary>
    public static readonly string[] Orders = { "largest", "smallest", "name", "table" };

    public string Type { get; init; } = "column";

    /// <summary>One of <see cref="Orders"/>, or empty: calendar names by the calendar, else largest first for columns and
    /// bars and as in the table for lines.</summary>
    public string Order { get; init; } = string.Empty;

    /// <summary>The column along the bottom (down the side of a bar chart).</summary>
    public string X { get; init; } = string.Empty;

    /// <summary>The columns drawn, one series each. None: the rows are counted.</summary>
    public IReadOnlyList<string> Y { get; init; } = Array.Empty<string>();

    /// <summary>A column that makes a series of each of its values; empty for none.</summary>
    public string Split { get; init; } = string.Empty;

    /// <summary>What is made of the rows with the same X: sum, average or count.</summary>
    public string Total { get; init; } = "sum";

    public bool Stacked { get; init; }

    /// <summary>How dates along the bottom are grouped: day, month, quarter, year, or empty to choose by their span.</summary>
    public string Dates { get; init; } = string.Empty;

    /// <summary>A condition, as in a validation, on the rows drawn; empty for all of them.</summary>
    public string Where { get; init; } = string.Empty;

    /// <summary>Columns kept to some of their values, as ticked in the chart's Filter; empty for all rows.</summary>
    public IReadOnlyList<ChartFilter> Only { get; init; } = Array.Empty<ChartFilter>();

    /// <summary>What is wrong with the settings themselves, or null. Whether the columns exist shows when it is drawn.</summary>
    public string? Check()
    {
        if (!Types.Contains(Type)) return $"type must be one of: {string.Join(", ", Types)}";
        if (!Totals.Contains(Total)) return $"total must be one of: {string.Join(", ", Totals)}";
        if (Dates.Length > 0 && !DateGroups.Contains(Dates)) return $"dates must be one of: {string.Join(", ", DateGroups)}";
        if (Order.Length > 0 && !Orders.Contains(Order)) return $"order must be one of: {string.Join(", ", Orders)}";
        if (X.Length == 0) return "x, the column along the bottom, is missing";
        return null;
    }

    /// <summary>The inline table of the [charts] section, as also kept in the database.</summary>
    public string ToToml()
    {
        var sb = new StringBuilder("{ ");
        StringBuilder Key(string key) => sb.Append(sb.Length > 2 ? ", " : string.Empty).Append(key).Append(" = ");
        void Add(string key, string value) => HeredocToml.AppendQuoted(Key(key), value);

        Add("type", Type);
        Add("x", X);
        if (Y.Count > 0)
        {
            Key("y").Append('[');
            for (int i = 0; i < Y.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                HeredocToml.AppendQuoted(sb, Y[i]);
            }
            sb.Append(']');
        }
        if (Split.Length > 0) Add("split", Split);
        if (Total != "sum") Add("total", Total);
        if (Stacked) Key("stacked").Append("true");
        if (Dates.Length > 0) Add("dates", Dates);
        if (Order.Length > 0) Add("order", Order);
        if (Where.Length > 0) Add("where", Where);
        if (Only.Count > 0)
        {
            // Each is a list: the column, then the values kept.
            Key("only").Append('[');
            for (int i = 0; i < Only.Count; i++)
            {
                sb.Append(i > 0 ? ", [" : "[");
                HeredocToml.AppendQuoted(sb, Only[i].Column);
                foreach (string value in Only[i].Values)
                {
                    sb.Append(", ");
                    HeredocToml.AppendQuoted(sb, value);
                }
                sb.Append(']');
            }
            sb.Append(']');
        }
        return sb.Append(" }").ToString();
    }

    // A record compares a list by reference, which would call two equal charts different.
    public bool Equals(ChartDefinition? other) => other != null && ToToml() == other.ToToml();

    public override int GetHashCode() => ToToml().GetHashCode();
}

/// <summary>A column and the values of it that a chart keeps, as the cells hold them (a link's ID, not its name).</summary>
internal sealed record ChartFilter(string Column, IReadOnlyList<string> Values);
