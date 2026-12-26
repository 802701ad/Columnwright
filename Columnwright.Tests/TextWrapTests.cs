namespace Columnwright;

/// <summary>The lines of the formula bar, and finding a place in them.</summary>
internal static class TextWrapTests
{
    public static void Run(Action<string, object?, object?> check)
    {
        string Lines(string text, int columns) =>
            string.Join("|", TextWrap.Wrap(text, columns).Select(l => text.Substring(l.Start, l.Length)));

        check("wrap: short", Lines("=Qty * 2", 20), "=Qty * 2");
        check("wrap: nothing", Lines("", 20), "");
        check("wrap: after a space", Lines("=Qty * [Unit price]", 12), "=Qty * |[Unit price]");
        check("wrap: after a comma or bracket", Lines("=IF(Quantity>1,2,3)", 16), "=IF(Quantity>1,|2,3)");
        check("wrap: no good place", Lines("abcdefghij", 4), "abcd|efgh|ij");
        check("wrap: not after a very short piece", Lines("a bcdefghijkl", 9), "a bcdefgh|ijkl");
        check("wrap: exactly full", Lines("abcd", 4), "abcd");
        check("wrap: lines of its own", Lines("a\nbcdef\n\nz", 4), "a|bcde|f||z");
        check("wrap: ends in a new line", Lines("a\n", 4), "a|");
        check("wrap: no room at all", Lines("abc", 0), "a|b|c");

        // Every character is in one line, in order, whatever the text and width.
        var random = new Random(7);
        int wrong = 0;
        for (int i = 0; i < 2000; i++)
        {
            string text = new(Enumerable.Range(0, random.Next(60)).Select(_ => "ab ,(\n"[random.Next(6)]).ToArray());
            int columns = random.Next(1, 15);
            var lines = TextWrap.Wrap(text, columns);
            if (string.Concat(lines.Select(l => text.Substring(l.Start, l.Length))) != text.Replace("\n", "")) wrong++;
            if (lines.Any(l => l.Length > columns)) wrong++;
            for (int at = 0; at <= text.Length; at++) // a place, as line and column, leads back to itself
            {
                int line = TextWrap.LineOf(lines, at);
                if (TextWrap.IndexAt(lines, line, at - lines[line].Start) != at) wrong++;
            }
        }
        check("wrap: nothing lost, and every place found again", wrong, 0);

        var full = TextWrap.Wrap("abcdefgh\nij", 4);
        check("wrap: past the end of a broken line", TextWrap.IndexAt(full, 0, 99), 3);
        check("wrap: past the end of a real one", TextWrap.IndexAt(full, 1, 99), 8);
        check("wrap: beyond the lines", $"{TextWrap.IndexAt(full, -3, 0)} {TextWrap.IndexAt(full, 9, 9)}", "0 11");

        var watch = System.Diagnostics.Stopwatch.StartNew();
        int count = TextWrap.Wrap(new string('x', 1_000_000), 80).Count;
        Console.WriteLine($"  a million characters in {count:N0} lines: {watch.ElapsedMilliseconds} ms");
        check("wrap: long", count, 12_500);
    }
}