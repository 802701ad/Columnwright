namespace Columnwright;

/// <summary>
/// Helpers for text whose line breaks are stored as '\n' (grid cell values and the cell editor's buffer).
/// </summary>
public static class TextLines
{
    /// <summary>Converts "\r\n" and lone '\r' to '\n'.</summary>
    public static string NormalizeNewlines(string s) => s.Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>Number of lines in the text; an empty string is one line.</summary>
    public static int CountLines(string s)
    {
        int n = 1;
        foreach (char ch in s)
            if (ch == '\n') n++;
        return n;
    }

    /// <summary>Length in characters of the longest line.</summary>
    public static int LongestLine(string s)
    {
        int best = 0, current = 0;
        foreach (char ch in s)
        {
            if (ch == '\n') { best = Math.Max(best, current); current = 0; }
            else current++;
        }
        return Math.Max(best, current);
    }
}
