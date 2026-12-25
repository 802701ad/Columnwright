namespace Exceler;

/// <summary>Ctrl+F: which cells and texts are found, and going from one to the next.</summary>
internal static class FinderTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Cells();
        Shown();
        Stepping();
        Text();
        Stamps();
        Scale();
    }

    private static GridModel Sheet(string[] headers, params string[][] rows)
    {
        var m = new GridModel();
        foreach (string h in headers) m.AddColumn(h);
        foreach (var row in rows) m.AddRow(row);
        return m;
    }

    private static string Found(GridModel m, string what) =>
        string.Join(" ", Finder.InTable(m, what).Select(p => Finder.CellAt(m, p)).Select(c => $"{c.Row}{c.Column}"));

    private static void Cells()
    {
        var m = Sheet(new[] { "Item", "Qty", "Double" }, new[] { "Widget", "12", "=Qty * 2" }, new[] { "gadget\nblue", "5", "=1/0" }, new[] { "", "24", "==x" });
        Check("find: whatever the capitals", Found(m, "GET"), "00 10");
        Check("find: along the rows, results of formulas too", Found(m, "24"), "02 21");
        Check("find: not the formula itself", Found(m, "Qty"), "");
        Check("find: an error", Found(m, "#DIV"), "12");
        Check("find: a later line of a cell", Found(m, "blue"), "10");
        Check("find: text that looks like a formula", Found(m, "=x"), "22");
        Check("find: nothing asked for", Found(m, ""), "");
        Check("find: an empty table", Found(new GridModel(), "a"), "");

        m.SetColumnFormat(1, ColumnFormat.Date("yyyy/MM"));
        m.SetCell(0, 1, "2025-03-04");
        Check("find: as formatted", Found(m, "2025/03"), "01");
        Check("find: as stored", Found(m, "2025-03-04"), "01");

        var ids = Sheet(new[] { "Item", "ID" }, new[] { "a", "3f2b9c1e-7a4d-4e8b-9c0f-5d6a1b2e3c4f" }, new[] { "3f", "rate-3f" });
        Check("find: not a scrap of a random ID", Found(ids, "3f"), "10 11");
        Check("find: an ID by its start", Found(ids, "3F2B9C1E"), "01");
    }

    private static void Shown()
    {
        var m = Sheet(new[] { "Item", "Qty" }, new[] { "ab", "1" }, new[] { "abc", "3" }, new[] { "abcd", "2" });
        m.View.Sort(1, true);
        Check("find: in the order shown", Found(m, "ab"), "10 20 00");
        m.View.Clear();
        m.View.Filter(1, new[] { "1", "2" });
        Check("find: only rows that show", Found(m, "ab"), "00 20");
    }

    private static void Stepping()
    {
        var found = new List<long> { 3, 7, 9 };
        string Go(long from, bool forward, bool orHere = false) => Finder.Step(found, from, forward, orHere).ToString();
        Check("step: on", Go(3, true) + Go(4, true) + Go(0, true), "110");
        Check("step: round the end", Go(9, true) + Go(20, true), "00");
        Check("step: back", Go(9, false) + Go(8, false) + Go(20, false), "112");
        Check("step: round the start", Go(3, false) + Go(0, false), "22");
        Check("step: here will do", Go(7, true, true) + Go(7, false, true) + Go(8, true, true), "112");
        Check("step: nothing found", Finder.Step(new List<long>(), 5, true), -1);
        Check("step: the only one", Finder.Step(new List<long> { 5 }, 5, true) + Finder.Step(new List<long> { 5 }, 5, false), 0);
    }

    private static void Text()
    {
        Check("find: in text", string.Join(" ", Finder.InText("Net = net\r\nNET", "net")), "0 6 11");
        Check("find: in text, not overlapping", string.Join(" ", Finder.InText("aaaa", "aa")), "0 2");
        Check("find: in text, nothing asked for", Finder.InText("abc", "").Count, 0);
    }

    private static void Stamps()
    {
        var m = Sheet(new[] { "Item", "Qty" }, new[] { "a", "1" }, new[] { "b", "2" }, new[] { "c", "3" });
        var last = m.ShownStamp;
        bool Changed() { var now = m.ShownStamp; bool differs = now != last; last = now; return differs; }
        Finder.InTable(m, "a");
        Check("stamp: searching changes nothing", Changed(), false);
        m.SetCell(0, 0, "x"); Check("stamp: a cell", Changed(), true);
        m.View.Sort(1, true); Check("stamp: a sort", Changed(), true);
        m.View.Filter(1, new[] { "1" }); Check("stamp: a filter", Changed(), true);
        m.View.Clear(); Check("stamp: cleared", Changed(), true);
        m.SetColumnFormat(1, ColumnFormat.Date("yyyy")); Check("stamp: a format", Changed(), true);
        m.AddRow("d", "4"); Check("stamp: a row", Changed(), true);
        m.RemoveRow(0); Check("stamp: a row gone", Changed(), true);
        m.AddColumn("More"); Check("stamp: a column", Changed(), true);
        m.MoveRow(0, 1); Check("stamp: a row moved", Changed(), true);
    }

    private static void Scale()
    {
        var m = new GridModel();
        m.BeginUpdate();
        for (int c = 0; c < 10; c++) m.AddColumn("K" + c);
        for (int r = 0; r < 50_000; r++) m.AddRow(Enumerable.Range(0, 10).Select(c => (r * c).ToString()).ToArray());
        m.EndUpdate();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int count = Finder.InTable(m, "4999").Count;
        Console.WriteLine($"  found {count:N0} of 500,000 cells: {watch.ElapsedMilliseconds} ms");
        Check("find: many cells", count > 0, true);
    }
}