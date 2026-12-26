namespace Columnwright;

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
        Replacing();
    }

    private static void Replacing()
    {
        string Rows(GridModel t) => string.Join(" ", Enumerable.Range(0, t.RowCount).Select(r => string.Join(",", Enumerable.Range(0, t.ColumnCount).Select(c => t.GetSource(r, c)))));
        var m = Sheet(new[] { "Item", "Qty", "Double" }, new[] { "Red red", "12", "=Qty * 2" }, new[] { "blue", "24", "" }, new[] { "bored", "1", "=Qty" });
        string before = Rows(m);
        Check("replace: all of it in a cell, whatever the capitals", Finder.Replaced(m, 0, 0, "RED", "tan"), "tan tan");
        Check("replace: not there", Finder.Replaced(m, 1, 0, "red", "tan"), null);
        Check("replace: not in a formula, nor its result", $"{Finder.Replaced(m, 0, 2, "Qty", "x")}{Finder.Replaced(m, 0, 2, "24", "x")}", "");
        Check("replace: nothing to look for", Finder.Replaced(m, 0, 0, "", "x"), null);
        Check("replace: where it comes from", $"{Finder.ComesFrom(m, 0, 2, "24")} {Finder.ComesFrom(m, 1, 1, "24")}", "formulas ");

        var changes = m.ReplaceIn(Finder.InTable(m, "2"), "2", "3");
        Check("replace: cells", Rows(m), "Red red,13,=Qty * 2 blue,34, bored,1,=Qty");
        Check("replace: calculates", m.GetCell(0, 2), "26");
        Check("replace: how many", changes.Count, 2);
        GridModel.Replay(changes, undo: true);
        Check("replace: undone", Rows(m), before);
        Check("replace: taken out", m.ReplaceIn(Finder.InTable(m, "red"), "red", "").Count + Rows(m), "2 ,12,=Qty * 2 blue,24, bo,1,=Qty");
        Check("replace: by the same", m.ReplaceIn(Finder.InTable(m, "blue"), "blue", "blue").Count, 0);

        var f = Sheet(new[] { "When", "Price", "Sum", "ID" }, new[] { "2025-03-04", "1200", "", "3f2b9c1e-7a4d-4e8b-9c0f-5d6a1b2e3c4f" }, new[] { "2025-05-06", "7", "9", "" });
        f.SetColumnFormat(0, ColumnFormat.Date("yyyy/MM/dd"));
        f.SetColumnFormat(1, ColumnFormat.Currency("$"));
        f.SetColumnRules(2, "=Price + 1", null);
        Check("replace: in a date", f.ReplaceIn(Finder.InTable(f, "2025"), "2025", "2026").Count + f.GetDisplay(0, 0), "22026/03/04");
        Check("replace: what only the format shows", $"{Finder.InTable(f, "$").Count} {Finder.ComesFrom(f, 0, 1, "$")} {f.ReplaceIn(Finder.InTable(f, "$"), "$", "x").Count}", "2 column formats 0");
        Check("replace: a column's formula", Finder.ComesFrom(f, 0, 2, "1201"), "formulas");
        Check("replace: a cell with its own value there", Finder.Replaced(f, 1, 2, "9", "8"), "8");
        Check("replace: an ID", $"{Finder.ComesFrom(f, 0, 3, "3f2b9c1e")} {f.ReplaceIn(Finder.InTable(f, "3f2b9c1e"), "3f2b9c1e", "0").Count}", "IDs 0");
        f.ReplaceIn(Finder.InTable(f, "9"), "9", "=Price + 1");
        Check("replace: back to the column's formula", f.FollowsColumnFormula(1, 2), true);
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