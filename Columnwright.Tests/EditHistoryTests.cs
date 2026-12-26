namespace Columnwright;

/// <summary>Undo and redo of what is done in the grid, step by step, without the grid.</summary>
internal static class EditHistoryTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Cells();
        Inserting();
        Deleting();
        Pasting();
        Ordering();
        Linking();
        OtherTables();
        Columns();
        HandingOver();
        AnySequence();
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

    /// <summary>The first column as it is shown, sorted or filtered.</summary>
    private static string Shown(GridModel m) =>
        string.Join(",", Enumerable.Range(0, m.View.Count).Select(i => m.GetCell(m.View.ModelRow(i), 0)));

    // What the grid does for each kind of change: make it, then record it.

    private static void Type(EditHistory history, int row, int column, string text)
    {
        var m = history.Table;
        bool unused = m.IsBlankRow(row);
        var changes = new List<CellEdit> { new(column, m.GetSource(row, column), text) };
        m.SetCell(row, column, text);
        if (unused && !m.IsBlankRow(row))
            changes.AddRange(m.ApplyDefaults(row).Select(d => new CellEdit(d.Column, "", d.Value)));
        history.Record(new EditStep(row, column, changes.ToArray()));
    }

    private static void Insert(EditHistory history, int row, int position, params string[] values)
    {
        var m = history.Table;
        m.InsertRow(row, values);
        m.View.Place(row, position);
        var inserted = Enumerable.Range(0, m.ColumnCount).Select(c => m.GetSource(row, c)).ToArray();
        history.Record(new EditStep(row, 0, Inserted: inserted, Position: position));
    }

    private static void Delete(EditHistory history, params int[] rows) =>
        history.Record(new EditStep(rows[0], 0, Deleted: history.Table.RemoveRows(rows)));

    private static void Paste(EditHistory history, int row, int column, params string[][] block)
    {
        var result = history.Table.PasteBlock(row, column, block);
        history.Record(new EditStep(row, column, Pasted: result.Changes.ToArray(), Appended: result.RowsAdded,
            Area: (row + block.Length - 1, column, block.Length)));
    }

    private static void Settle(EditHistory history, int row)
    {
        int to = history.Table.PlaceOf(row);
        if (to == row) return;
        history.Table.MoveRow(row, to);
        history.Record(new EditStep(to, 0, Moved: (row, to), Chained: true));
    }

    private static void Arrange(EditHistory history, bool chained)
    {
        var m = history.Table;
        var numbered = m.NumberNewRows();
        var rows = m.Arrangement(m.RowOrder!);
        if (rows == null && numbered.Count == 0) return;
        if (rows != null) m.Reorder(rows);
        history.Record(new EditStep(0, 0, Pasted: numbered.ToArray(), Arranged: rows, Chained: chained));
    }

    private static string Describe(StepsTaken? taken) => taken == null ? "nothing"
        : $"{taken.Last.Row},{taken.Last.Column}{(taken.RowsChanged ? " rows" : "")}{(taken.OthersInPlace ? " others" : "")}";

    // ── one kind of change at a time ────────────────────────────────────

    private static void Cells()
    {
        var m = Sheet(new[] { "Item", "Qty", "Double" }, new[] { "a", "1", "=Qty*2" }, new[] { "", "", "" });
        m.SetColumnRules(1, null, "5");
        var history = new EditHistory(m);
        Check("undo: nothing yet", $"{history.CanUndo} {history.CanRedo} {Describe(history.Undo())} {Describe(history.Redo())}", "False False nothing nothing");

        Type(history, 0, 1, "4");
        Type(history, 1, 0, "b");
        Check("undo: typed", Print(m), "a,4,=Qty*2 / b,5,");
        Check("undo: goes to the cell", Describe(history.Undo()), "1,0");
        Check("undo: along with the defaults", Print(m), "a,4,=Qty*2 / ,,");
        Check("undo: the one before", Describe(history.Undo()), "0,1");
        Check("undo: the source, and it calculates", Print(m) + " " + m.GetCell(0, 2), "a,1,=Qty*2 / ,, 2");
        Check("undo: no more", $"{history.CanUndo} {history.CanRedo}", "False True");

        history.Redo();
        Check("redo: the first again", Print(m), "a,4,=Qty*2 / ,,");
        Check("redo: goes to the cell", Describe(history.Redo()), "1,0");
        Check("redo: and the second", Print(m), "a,4,=Qty*2 / b,5,");

        history.Undo();
        Type(history, 0, 0, "c");
        Check("redo: not after something else", $"{history.CanRedo} {Describe(history.Redo())}", "False nothing");
        history.Undo();
        history.ForgetRedo();
        Check("redo: forgotten, and undo not", $"{history.CanUndo} {history.CanRedo}", "True False");
        history.Clear();
        Check("undo: forgotten", $"{history.CanUndo} {history.CanRedo}", "False False");
    }

    private static void Inserting()
    {
        var m = Sheet(new[] { "A", "B" }, new[] { "1", "" }, new[] { "2", "" });
        var history = new EditHistory(m);
        Insert(history, 1, 1, "x", "=A");
        Check("undo: insert", Describe(history.Undo()) + " " + Print(m), "1,0 rows 1, / 2,");
        Check("redo: insert", Describe(history.Redo()) + " " + Print(m), "1,0 rows 1, / x,=A / 2,");

        // Sorted, a new row shows where it was asked for, and not where its value would put it.
        var sorted = Sheet(new[] { "A" }, new[] { "3" }, new[] { "1" }, new[] { "2" });
        sorted.View.Sort(0, false);
        history = new EditHistory(sorted);
        Insert(history, 3, 1, "9");
        Check("undo: inserted while sorted", Shown(sorted), "1,9,2,3");
        history.Undo();
        Check("undo: and gone", Shown(sorted), "1,2,3");
        history.Redo();
        Check("redo: shows where it did", Shown(sorted) + " " + Print(sorted), "1,9,2,3 3 / 1 / 2 / 9");
    }

    private static void Deleting()
    {
        var m = Sheet(new[] { "A" }, new[] { "3" }, new[] { "1" }, new[] { "2" }, new[] { "5" });
        m.SetRowHeight(2, 77);
        m.View.Sort(0, false);
        var history = new EditHistory(m);
        Delete(history, 1, 2);
        Check("undo: delete", Describe(history.Undo()) + " " + Print(m), "1,0 rows others 3 / 1 / 2 / 5");
        Check("undo: as they showed", Shown(m) + " " + m.GetRowHeight(2), "1,2,3,5 77");
        Check("redo: delete", Describe(history.Redo()) + " " + Print(m) + " " + Shown(m), "1,0 rows others 3 / 5 3,5");

        // Deleting every row clears one, which is a step of its own.
        history = new EditHistory(m);
        Type(history, 0, 0, "");
        history.Record(new EditStep(1, 0, Deleted: m.RemoveRows(new[] { 1 }), Chained: true));
        Check("undo: all rows deleted", Print(m), "");
        Check("undo: both steps in one", Describe(history.Undo()) + " " + Print(m), "0,0 rows others 3 / 5");
        Check("redo: both steps in one", Describe(history.Redo()) + " " + Print(m), "1,0 rows others ");
    }

    private static void Pasting()
    {
        var m = Sheet(new[] { "A", "B" }, new[] { "1", "x" }, new[] { "2", "y" });
        var history = new EditHistory(m);
        int told = 0;
        Paste(history, 1, 0, new[] { "p", "q" }, new[] { "r", "s" }, new[] { "t", "" });
        m.CellChanged += (_, _) => told++;
        Check("undo: paste", Describe(history.Undo()) + " " + Print(m), "1,0 rows 1,x / 2,y");
        Check("undo: told once, not per cell", told, 1);
        var redone = history.Redo();
        Check("redo: paste", Describe(redone) + " " + Print(m), "1,0 rows 1,x / p,q / r,s / t,");
        Check("redo: which cells to select", redone!.Last.Area, (3, 0, 3));

        history = new EditHistory(m);
        Paste(history, 0, 1, new[] { "z" });
        Check("undo: no rows were added", Describe(history.Undo()), "0,1");

        // Rows of nothing are still rows.
        Paste(history, 4, 0, new[] { "" });
        history.Undo();
        Check("undo: a blank row pasted", m.RowCount, 4);
        history.Redo();
        Check("redo: a blank row pasted", m.RowCount, 5);
    }

    private static void Ordering()
    {
        var m = Sheet(new[] { "When", "Note" }, new[] { "1", "a" }, new[] { "2", "b" }, new[] { "3", "c" });
        m.DeclareRowOrder(TableOrder.Of("When"));
        var history = new EditHistory(m);
        Type(history, 0, 0, "9");
        Settle(history, 0);
        Check("undo: a row went to its place", Print(m), "2,b / 3,c / 9,a");
        Check("undo: back, together with the change", Describe(history.Undo()) + " " + Print(m), "0,0 others 1,a / 2,b / 3,c");
        Check("undo: that was all", history.CanUndo, false);
        Check("redo: there again, and where to go", Describe(history.Redo()) + " " + Print(m), "2,0 others 2,b / 3,c / 9,a");
        Check("redo: that was all", history.CanRedo, false);

        // A paste puts all rows in order, whichever way they have to go.
        var numbered = Sheet(new[] { "Group", "Row", "Note" }, new[] { "b", "1", "x" }, new[] { "c", "1", "y" });
        numbered.DeclareRowOrder(TableOrder.Of("Group", "Row") with { Numbered = true });
        history = new EditHistory(numbered);
        string before = Print(numbered);
        numbered.InsertRow(0, "a", "", "first");
        history.Record(new EditStep(0, 0, Inserted: new[] { "a", "", "first" }));
        Paste(history, 3, 0, new[] { "c" }, new[] { "a" }, new[] { "b" });
        Arrange(history, chained: true);
        string after = Print(numbered);
        Check("undo: arranged and numbered", string.Concat(Enumerable.Range(0, 6).Select(r => numbered.GetSource(r, 0))) + " " +
            Enumerable.Range(0, 6).Any(r => numbered.GetSource(r, 1) == ""), "aabbcc False");
        Check("undo: arranged", Describe(history.Undo()) + " " + Print(numbered), "3,0 rows others a,,first / " + before);
        history.Undo();
        Check("undo: and the row before", Print(numbered), before);
        history.Redo();
        Check("redo: one step does not take the next along", Print(numbered), "a,,first / " + before);
        history.Redo();
        Check("redo: arranged", Print(numbered), after);

        // Numbers given without any row moving.
        Type(history, 0, 1, "");
        Arrange(history, chained: false);
        Check("undo: numbered again", numbered.GetSource(0, 1) != "", true);
        history.Undo();
        Check("undo: only numbered", numbered.GetSource(0, 1), "");

        // The step before is gone, as after a change to the columns, but its consequence can still be taken back.
        history = new EditHistory(m);
        m.MoveRow(0, 2);
        history.Record(new EditStep(2, 0, Moved: (0, 2), Chained: true));
        history.Undo();
        Check("undo: a consequence by itself", Print(m) + " " + history.CanUndo, "2,b / 3,c / 9,a False");
        history.Redo();
        Check("redo: a consequence by itself", Print(m) + " " + history.CanRedo, "3,c / 9,a / 2,b False");
    }

    // ── several tables ──────────────────────────────────────────────────

    private static void Linking()
    {
        var people = Sheet(new[] { "Name", "ID" }, new[] { "Ann", "a" });
        var orders = Sheet(new[] { "Who", "ID" }, new[] { "a", "1" }, new[] { "", "2" });
        var tables = new List<TableEntry> { new("People", people), new("Orders", orders) };
        new TableLinks().SetTables(tables.Select(t => t.Model).ToList());
        FunctionLibrary.Apply(tables);
        orders.SetColumnFormat(0, ColumnFormat.Link("People"));

        // Choosing "add Bob" in a link cell: a row in the other table, then the link to it.
        var history = new EditHistory(orders);
        string id = orders.AddLinkedRow(0, "Bob")!;
        history.Record(new EditStep(1, 0, AppendedTo: people,
            Linked: new[] { new CellChange(people, 1, 0, "", "Bob"), new CellChange(people, 1, 1, "", id) }));
        orders.SetCell(1, 0, id);
        history.Record(new EditStep(1, 0, Linked: new[] { new CellChange(orders, 1, 0, "", id) }, Chained: true));
        Check("undo: linked to a new row", orders.GetDisplay(1, 0) + " " + people.RowCount, "Bob 2");
        Check("undo: goes to the link", Describe(history.Undo()), "1,0");
        Check("undo: the link and the row", Print(orders) + " | " + Print(people), "a,1 / ,2 | Ann,a");
        history.Redo();
        Check("redo: with the same ID", orders.GetDisplay(1, 0) + " | " + Print(people), $"Bob | Ann,a / Bob,{id}");

        // The same cell may be written twice: the first of the old values is the one to end with.
        people.SetCell(0, 0, "Al");
        people.SetCell(0, 0, "Alf");
        history.Record(new EditStep(0, 0, Linked: new[] { new CellChange(people, 0, 0, "Ann", "Al"), new CellChange(people, 0, 0, "Al", "Alf") }));
        history.Undo();
        Check("undo: written twice", people.GetSource(0, 0), "Ann");
        history.Redo();
        Check("redo: written twice", people.GetSource(0, 0), "Alf");
    }

    private static void OtherTables()
    {
        var one = Sheet(new[] { "A" }, new[] { "1" });
        var two = Sheet(new[] { "A" }, new[] { "2" });
        var history = new EditHistory(one);
        Type(history, 0, 0, "one");
        history.Table = two;
        Type(history, 0, 0, "two");

        var asked = new List<GridModel>();
        bool Show(GridModel table)
        {
            asked.Add(table);
            history.Table = table;
            return true;
        }
        history.Undo(Show);
        Check("undo: the table shown is not asked for", Print(two) + " " + asked.Count, "2 0");
        history.Undo(Show);
        Check("undo: shows the other table", $"{Print(one)} {asked.Count} {ReferenceEquals(history.Table, one)}", "1 1 True");
        history.Redo(Show);
        history.Redo(Show);
        Check("redo: and back to the second", $"{Print(one)} {Print(two)} {asked.Count} {ReferenceEquals(history.Table, two)}", "one two 2 True");

        history.Undo(Show);
        Check("undo: can't show the table", Describe(history.Undo(_ => false)) + " " + Print(one), "nothing one");
        Check("undo: nobody to show it", Describe(history.Undo()) + " " + Print(one), "nothing one");
        Check("undo: says so, but shows another", Describe(history.Undo(_ => true)) + " " + Print(one), "nothing one");
        Check("undo: the step is still there", $"{history.CanUndo} {Describe(history.Undo(Show))} {Print(one)}", "True 0,0 1");
        history.Table = two;
        Check("redo: can't show the table", Describe(history.Redo(_ => false)) + " " + Print(one), "nothing 1");
        Check("redo: the step is still there", $"{Describe(history.Redo(Show))} {Print(one)}", "0,0 one");
    }

    private static void Columns()
    {
        var m = Sheet(new[] { "A", "B" }, new[] { "1", "x" }, new[] { "2", "y" });
        var history = new EditHistory(m);
        Type(history, 0, 0, "7");
        Delete(history, 1);
        RowIds.Ensure(m);
        Check("columns: IDs added", $"{history.ColumnsChanged()} {history.CanUndo}", "False True");
        history.Undo();
        history.Undo();
        Check("columns: undone after that", Enumerable.Range(0, 2).Select(r => m.GetSource(r, 0) + m.GetSource(r, 1)).Aggregate((a, b) => a + " " + b), "1x 2y");
        history.Redo();

        m.AddColumn("C");
        Check("columns: any other", $"{history.ColumnsChanged()} {history.CanUndo} {history.CanRedo}", "True False False");
        Type(history, 0, 0, "8");
        m.RenameColumn(0, "Z");
        Check("columns: one that was renamed", $"{history.ColumnsChanged()} {history.CanUndo}", "True False");

        // An ID column put before the others moves them.
        var first = Sheet(new[] { "A" }, new[] { "1" });
        history = new EditHistory(first);
        Type(history, 0, 0, "2");
        first.InsertColumn(0, "ID", 60);
        Check("columns: IDs, but in front", $"{history.ColumnsChanged()} {history.CanUndo}", "True False");

        // The columns are counted for the table shown.
        var other = Sheet(new[] { "A", "B", "C" }, new[] { "1", "", "" });
        history = new EditHistory(Sheet(new[] { "A" }, new[] { "1" })) { Table = other };
        Type(history, 0, 0, "2");
        RowIds.Ensure(other);
        Check("columns: IDs in another table", $"{history.ColumnsChanged()} {history.CanUndo}", "False True");
    }

    private static void HandingOver()
    {
        var one = Sheet(new[] { "A" }, new[] { "1" });
        var two = Sheet(new[] { "A" }, new[] { "p" }, new[] { "q" });
        var history = new EditHistory(one);
        Type(history, 0, 0, "2");
        Paste(history, 0, 0, new[] { "3" }, new[] { "4" });
        two.AddRow("r");
        history.Record(new EditStep(0, 0, Linked: new[] { new CellChange(two, 2, 0, "", "r") }, AppendedTo: two));
        Type(history, 1, 0, "5");
        history.Undo();

        var copies = new Dictionary<GridModel, GridModel> { [one] = one.Clone(), [two] = two.Clone() };
        var kept = history.Take(table => copies[table]);
        Check("kept: none left", $"{history.CanUndo} {history.CanRedo}", "False False");

        // Another change is made meanwhile, whose steps have nothing to do with the copies.
        Type(history, 0, 0, "other");
        string here = Print(one) + " | " + Print(two);
        history.Table = copies[one];
        history.Put(kept);
        history.Redo();
        Check("kept: redone in the copy", Print(copies[one]), "3 / 5");
        int steps = 0;
        while (history.Undo() != null) steps++;
        Check("kept: the latest first, all in the copies", $"{steps} {Print(copies[one])} | {Print(copies[two])}", "4 1 | p / q");
        Check("kept: the tables themselves are left alone", Print(one) + " | " + Print(two), here);
        while (history.Redo() != null) steps--;
        Check("kept: and redone", $"{steps} {Print(copies[one])} | {Print(copies[two])}", "0 3 / 5 | p / q / r");
    }

    // ── all together ────────────────────────────────────────────────────

    /// <summary>
    /// Makes changes of every kind in two tables, then goes all the way back and forward again: each state has to come up
    /// just as it was.
    /// </summary>
    private static void AnySequence()
    {
        var random = new Random(20251226);
        int wrong = 0, seen = 0;
        string first = "";
        for (int run = 0; run < 60; run++)
        {
            var tables = new[] { Any(random), Any(random) };
            if (run % 3 == 1) tables[0].View.Sort(1, run % 2 == 0);
            if (run % 3 == 2) tables[0].View.Filter(1, new[] { "0", "1", "2", "3", "" });
            var history = new EditHistory(tables[0]);
            bool Show(GridModel table)
            {
                history.Table = table;
                return true;
            }
            string State() => string.Join(" || ", tables.Select(t => Print(t) + " | " + Everything(t)));

            var states = new List<string> { State() };
            for (int i = 0; i < 25; i++)
            {
                if (random.Next(6) == 0) history.Table = tables[random.Next(2)];
                if (!Something(history, random, tables)) continue;
                states.Add(State());
            }

            void Same(string when, int at)
            {
                seen++;
                if (State() == states[at]) return;
                if (wrong++ == 0) first = $"run {run}, {when} to {at} of {states.Count - 1}:\n{State()}\nrather than\n{states[at]}";
            }
            for (int at = states.Count - 2; at >= 0; at--)
            {
                history.Undo(Show);
                Same("undone", at);
                if (random.Next(4) > 0) continue; // now and then, there and back
                history.Redo(Show);
                Same("redone", at + 1);
                history.Undo(Show);
                Same("undone again", at);
            }
            if (history.CanUndo) wrong++;
            for (int at = 1; at < states.Count; at++)
            {
                history.Redo(Show);
                Same("redone", at);
            }
            if (history.CanRedo) wrong++;
        }
        Check("any: undone and redone exactly", first, "");
        Check("any: every time", $"{wrong} {seen > 2000}", "0 True");
    }

    private static GridModel Any(Random random)
    {
        var m = Sheet(new[] { "Name", "Key", "Sum", "Twice" });
        for (int r = 0; r < 6; r++)
        {
            m.AddRow("n" + r, r.ToString(), r % 2 == 0 ? "=RUNNING_SUM(Key)" : "");
            if (r % 4 == 1) m.SetRowHeight(r, 40 + r);
        }
        m.AddRow();
        m.SetColumnRules(3, "=Key * 2", null);
        if (random.Next(2) == 0) m.DeclareRowOrder(TableOrder.Of("Key"));
        return m;
    }

    /// <summary>What can be told of a table apart from its cells: what they show, how it is counted, and what the grid lays out.</summary>
    private static string Everything(GridModel m) =>
        string.Join(",", Enumerable.Range(0, m.RowCount).Select(r => $"{m.GetCell(r, 2)};{m.GetCell(r, 3)};{m.GetRowHeight(r)};{m.GetRowLines(r)}")) +
        " | " + string.Join(",", Enumerable.Range(0, m.ColumnCount).Select(m.GetFormulaCount)) +
        " | " + string.Join(",", Enumerable.Range(0, m.View.Count).Select(m.View.ModelRow));

    /// <summary>Makes a change of some kind. False if it came to nothing.</summary>
    private static bool Something(EditHistory history, Random random, GridModel[] tables)
    {
        var m = history.Table;
        int row = random.Next(m.RowCount), at = random.Next(m.View.Count);
        string Text() => random.Next(5) switch { 0 => "", 1 => "=Key + 1", 2 => "two\nlines", _ => random.Next(9).ToString() };
        switch (random.Next(7))
        {
            case 0:
                Type(history, row, random.Next(4), Text());
                return true;
            case 1 when m.RowOrder != null:
                Type(history, row, 1, random.Next(9).ToString());
                Settle(history, row);
                return true;
            case 2:
                // Below a row that is shown, as Ctrl+Enter does.
                int below = m.View.ModelRow(at) + 1;
                Insert(history, below, at + 1, Text(), Text(), Text(), "");
                return true;
            case 3 when m.View.Count > 3:
                Delete(history, Enumerable.Range(Math.Min(at, m.View.Count - 2), 2).Select(m.View.ModelRow).ToArray());
                return true;
            case 4:
                Paste(history, row, random.Next(3), Enumerable.Range(0, 3).Select(_ => new[] { Text(), Text() }).ToArray());
                if (m.RowOrder != null) Arrange(history, chained: true);
                return true;
            case 5:
                var changes = m.ClearCells(new[] { row, m.RowCount - 1 }.Distinct().ToArray(), 0, 2);
                if (changes.Count == 0) return false;
                history.Record(new EditStep(row, 0, Pasted: changes.ToArray()));
                return true;
            case 6:
                var other = tables[ReferenceEquals(m, tables[0]) ? 1 : 0];
                int added = other.AddRow("new");
                history.Record(new EditStep(row, 0, Linked: new[] { new CellChange(other, added, 0, "", "new") }, AppendedTo: other));
                return true;
        }
        return false;
    }
}
