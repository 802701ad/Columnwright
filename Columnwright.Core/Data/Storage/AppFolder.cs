namespace Columnwright;

/// <summary>
/// Where the program keeps its own small files, in the user's application data. The program was called Exceler until
/// December 2026, so a file that is still in the folder of that name is moved over when it is first wanted.
/// </summary>
internal static class AppFolder
{
    private const string Name = "Columnwright";
    private const string OldName = "Exceler";

    public static string PathOf(string fileName) =>
        PathOf(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), fileName);

    /// <summary>Where copies of unsaved work are kept: on this computer only, as they can be large and are soon gone.</summary>
    public static string Recovery =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name, "Recovery");

    /// <summary>
    /// The path of a file under <paramref name="root"/>. If the old file can't be moved, this is the old path: the AI
    /// settings may name a local server so that nothing leaves the machine, and must not be passed over.
    /// </summary>
    internal static string PathOf(string root, string fileName)
    {
        string path = Path.Combine(root, Name, fileName);
        string old = Path.Combine(root, OldName, fileName);
        if (File.Exists(path) || !File.Exists(old)) return path;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, Name));
            File.Move(old, path);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return File.Exists(path) ? path : old; // another window may have moved it just now
        }
    }
}
