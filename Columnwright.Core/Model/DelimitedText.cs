using System.Text;

namespace Columnwright;

/// <summary>
/// Rows and cells from delimited text: a block copied from a spreadsheet (tabs) or a CSV file (commas or semicolons).
/// A cell that starts with a quote and has a matching one at its end may hold delimiters, line breaks and doubled quotes;
/// any other quote is an ordinary character.
/// </summary>
internal static class DelimitedText
{
    public static List<string[]> Parse(string text, char delimiter)
    {
        text = TextLines.NormalizeNewlines(text);
        var rows = new List<string[]>();
        var cells = new List<string>();
        int i = 0;
        bool pending = false; // a delimiter was just read, so another cell follows

        while (i < text.Length || pending)
        {
            pending = false;
            cells.Add(ReadCell(text, ref i, delimiter));
            if (i < text.Length && text[i] == delimiter)
            {
                i++;
                pending = true;
                continue;
            }
            i++; // the line break, or past the end
            rows.Add(cells.ToArray());
            cells.Clear();
        }
        return rows;
    }

    /// <summary>
    /// The text for a block of cells, as a spreadsheet puts it on the clipboard. A cell that would be read back differently
    /// is quoted; line breaks inside one are bare line feeds, which is how a spreadsheet tells them from the end of a row.
    /// </summary>
    public static string Write(IEnumerable<IReadOnlyList<string>> rows, char delimiter)
    {
        string Quoted(string cell) =>
            cell.Contains(delimiter) || cell.Contains('\n') || cell.StartsWith('"') ? "\"" + cell.Replace("\"", "\"\"") + "\"" : cell;
        return string.Join("\r\n", rows.Select(row => string.Join(delimiter, row.Select(Quoted))));
    }

    private static string ReadCell(string text, ref int i, char delimiter)
    {
        if (i < text.Length && text[i] == '"')
        {
            var quoted = new StringBuilder();
            for (int j = i + 1; j < text.Length; j++)
            {
                if (text[j] != '"') { quoted.Append(text[j]); continue; }
                if (j + 1 < text.Length && text[j + 1] == '"') { quoted.Append('"'); j++; continue; }
                if (j + 1 < text.Length && text[j + 1] != delimiter && text[j + 1] != '\n') break; // not a quoted cell
                i = j + 1;
                return quoted.ToString();
            }
        }

        int start = i;
        while (i < text.Length && text[i] != delimiter && text[i] != '\n') i++;
        return text[start..i];
    }

    /// <summary>The delimiter a file most likely uses: whichever of comma, semicolon and tab its first line has most of.</summary>
    public static char DetectDelimiter(string text)
    {
        int commas = 0, semicolons = 0, tabs = 0;
        bool quoted = false;
        foreach (char c in text)
        {
            if (c == '"') quoted = !quoted;
            else if (quoted) continue;
            else if (c == '\n') break;
            else if (c == ',') commas++;
            else if (c == ';') semicolons++;
            else if (c == '\t') tabs++;
        }
        if (tabs > commas && tabs > semicolons) return '\t';
        return semicolons > commas ? ';' : ',';
    }
}
