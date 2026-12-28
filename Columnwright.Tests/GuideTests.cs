using System.Text.RegularExpressions;
using Columnwright;

/// <summary>Keeps the list of source files in CodeGuide.md in step with the files there are.</summary>
internal static class GuideTests
{
    public static void Run(Action<string, object?, object?> check)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "CodeGuide.md"))) root = root.Parent;
        check("guide: found above the test program", root != null, true);
        if (root == null) return;

        string guide = File.ReadAllText(Path.Combine(root.FullName, "CodeGuide.md"));
        int start = guide.IndexOf("\n## 2. Repository layout", StringComparison.Ordinal);
        int end = start < 0 ? -1 : guide.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        check("guide: has the layout section", end > start && start >= 0, true);
        if (end < 0) return;

        // The first word of a line is a file in the lists.
        var listed = Regex.Matches(guide[start..end], @"^ *([\w.]+\.cs)\b", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).ToList();
        var files = new[] { "Columnwright", "Columnwright.Controls", "Columnwright.Core", "Columnwright.Formulas", "Columnwright.Grid" }
            .SelectMany(project => Directory.EnumerateFiles(Path.Combine(root.FullName, project), "*.cs", SearchOption.AllDirectories)
                .Where(path => !Regex.IsMatch(Path.GetRelativePath(root.FullName, path), @"[\\/](bin|obj)[\\/]")))
            .Select(path => Path.GetFileName(path)).ToList();

        check("guide: files missing from the layout", string.Join(", ", files.Except(listed).Order()), "");
        check("guide: files listed that are gone", string.Join(", ", listed.Except(files).Order()), "");
        check("guide: files listed twice", string.Join(", ", listed.GroupBy(f => f).Where(g => g.Count() > 1).Select(g => g.Key)), "");
    }
}
