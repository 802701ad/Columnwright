using System.Text;

namespace Columnwright;

/// <summary>A table from a CSV file or a pasted block whose first row holds the column names.</summary>
internal static class CsvImport
{
    /// <summary>The text of a file: by its byte order mark, else UTF-8, else Windows-1252 (what Excel's plain CSV uses).</summary>
    public static string Decode(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, throwOnInvalidBytes: true),
            detectEncodingFromByteOrderMarks: true);
        try
        {
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(bytes);
        }
    }

    /// <summary>
    /// Builds the table. Every value stays text exactly as it is, so one starting with '=' is escaped rather than run as a
    /// formula. A column called ID is renamed, because another program's numbers would clash with row IDs.
    /// </summary>
    public static GridModel Build(IReadOnlyList<string[]> rows)
    {
        // Lines with nothing on them are not rows.
        var used = rows.Where(r => r.Any(v => v.Trim().Length > 0)).ToList();
        if (used.Count == 0) throw new InvalidDataException("There is nothing to import.");

        int width = used.Max(r => r.Length);
        while (width > 1 && used.All(r => r.Length < width || r[width - 1].Trim().Length == 0)) width--;

        var model = new GridModel();
        model.BeginUpdate();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int c = 0; c < width; c++)
        {
            string header = c < used[0].Length ? string.Join(' ', used[0][c].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : string.Empty;
            if (header.Length == 0) header = $"Column{c + 1}";
            if (RowIds.IsIdColumn(header)) header = "Source ID";
            string name = header;
            for (int i = 2; !taken.Add(name); i++) name = $"{header} {i}";

            int longest = used.Skip(1).Take(200).Select(r => c < r.Length ? TextLines.LongestLine(r[c]) : 0).DefaultIfEmpty(0).Max();
            model.AddColumn(name, Math.Clamp(Math.Max(GridColumn.DefaultWidthFor(name), longest * 9 + 16), 90, 360));
        }
        foreach (var row in used.Skip(1))
            model.AddRow(row.Take(width).Select(v => v.StartsWith('=') ? "=" + v : v).ToArray());
        model.EndUpdate();
        return model;
    }

    /// <summary>A table name made from <paramref name="wanted"/> that is free and has no special meaning.</summary>
    public static string TableName(string wanted, IEnumerable<string> existing)
    {
        string name = wanted.Trim();
        if (name.Length == 0 || name.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase)) name = "Imported";
        // Tables of these names define functions and reports.
        if (FunctionLibrary.IsLibrary(name) || name.Equals("Reports", StringComparison.OrdinalIgnoreCase)) name += " data";

        var taken = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase) { "table_meta" };
        string free = name;
        for (int i = 2; taken.Contains(free); i++) free = $"{name} {i}";
        return free;
    }
}
