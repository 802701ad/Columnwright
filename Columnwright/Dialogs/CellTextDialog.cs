using System.Runtime.InteropServices;

namespace Columnwright;

/// <summary>Edits what one cell holds in a window of its own, for text or a formula that is too long for the cell.</summary>
internal sealed class CellTextDialog : Form
{
    private static Size s_size; // as it was left, for the next cell

    private readonly IReadOnlyList<KeyValuePair<string, string>> _functions;
    private readonly string _original;
    private readonly TextBox _input;
    private readonly Label _help;
    private readonly Font _font = Theme.CreateMonoFont();

    /// <summary>The text, with '\n' between lines as cells have it; exactly what it was if nothing was changed.</summary>
    public string Value
    {
        get
        {
            string text = TextLines.NormalizeNewlines(_input.Text);
            return text == TextLines.NormalizeNewlines(_original) ? _original : text.Replace('\t', ' '); // as when pasted into a cell
        }
    }

    /// <param name="selection">What is selected in the text to start with.</param>
    /// <param name="functions">The functions that the table can call, for the help while a formula is typed.</param>
    public CellTextDialog(string title, string text, (int From, int To) selection, IReadOnlyList<KeyValuePair<string, string>> functions)
    {
        _original = text;
        _functions = functions;

        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(720, 460);
        MinimumSize = new Size(420, 240);
        Padding = new Padding(10);

        _input = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            MaxLength = 0,
            Font = _font,
            Text = TextLines.NormalizeNewlines(text).Replace("\n", "\r\n")
        };
        int from = InBox(text, selection.From);
        _input.Select(from, InBox(text, selection.To) - from);
        _input.TextChanged += (_, _) => ShowHelp();
        _input.KeyUp += (_, _) => ShowHelp();
        _input.MouseUp += (_, _) => ShowHelp();

        var okButton = new Button { Text = "OK", Size = new Size(80, 28), DialogResult = DialogResult.OK };
        var cancelButton = new Button { Text = "Cancel", Size = new Size(80, 28), DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false };
        buttons.Controls.Add(okButton);
        buttons.Controls.Add(cancelButton);

        _help = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Theme.MutedText,
            TextAlign = ContentAlignment.MiddleLeft,
            UseMnemonic = false,
            AutoEllipsis = true
        };
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(0, 8, 0, 0) };
        bottom.Controls.Add(_help);
        bottom.Controls.Add(buttons);

        CancelButton = cancelButton;

        // Fill control first, edge-docked controls afterward.
        Controls.Add(_input);
        Controls.Add(bottom);
        ShowHelp();
    }

    /// <summary>Where a place in the cell's text is in the box, whose line breaks are two characters.</summary>
    private static int InBox(string text, int at) => at + text.AsSpan(0, at).Count('\n') - text.AsSpan(0, at).Count("\r\n");

    protected override void Dispose(bool disposing)
    {
        if (disposing) _font.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnLoad(EventArgs e)
    {
        if (!s_size.IsEmpty) Size = s_size; // before it is centred
        base.OnLoad(e);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _input.Focus();
        _input.ScrollToCaret();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        s_size = WindowState == FormWindowState.Normal ? Size : RestoreBounds.Size;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.Enter:
                DialogResult = DialogResult.OK;
                return true;
            case Keys.Control | Keys.V or Keys.Shift | Keys.Insert when _input.Focused:
                PasteLines();
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>Pastes text whose lines may end as on other systems, which the box by itself would run together.</summary>
    private void PasteLines()
    {
        try
        {
            if (Clipboard.ContainsText()) _input.Paste(TextLines.NormalizeNewlines(Clipboard.GetText()).Replace("\n", "\r\n"));
        }
        catch (ExternalException) { /* clipboard busy; ignore */ }
    }

    /// <summary>In a formula, how to call the function the caret is in, as the status bar shows for the cell.</summary>
    private void ShowHelp()
    {
        var help = FormulaHelp.Describe(_input.Text, _input.SelectionStart, _functions);
        _help.Text = help == null ? "Ctrl+Enter: OK" : $"{help}\n{help.Summary}";
    }
}