using System.Text;
using System.Text.RegularExpressions;

namespace Columnwright;

/// <summary>
/// Where a table's rows are pulled from and how they are read: the <c>[external]</c> section of the Text view.
/// Nothing is fetched until the user asks for it (Data → Pull).
/// </summary>
internal sealed record ExternalSource
{
    public static readonly string[] Formats = { "json", "xml", "toml", "csv", "xlsx" };
    public static readonly string[] Modes = { "upsert", "add", "purge" };

    /// <summary>A file path or http(s) URL; or, starting with '=', a formula that gives one.</summary>
    public string Source { get; init; } = string.Empty;
    public string Format { get; init; } = "json";

    /// <summary>The sheet of an Excel workbook to read; blank for the first.</summary>
    public string Sheet { get; init; } = string.Empty;

    /// <summary>
    /// The SQL query that makes the rows from the data. JSON and XML need one; CSV, sheets and TOML are taken as they are
    /// without it.
    /// </summary>
    public string Transform { get; init; } = string.Empty;

    /// <summary>
    /// How dates and amounts are written in columns that hold them in another way than a cell does, one entry a column,
    /// such as <c>Date: day first</c>. See <see cref="ColumnReading"/>.
    /// </summary>
    public IReadOnlyList<string> Convert { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Key { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Order { get; init; } = Array.Empty<string>();
    public string Mode { get; init; } = "upsert";

    /// <summary>The columns the last pull supplied. A later pull that lacks one of them is refused.</summary>
    public IReadOnlyList<string> Fields { get; init; } = Array.Empty<string>();

    /// <summary>What is wrong with the settings, or null.</summary>
    public string? Check()
    {
        if (Source.Trim().Length == 0) return "Give a source: a file path or a URL.";
        if (!Formats.Contains(Format)) return $"The format must be one of: {string.Join(", ", Formats)}.";
        if (Sheet.Length > 0 && Format != "xlsx") return "Only the xlsx format has sheets.";
        if (Convert.FirstOrDefault(c => ColumnReading.Parse(c) == null) is { } unclear)
            return $"'{unclear}' in convert should be a column, a colon and one of: {ColumnReading.AllNames}.";
        if (Convert.GroupBy(c => ColumnReading.Parse(c)!.Value.Column, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            return $"convert names the column '{twice.Key}' more than once.";
        if (!Modes.Contains(Mode)) return $"The mode must be one of: {string.Join(", ", Modes)}.";
        if (Mode == "upsert" && Key.Count == 0) return "Upsert needs a key: the columns that identify a row.";
        if (Key.Any(RowIds.IsIdColumn))
            return "The key must be made of imported columns, not ID. (ID can have a starting formula made from them.)";
        return null;
    }

    /// <summary>
    /// These settings with <see cref="Fields"/> taken from <paramref name="before"/>: what was last supplied holds while
    /// the same data is read the same way.
    /// </summary>
    public ExternalSource KeepingFields(ExternalSource? before) =>
        before != null && before.Source == Source && before.Format == Format &&
        before.Sheet == Sheet && before.Transform == Transform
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

    /// <summary>The settings in use, as names and values for showing, with likely keys in the source hidden.</summary>
    public IReadOnlyList<(string Setting, string Value)> Describe()
    {
        var all = new (string, string)[]
        {
            ("Source", RedactedSource()),
            ("Format", Format),
            ("Sheet", Sheet),
            ("Query", Transform),
            ("Convert", string.Join(", ", Convert)),
            ("Key", string.Join(", ", Key)),
            ("Order by", string.Join(", ", Order)),
            ("Mode", Mode)
        };
        return all.Where(s => s.Item2.Length > 0).ToList();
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
        Text("sheet", Sheet);
        Text("transform", Transform);
        List("convert", Convert);
        List("key", Key);
        List("order", Order);
        Text("mode", Mode);
        List("fields", Fields);

        return sb.ToString();
    }
}
