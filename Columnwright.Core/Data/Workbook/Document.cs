using System.Data.SQLite;

namespace Columnwright;

/// <summary>
/// What the window has open: the tables, the file they came from, whether they have changed since, and the way back
/// through those changes. Another file is another <see cref="Document"/>. How it is looked at (the selected table, the
/// current cell) is the window's own business.
/// </summary>
internal sealed class Document
{
    /// <summary>The document as it was before a change.</summary>
    /// <param name="Label">What the change is called.</param>
    /// <param name="View">What the window wants back along with the tables.</param>
    internal sealed record Snapshot(string Label, IReadOnlyList<TableEntry> Tables, object View)
    {
        /// <summary>True if the tables as they were here are not what the file holds.</summary>
        public bool Dirty { get; set; }
    }

    private readonly TableLinks _links = new(); // lets formulas in one table look up rows in the others
    private readonly ChangeHistory<Snapshot> _history = new();
    private IReadOnlyList<TableEntry> _tables = Array.Empty<TableEntry>(); // never changed in place, only replaced
    private IReadOnlyList<string> _tablesInFile = Array.Empty<string>();   // as last read or saved there
    private string? _fingerprint; // of the file, as last read or saved there
    private bool _isDirty;

    private Document()
    {
    }

    /// <summary>A new document with these tables, not saved anywhere yet.</summary>
    public Document(IReadOnlyList<TableEntry> tables)
    {
        IsOpen = true;
        SetTables(tables);
    }

    /// <summary>What there is while no document is open.</summary>
    public static Document Closed() => new();

    /// <summary>Reads a file, throwing if it isn't there or can't be read.</summary>
    public static Document Open(string path)
    {
        // A missing file would otherwise be created empty by SQLite.
        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"The file \"{fullPath}\" does not exist.");

        // Taken first: a change made while the file is being read is then noticed on saving, not missed.
        string? fingerprint = FileFingerprint.Of(fullPath);
        var tables = FileTypes.IsArchive(fullPath) ? TomlArchiveStore.Load(fullPath) : SqliteTableStore.Load(fullPath);
        return new Document(tables)
        {
            _fingerprint = fingerprint,
            FilePath = fullPath,
            IsForeign = !SqliteTableStore.IsColumnwrightFile(fullPath),
            _tablesInFile = tables.Select(t => t.Name).ToList()
        };
    }

    /// <summary>The document as a recovery copy has it: with changes that its file doesn't have.</summary>
    public static Document Recover(RecoveryState state, IReadOnlyList<TableEntry> tables) => new(tables)
    {
        _fingerprint = state.Fingerprint,
        FilePath = state.FilePath,
        IsForeign = state.IsForeign,
        _tablesInFile = state.TablesInFile,
        _isDirty = true
    };

    /// <summary>What a recovery copy needs to know beside the tables. The last two are the window's to say.</summary>
    public RecoveryState StateToRecover(string? selected, string? text) =>
        new(FilePath, _fingerprint, IsForeign, _tablesInFile, DateTime.Now, _tables.Select(t => t.Name).ToList(), selected, text);

    public bool IsOpen { get; }

    /// <summary>Raised when <see cref="IsDirty"/> changes.</summary>
    public event Action? DirtyChanged;

    /// <summary>Raised after a cell of any of the tables was changed.</summary>
    public event EventHandler<CellChangedEventArgs>? CellChanged;

    // ── the file ────────────────────────────────────────────────────────

    /// <summary>Where the document was read from or last saved; null if it never was.</summary>
    public string? FilePath { get; private set; }

    /// <summary>What to call the document: the name of its file.</summary>
    public string Name => FilePath == null ? "Untitled" : Path.GetFileName(FilePath);

    /// <summary>The folder of its file, which relative paths in it start from.</summary>
    public string? Folder => FilePath == null ? null : Path.GetDirectoryName(Path.GetFullPath(FilePath));

    /// <summary>True if the file is an archive of TOML files, not a database.</summary>
    public bool IsArchive => FileTypes.IsArchive(FilePath);

    /// <summary>True if another program made the file, and it hasn't been saved over yet.</summary>
    public bool IsForeign { get; private set; }

    /// <summary>True if there are changes that the file doesn't have.</summary>
    public bool IsDirty
    {
        get => _isDirty;
        private set
        {
            if (_isDirty == value) return;
            _isDirty = value;
            DirtyChanged?.Invoke();
        }
    }

    /// <summary>Goes up with every change, to tell whether there was any since.</summary>
    public int Changes { get; private set; }

    public void MarkDirty()
    {
        Changes++;
        IsDirty = true;
    }

    /// <summary>True if the path is that of the document's own file.</summary>
    public bool IsFile(string path) =>
        FilePath != null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(FilePath), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True if another window or program has changed the document's file since it was last read or saved here, so that
    /// saving there would undo their changes. A file that has gone is no reason to ask: there is nothing to lose in it.
    /// </summary>
    public bool HasFileChanged() =>
        FilePath != null && FileFingerprint.Of(FilePath) is { } now && now != _fingerprint;

    /// <summary>
    /// Writes the document, in the format that the name asks for. Its own file is brought up to date in place; any other
    /// is replaced whole, and becomes the document's file. If it throws, the document is as it was.
    /// </summary>
    /// <param name="overwriteChanges">Save even if <see cref="HasFileChanged"/>.</param>
    /// <exception cref="FileChangedException">The document's own file has been changed by someone else.</exception>
    public void Save(string path, bool overwriteChanges = false)
    {
        // Called by the stores right before they write.
        Action? check = overwriteChanges || !IsFile(path) ? null : () =>
        {
            if (HasFileChanged()) throw new FileChangedException(path);
        };
        if (FileTypes.IsArchive(path)) TomlArchiveStore.Save(path, _tables, check);
        else SqliteTableStore.Save(path, _tables, overwriteTarget: !IsFile(path), _tablesInFile, check);

        FilePath = path;
        try { _fingerprint = FileFingerprint.Of(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _fingerprint = null; // it is saved all the same; the next save will ask
        }
        IsForeign = false;
        _tablesInFile = _tables.Select(t => t.Name).ToList();
        foreach (var step in _history.All) step.Dirty = true; // none of them is what the file holds now
        IsDirty = false;
    }

    /// <summary>A throwaway copy in memory of what the tables show, to run SQL against.</summary>
    public SQLiteConnection CreateSqlSnapshot() =>
        SqliteTableStore.CreateSavedSnapshot(IsArchive ? null : FilePath, _tables, _tablesInFile);

    // ── the tables ──────────────────────────────────────────────────────

    /// <summary>The tables in the order of their tabs. A list once taken stays as it was.</summary>
    public IReadOnlyList<TableEntry> Tables => _tables;

    /// <summary>The table called so, whatever the capitals.</summary>
    public GridModel? Find(string name) =>
        _tables.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))?.Model;

    /// <summary>The table whose functions all the others can call, if there is one.</summary>
    public GridModel? Library => _tables.FirstOrDefault(t => FunctionLibrary.IsLibrary(t.Name))?.Model;

    /// <summary>The first of Sheet1, Sheet2... that is free.</summary>
    public string UnusedName()
    {
        for (int i = 1; ; i++)
            if (Find($"Sheet{i}") == null) return $"Sheet{i}";
    }

    public void Add(string name, GridModel table) => SetTables(_tables.Append(new TableEntry(name, table)));

    public void Remove(GridModel table) => SetTables(_tables.Where(t => t.Model != table));

    /// <summary>Puts another table in the place of one, under its name.</summary>
    public void Replace(GridModel table, GridModel other) =>
        SetTables(_tables.Select(t => t.Model == table ? t with { Model = other } : t));

    /// <summary>Gives a table another name, and points the links to it there.</summary>
    public void Rename(GridModel table, string name)
    {
        string old = _tables.First(t => t.Model == table).Name;
        foreach (var entry in _tables) entry.Model.RetargetLinks(old, name);
        SetTables(_tables.Select(t => t.Model == table ? t with { Name = name } : t));
    }

    /// <summary>Puts the tables in this order.</summary>
    public void Reorder(IEnumerable<GridModel> order)
    {
        var places = order.ToList();
        _tables = _tables.OrderBy(t => places.IndexOf(t.Model)).ToList();
    }

    /// <summary>Puts other tables in place of them all.</summary>
    public void ReplaceAll(IReadOnlyList<TableEntry> tables)
    {
        _links.Sql.Clear(); // the answers belong to the tables they were asked of
        SetTables(tables);
    }

    /// <summary>Gives every row an ID, as it needs to be saved or named to an AI. Returns true if any was missing.</summary>
    public bool EnsureRowIds()
    {
        bool changed = false;
        foreach (var table in _tables) changed |= RowIds.Ensure(table.Model);
        if (changed) MarkDirty();
        return changed;
    }

    /// <summary>
    /// Lets the tables look up each other's rows, and gives each the functions of the library. Done by itself when a table
    /// comes, goes or gets a name, and when a cell changes. Cheap when nothing did.
    /// </summary>
    public void RefreshLibrary()
    {
        _links.SetTables(_tables.Select(t => t.Model).ToList());
        FunctionLibrary.Apply(_tables);
    }

    private void SetTables(IEnumerable<TableEntry> tables)
    {
        foreach (var table in _tables) table.Model.CellChanged -= OnCellChanged;
        _tables = tables.ToList();
        foreach (var table in _tables) table.Model.CellChanged += OnCellChanged;
        RefreshLibrary();
    }

    private void OnCellChanged(object? sender, CellChangedEventArgs e)
    {
        if (ReferenceEquals(sender, Library)) RefreshLibrary();
        MarkDirty();
        CellChanged?.Invoke(sender, e);
    }

    // ── undo ────────────────────────────────────────────────────────────
    // A change is taken back by returning to a copy of the tables made just before it.

    /// <summary>True while <see cref="Change"/> is making a change.</summary>
    public bool IsChanging { get; private set; }

    public bool CanUndo => _history.CanUndo;
    public bool CanRedo => _history.CanRedo;

    /// <summary>Makes a change that <see cref="Undo"/> takes back in one go. One made as part of another belongs to that.</summary>
    /// <param name="view">See <see cref="Remember"/>.</param>
    public void Change(string label, Action change, Func<Func<GridModel, GridModel>, object> view)
    {
        if (IsChanging)
        {
            change();
            return;
        }

        Remember(label, view);
        IsChanging = true;
        try
        {
            change();
            RefreshLibrary();
        }
        finally
        {
            IsChanging = false;
            MarkDirty();
        }
    }

    /// <summary>Keeps a copy of the tables, which are about to change.</summary>
    /// <param name="view">
    /// Gives what the window wants back on returning here. It is handed the way from each table to the copy that will
    /// then take its place.
    /// </param>
    public void Remember(string label, Func<Func<GridModel, GridModel>, object> view)
    {
        var copies = new Dictionary<GridModel, GridModel>();
        foreach (var table in _tables)
        {
            var copy = table.Model.Clone();
            copy.View.CopyFrom(table.Model.View);
            copies.Add(table.Model, copy);
        }
        _history.Add(new Snapshot(label, _tables.Select(t => t with { Model = copies[t.Model] }).ToList(),
            view(table => copies.GetValueOrDefault(table, table))) { Dirty = IsDirty });
    }

    /// <summary>Goes back to before the last change. Returns what was returned to, or null if there is nothing to undo.</summary>
    /// <param name="view">Gives what the window wants back on redoing the change.</param>
    public Snapshot? Undo(Func<object> view) => Return(_history.Undo(before => Current(before.Label, view)));

    /// <summary>Makes the last change undone again. Returns what was returned to, or null if there is nothing to redo.</summary>
    public Snapshot? Redo(Func<object> view) => Return(_history.Redo(after => Current(after.Label, view)));

    /// <summary>Forgets what was undone, because something else has been done instead.</summary>
    public void ForgetRedo() => _history.ForgetRedo();

    public void ForgetHistory() => _history.Clear();

    // No copy is needed, since other tables are about to take the place of these.
    private Snapshot Current(string label, Func<object> view) => new(label, _tables, view()) { Dirty = IsDirty };

    private Snapshot? Return(Snapshot? to)
    {
        if (to == null) return null;
        SetTables(to.Tables);
        Changes++;
        IsDirty = to.Dirty;
        return to;
    }
}
