namespace Columnwright;

/// <summary>Sorting and filtering: what is shown, and that the table itself is left alone.</summary>
internal static class RowViewTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Sorting();
        Clicking();
        Filtering();
        Changes();
        Searching();
        FillingAndPasting();
        Copying();
        GoingBack();
    }

    private static GridModel Sheet()
    {
        var model = new GridModel();
        foreach (var column in new[] { "Name", "Qty" }) model.AddColumn(column);
        foreach (var row in new[] { new[] { "pear", "10" }, new[] { "apple", "9" }, new[] { "fig", "" }, new[] { "Apple", "100" } })
            model.AddRow(row);
        return model;
    }

    private static string Shown(GridModel model, int column = 0) =>
        string.Join("|", Enumerable.Range(0, model.View.Count).Select(v => model.GetCell(model.View.ModelRow(v), column)));

    private static void Sorting()
    {
        var m = Sheet();
        m.View.Sort(1, false);
        Check("view: numbers sort as numbers, blanks last", Shown(m, 1), "9|10|100|");
        m.View.Sort(1, true);
        Check("view: blanks stay last descending", Shown(m, 1), "100|10|9|");
        m.View.Sort(0, false);
        Check("view: the earlier sort breaks ties", Shown(m, 1), "100|9||10");
        Check("view: the table is not reordered", m.GetCell(0, 0), "pear");
        Check("view: positions", m.View.ViewRow(0), 3);
        m.View.ClearSort();
        Check("view: cleared", m.View.IsActive, false);

        m = new GridModel();
        m.AddColumn("Period");
        foreach (var period in new[] { "Year 10", "Year 2", "year 1", "Year 11", "Total", "Year 02", "" }) m.AddRow(period);
        m.View.Sort(0, false);
        Check("view: numbers inside text sort by value", Shown(m), "Total|year 1|Year 02|Year 2|Year 10|Year 11|");
        m.View.Sort(0, true);
        Check("view: and descending", Shown(m), "Year 11|Year 10|Year 2|Year 02|year 1|Total|");
        Check("view: filter choices in the same order", string.Join("|", m.View.FilterChoices(0)),
            "Total|year 1|Year 02|Year 2|Year 10|Year 11|");
    }

    /// <summary>What clicks on the column headers do; + is with Shift.</summary>
    private static void Clicking()
    {
        GridModel m = Sheet();
        string Click(int column, bool add = false)
        {
            m.View.ClickSort(column, add);
            return string.Join(" ", m.View.Sorts.Select(s => (s.Descending ? "-" : "+") + m.Columns[s.Column].Header));
        }

        Check("click: up, down, off", $"{Click(1)}, {Click(1)}, {Click(1)}.", "+Qty, -Qty, .");
        Check("click: off shows the table as it is", m.View.IsActive, false);
        Check("click: another column replaces the sort", $"{Click(1)}, {Click(0)}", "+Qty, +Name");
        Check("click: Shift adds a column", $"{Click(1, true)}, {Click(1, true)}", "+Name +Qty, +Name -Qty");
        Check("click: which decides between equal values", Shown(m, 1), "100|9||10");
        Check("click: Shift takes it out again", Click(1, true), "+Name");
        Check("click: Shift on the first column", Click(1) + ", " + Click(1, true), "+Qty, -Qty");
        Check("click: Shift alone sorts", Click(1, true) + Click(1, true), "+Qty");
        Check("click: a filter stays", ((Func<bool>)(() => { m.View.Filter(0, new[] { "fig" }); Click(1); Click(1); return m.View.IsFiltered && !m.View.IsSorted; }))(), true);

        m = Sheet();
        m.AddColumn("Note");
        Check("click: nothing to sort by", Click(2), "");
        Check("click: which leaves another sort alone", Click(1) + "," + Click(2), "+Qty,+Qty");

        m = Sheet();
        m.DeclareRowOrder(TableOrder.Of("Qty"));
        Check("click: the table's own column goes the other way at once", $"{Click(1)},{Click(1)}.", "-Qty,.");
        Check("click: and is the way back from another", $"{Click(0)},{Click(1)}.", "+Name,.");
        m.DeclareRowOrder(TableOrder.Of("Qty") with { LastFirst = true });
        Check("click: likewise with the last rows first", $"{Click(1)},{Click(1)}.", "+Qty,.");
    }

    private static void Filtering()
    {
        var m = Sheet();
        Check("view: choices once each, sorted", string.Join("|", m.View.FilterChoices(0)), "apple|fig|pear");
        m.View.Filter(0, new[] { "apple" });
        Check("view: filtered, ignoring case", Shown(m, 1), "9|100");
        Check("view: hidden row", m.View.ViewRow(0), -1);
        Check("view: other columns offer what is left", string.Join("|", m.View.FilterChoices(1)), "9|100");
        Check("view: its own column offers everything", m.View.FilterChoices(0).Count, 3);
        m.View.Reveal(2);
        Check("view: revealed in table order", Shown(m), "apple|fig|Apple");
        m.View.Filter(0, null);
        Check("view: filter removed", m.View.Count, 4);
    }

    private static void Changes()
    {
        var m = Sheet();
        m.View.Sort(1, false);
        m.SetCell(1, 1, "500");
        Check("view: an edit does not move the row", Shown(m, 0), "apple|pear|Apple|fig");
        m.View.Apply();
        Check("view: reapplied", Shown(m, 0), "pear|Apple|apple|fig");
        m.InsertRow(0, "kiwi", "1");
        Check("view: a new row is shown", Shown(m, 0), "pear|Apple|apple|fig|kiwi");
        m.View.Place(0, 1);
        Check("view: and can be placed", Shown(m, 0), "pear|kiwi|Apple|apple|fig");
        m.RemoveRow(1);
        Check("view: a removed row goes", Shown(m, 0), "kiwi|Apple|apple|fig");
        m.InsertColumn(0, "New");
        Check("view: the sort follows its column", m.View.SortDirection(2), false);
        m.RemoveColumn(2);
        Check("view: dropping the column drops its sort", m.View.IsActive, false);

        m = Sheet();
        m.View.Filter(0, new[] { "pear" });
        m.RemoveRow(0);
        Check("view: never left empty", m.View.Count, 3);

        // Each step filters again, as a filter that lost its column would go on showing the right rows until then.
        m = Sheet();
        m.View.Filter(1, new[] { "9", "100" });
        string Filtered()
        {
            m.View.Apply();
            var columns = Enumerable.Range(0, m.ColumnCount).Where(m.View.IsColumnFiltered).Select(c => m.Columns[c].Header);
            return string.Join(",", columns) + " " + Shown(m, m.ColumnCount - 1);
        }
        m.InsertColumn(0, "New");
        Check("view: the filter follows its column", Filtered(), "Qty 9|100");
        m.RemoveColumn(0);
        Check("view: and back", Filtered(), "Qty 9|100");
        m.RemoveColumn(1);
        Check("view: dropping the column drops its filter", $"{m.View.IsFiltered} {m.View.Count}", "False 4");
    }

    private static void Searching()
    {
        Check("view: contains", RowView.Matches("Pineapple", "apple"), true);
        Check("view: greater, as numbers", RowView.Matches("100", ">9"), true);
        Check("view: a blank is not less than a number", RowView.Matches("", "<5"), false);
        Check("view: not equal", RowView.Matches("done", "<>done"), false);
        Check("view: half typed", RowView.Matches("x", ">"), true);
        Check("view: greater, as the column sorts", RowView.Matches("Year 10", ">Year 2"), true);
        Check("view: leading zeros are not equal", RowView.Matches("Year 02", "=Year 2"), false);
    }

    private static void FillingAndPasting()
    {
        var m = Sheet();
        Check("view: fill only what is shown", string.Join(",", m.FillTargets(1, 1, new[] { 1, 3 }, false)), "3");
        m.View.Filter(0, new[] { "apple" });
        m.PasteBlock(1, 1, new[] { new[] { "1" }, new[] { "2" }, new[] { "3" } }, targets: new[] { 1, 3, 4 });
        Check("view: pasted into the rows shown", string.Join("|", Enumerable.Range(0, 5).Select(r => m.GetCell(r, 1))), "10|1||2|3");
        Check("view: a row added by a paste is shown", m.View.ViewRow(4), 2);
    }

    private static void Copying()
    {
        var m = Sheet();
        m.View.Filter(0, new[] { "apple", "pear" });
        m.View.Sort(1, true);
        var copy = m.Clone();
        copy.View.CopyFrom(m.View);
        Check("view copy: the same rows in the same places", Shown(copy, 1), Shown(m, 1));
        m.View.Clear();
        Check("view copy: on its own", $"{copy.View.IsFiltered} {copy.View.IsSorted} {copy.View.Count}", "True True 3");
        copy.View.ClearSort();
        Check("view copy: it can be changed", Shown(copy), "pear|apple|Apple");
    }

    /// <summary>The list of changes that Ctrl+Z and Ctrl+Y go through.</summary>
    private static void GoingBack()
    {
        var changes = new ChangeHistory<string>();
        string now = "A";
        void To(string next) { changes.Add(now); now = next; }
        bool Back() { if (changes.Undo(_ => now) is not { } to) return false; now = to; return true; }
        bool Forward() { if (changes.Redo(_ => now) is not { } to) return false; now = to; return true; }

        Check("changes: nothing yet", Back() || Forward(), false);
        To("B");
        To("C");
        Check("changes: back", $"{Back()} {now} {Back()} {now} {Back()} {now}", "True B True A False A");
        Check("changes: forward", $"{Forward()} {now} {Forward()} {now} {Forward()} {now}", "True B True C False C");
        Back();
        To("D");
        Check("changes: another change ends what was undone", $"{Forward()} {Back()} {now}", "False True B");
        for (int i = 0; i < 100; i++) To("X" + i);
        int steps = 0;
        while (Back()) steps++;
        Check("changes: a limited number are kept", steps, ChangeHistory<string>.Limit);
    }
}
