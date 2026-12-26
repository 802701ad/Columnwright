namespace Columnwright;

/// <summary>
/// Text broken into lines of at most so many characters, for the formula bar. Every character belongs to one line (a line
/// break to none), so a place in the text is a line and a column, and the other way round.
/// </summary>
internal static class TextWrap
{
    /// <summary>A line: where it starts in the text, and how many characters it has.</summary>
    public readonly record struct Line(int Start, int Length)
    {
        public int End => Start + Length;
    }

    /// <summary>
    /// Breaks after a space, comma or bracket where there is one in the last two thirds of a line, and otherwise wherever the
    /// line is full. There is always at least one line.
    /// </summary>
    public static List<Line> Wrap(string text, int columns)
    {
        columns = Math.Max(1, columns);
        var lines = new List<Line>();
        for (int start = 0; ;)
        {
            int end = text.IndexOf('\n', start);
            if (end < 0) end = text.Length;
            while (end - start > columns)
            {
                int cut = text.LastIndexOfAny(Breaks, start + columns - 1, columns) + 1;
                if (cut - start <= columns / 3) cut = start + columns;
                lines.Add(new Line(start, cut - start));
                start = cut;
            }
            lines.Add(new Line(start, end - start));
            if (end == text.Length) return lines;
            start = end + 1;
        }
    }

    private static readonly char[] Breaks = { ' ', ',', ';', '(', ')' };

    /// <summary>The line that a caret before the character at <paramref name="index"/> is on.</summary>
    public static int LineOf(IReadOnlyList<Line> lines, int index)
    {
        int line = 0;
        while (line + 1 < lines.Count && lines[line + 1].Start <= index) line++;
        return line;
    }

    /// <summary>The place in the text nearest to a line and column.</summary>
    public static int IndexAt(IReadOnlyList<Line> lines, int line, int column)
    {
        line = Math.Clamp(line, 0, lines.Count - 1);
        // After the last character of a line that was only broken for its length, the caret would be on the next one.
        bool goesOn = line + 1 < lines.Count && lines[line + 1].Start == lines[line].End;
        return lines[line].Start + Math.Clamp(column, 0, Math.Max(0, lines[line].Length - (goesOn ? 1 : 0)));
    }
}