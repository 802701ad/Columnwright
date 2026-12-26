namespace Columnwright;

/// <summary>Tests for the copies of unsaved work: written, found by whom, given up, and gone on with.</summary>
internal static class RecoveryTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        string dir = Path.Combine(Path.GetTempPath(), "columnwright-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Changes();
            WrittenAndFound(Path.Combine(dir, "a"));
            GivenUp(Path.Combine(dir, "b"));
            Leftovers(Path.Combine(dir, "c"));
            GoingOn(dir, Path.Combine(dir, "d"));
            Everything(Path.Combine(dir, "e"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static GridModel One(string value)
    {
        var model = new GridModel();
        model.AddColumn("A");
        model.AddColumn("ID");
        model.AddRow(value, "r1");
        return model;
    }

    private static Document With(string value) => new(new[] { new TableEntry("T", One(value)) });

    private static Task Write(RecoveryCopy copy, Document document, string? text = null) =>
        copy.Write(document.StateToRecover("T", text), document.Tables.Select(t => t with { Model = t.Model.Clone() }).ToList());

    private static string Files(string folder) =>
        string.Join(",", Directory.GetFiles(folder).Select(f => Path.GetExtension(f)).Order());

    private static int Found(string folder)
    {
        var copies = RecoveryCopy.Find(folder);
        foreach (var copy in copies) copy.Dispose();
        return copies.Count;
    }

    private static void Changes()
    {
        var document = With("1");
        int before = document.Changes;
        document.Tables[0].Model.SetCell(0, 0, "2");
        int cell = document.Changes;
        document.Change("add", () => document.Add("U", One("x")), _ => "");
        int table = document.Changes;
        document.Undo(() => "");
        Check("changes: a cell, a table and an undo each count", $"{cell > before} {table > cell} {document.Changes > table}", "True True True");
    }

    private static void WrittenAndFound(string folder)
    {
        Check("recovery: no folder, no copies", RecoveryCopy.Find(folder).Count, 0);
        var window = new RecoveryCopy(folder);
        Check("recovery: nothing is written before there is something to keep", Directory.Exists(folder), false);

        var document = With("first");
        Write(window, document).Wait();
        Check("recovery: a copy and its lock", Files(folder), ".clrz,.lock");
        Check("recovery: a window's own copy is not offered to others", Found(folder), 0);
        document.Tables[0].Model.SetCell(0, 0, "second");
        Write(window, document, "[[rows]]\nA = \"not appl").Wait();

        window.Dispose(); // as the system does when the program stops
        Check("recovery: the lock goes with the window", Files(folder), ".clrz");
        var copies = RecoveryCopy.Find(folder);
        Check("recovery: found", copies.Count, 1);
        Check("recovery: held by who found it", Found(folder), 0);
        Check("recovery: nor by name", RecoveryCopy.Claim(folder, copies[0].Id), null);
        var state = copies[0].State!;
        Check("recovery: what it says", $"{state.FilePath ?? "never saved"} {string.Join(",", state.Tables)} {state.Selected} {state.Text}",
            "never saved T T [[rows]]\nA = \"not appl");
        Check("recovery: when", Math.Abs((DateTime.Now - state.Time).TotalMinutes) < 5, true);
        Check("recovery: the latest", copies[0].LoadTables()[0].Model.GetSource(0, 0), "second");

        copies[0].Dispose();
        Check("recovery: put off, it is there the next time", Found(folder), 1);

        var newer = new RecoveryCopy(folder);
        Write(newer, With("newer")).Wait();
        newer.Dispose();
        var both = RecoveryCopy.Find(folder);
        Check("recovery: newest first", string.Join(",", both.Select(c => c.LoadTables()[0].Model.GetSource(0, 0))), "newer,second");

        // Whoever recovers a copy goes on with it.
        Write(both[0], With("gone on")).Wait();
        both[1].Discard();
        foreach (var copy in both) copy.Dispose();
        var last = RecoveryCopy.Find(folder);
        Check("recovery: gone on with", string.Join(",", last.Select(c => c.LoadTables()[0].Model.GetSource(0, 0))), "gone on");
        foreach (var copy in last) copy.Dispose();
    }

    private static void GivenUp(string folder)
    {
        var window = new RecoveryCopy(folder);
        window.Discard();
        Write(window, With("1")).Wait();
        window.Discard();
        Check("recovery: discarded", Files(folder), ".lock");
        Write(window, With("2")).Wait();
        Check("recovery: and again kept", Files(folder), ".clrz,.lock");

        // Saved while the copy was still being written: whichever comes first, none is left.
        string left = ".lock";
        for (int i = 0; i < 20 && left == ".lock"; i++)
        {
            var writing = Write(window, With("3"));
            if (i % 2 == 0) Thread.Sleep(i / 4);
            window.Discard();
            writing.Wait();
            left = Files(folder);
        }
        Check("recovery: discarded while writing", left, ".lock");
        window.Dispose();
        Check("recovery: nothing left behind", Files(folder), "");
    }

    private static void Leftovers(string folder)
    {
        Directory.CreateDirectory(folder);
        string Name(string extension) => Path.Combine(folder, Guid.NewGuid().ToString("N") + extension);
        File.WriteAllText(Name(".tmp"), "half a co");
        File.WriteAllText(Name(".lock"), ""); // the power failed
        Check("recovery: half written is no copy, and is cleared away", $"{Found(folder)} {Files(folder)}", "0 ");

        File.WriteAllText(Name(".clrz"), "not a zip file");
        TomlArchiveStore.Save(Name(".clrz"), With("1").Tables);
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "someone else's");
        Check("recovery: what can't be read is passed over", $"{Found(folder)} {Files(folder)}", "0 .clrz,.clrz,.txt");
        Check("recovery: a name from outside is no path", RecoveryCopy.Claim(folder, "../notes"), null);
    }

    private static void GoingOn(string dir, string folder)
    {
        string path = Path.Combine(dir, "book.clrs");
        With("saved").Save(path);
        void Crash(string value)
        {
            var document = Document.Open(path);
            document.Tables[0].Model.SetCell(0, 0, value);
            using var window = new RecoveryCopy(folder);
            Write(window, document).Wait();
        }
        Document Recover()
        {
            using var copy = RecoveryCopy.Find(folder).Single();
            var document = Document.Recover(copy.State!, copy.LoadTables());
            copy.Discard();
            return document;
        }

        Crash("unsaved");
        Check("recovery: the file is as it was", Document.Open(path).Tables[0].Model.GetSource(0, 0), "saved");
        var recovered = Recover();
        Check("recovery: the document as it was", $"{recovered.Name} {recovered.IsDirty} {recovered.IsForeign} {recovered.HasFileChanged()}", "book.clrs True False False");
        recovered.Save(path);
        Check("recovery: saved", Document.Open(path).Tables[0].Model.GetSource(0, 0), "unsaved");

        Crash("mine");
        var other = Document.Open(path);
        other.Tables[0].Model.SetCell(0, 0, "theirs");
        other.Save(path);
        string told = "saved";
        try { Recover().Save(path); }
        catch (FileChangedException) { told = "refused"; }
        Check("recovery: not over what was saved since", $"{told} {Document.Open(path).Tables[0].Model.GetSource(0, 0)}", "refused theirs");
    }

    private static void Everything(string folder)
    {
        var tables = SampleTables.Create().ToList();
        var odd = One("tab\t, \"both' quotes\", \\ and \u0001\u0000 and \U0001F600\nEOT\nlast");
        odd.SetColumnWidth(0, 24);
        tables.Add(new TableEntry("table_meta", odd)); // a name that a database would have no room for
        var document = new Document(tables);
        using (var window = new RecoveryCopy(folder))
            Write(window, document).Wait();

        using var copy = RecoveryCopy.Find(folder).Single();
        var back = copy.LoadTables();
        Check("recovery: every table", string.Join(",", back.Select(t => t.Name)), string.Join(",", tables.Select(t => t.Name)));
        Check("recovery: with all that is in it", string.Join(",", back.Where((t, i) =>
            GridTomlSerializer.Serialize(t.Model) != GridTomlSerializer.Serialize(tables[i].Model)).Select(t => t.Name)), "");
        Check("recovery: any text", back[^1].Model.GetSource(0, 0), odd.GetSource(0, 0));
        copy.Discard();
    }
}
