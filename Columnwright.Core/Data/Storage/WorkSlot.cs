namespace Columnwright;

/// <summary>
/// The place where one running program keeps files in a shared folder, told apart from those of others by an ID. It holds
/// a lock file open, which the system lets go of however the program ends: a slot that nobody holds was left behind.
/// </summary>
internal sealed class WorkSlot : IDisposable
{
    private readonly string _folder;
    private FileStream? _lock;

    /// <summary>A new slot. Nothing is written until it is held.</summary>
    public WorkSlot(string folder) : this(folder, Guid.NewGuid().ToString("N"))
    {
    }

    private WorkSlot(string folder, string id) => (_folder, Id) = (folder, id);

    public string Id { get; }

    /// <summary>A file of this slot, by its extension.</summary>
    public string PathFor(string extension) => Path.Combine(_folder, Id + extension);

    /// <summary>For writing a file before it is put in place. It is deleted when the slot is taken over.</summary>
    public string TemporaryPath => PathFor(".tmp");

    /// <summary>Takes the lock, if the slot doesn't have it yet. The folder has to exist.</summary>
    public void Hold() =>
        _lock ??= new FileStream(PathFor(".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
            bufferSize: 1, FileOptions.DeleteOnClose);

    /// <summary>Takes over a slot; null if it is held, or <paramref name="id"/> is not one.</summary>
    public static WorkSlot? Claim(string folder, string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) return null;
        var slot = new WorkSlot(folder, id);
        try
        {
            slot.Hold();
            File.Delete(slot.TemporaryPath); // the program stopped while writing it
            return slot;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            slot.Dispose();
            return null;
        }
    }

    /// <summary>What may be slots of a folder, going by the names of its files.</summary>
    public static IEnumerable<string> Ids(string folder) =>
        Directory.GetFiles(folder).Select(file => Path.GetFileNameWithoutExtension(file)!).Distinct();

    public void Dispose()
    {
        _lock?.Dispose();
        _lock = null;
    }
}
