using Exceler;

internal static class RecentFilesTests
{
    public static void Run(Action<string, object?, object?> check)
    {
        string folder = Path.Combine(Path.GetTempPath(), $"recent-{Guid.NewGuid():N}");
        try
        {
            var recent = new RecentFiles(Path.Combine(folder, "recent.txt"));
            check("recent: none at first", recent.Load().Count, 0);

            recent.Add("a.xlrs");
            recent.Add("b.xlrs");
            check("recent: newest first", string.Join(",", recent.Load()), "b.xlrs,a.xlrs");

            recent.Add("A.XLRS");
            check("recent: listed once, whatever the case", string.Join(",", recent.Load()), "A.XLRS,b.xlrs");

            recent.Remove("a.xlrs");
            check("recent: removed", string.Join(",", recent.Load()), "b.xlrs");

            for (int i = 0; i < 12; i++) recent.Add($"{i}.xlrs");
            check("recent: capped", recent.Load().Count, RecentFiles.Capacity);
            check("recent: oldest dropped", recent.Load()[^1], "3.xlrs");

            recent.Clear();
            check("recent: cleared", recent.Load().Count, 0);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
