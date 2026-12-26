using System.IO.Compression;
using System.Text.Json;

namespace Columnwright;

/// <summary>What a recovery copy holds beside the tables, for the document to go on as it was.</summary>
/// <param name="FilePath">The document's own file, which doesn't have the changes; null if it was never saved.</param>
/// <param name="Fingerprint">What that file was when it was read or saved (see <see cref="FileFingerprint"/>).</param>
/// <param name="Time">When the copy was made.</param>
/// <param name="Tables">The names of the tables, to say what is in the copy without reading it all.</param>
/// <param name="Selected">The table that was shown.</param>
/// <param name="Text">The text of that table, if it was being edited as text and not applied yet.</param>
internal sealed record RecoveryState(string? FilePath, string? Fingerprint, bool IsForeign, IReadOnlyList<string> TablesInFile,
    DateTime Time, IReadOnlyList<string> Tables, string? Selected, string? Text);

/// <summary>
/// A copy of one window's unsaved work, kept in the program's own folder in case the program or the computer stops. It is
/// a .clrz archive with a <see cref="RecoveryState"/> added. The window keeps a lock file open beside it, which the
/// system lets go of however the program ends: a copy that nobody holds is one to recover.
/// </summary>
internal sealed class RecoveryCopy : IDisposable
{
    private const string StateEntry = "recovery.json";

    private readonly string _folder;
    private readonly object _gate = new();
    private FileStream? _lock;
    private int _turn;  // goes up when the copy is no longer wanted, also one that is still being written
    private bool _kept; // there is a copy

    /// <summary>A place for the copy of a window. Nothing is written until there is something to keep.</summary>
    public RecoveryCopy(string folder) : this(folder, Guid.NewGuid().ToString("N"))
    {
    }

    private RecoveryCopy(string folder, string id) => (_folder, Id) = (folder, id);

    public string Id { get; }

    /// <summary>For a copy that was found: what it says of itself.</summary>
    public RecoveryState? State { get; private set; }

    private string CopyPath => Path.Combine(_folder, Id + FileTypes.Archive);
    private string TempPath => Path.Combine(_folder, Id + ".tmp");
    private string LockPath => Path.Combine(_folder, Id + ".lock");

    /// <summary>
    /// Writes the copy over the one before, in the background. The tables must be the copy's own (see
    /// <see cref="GridModel.Clone"/>), as the user goes on changing the others. Not to be called again until it is done.
    /// </summary>
    public Task Write(RecoveryState state, IReadOnlyList<TableEntry> tables)
    {
        Directory.CreateDirectory(_folder);
        _lock ??= Lock();
        int turn;
        lock (_gate) turn = _turn;

        return Task.Run(() =>
        {
            using (var memory = new MemoryStream())
            {
                memory.Write(TomlArchiveStore.SaveToBytes(tables));
                using (var archive = new ZipArchive(memory, ZipArchiveMode.Update, leaveOpen: true))
                using (var entry = archive.CreateEntry(StateEntry).Open())
                    JsonSerializer.Serialize(entry, state);
                using var file = new FileStream(TempPath, FileMode.Create, FileAccess.Write, FileShare.None);
                memory.WriteTo(file);
                file.Flush(flushToDisk: true); // or it could be put in place empty when the power fails
            }
            lock (_gate)
            {
                if (turn == _turn)
                {
                    File.Move(TempPath, CopyPath, overwrite: true);
                    _kept = true;
                }
                else File.Delete(TempPath);
            }
        });
    }

    /// <summary>Deletes the copy, because the work was saved or given up.</summary>
    public void Discard()
    {
        lock (_gate)
        {
            _turn++;
            if (!_kept) return;
            try
            {
                File.Delete(CopyPath);
                _kept = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Tried again the next time.
            }
        }
    }

    /// <summary>Lets go of the copy. If it wasn't discarded, it is there to be found again.</summary>
    public void Dispose()
    {
        _lock?.Dispose();
        _lock = null;
    }

    /// <summary>The copies left by windows that are gone, newest first. They are held until they are disposed of.</summary>
    public static IReadOnlyList<RecoveryCopy> Find(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return Array.Empty<RecoveryCopy>();
            return Directory.GetFiles(folder).Select(file => Path.GetFileNameWithoutExtension(file)!).Distinct()
                .Select(id => Claim(folder, id)).OfType<RecoveryCopy>()
                .OrderByDescending(copy => copy.State!.Time).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<RecoveryCopy>();
        }
    }

    /// <summary>Takes over a copy; null if a window has it, or it isn't there or can't be read.</summary>
    public static RecoveryCopy? Claim(string folder, string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) return null;
        var copy = new RecoveryCopy(folder, id);
        try
        {
            copy._lock = copy.Lock();
            File.Delete(copy.TempPath); // the program stopped while writing it
            if (File.Exists(copy.CopyPath))
            {
                using var archive = ZipFile.OpenRead(copy.CopyPath);
                using var entry = archive.GetEntry(StateEntry)?.Open();
                copy.State = entry == null ? null : JsonSerializer.Deserialize<RecoveryState>(entry);
                copy._kept = copy.State != null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            copy.State = null;
        }
        if (copy.State != null) return copy;
        copy.Dispose();
        return null;
    }

    public IReadOnlyList<TableEntry> LoadTables() => TomlArchiveStore.Load(CopyPath);

    private FileStream Lock() =>
        new(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, bufferSize: 1, FileOptions.DeleteOnClose);
}
