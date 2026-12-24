namespace Exceler;

/// <summary>
/// How every window that uses AI takes a request: a box, <b>Ask AI</b> for the built-in service, <b>Copy Prompt</b> for
/// the user's own assistant, the choice to include sample values, what is sent where, and what is happening. Windows add
/// to this rather than making their own, so that they stay alike.
/// </summary>
internal sealed class AiRequestBar : TableLayoutPanel
{
    private const string AskText = "Ask A&I";

    public readonly TextBox Request = new() { Name = "request", Dock = DockStyle.Fill };
    public readonly Button Ask = new() { Name = "ask", Text = AskText, AutoSize = true };
    public readonly Button Copy = new() { Name = "copy", Text = "Cop&y Prompt", AutoSize = true };
    public readonly CheckBox Samples = new() { Text = "Include sample &values", AutoSize = true, Margin = new Padding(12, 6, 3, 3) };

    private readonly FlowLayoutPanel _buttons = new() { AutoSize = true, Margin = new Padding(0) };
    private readonly Label _status = new() { AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false, Visible = false };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };
    private readonly System.Diagnostics.Stopwatch _clock = new();
    private string _doing = string.Empty;
    private bool _asking;

    /// <param name="placeholder">What to type in the box; null for a window that takes the request elsewhere.</param>
    /// <param name="notice">The line made by <see cref="Notice"/>.</param>
    public AiRequestBar(string? placeholder, string notice)
    {
        AutoSize = true;
        ColumnCount = 1;
        Dock = DockStyle.Fill;
        Margin = new Padding(0, 0, 0, 6);
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Request.PlaceholderText = placeholder ?? string.Empty;
        Request.Visible = Samples.Visible = placeholder != null;
        _buttons.Controls.AddRange(new Control[] { Ask, Copy, Samples });
        var note = new Label
        {
            Text = notice, AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false, ForeColor = Theme.MutedText
        };
        Controls.Add(Request, 0, 0);
        Controls.Add(_buttons, 0, 1);
        Controls.Add(note, 0, 2);
        Controls.Add(_status, 0, 3);
        _timer.Tick += (_, _) => Show($"{_doing} {(int)_clock.Elapsed.TotalSeconds} s", Theme.MutedText);
    }

    /// <summary>What is sent where, worded the same in every window.</summary>
    /// <param name="settings">Null if the user's settings file can't be used, which <paramref name="error"/> says.</param>
    /// <param name="sent">What goes besides sample values.</param>
    /// <param name="reply">Where the reply of the user's own assistant goes.</param>
    public static string Notice(SqlAssistantSettings? settings, string? error, string sent, string reply)
    {
        string own = $"Copy Prompt is for your own assistant: {reply}.";
        if (settings == null) return $"{error} {own}";
        string warning = settings.MayLog
            ? " Its free models may log what is sent: don't send personal or confidential data."
            : "";
        return $"Ask AI sends {sent} to {new Uri(settings.Url).Host}, with sample values only if you include them." +
               $"{warning} {own}";
    }

    /// <summary>While true, the Ask button stops the request.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Asking
    {
        get => _asking;
        set
        {
            _asking = value;
            Ask.Text = value ? "Stop" : AskText;
        }
    }

    /// <summary>Puts another button after Copy Prompt.</summary>
    public void AddButton(Button button)
    {
        _buttons.Controls.Add(button);
        _buttons.Controls.SetChildIndex(button, _buttons.Controls.IndexOf(Copy) + 1);
    }

    /// <summary>Shows what is being waited for, and for how long it has been.</summary>
    public void Waiting(string text)
    {
        _doing = text;
        _clock.Restart();
        _timer.Start();
        Show(text, Theme.MutedText);
    }

    /// <summary>Says how things stand, ending any wait.</summary>
    public void Say(string text, bool failed = false)
    {
        _timer.Stop();
        Show(text, failed ? Theme.ErrorText : Theme.MutedText);
    }

    /// <summary>Puts a prompt on the clipboard, saying <paramref name="done"/> or why it couldn't.</summary>
    public void CopyPrompt(string prompt, string done)
    {
        try
        {
            Clipboard.SetText(prompt);
            Say(done);
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            Say($"Could not use the clipboard: {ex.Message}", failed: true);
        }
    }

    // Enter in the box asks, rather than pressing the window's default button.
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Enter && Request.Focused)
        {
            if (!Asking) Ask.PerformClick();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void Show(string text, Color color)
    {
        _status.ForeColor = color;
        _status.Text = text;
        _status.Visible = text.Length > 0;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
