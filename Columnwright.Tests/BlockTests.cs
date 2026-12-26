using System.Globalization;

namespace Columnwright;

/// <summary>What is done to several selected cells or rows at once: clearing, filling, adding up, copying and deleting.</summary>
internal static class BlockTests
{
    private static Action<string, object?, object?> Check = null!;
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Clear();
        ClearLinks();
        Fill();
        Totals();
        Waiting();
        Copy();
        Delete();
        DeleteShown();
        DeleteLinked();
        Scale();
    }

    private static GridModel Sheet(string[] headers, params string[][] rows)
    {
        var m = new GridModel();
        foreach (string h in headers) m.AddColumn(h);
        foreach (var row in rows) m.AddRow(row);
        return m;
    }

    private static string Print(GridModel m) => string.Join(" / ", Enumerable.Range(0, m.RowCount)
        .Select(r => string.Join(",", Enumerable.Range(0, m.ColumnCount).Select(c => m.GetSource(r, c)))));

    private static int[] Rows(int from, int to) => Enumerable.Range(from, to - from + 1).ToArray();

    private static void Clear()
    {
        var m = Sheet(new[] { "Item", "Qty", "Double", "ID" },
            new[] { "a", "1", "", "x" }, new[] { "b", "2", "7", "y" }, new[] { "c", "3", "", "z" });
        m.SetColumnRules(2, "=Qty * 2", null);
        string before = Print(m);
        int told = 0;
        m.CellChanged += (_, _) => told++;

        var changes = m.ClearCells(Rows(0, 1), 1, 3);
        Check("clear: block, but not IDs", Print(m), "a,,,x / b,,,y / c,3,,z");
        Check("clear: listeners told once", told, 1);
        Check("clear: a cell goes back to its column's formula", m.GetCell(1, 2), "0");
        GridModel.Replay(changes, undo: true);
        Check("clear: undone", Print(m), before);
        GridModel.Replay(changes, undo: false);
        Check("clear: redone", Print(m), "a,,,x / b,,,y / c,3,,z");
        Check("clear: nothing left to clear", m.ClearCells(Rows(0, 1), 1, 3).Count, 0);
        Check("clear: rows apart in the table", m.ClearCells(new[] { 2, 0 }, 0, 0).Count + " " + Print(m), "2 ,,,x / b,,,y / ,3,,z");

        var ordered = Sheet(new[] { "Line", "Item" }, new[] { "1", "a" }, new[] { "2", "b" }, new[] { "3", "c" });
        ordered.DeclareRowOrder(TableOrder.Of("Line") with { Numbered = true });
        ordered.ClearCells(Rows(1, 1), 0, 1);
        Check("clear: rows stay where they are, unnumbered", Print(ordered), "1,a / , / 3,c");
    }

    private static void ClearLinks()
    {
        var people = Sheet(new[] { "Name", "Friends", "ID" }, new[] { "Ann", "", "a" }, new[] { "Bob", "", "b" }, new[] { "Cy", "", "c" });
        people.TableName = "People";
        var orders = Sheet(new[] { "Who", "Note" }, new[] { "a", "1" }, new[] { "b", "2" });
        orders.TableName = "Orders";
        var links = new TableLinks();
        links.SetTables(new[] { people, orders });
        people.SetLinks(links);
        orders.SetLinks(links);
        orders.SetColumnFormat(0, ColumnFormat.Link("People"));
        people.SetColumnFormat(1, ColumnFormat.Link("People", several: true, mutual: true));
        people.AddColumn("Orders");
        people.SetColumnFormat(3, ColumnFormat.Backlinks("Orders", "Who"));
        foreach (var write in people.PlanLinks(0, 1, new[] { "b", "c" })) write.Table.SetCell(write.Row, write.Column, write.Value);
        string Friends() => string.Join("/", Rows(0, 2).Select(r => people.GetCell(r, 1)));
        string friends = Friends();
        Check("clear: friends to begin with", friends, "b, c/a/a");

        var changes = people.ClearCells(Rows(0, 1), 0, 3);
        Check("clear: a shared list on both ends", Friends(), "//");
        Check("clear: the rows that link here are left alone", orders.GetCell(0, 0) + people.GetCell(0, 2), "aa");
        GridModel.Replay(changes, undo: true);
        Check("clear: and back", Friends(), friends);

        Check("copy: a link gives its name", orders.CopiedText(0, 0) + "|" + orders.CopiedSource(0, 0), "Ann|a");
        Check("copy: the rows that link here", people.CopiedSource(0, 3), people.GetCell(0, 3));
    }

    private static void Fill()
    {
        var m = Sheet(new[] { "A", "B", "ID" }, new[] { "1", "x", "i" }, new[] { "2", "=A", "j" },
            new[] { "", "", "k" }, new[] { "9", "", "l" }, new[] { "", "", "m" });
        string before = Print(m);
        var changes = m.FillCells(Rows(0, 1), Rows(2, 4), 0, 2, blanksOnly: false);
        Check("fill: a block over and over", Print(m), "1,x,i / 2,=A,j / 1,x,k / 2,=A,l / 1,x,m");
        GridModel.Replay(changes, undo: true);
        Check("fill: undone", Print(m), before);
        m.FillCells(Rows(0, 1), Rows(2, 4), 0, 2, blanksOnly: true);
        Check("fill: only blanks", Print(m), "1,x,i / 2,=A,j / 1,x,k / 9,=A,l / 1,x,m");

        var up = Sheet(new[] { "A" }, new[] { "" }, new[] { "" }, new[] { "" }, new[] { "p" }, new[] { "q" });
        up.FillCells(new[] { 4, 3 }, new[] { 2, 1, 0 }, 0, 0, blanksOnly: false);
        Check("fill: upwards", Print(up), "q / p / q / p / q");
    }

    private static void Totals()
    {
        var m = Sheet(new[] { "Item", "Qty", "Double", "When", "ID" },
            new[] { "a", "1000", "=Qty*2", "2026-01-02", "1" }, new[] { "b", "2.5", "=1/0", "", "2" }, new[] { "", " ", "", "", "" });
        m.SetColumnFormat(3, ColumnFormat.Date());
        string Told(int from, int to, int left, int right) => m.Summarize(Rows(from, to), left, right).Describe(Us);
        Check("sum: a column", Told(0, 2, 1, 1), "Sum: 1,002.5   Average: 501.25   Count: 2");
        Check("sum: text is counted", Told(0, 1, 0, 0), "Count: 2");
        Check("sum: IDs and dates are not added", Told(0, 1, 3, 4), "Count: 3");
        Check("sum: an error is told", Told(0, 1, 2, 2), "Sum: 2,000   Average: 2,000   Count: 2   1 error");
        Check("sum: nothing there", Told(2, 2, 0, 4), "");

        m.SetColumnFormat(1, ColumnFormat.Currency("$"));
        Check("sum: money", Told(0, 1, 1, 1), "Sum: $1,002.50   Average: $501.25   Count: 2");
        Check("sum: money with plain numbers", Told(0, 0, 1, 2), "Sum: 3,000   Average: 1,500   Count: 2");
        m.SetColumnFormat(2, ColumnFormat.Currency("$"));
        Check("sum: money in two columns", Told(0, 0, 1, 2), "Sum: $3,000.00   Average: $1,500.00   Count: 2");
        m.SetColumnFormat(2, ColumnFormat.Currency("\u20AC"));
        Check("sum: two currencies", Told(0, 0, 1, 2), "Sum: 3,000   Average: 1,500   Count: 2");

        var tenths = Sheet(new[] { "n" }, new[] { "0.1" }, new[] { "0.2" });
        Check("sum: as a spreadsheet shows it", tenths.Summarize(Rows(0, 1), 0, 0).Describe(Us), "Sum: 0.3   Average: 0.15   Count: 2");
        var small = Sheet(new[] { "n" }, new[] { "0.00001" }, new[] { "1e300" });
        Check("sum: very small", small.Summarize(new[] { 0 }, 0, 0).Describe(Us), "Sum: 1E-05   Average: 1E-05   Count: 1");
        Check("sum: very large", small.Summarize(new[] { 1 }, 0, 0).Describe(Us), "Sum: 1E+300   Average: 1E+300   Count: 1");
    }

    private static void Waiting()
    {
        var m = Sheet(new[] { "Qty", "Asked", "Uses" }, new[] { "2", "=SQL(\"SELECT ?\", Qty)", "=Asked * 2" }, new[] { "3", "=1/0", "" });
        string Told(int from, int to, int left, int right) => m.Summarize(Rows(from, to), left, right).Describe(Us);
        Check("waiting: a query, and what uses it", $"{m.IsWaiting(0, 1)} {m.IsWaiting(0, 2)}", "True True");
        Check("waiting: not numbers, errors or blanks", $"{m.IsWaiting(0, 0)} {m.IsWaiting(1, 1)} {m.IsWaiting(1, 2)}", "False False False");
        Check("waiting: not counted as errors", Told(0, 0, 0, 2), "Sum: 2   Average: 2   Count: 3   2 not run yet (F9)");
        Check("waiting: beside an error", Told(0, 1, 1, 1), "Count: 2   1 error   1 not run yet (F9)");
        m.SetCell(1, 2, "#SQL?");
        Check("waiting: typed text is only text", m.IsWaiting(1, 2), false);
        SqlExecution.Run(new[] { new TableEntry("T", m) });
        Check("waiting: not after running", Told(0, 0, 0, 2), "Sum: 8   Average: 2.6667   Count: 3");
    }

    private static void Copy()
    {
        var cells = new[] { new[] { "a", "two\nlines", "\"q\" x" }, new[] { "", "tab\there", "say \"hi\"" }, new[] { "", "", "" } };
        string text = DelimitedText.Write(cells, '\t');
        Check("copy: as a spreadsheet writes it", text, "a\t\"two\nlines\"\t\"\"\"q\"\" x\"\r\n\t\"tab\there\"\tsay \"hi\"\r\n\t\t");
        Check("copy: read back the same", string.Join("|", DelimitedText.Parse(text, '\t').Select(r => string.Join(";", r))),
            string.Join("|", cells.Select(r => string.Join(";", r))));
    }

    private static void Delete()
    {
        var m = Sheet(new[] { "A", "B" }, Enumerable.Range(0, 6).Select(i => new[] { "r" + i, i % 2 == 0 ? "=A" : "" }).ToArray());
        m.SetRowHeight(2, 77);
        string before = Print(m);
        int formulas = m.GetFormulaCount(1);
        var gone = m.RemoveRows(new[] { 1, 2, 5 });
        Check("delete: several rows", Print(m) + " " + m.GetFormulaCount(1), "r0,=A / r3, / r4,=A 2");
        m.RestoreRows(gone);
        Check("delete: back", Print(m) + " " + m.GetFormulaCount(1) + " " + m.GetRowHeight(2), before + " " + formulas + " 77");
        Check("delete: calculated again", m.GetCell(2, 1), "r2");

        gone = m.RemoveRows(new[] { 0, 5 });
        m.AddColumn("ID");
        m.RestoreRows(gone);
        Check("delete: back after IDs were added", Print(m), before.Replace(" /", ", /") + ",");
    }

    private static void DeleteShown()
    {
        var m = Sheet(new[] { "A" }, new[] { "3" }, new[] { "1" }, new[] { "2" }, new[] { "5" }, new[] { "4" });
        string Shown() => string.Join(",", Enumerable.Range(0, m.View.Count).Select(i => m.GetCell(m.View.ModelRow(i), 0)));
        m.View.Sort(0, false);
        var gone = m.RemoveRows(Enumerable.Range(1, 2).Select(m.View.ModelRow).ToArray());
        Check("delete: as sorted", Shown() + " " + Print(m), "1,4,5 1 / 5 / 4");
        m.RestoreRows(gone);
        Check("delete: shown where they were", Shown() + " " + Print(m), "1,2,3,4,5 3 / 1 / 2 / 5 / 4");

        m.View.Clear();
        m.View.Filter(0, new[] { "1", "5" });
        gone = m.RemoveRows(new[] { m.View.ModelRow(0), m.View.ModelRow(1) });
        Check("delete: all that a filter shows", Shown() + " " + m.View.IsFiltered, "3,2,4 False");
        m.RestoreRows(gone);
        Check("delete: and back", Shown(), "3,1,2,5,4");
    }

    private static void DeleteLinked()
    {
        var m = Sheet(new[] { "Name", "Boss", "ID" }, new[] { "a", "", "1" }, new[] { "b", "1", "2" }, new[] { "c", "1", "3" }, new[] { "d", "3", "4" });
        m.TableName = "Staff";
        var links = new TableLinks();
        links.SetTables(new[] { m });
        m.SetLinks(links);
        m.SetColumnFormat(1, ColumnFormat.Link("Staff"));
        Check("delete: links from other rows", m.CountLinksTo(new[] { 0 }), 2);
        Check("delete: not from the rows that go too", m.CountLinksTo(new[] { 0, 1, 2 }), 1);
        Check("delete: none", m.CountLinksTo(new[] { 1, 3 }), 0);
    }

    private static void Scale()
    {
        var m = new GridModel();
        for (int c = 0; c < 6; c++) m.AddColumn("C" + c);
        m.BeginUpdate();
        for (int r = 0; r < 50_000; r++) m.AddRow(r.ToString(), "x" + r, "1.5", "", "y", "=C0+1");
        m.EndUpdate();
        var all = Rows(0, m.RowCount - 1);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Check("scale: sum", m.Summarize(all, 2, 2).Describe(Us), "Sum: 75,000   Average: 1.5   Count: 50,000");
        var gone = m.RemoveRows(all[1000..]);
        m.RestoreRows(gone);
        GridModel.Replay(m.ClearCells(all, 0, 5), undo: true);
        m.FillCells(Rows(0, 1), Rows(2, m.RowCount - 1), 0, 5, blanksOnly: false);
        Check("scale: all of it", m.GetCell(49_999, 5) + " " + (watch.ElapsedMilliseconds < 6000), "2 True");
        Console.WriteLine($"  blocks of 50,000 rows: {watch.ElapsedMilliseconds} ms");
    }
}
