namespace Columnwright;

/// <summary>
/// A file that is written beside its place and then put there, so that a failure leaves what was there as it was. Write
/// to <see cref="TemporaryPath"/> and close it, then <see cref="Commit"/>. What isn't committed is deleted on disposal.
/// </summary>
internal sealed class FileReplacement : IDisposable
{
    private readonly string _path;
    private bool _flushed;
    private bool _committed;

    /// <param name="path">The file to write or replace. Its folder has to exist by the time it is written to.</param>
    /// <param name="temporaryPath">
    /// Where to write first, on the same volume; a name of its own beside the target if none is given.
    /// </param>
    public FileReplacement(string path, string? temporaryPath = null)
    {
        _path = Path.GetFullPath(path);
        TemporaryPath = temporaryPath ??
            Path.Combine(Path.GetDirectoryName(_path)!, $".{Path.GetFileName(_path)}.{Guid.NewGuid():N}.tmp");
    }

    public string TemporaryPath { get; }

    /// <summary>
    /// Waits until what was written is on the disk, or the file could be put in place empty when the power fails.
    /// <see cref="Commit"/> does this; calling it first keeps the wait out of a lock that the commit is made under.
    /// </summary>
    public void Flush()
    {
        using var file = new FileStream(TemporaryPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        file.Flush(flushToDisk: true);
        _flushed = true;
    }

    /// <summary>Puts the file in its place, over any that is there.</summary>
    public void Commit()
    {
        if (!_flushed) Flush();
        File.Move(TemporaryPath, _path, overwrite: true);
        _committed = true;
    }

    public void Dispose()
    {
        if (_committed) return;
        try
        {
            File.Delete(TemporaryPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left behind, rather than hiding why the file wasn't written.
        }
    }
}
