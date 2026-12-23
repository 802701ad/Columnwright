using System.Text;
using System.Text.RegularExpressions;

namespace Exceler;

/// <summary>
/// Where a table's rows are pulled from and how they are read: the <c>[external]</c> section of the Text view.
/// Nothing is fetched until the user asks for it (Data → Pull).
/// </summary>
internal sealed record ExternalSource
{
    public static readonly string[] Formats = { "json", "xml", "toml", "csv" };
    public static readonly string[] Layouts = { "records", "table", "keyed", "arrays" };
    public static readonly string[] Modes = { "upsert", "add", "purge" };

    /// <summary>A file path or http(s) URL; or, starting with '=', a formula that gives one.</summary>
    public string Source { get; init; } = string.Empty;
    public string Format { get; init; } = "json";

    /// <summary>How JSON data is arranged; not used for XML, TOML or CSV.</summary>
    public string Layout { get; init; } = "records";

    /// <summary>The path to the data: "Results.series[0].data" in JSON, the repeating element in XML.</summary>
    public string Rows { get; init; } = string.Empty;

    /// <summary>A condition on the incoming fields; rows for which it is false are left out.</summary>
    public string Where { get; init; } = string.Empty;

    /// <summary>Texts that mean "no value" and are read as blank.</summary>
    public IReadOnlyList<string> Nulls { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> Key { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Order { get; init; } = Array.Empty<string>();
    public string Mode { get; init; } = "upsert";

    /// <summary>Columns to make from the incoming fields, as (name, formula). Empty takes every field as it is.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Columns { get; init; } = Array.Empty<KeyValuePair<string, string>>();

    /// <summary>The columns the last pull supplied. A later pull that lacks one of them is refused.</summary>
    public IReadOnlyList<string> Fields { get; init; } = Array.Empty<string>();

    /// <summary>What is wrong with the settings, or null.</summary>
    public string? Check()
    {
        if (Source.Trim().Length == 0) return "Give a source: a file path or a URL.";
        if (!Formats.Contains(Format)) return $"The format must be one of: {string.Join(", ", Formats)}.";
        if (!Layouts.Contains(Layout)) return $"The layout must be one of: {string.Join(", ", Layouts)}.";
        if (!Modes.Contains(Mode)) return $"The mode must be one of: {string.Join(", ", Modes)}.";
        if (Mode == "upsert" && Key.Count == 0) return "Upsert needs a key: the columns that identify a row.";
        if (Key.Any(RowIds.IsIdColumn))
            return "The key must be made of imported columns, not ID. (ID can have a starting formula made from them.)";
        if (Columns.Any(c => RowIds.IsIdColumn(c.Key)))
            return "[external.columns] can't supply ID. Give the ID column a starting formula in Column Settings instead.";
        return null;
    }

    /// <summary>
    /// These settings with <see cref="Fields"/> taken from <paramref name="before"/>: what was last supplied holds while
    /// the same data is read the same way.
    /// </summary>
    public ExternalSource KeepingFields(ExternalSource? before) =>
        before != null && before.Source == Source && before.Columns.SequenceEqual(Columns) &&
        before.Format == Format && before.Layout == Layout && before.Rows == Rows
            ? this with { Fields = before.Fields }
            : this with { Fields = Array.Empty<string>() };

    /// <summary>Stands for text left out of an AI export because it may be a key.</summary>
    public const string Hidden = "HIDDEN";

    // A user name or password before the host.
    private static readonly Regex UserInfo = new(@"(?<=://)[^/?#""\s]+@", RegexOptions.CultureInvariant);
    // Every value in a query string: there is no telling which of them is the key.
    private static readonly Regex QueryValue = new(@"(?<=[?&#][^=&#?""\s]*=)[^&#""\s]+", RegexOptions.CultureInvariant);
    // In a formula, a literal joined on after one that ends "name=".
    private static readonly Regex JoinedValue =
        new(@"(=""\s*\|\|\s*(?:URLENCODE\s*\(\s*)?"")[^""]+", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    // A long run of letters and digits mixed, such as a key that is part of the path.
    private static readonly Regex KeyLike = new(
        @"(?<![A-Za-z0-9_\-~%])(?=[A-Za-z0-9_\-~%]*[A-Za-z])(?=[A-Za-z0-9_\-~%]*[0-9])[A-Za-z0-9_\-~%]{16,}",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// The source with whatever may be a key replaced by <see cref="Hidden"/>, for text that leaves the computer. A file
    /// path is left as it is. A short key that is part of a URL's path can't be told from a name, and is not hidden.
    /// </summary>
    public string RedactedSource()
    {
        bool formula = Source.StartsWith('=');
        if (!formula && !Source.Contains("://", StringComparison.Ordinal)) return Source;

        string text = UserInfo.Replace(Source, Hidden + "@");
        text = QueryValue.Replace(text, Hidden);
        if (formula) text = JoinedValue.Replace(text, "$1" + Hidden);
        return KeyLike.Replace(text, Hidden);
    }

    public string ToToml(string newline = "\r\n")
    {
        var sb = new StringBuilder("[external]").Append(newline);

        void Text(string key, string value)
        {
            if (value.Length == 0) return;
            HeredocToml.AppendKeyValue(sb, key, value, newline);
            sb.Append(newline);
        }

        void List(string key, IReadOnlyList<string> values)
        {
            if (values.Count == 0) return;
            sb.Append(key).Append(" = [");
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                HeredocToml.AppendQuoted(sb, values[i]);
            }
            sb.Append(']').Append(newline);
        }

        Text("source", Source);
        Text("format", Format);
        if (Format == "json") Text("layout", Layout);
        Text("rows", Rows);
        Text("where", Where);
        List("nulls", Nulls);
        List("key", Key);
        List("order", Order);
        Text("mode", Mode);
        List("fields", Fields);

        if (Columns.Count > 0)
        {
            sb.Append(newline).Append("[external.columns]").Append(newline);
            foreach (var (name, formula) in Columns)
            {
                HeredocToml.AppendKeyValue(sb, name, formula, newline);
                sb.Append(newline);
            }
        }
        return sb.ToString();
    }
}
