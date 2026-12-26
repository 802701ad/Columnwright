using Columnwright;

internal static class RecentFilesTests
{
    public static void Run(Action<string, object?, object?> check)
    {
        string folder = Path.Combine(Path.GetTempPath(), $"recent-{Guid.NewGuid():N}");
        try
        {
            var recent = new RecentFiles(Path.Combine(folder, "recent.txt"));
            check("recent: none at first", recent.Load().Count, 0);

            recent.Add("a.clrs");
            recent.Add("b.clrs");
            check("recent: newest first", string.Join(",", recent.Load()), "b.clrs,a.clrs");

            recent.Add("A.CLRS");
            check("recent: listed once, whatever the case", string.Join(",", recent.Load()), "A.CLRS,b.clrs");

            recent.Remove("a.clrs");
            check("recent: removed", string.Join(",", recent.Load()), "b.clrs");

            for (int i = 0; i < 12; i++) recent.Add($"{i}.clrs");
            check("recent: capped", recent.Load().Count, RecentFiles.Capacity);
            check("recent: oldest dropped", recent.Load()[^1], "3.clrs");

            recent.Clear();
            check("recent: cleared", recent.Load().Count, 0);

            AppFolderFiles(check, folder);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    // The program was called Exceler, and its files are moved from the folder of that name.
    private static void AppFolderFiles(Action<string, object?, object?> check, string root)
    {
        string old = Path.Combine(root, "Exceler", "ai.json"), now = Path.Combine(root, "Columnwright", "ai.json");
        check("app folder: nothing to move", AppFolder.PathOf(root, "ai.json"), now);
        check("app folder: asking makes no folder", Directory.Exists(Path.GetDirectoryName(now)), false);

        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        File.WriteAllText(old, "mine");
        using (new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.Read))
            check("app folder: a file that can't be moved is used where it is", AppFolder.PathOf(root, "ai.json"), old);

        check("app folder: moved", AppFolder.PathOf(root, "ai.json"), now);
        check("app folder: as it was", File.ReadAllText(now), "mine");
        check("app folder: gone from the old folder", File.Exists(old), false);

        File.WriteAllText(old, "older");
        check("app folder: the new file wins", File.ReadAllText(AppFolder.PathOf(root, "ai.json")), "mine");
    }
}
