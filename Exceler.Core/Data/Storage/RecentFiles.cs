namespace Exceler;

/// <summary>
/// The most recently used files, newest first, one path to a line in a small text file. The file is read afresh each
/// time, so two open windows add to one list. Losing the list matters little, so a file that can't be read or written
/// is passed over.
/// </summary>
internal sealed class RecentFiles
{
    public const int Capacity = 9; // one for each digit in the menu

    private readonly string _listPath;

    public RecentFiles(string listPath) => _listPath = listPath;

    public static string DefaultListPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Exceler", "recent.txt");

    public IReadOnlyList<string> Load()
    {
        try
        {
            return File.Exists(_listPath)
                ? File.ReadLines(_listPath).Where(line => !string.IsNullOrWhiteSpace(line)).Take(Capacity).ToList()
                : new List<string>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new List<string>();
        }
    }

    /// <summary>Puts a file at the head of the list.</summary>
    public void Add(string path) => Save(Without(path).Prepend(path));

    public void Remove(string path) => Save(Without(path));

    public void Clear() => Save(Enumerable.Empty<string>());

    private IEnumerable<string> Without(string path) =>
        Load().Where(other => !string.Equals(other, path, StringComparison.OrdinalIgnoreCase));

    private void Save(IEnumerable<string> paths)
    {
        var kept = paths.Take(Capacity).ToList();
        try
        {
            if (Path.GetDirectoryName(_listPath) is { Length: > 0 } directory)
                Directory.CreateDirectory(directory);
            File.WriteAllLines(_listPath, kept);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
