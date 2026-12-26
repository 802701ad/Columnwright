namespace Columnwright;

/// <summary>
/// The extensions of the program's own files. They were .xlrs and .xlrz until December 2026: files of those names are
/// opened, and saved in place, like any other.
/// </summary>
internal static class FileTypes
{
    public const string Database = ".clrs";
    public const string Archive = ".clrz";
    private const string OldDatabase = ".xlrs";
    private const string OldArchive = ".xlrz";

    /// <summary>Whether the file is an archive of TOML files, not a database.</summary>
    public static bool IsArchive(string? path) => Has(path, Archive) || Has(path, OldArchive);

    public static bool IsOwn(string? path) => IsArchive(path) || Has(path, Database) || Has(path, OldDatabase);

    /// <summary>The name to offer for saving under another name: an old extension becomes the new one.</summary>
    public static string NameToOffer(string fileName) =>
        Has(fileName, OldDatabase) ? Path.ChangeExtension(fileName, Database)
        : Has(fileName, OldArchive) ? Path.ChangeExtension(fileName, Archive)
        : fileName;

    private static bool Has(string? path, string extension) =>
        string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase);
}