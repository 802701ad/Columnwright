using System.Reflection;
using System.Text;

namespace Columnwright;

/// <summary>Modeless window that displays the embedded Columnwright User Guide.</summary>
internal sealed class UserGuideDialog : MarkdownDialog
{
    private const string ResourceName = "Columnwright.UserGuide.md";

    public UserGuideDialog() : base("Columnwright User Guide", LoadMarkdown())
    {
    }

    private static string LoadMarkdown()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
        if (stream == null)
            return "# Columnwright User Guide\n\nThe embedded user guide could not be found.";

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
