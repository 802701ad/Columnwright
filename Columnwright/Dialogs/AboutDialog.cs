using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Columnwright;

/// <summary>Help → About: what program this is, which version of it, and where new ones are.</summary>
internal sealed class AboutDialog : Form
{
    private const string Website = "https://github.com/802701ad/Columnwright";

    private readonly Font _nameFont;
    private readonly Bitmap? _icon;

    public AboutDialog()
    {
        Text = "About Columnwright";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        AutoScaleMode = AutoScaleMode.Font;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);
        _nameFont = new Font(Font.FontFamily, Font.Size * 1.8f, FontStyle.Bold);

        // "0.1.0-beta.2+<commit>": the part after the plus says which source this was built from.
        string[] version = (Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? Application.ProductVersion)
            .Split('+');
        string build = version.Length > 1 ? $" (build {version[1][..Math.Min(7, version[1].Length)]})" : string.Empty;
        string details = $"Version {version[0]}{build}\n{RuntimeInformation.FrameworkDescription}";

        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Columnwright.Columnwright.ico"))
            if (stream != null)
            {
                using var icon = new Icon(stream, 64, 64);
                _icon = icon.ToBitmap();
            }

        var picture = new PictureBox
        {
            Image = _icon,
            Size = new Size(64, 64),
            SizeMode = PictureBoxSizeMode.Zoom,
            Margin = new Padding(0, 0, 16, 0)
        };
        var text = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = Padding.Empty
        };
        var link = new LinkLabel { Text = Website, AutoSize = true, Margin = new Padding(3, 0, 3, 12) };
        link.LinkClicked += (_, _) => Open(Website);
        text.Controls.Add(new Label { Text = "Columnwright", Font = _nameFont, AutoSize = true });
        text.Controls.Add(new Label { Text = details, AutoSize = true, Margin = new Padding(3, 6, 3, 12) });
        text.Controls.Add(link);

        var copyButton = new Button { Text = "Copy", Size = new Size(80, 28) };
        copyButton.Click += (_, _) =>
        {
            try { Clipboard.SetText($"Columnwright\r\n{details.ReplaceLineEndings("\r\n")}"); }
            catch (ExternalException) { /* clipboard busy; ignore */ }
        };
        var okButton = new Button { Text = "OK", Size = new Size(80, 28), DialogResult = DialogResult.OK };
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right };
        buttons.Controls.Add(copyButton);
        buttons.Controls.Add(okButton);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Location = new Point(16, 16) };
        layout.Controls.Add(picture, 0, 0);
        layout.Controls.Add(text, 1, 0);
        layout.Controls.Add(buttons, 0, 1);
        layout.SetColumnSpan(buttons, 2);
        Controls.Add(layout);

        AcceptButton = okButton;
        CancelButton = okButton;
        ActiveControl = okButton;
    }

    private void Open(string address)
    {
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); }
        catch (Win32Exception ex)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _nameFont.Dispose();
            _icon?.Dispose();
        }
        base.Dispose(disposing);
    }
}
