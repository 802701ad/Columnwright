using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Columnwright;

/// <summary>
/// Reads what the cells of an Excel workbook (.xlsx, .xlsm) hold: results rather than formulas, dates as yyyy-mm-dd, and
/// numbers as stored rather than as formatted. Nothing in the file is run, and nothing is written.
/// </summary>
/// <exception cref="FormatException">Every problem with the file is reported as one of these.</exception>
internal sealed class XlsxReader
{
    /// <summary>The most characters of one part that are read, so that a small file can't unpack into all of memory.</summary>
    private const long MaxCharacters = 500_000_000;

    private enum Shown { Plain, Date, Time, Elapsed }

    // Excel numbers days from here; the last one it has is 31 December 9999.
    private static readonly DateTime Epoch = new(1899, 12, 30);
    private const double LastDay = 2958465;

    private sealed record Sheet(string Name, string Part, bool Visible);

    private readonly byte[] _bytes;
    private readonly List<Sheet> _sheets = new();
    private readonly List<string> _strings = new();
    private readonly List<Shown> _styles = new();
    private readonly bool _from1904;

    /// <summary>The names of the sheets with cells that Excel shows.</summary>
    public IReadOnlyList<string> Sheets => _sheets.Where(s => s.Visible).Select(s => s.Name).ToList();

    /// <summary>Whether a file is a ZIP archive, as a workbook is, or one of the older kinds that can't be read.</summary>
    public static bool IsWorkbook(byte[] bytes) => StartsWith(bytes, 0x50, 0x4B, 0x03, 0x04) || IsOldWorkbook(bytes);

    // Both an .xls file and a workbook with a password start like this.
    private static bool IsOldWorkbook(byte[] bytes) => StartsWith(bytes, 0xD0, 0xCF, 0x11, 0xE0);

    private static bool StartsWith(byte[] bytes, params byte[] start) => bytes.AsSpan().StartsWith(start);

    public XlsxReader(byte[] bytes)
    {
        if (IsOldWorkbook(bytes))
            throw new FormatException("This is an old .xls workbook, or one with a password. Open it in Excel and save it as " +
                "an .xlsx workbook without a password.");
        if (!IsWorkbook(bytes))
            throw new FormatException("This is not an Excel workbook (.xlsx)." +
                IncomingData.Received(IncomingData.Decode(bytes[..Math.Min(bytes.Length, 1000)]), "xlsx"));
        _bytes = bytes;

        _from1904 = Guard(() =>
        {
            using var zip = Open();
            string workbookPart = Relations(zip, string.Empty).FirstOrDefault(r => r.Type.EndsWith("/officeDocument", StringComparison.Ordinal)).Target
                ?? throw new FormatException("This file is not an Excel workbook.");
            if (workbookPart.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                throw new FormatException("This is a binary workbook (.xlsb). Open it in Excel and save it as .xlsx.");

            var relations = Relations(zip, workbookPart);
            var workbook = Load(zip, workbookPart) ?? throw new FormatException("This file is not an Excel workbook.");
            foreach (var sheet in workbook.Descendants().Where(e => e.Name.LocalName == "sheet"))
            {
                // The attribute r:id; sheetId is another.
                string? id = sheet.Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value;
                var relation = relations.FirstOrDefault(r => r.Id == id);
                if (relation.Target == null || !relation.Type.EndsWith("/worksheet", StringComparison.Ordinal)) continue; // a chart
                _sheets.Add(new Sheet(Attribute(sheet, "name") ?? "Sheet", relation.Target, Attribute(sheet, "state") is null or "visible"));
            }
            if (_sheets.Count == 0) throw new FormatException("The workbook has no sheets with cells.");

            string? Part(string type) => relations.FirstOrDefault(r => r.Type.EndsWith(type, StringComparison.Ordinal)).Target;
            if (Part("/sharedStrings") is { } strings && Load(zip, strings) is { } texts)
                _strings.AddRange(texts.Elements().Where(e => e.Name.LocalName == "si").Select(Text));
            if (Part("/styles") is { } styles && Load(zip, styles) is { } looks) ReadStyles(looks);

            string? date1904 = workbook.Elements().Where(e => e.Name.LocalName == "workbookPr").Select(e => Attribute(e, "date1904")).FirstOrDefault();
            return date1904 is "1" or "true";
        });
    }

    /// <summary>
    /// The rows of a sheet that hold something, headings first, all equally long. Columns with nothing in them are left
    /// out, and so are the lines of a title above the headings: those with one cell filled in, before the first with more.
    /// </summary>
    /// <param name="name">The sheet, or blank for the first.</param>
    public List<string[]> Read(string name = "")
    {
        name = name.Trim();
        var sheet = name.Length == 0
            ? _sheets.FirstOrDefault(s => s.Visible) ?? _sheets[0]
            : _sheets.FirstOrDefault(s => s.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
              ?? throw new FormatException($"The workbook has no sheet called '{name}'. It has: {string.Join(", ", _sheets.Select(s => s.Name))}.");

        var rows = Guard(() => ReadCells(sheet));
        int start = rows.FindIndex(r => r.Count > 1);
        if (start > 0) rows.RemoveRange(0, start);

        var columns = rows.SelectMany(r => r.Keys).Distinct().Order().ToList();
        return rows.Select(r => columns.Select(c => r.GetValueOrDefault(c, string.Empty)).ToArray()).ToList();
    }

    private List<Dictionary<int, string>> ReadCells(Sheet sheet)
    {
        using var zip = Open();
        using var stream = Find(zip, sheet.Part)?.Open() ?? throw new FormatException($"The sheet '{sheet.Name}' is missing from the workbook.");
        using var reader = XmlReader.Create(stream, Settings);

        var rows = new List<Dictionary<int, string>>();
        int uncalculated = 0;
        string firstUncalculated = string.Empty;
        while (!reader.EOF)
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "row")
            {
                reader.Read();
                continue;
            }
            var row = (XElement)XNode.ReadFrom(reader); // moves past it
            var cells = new Dictionary<int, string>();
            int next = 0;
            foreach (var cell in row.Elements().Where(e => e.Name.LocalName == "c"))
            {
                string? place = Attribute(cell, "r");
                int column = place == null ? next : ColumnOf(place);
                next = column + 1;
                if (Child(cell, "f") != null && Child(cell, "v") == null)
                {
                    if (uncalculated++ == 0) firstUncalculated = place ?? "a cell";
                    continue;
                }
                string value = Value(cell);
                if (value.Trim().Length > 0) cells[column] = value;
            }
            if (cells.Count > 0) rows.Add(cells);
        }

        // Blanks in their place would look like data that isn't there.
        if (uncalculated > 0)
            throw new FormatException($"The sheet '{sheet.Name}' has formulas without results ({uncalculated:N0}, the first in {firstUncalculated}), " +
                "because the program that made it didn't calculate them. Open it in Excel, save it, and try again.");
        return rows;
    }

    // ── Cells ───────────────────────────────────────────────────────────

    private string Value(XElement cell)
    {
        string stored = Child(cell, "v")?.Value ?? string.Empty;
        switch (Attribute(cell, "t"))
        {
            case "s":
                return int.TryParse(stored, NumberStyles.None, CultureInfo.InvariantCulture, out int index) && index < _strings.Count
                    ? _strings[index]
                    : throw new FormatException("The workbook is damaged: a cell refers to a text that isn't there.");
            case "inlineStr":
                return Child(cell, "is") is { } inline ? Text(inline) : string.Empty;
            case "str":
                return Unescape(stored);
            case "b":
                return stored == "1" ? "TRUE" : "FALSE";
            case "e":
                return stored;
            case "d":
                return ReadDate(stored) ?? stored;
        }

        if (!double.TryParse(stored, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return stored;
        var shown = int.TryParse(Attribute(cell, "s"), NumberStyles.None, CultureInfo.InvariantCulture, out int style) && style < _styles.Count
            ? _styles[style]
            : Shown.Plain;
        return (shown == Shown.Plain ? null : Moment(number, shown)) ?? Plain(number, stored);
    }

    /// <summary>A number as the 15 digits Excel shows, so that 0.1 + 0.2 is 0.3, and never with an exponent if it can be helped.</summary>
    private static string Plain(double number, string stored)
    {
        if (stored.Length <= 15 && stored.All(c => char.IsAsciiDigit(c) || c is '.' or '-')) return stored;
        string digits = number.ToString("G15", CultureInfo.InvariantCulture);
        return digits.Contains('E') && decimal.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal exact) && exact != 0
            ? exact.ToString(CultureInfo.InvariantCulture)
            : digits;
    }

    private string? Moment(double serial, Shown shown)
    {
        if (serial < 0) return null;
        double seconds = Math.Round(serial * 86400);
        if (shown == Shown.Elapsed)
        {
            var (hours, rest) = Math.DivRem((long)seconds, 3600L);
            return $"{hours}:{rest / 60:00}" + (rest % 60 == 0 ? string.Empty : $":{rest % 60:00}");
        }
        if (seconds < 86400)
            return shown == Shown.Time ? TimeOnly.FromTimeSpan(TimeSpan.FromSeconds(seconds)).ToString(seconds % 60 == 0 ? "HH:mm" : "HH:mm:ss", CultureInfo.InvariantCulture) : null;

        if (_from1904) seconds += 1462 * 86400.0;
        else if (seconds < 60 * 86400.0) seconds += 86400; // Excel counts a 29 February 1900 that never was
        double day = seconds / 86400;
        return day <= LastDay + 1 ? IncomingData.IsoDate(Epoch.AddSeconds(seconds)) : null;
    }

    /// <summary>The text of a shared or inline string, whose parts may each have a font of their own. Reading aids are left out.</summary>
    private static string Text(XElement element) => Unescape(string.Concat(element.Elements()
        .Select(e => e.Name.LocalName switch
        {
            "t" => e.Value,
            "r" => string.Concat(e.Elements().Where(t => t.Name.LocalName == "t").Select(t => t.Value)),
            _ => string.Empty
        })));

    // A cell of type "d" holds a date written the ISO way.
    private static string? ReadDate(string text)
    {
        var match = Regex.Match(text.Trim(), @"^(\d{4})-(\d{1,2})-(\d{1,2})(?:T(\d{1,2}):(\d{2})(?::(\d{2})(?:\.\d+)?)?)?$");
        if (!match.Success) return null;
        int Part(int i) => match.Groups[i].Success ? int.Parse(match.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
        try
        {
            return IncomingData.IsoDate(new DateTime(Part(1), Part(2), Part(3), Part(4), Part(5), Part(6)));
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    // Characters XML can't hold are written _x000D_.
    private static string Unescape(string text) =>
        (text.Contains("_x", StringComparison.Ordinal)
            ? Regex.Replace(text, "_x([0-9A-Fa-f]{4})_", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString())
            : text).ReplaceLineEndings("\n");

    private static int ColumnOf(string place)
    {
        int column = 0;
        foreach (char c in place)
        {
            if (!char.IsAsciiLetter(c)) break;
            column = column * 26 + (char.ToUpperInvariant(c) - 'A' + 1);
        }
        return column - 1;
    }

    // ── Number formats ──────────────────────────────────────────────────

    private void ReadStyles(XElement styles)
    {
        var codes = styles.Descendants().Where(e => e.Name.LocalName == "numFmt" && e.Parent!.Name.LocalName == "numFmts")
            .GroupBy(e => Attribute(e, "numFmtId") ?? string.Empty)
            .ToDictionary(g => g.Key, g => Attribute(g.Last(), "formatCode") ?? string.Empty);
        var formats = styles.Elements().FirstOrDefault(e => e.Name.LocalName == "cellXfs");
        if (formats == null) return;
        foreach (var format in formats.Elements())
        {
            string id = Attribute(format, "numFmtId") ?? "0";
            _styles.Add(codes.TryGetValue(id, out string? code) ? KindOf(code) : BuiltIn(id));
        }
    }

    private static Shown BuiltIn(string id) => int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out int n)
        ? n switch
        {
            (>= 14 and <= 17) or 22 or (>= 27 and <= 36) or (>= 50 and <= 58) => Shown.Date,
            (>= 18 and <= 21) or 45 or 47 => Shown.Time,
            46 => Shown.Elapsed,
            _ => Shown.Plain
        }
        : Shown.Plain;

    /// <summary>What a number format shows, going by its letters outside quotes, colours and the like.</summary>
    private static Shown KindOf(string code)
    {
        if (code.Equals("General", StringComparison.OrdinalIgnoreCase)) return Shown.Plain;
        code = Regex.Replace(code, "\"[^\"]*\"|\\\\.|_.|\\*.", string.Empty).Split(';')[0];
        if (Regex.IsMatch(code, @"\[(h+|m+|s+)\]", RegexOptions.IgnoreCase)) return Shown.Elapsed;
        code = Regex.Replace(code, @"\[[^\]]*\]|AM/PM|A/P", string.Empty, RegexOptions.IgnoreCase).ToLowerInvariant();
        if (code.IndexOfAny(new[] { 'd', 'y' }) >= 0) return Shown.Date;
        if (code.IndexOfAny(new[] { 'h', 's' }) >= 0) return Shown.Time;
        return code.Contains('m') ? Shown.Date : Shown.Plain;
    }

    // ── The package ─────────────────────────────────────────────────────

    private static readonly XmlReaderSettings Settings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxCharacters
    };

    private ZipArchive Open() => new(new MemoryStream(_bytes, writable: false), ZipArchiveMode.Read);

    private static T Guard<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or EndOfStreamException or UriFormatException)
        {
            throw new FormatException("The workbook can't be read; it may be damaged. " + ex.Message, ex);
        }
    }

    private static ZipArchiveEntry? Find(ZipArchive zip, string part) =>
        zip.Entries.FirstOrDefault(e => e.FullName.Equals(part, StringComparison.OrdinalIgnoreCase));

    private static XElement? Load(ZipArchive zip, string part)
    {
        using var stream = Find(zip, part)?.Open();
        if (stream == null) return null;
        using var reader = XmlReader.Create(stream, Settings);
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace).Root;
    }

    /// <summary>What a part refers to; a blank part is the package itself.</summary>
    private static List<(string Id, string Type, string? Target)> Relations(ZipArchive zip, string part)
    {
        int slash = part.LastIndexOf('/') + 1;
        string folder = part[..slash];
        var root = Load(zip, $"{folder}_rels/{part[slash..]}.rels");
        if (root == null) return new();

        var at = new Uri("http://package/" + folder);
        return root.Elements()
            .Where(e => Attribute(e, "TargetMode") != "External")
            .Select(e => (Attribute(e, "Id") ?? string.Empty, Attribute(e, "Type") ?? string.Empty,
                (string?)Uri.UnescapeDataString(new Uri(at, Attribute(e, "Target") ?? string.Empty).AbsolutePath).TrimStart('/')))
            .ToList();
    }

    private static string? Attribute(XElement element, string name) => element.Attribute(name)?.Value;

    private static XElement? Child(XElement element, string name) => element.Elements().FirstOrDefault(e => e.Name.LocalName == name);
}
