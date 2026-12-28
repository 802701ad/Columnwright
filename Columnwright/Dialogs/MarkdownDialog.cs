using System.Diagnostics;

namespace Columnwright;

/// <summary>Modeless window that displays a Markdown document. Web links open in the user's browser.</summary>
internal class MarkdownDialog : Form
{
    public MarkdownDialog(string title, string markdown)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ShowIcon = false;
        KeyPreview = true;
        MinimumSize = new Size(640, 480);
        ClientSize = new Size(920, 700);

        var browser = new WebBrowser
        {
            Dock = DockStyle.Fill,
            AllowWebBrowserDrop = false,
            WebBrowserShortcutsEnabled = true,
            ScriptErrorsSuppressed = true
        };
        browser.Navigating += Browser_Navigating;
        browser.DocumentText = MarkdownHtml.ToPage(markdown, title);

        Controls.Add(browser);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            Close();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void Browser_Navigating(object? sender, WebBrowserNavigatingEventArgs e)
    {
        if (e.Url == null) return;
        string url = e.Url.ToString();
        if (url.Equals("about:blank", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("about:blank#", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (e.Url.Scheme is "http" or "https")
        {
            e.Cancel = true;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
                // Ignore if no browser is available.
            }
        }
    }
}
