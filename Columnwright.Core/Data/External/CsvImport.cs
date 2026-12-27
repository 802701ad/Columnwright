using System.Text;

namespace Columnwright;

/// <summary>A table from the rows of a CSV file, a sheet or a pasted block, the first of which holds the column names.</summary>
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

    /// <summary>A file's contents, also while Excel has it open, which keeps others from opening it the usual way.</summary>
    public static byte[] ReadFile(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var bytes = new MemoryStream();
        file.CopyTo(bytes);
        return bytes.ToArray();
    }

    /// <summary>
    /// The column names and rows, every value as it was written. A column called ID is renamed, because another program's
    /// numbers would clash with row IDs.
    /// </summary>
    public static Feed Read(IReadOnlyList<string[]> rows)
    {
        // Lines with nothing on them are not rows.
        var used = rows.Where(r => r.Any(v => v.Trim().Length > 0)).ToList();
        if (used.Count == 0) throw new InvalidDataException("There is nothing to import.");

        int width = used.Max(r => r.Length);
        while (width > 1 && used.All(r => r.Length < width || r[width - 1].Trim().Length == 0)) width--;

        var names = new List<string>(width);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int c = 0; c < width; c++)
        {
            string header = c < used[0].Length ? string.Join(' ', used[0][c].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : string.Empty;
            if (header.Length == 0) header = $"Column{c + 1}";
            if (RowIds.IsIdColumn(header)) header = "Source ID";
            string name = header;
            for (int i = 2; !taken.Add(name); i++) name = $"{header} {i}";
            names.Add(name);
        }
        return new Feed(names, used.Skip(1)
            .Select(row => Enumerable.Range(0, width).Select(c => c < row.Length ? row[c] : string.Empty).ToArray()).ToList());
    }

    /// <summary>Builds the table. Text that starts with '=' is escaped rather than run as a formula.</summary>
    /// <param name="typedDates">Whether the file says which cells are dates, as a workbook does: those columns are shown as such.</param>
    public static GridModel Build(Feed feed, bool typedDates = false)
    {
        var model = new GridModel();
        model.BeginUpdate();
        for (int c = 0; c < feed.Columns.Count; c++)
        {
            int at = c;
            model.AddColumn(feed.Columns[c]);
            if (feed.Formats.TryGetValue(feed.Columns[c], out var format)) model.SetColumnFormat(c, format);
            else if (typedDates && feed.Rows.Any(r => r[at].Length > 0) &&
                     feed.Rows.All(r => r[at].Length == 0 || ColumnReading.Read(r[at], Reading.YearFirst) == r[at]))
                model.SetColumnFormat(c, ColumnFormat.Date());
        }
        foreach (var row in feed.Rows)
            model.AddRow(row.Select(v => v.StartsWith('=') ? "=" + v : v).ToArray());
        model.EndUpdate();
        return model;
    }

    public static GridModel Build(IReadOnlyList<string[]> rows) => Build(Read(rows));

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
