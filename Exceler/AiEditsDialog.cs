using System.Text;

namespace Exceler;

/// <summary>Takes an AI assistant's reply, shows what its edits would do, and lets the user apply them or not.</summary>
internal sealed class AiEditsDialog : Form
{
    private readonly TextBox _reply = CreateBox(readOnly: false);
    private readonly TextBox _report = CreateBox(readOnly: true);
    private readonly Button _apply = new() { Text = "&Apply", AutoSize = true, Enabled = false };
    private readonly TextBox _note = new() { Dock = DockStyle.Bottom, PlaceholderText = "Note to your assistant, added by Copy Report (optional)" };
    private readonly Button _copy = new() { Text = "&Copy Report", AutoSize = true, Enabled = false };
    private readonly Font _font = Theme.CreateMonoFont();
    private string _feedback = string.Empty; // what the assistant needs to hear about the last check
    private readonly Func<string, AiEditResult> _check;

    /// <summary>The checked result to apply, when the dialog returns OK.</summary>
    public AiEditResult? Result { get; private set; }

    public AiEditsDialog(Func<string, AiEditResult> check, string? reply = null)
    {
        _check = check;
        Text = "Apply AI Edits";
        ClientSize = new Size(820, 600);
        MinimumSize = new Size(520, 400);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;

        _reply.Font = _report.Font = _font;
        _reply.PlaceholderText = "Paste your assistant's reply here, then choose Check.";
        _reply.TextChanged += (_, _) => { Result = null; _apply.Enabled = _copy.Enabled = false; };

        var load = new Button { Text = "&Load File...", AutoSize = true };
        load.Click += (_, _) => LoadReply();
        var checkButton = new Button { Text = "Chec&k", AutoSize = true };
        checkButton.Click += (_, _) => Check();
        _copy.Click += (_, _) => CopyReport();
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        _apply.Click += (_, _) => DialogResult = DialogResult.OK;
        CancelButton = cancel;

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
        buttons.Controls.AddRange(new Control[] { cancel, _apply, _copy, checkButton, load });

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, Size = ClientSize, SplitterDistance = 250 };
        split.Panel1.Controls.Add(_reply);
        split.Panel2.Controls.Add(_report);

        Controls.Add(split);
        Controls.Add(_note);
        Controls.Add(buttons);
        Disposed += (_, _) => _font.Dispose();

        if (reply != null)
        {
            SetText(_reply, reply);
            Shown += (_, _) => Check();
        }
    }

    private static TextBox CreateBox(bool readOnly) => new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ScrollBars = ScrollBars.Both,
        WordWrap = readOnly,
        AcceptsReturn = true,
        MaxLength = 0,
        ReadOnly = readOnly
    };

    private void LoadReply()
    {
        using var dialog = new OpenFileDialog { Title = "Open the reply", Filter = "Text files (*.txt;*.toml;*.md)|*.txt;*.toml;*.md|All files (*.*)|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            SetText(_reply, File.ReadAllText(dialog.FileName));
            Check();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Could not read the file:\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void Check()
    {
        Cursor.Current = Cursors.WaitCursor;
        var result = _check(_reply.Text);
        Cursor.Current = Cursors.Default;

        var report = new StringBuilder();
        void Section(string title, IReadOnlyList<string> lines)
        {
            if (lines.Count == 0) return;
            report.AppendLine(title);
            foreach (string line in lines) report.Append("  ").AppendLine(line);
            report.AppendLine();
        }

        Section("These edits can't be applied, so nothing will change:", result.Errors);
        Section("Warnings:", result.Warnings);
        Section("New problems the workbook would have:", result.Problems);
        Section($"Changes ({result.Changes.Count:N0}):", result.Changes);
        if (result.Tables != null && result.Changes.Count == 0)
            report.AppendLine("The edits change nothing.");

        SetText(_report, report.ToString());

        // The assistant knows what it asked for, so it only needs to be told what went wrong.
        var wrong = result.Errors.Concat(result.Warnings).Concat(result.Problems).ToList();
        _feedback = wrong.Count == 0 ? string.Empty : string.Join("\r\n", wrong);
        _copy.Enabled = true;
        Result = result.Tables != null && result.Changes.Count > 0 ? result : null;
        _apply.Enabled = Result != null;
    }

    private void CopyReport()
    {
        string text = "None of your edits have been applied.";
        if (_feedback.Length > 0) text += " Checking them found:\r\n" + _feedback;
        if (_note.Text.Trim().Length > 0) text += "\r\n" + _note.Text.Trim();
        text += "\r\nReply with a corrected, complete edit block.";
        try
        {
            Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            MessageBox.Show(this, $"Could not use the clipboard:\n{ex.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>A Windows text box only breaks lines at CRLF.</summary>
    private static void SetText(TextBox box, string text) =>
        box.Text = text.ReplaceLineEndings("\r\n");
}
