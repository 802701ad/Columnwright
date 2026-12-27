using System.Text;

namespace Columnwright;

/// <summary>
/// The order the creator of a table has declared for its rows, such as "by Year, then Month". The rows are kept in it,
/// and LAG, running totals and the like follow it unless a formula says otherwise with ORDER BY.
/// </summary>
/// <remarks>
/// It names columns, so that the order is in the data. The order rows happen to be stored in is a habit of the database,
/// not a promise.
/// </remarks>
internal sealed record TableOrder
{
    /// <summary>The columns that decide, the most important first.</summary>
    public IReadOnlyList<string> By { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The columns whose every value is a sequence of its own, such as Account: the first row of an account has none
    /// before it. Usually, but not always, some of <see cref="By"/>. Empty when the rows go straight on, as December does
    /// into January.
    /// </summary>
    public IReadOnlyList<string> Separate { get; init; } = Array.Empty<string>();

    /// <summary>Shows the last rows first. Formulas are not affected: "previous" is still the earlier one.</summary>
    public bool LastFirst { get; init; }

    /// <summary>The month that starts a year, or the day that starts a week, for columns that hold their names.</summary>
    public string? First { get; init; }

    /// <summary>
    /// The last column of <see cref="By"/> is one that Columnwright fills with 1, 2, 3... as rows are entered.
    /// </summary>
    public bool Numbered { get; init; }

    /// <summary>What the column of row numbers is called, when the table has no other of that name.</summary>
    public const string RowColumn = "Row";

    public static TableOrder Of(params string[] by) => new() { By = by };

    public bool IsSeparate(string column) => Separate.Contains(column, StringComparer.OrdinalIgnoreCase);

    public bool Equals(TableOrder? other) =>
        other != null && By.SequenceEqual(other.By) && Separate.SequenceEqual(other.Separate) &&
        LastFirst == other.LastFirst && First == other.First && Numbered == other.Numbered;

    public override int GetHashCode() => HashCode.Combine(By.Count, By.FirstOrDefault(), LastFirst, Numbered);

    /// <summary>For reading: "Year, then Month", "Date, separately for each Account", "the order entered (Row)".</summary>
    /// <param name="adding">The column of row numbers isn't there yet (see <see cref="GridModel.AddsRowNumbers"/>).</param>
    public string Describe(bool adding = false)
    {
        var parts = By.Select((name, i) => !Numbered || i < By.Count - 1 ? name
            : adding ? $"as listed now (adds a {name} column)" : $"the order entered ({name})");
        string text = string.Join(", then ", parts);
        if (Separate.Count > 0) text += ", starting over for each " + string.Join(" and ", Separate);
        if (First != null) text += $", from {First}";
        return LastFirst ? text + ", last first" : text;
    }

    public TableOrder WithRenamed(string from, string to)
    {
        IReadOnlyList<string> Rename(IReadOnlyList<string> names) => names.Select(n => n == from ? to : n).ToList();
        return this with { By = Rename(By), Separate = Rename(Separate) };
    }

    /// <summary>The order without a column that is being dropped, or null if nothing is left of it.</summary>
    public TableOrder? Without(string column)
    {
        if (!By.Contains(column) && !Separate.Contains(column)) return this;
        var by = By.Where(n => n != column).ToList();
        if (by.Count == 0) return null;
        return this with
        {
            By = by,
            Separate = Separate.Where(n => n != column).ToList(),
            Numbered = Numbered && By[^1] != column
        };
    }

    /// <summary>The <c>[order]</c> section of the Text view.</summary>
    public string ToToml(string newLine = "\n")
    {
        var sb = new StringBuilder("[order]").Append(newLine);
        void List(string key, IReadOnlyList<string> names)
        {
            sb.Append(key).Append(" = [");
            for (int i = 0; i < names.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                HeredocToml.AppendQuoted(sb, names[i]);
            }
            sb.Append(']').Append(newLine);
        }

        List("by", By);
        if (Separate.Count > 0) List("separate", Separate);
        if (LastFirst) sb.Append("shown = \"last first\"").Append(newLine);
        if (First != null)
        {
            sb.Append("first = ");
            HeredocToml.AppendQuoted(sb, First);
            sb.Append(newLine);
        }
        if (Numbered) sb.Append("numbered = true").Append(newLine);
        return sb.ToString();
    }
}