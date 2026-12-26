using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Columnwright;

/// <summary>Modeless window that displays the embedded Columnwright User Guide.</summary>
internal sealed class UserGuideDialog : Form
{
    private const string ResourceName = "Columnwright.UserGuide.md";
    private readonly WebBrowser _browser;

    public UserGuideDialog()
    {
        Text = "Columnwright User Guide";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ShowIcon = false;
        KeyPreview = true;
        MinimumSize = new Size(640, 480);
        ClientSize = new Size(920, 700);

        _browser = new WebBrowser
        {
            Dock = DockStyle.Fill,
            AllowWebBrowserDrop = false,
            WebBrowserShortcutsEnabled = true,
            ScriptErrorsSuppressed = true
        };
        _browser.Navigating += Browser_Navigating;
        _browser.DocumentText = BuildHtmlDocument(LoadMarkdown());

        Controls.Add(_browser);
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

    private static string LoadMarkdown()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
        if (stream == null)
            return "# Columnwright User Guide\n\nThe embedded user guide could not be found.";

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static string BuildHtmlDocument(string markdown)
    {
        string body = MarkdownToHtml(markdown);
        return $$"""
            <!DOCTYPE html>
            <html>
            <head>
            <meta charset="utf-8">
            <meta http-equiv="X-UA-Compatible" content="IE=edge">
            <title>Columnwright User Guide</title>
            <style>
            body {
                font-family: "Segoe UI", Tahoma, sans-serif;
                font-size: 14px;
                line-height: 1.55;
                color: #202124;
                background: #ffffff;
                margin: 0;
                padding: 24px 32px 48px 32px;
                max-width: 920px;
            }
            h1, h2, h3, h4 {
                color: #1a1a1a;
                margin-top: 24px;
                margin-bottom: 10px;
                font-weight: 600;
            }
            h1 { font-size: 26px; border-bottom: 1px solid #dadce0; padding-bottom: 8px; margin-top: 0; }
            h2 { font-size: 20px; border-bottom: 1px solid #eceef1; padding-bottom: 6px; }
            h3 { font-size: 16px; }
            p { margin: 8px 0 12px 0; }
            a { color: #005a9e; text-decoration: none; }
            a:hover { text-decoration: underline; }
            code {
                font-family: Consolas, "Courier New", monospace;
                font-size: 13px;
                background: #f3f4f6;
                padding: 1px 5px;
                border-radius: 3px;
            }
            pre {
                font-family: Consolas, "Courier New", monospace;
                font-size: 13px;
                background: #f6f8fa;
                border: 1px solid #dadce0;
                border-radius: 4px;
                padding: 12px 14px;
                overflow-x: auto;
                line-height: 1.4;
            }
            pre code {
                background: transparent;
                padding: 0;
            }
            blockquote {
                margin: 12px 0;
                padding: 8px 14px;
                border-left: 4px solid #0078d4;
                background: #f5f9fd;
                color: #3c4043;
            }
            blockquote p { margin: 4px 0; }
            ul, ol { margin: 6px 0 12px 0; padding-left: 26px; }
            li { margin: 4px 0; }
            table {
                border-collapse: collapse;
                margin: 12px 0 16px 0;
                width: 100%;
                font-size: 13.5px;
            }
            th, td {
                border: 1px solid #dadce0;
                padding: 6px 10px;
                text-align: left;
                vertical-align: top;
            }
            th {
                background: #f3f4f6;
                font-weight: 600;
            }
            hr {
                border: 0;
                border-top: 1px solid #dadce0;
                margin: 24px 0;
            }
            </style>
            </head>
            <body>
            {{body}}
            </body>
            </html>
            """;
    }

    private static string MarkdownToHtml(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder();
        int i = 0;

        while (i < lines.Length)
        {
            string line = lines[i];

            if (string.IsNullOrWhiteSpace(line))
            {
                i++;
                continue;
            }

            // Fenced code block
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                sb.Append("<pre><code>");
                i++;
                while (i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    sb.Append(WebUtility.HtmlEncode(lines[i])).Append('\n');
                    i++;
                }
                if (i < lines.Length) i++;
                sb.Append("</code></pre>\n");
                continue;
            }

            // Horizontal rule
            if (Regex.IsMatch(line.Trim(), @"^-{3,}$|^\*{3,}$"))
            {
                sb.Append("<hr>\n");
                i++;
                continue;
            }

            // Heading
            var heading = Regex.Match(line, @"^(#{1,6})\s+(.+)$");
            if (heading.Success)
            {
                int level = heading.Groups[1].Value.Length;
                string text = heading.Groups[2].Value.Trim();
                string id = Slugify(text);
                sb.Append($"<h{level} id=\"{id}\">{FormatInline(text)}</h{level}>\n");
                i++;
                continue;
            }

            // Table (header + separator row)
            if (line.TrimStart().StartsWith('|') &&
                i + 1 < lines.Length &&
                Regex.IsMatch(lines[i + 1].Trim(), @"^\|[\s:|-]+\|?$"))
            {
                sb.Append("<table>\n<thead><tr>");
                foreach (var cell in SplitTableRow(line))
                    sb.Append("<th>").Append(FormatInline(cell)).Append("</th>");
                sb.Append("</tr></thead>\n<tbody>\n");
                i += 2;
                while (i < lines.Length && lines[i].TrimStart().StartsWith('|'))
                {
                    sb.Append("<tr>");
                    foreach (var cell in SplitTableRow(lines[i]))
                        sb.Append("<td>").Append(FormatInline(cell)).Append("</td>");
                    sb.Append("</tr>\n");
                    i++;
                }
                sb.Append("</tbody>\n</table>\n");
                continue;
            }

            // Blockquote
            if (line.TrimStart().StartsWith('>'))
            {
                sb.Append("<blockquote><p>");
                bool first = true;
                while (i < lines.Length && lines[i].TrimStart().StartsWith('>'))
                {
                    string content = lines[i].TrimStart()[1..].TrimStart();
                    if (!first) sb.Append("<br>");
                    sb.Append(FormatInline(content));
                    first = false;
                    i++;
                }
                sb.Append("</p></blockquote>\n");
                continue;
            }

            // Unordered list
            if (Regex.IsMatch(line, @"^\s*[-*]\s+"))
            {
                sb.Append("<ul>\n");
                while (i < lines.Length && Regex.IsMatch(lines[i], @"^\s*[-*]\s+"))
                {
                    string item = Regex.Replace(lines[i], @"^\s*[-*]\s+", string.Empty);
                    sb.Append("<li>").Append(FormatInline(item)).Append("</li>\n");
                    i++;
                }
                sb.Append("</ul>\n");
                continue;
            }

            // Ordered list
            if (Regex.IsMatch(line, @"^\s*\d+\.\s+"))
            {
                sb.Append("<ol>\n");
                while (i < lines.Length && Regex.IsMatch(lines[i], @"^\s*\d+\.\s+"))
                {
                    string item = Regex.Replace(lines[i], @"^\s*\d+\.\s+", string.Empty);
                    sb.Append("<li>").Append(FormatInline(item)).Append("</li>\n");
                    i++;
                }
                sb.Append("</ol>\n");
                continue;
            }

            // Paragraph
            var para = new StringBuilder();
            while (i < lines.Length &&
                   !string.IsNullOrWhiteSpace(lines[i]) &&
                   !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal) &&
                   !lines[i].TrimStart().StartsWith('>') &&
                   !Regex.IsMatch(lines[i], @"^#{1,6}\s+") &&
                   !Regex.IsMatch(lines[i].Trim(), @"^-{3,}$|^\*{3,}$") &&
                   !Regex.IsMatch(lines[i], @"^\s*[-*]\s+") &&
                   !Regex.IsMatch(lines[i], @"^\s*\d+\.\s+") &&
                   !(lines[i].TrimStart().StartsWith('|') && i + 1 < lines.Length &&
                     Regex.IsMatch(lines[i + 1].Trim(), @"^\|[\s:|-]+\|?$")))
            {
                if (para.Length > 0) para.Append(' ');
                para.Append(lines[i].Trim());
                i++;
            }
            sb.Append("<p>").Append(FormatInline(para.ToString())).Append("</p>\n");
        }

        return sb.ToString();
    }

    private static List<string> SplitTableRow(string line)
    {
        string trimmed = line.Trim();
        if (trimmed.StartsWith('|')) trimmed = trimmed[1..];
        if (trimmed.EndsWith('|')) trimmed = trimmed[..^1];

        var cells = new List<string>();
        var current = new StringBuilder();
        bool escaped = false;
        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (escaped)
            {
                current.Append(c);
                escaped = false;
            }
            else if (c == '\\')
            {
                escaped = true;
            }
            else if (c == '|')
            {
                cells.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        cells.Add(current.ToString().Trim());
        return cells;
    }

    private static string FormatInline(string text)
    {
        // Extract inline code spans first so formatting inside `...` is not altered.
        var codeSpans = new List<string>();
        string withPlaceholders = Regex.Replace(text, @"`([^`]+)`", m =>
        {
            int idx = codeSpans.Count;
            codeSpans.Add($"<code>{WebUtility.HtmlEncode(m.Groups[1].Value)}</code>");
            return $"\u0001CODE{idx}\u0001";
        });

        string encoded = WebUtility.HtmlEncode(withPlaceholders);

        // Links: [label](url)
        encoded = Regex.Replace(encoded, @"\[([^\]]+)\]\(([^)]+)\)", m =>
            $"<a href=\"{m.Groups[2].Value}\">{m.Groups[1].Value}</a>");

        // Bold: **text**
        encoded = Regex.Replace(encoded, @"\*\*([^*]+)\*\*", "<strong>$1</strong>");

        // Italic: *text*
        encoded = Regex.Replace(encoded, @"(?<!\*)\*([^*]+)\*(?!\*)", "<em>$1</em>");

        // Restore code spans
        encoded = Regex.Replace(encoded, @"\u0001CODE(\d+)\u0001", m =>
            codeSpans[int.Parse(m.Groups[1].Value)]);

        return encoded;
    }

    private static string Slugify(string headingText)
    {
        string plain = Regex.Replace(headingText, @"`([^`]+)`", "$1").ToLowerInvariant();
        var sb = new StringBuilder();
        foreach (char c in plain)
        {
            if (char.IsLetterOrDigit(c) || c == '-' || c == '_')
                sb.Append(c);
            else if (c == ' ')
                sb.Append('-');
        }
        return sb.ToString();
    }
}
