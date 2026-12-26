using System.Security.Cryptography;

namespace Columnwright;

/// <summary>The file to be saved is no longer as it was when it was last read or saved here.</summary>
internal sealed class FileChangedException(string path) : IOException($"\"{path}\" has changed since it was opened.");

/// <summary>
/// Tells whether a file is still the one that was read, by its contents: tools that copy or synchronize files change
/// their times without changing what is in them.
/// </summary>
internal static class FileFingerprint
{
    // SQLite locks these bytes (never using them for data) while it writes, and Windows then lets nobody read them.
    private const long LockedFrom = 0x40000000;
    private const int LockedLength = 512;
    private const int ChunkLength = 1 << 20; // the locked bytes are at the start of a chunk

    /// <summary>The fingerprint of the file, or null if there is no such file.</summary>
    public static string? Of(string path)
    {
        if (!File.Exists(path)) return null;

        // Whoever else has the file open can go on with whatever they are doing.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var chunk = new byte[ChunkLength];
        int read;
        while ((read = file.Read(chunk, 0, (int)(ChunkLength - file.Position % ChunkLength))) > 0)
        {
            hash.AppendData(chunk, 0, read);
            if (file.Position == LockedFrom) file.Position += LockedLength;
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
