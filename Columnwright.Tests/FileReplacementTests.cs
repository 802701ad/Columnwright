namespace Columnwright;

/// <summary>Writing a file beside its place and then putting it there.</summary>
internal static class FileReplacementTests
{
    public static void Run(Action<string, object?, object?> check)
    {
        string folder = Directory.CreateTempSubdirectory("replace").FullName;
        try
        {
            string path = Path.Combine(folder, "a.txt");
            string Files() => string.Join(",", Directory.GetFiles(folder).Select(Path.GetFileName));

            using (var file = new FileReplacement(path))
            {
                File.WriteAllText(file.TemporaryPath, "one");
                file.Commit();
            }
            check("replace: a new file", $"{File.ReadAllText(path)} {Files()}", "one a.txt");

            using (var file = new FileReplacement(path))
            {
                File.WriteAllText(file.TemporaryPath, "two");
                check("replace: the old one stays until the commit", File.ReadAllText(path), "one");
                file.Flush();
                file.Commit();
            }
            check("replace: over an old file", $"{File.ReadAllText(path)} {Files()}", "two a.txt");

            using (var file = new FileReplacement(path))
                File.WriteAllText(file.TemporaryPath, "three");
            check("replace: given up", $"{File.ReadAllText(path)} {Files()}", "two a.txt");

            using (new FileReplacement(path)) { }
            check("replace: nothing written", Files(), "a.txt");

            string elsewhere = Path.Combine(folder, "b.tmp");
            using (var file = new FileReplacement(path, elsewhere))
            {
                check("replace: a temporary name can be chosen", file.TemporaryPath, elsewhere);
                File.WriteAllText(file.TemporaryPath, "four");
                file.Commit();
            }
            check("replace: from there", $"{File.ReadAllText(path)} {Files()}", "four a.txt");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
