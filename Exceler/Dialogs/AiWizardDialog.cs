using System.Text;
using System.Text.Json.Nodes;

namespace Exceler;

/// <summary>
/// General help from AI with the whole workbook, one step at a time: say what is wanted, get a reply (from the built-in
/// AI, or from the user's own assistant by copy and paste), then look over what it would change before applying it.
/// A reply that isn't right can be sent back, as often as needed.
/// </summary>
internal sealed class AiWizardDialog : Form
{
    private enum Step { Request, Reply, Review }

    // A whole workbook takes a model longer to answer than a single query does.
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(5);

    private readonly Func<string, int, AiTopics, string> _export;
    private readonly Func<string, AiEditResult> _check;
    private readonly SqlAssistantSettings? _settings;
    private readonly HttpClient? _client;

    private readonly TabControl _steps = new() { Name = "steps", Dock = DockStyle.Fill };

    // step 1
    private readonly TextBox _request = CreateBox("request", readOnly: false);
    private readonly List<(CheckBox Box, AiTopics Topic)> _topics = new();
    private readonly CheckBox _sample = new()
    {
        Text = $"Send only the first {WorkbookExport.SampleRows} &rows of each table (the Library stays whole)", AutoSize = true
    };
    private readonly Label _size = new() { AutoSize = true, Dock = DockStyle.Fill };

    // step 2
    private readonly AiRequestBar _ai;
    private readonly Button _paste = new() { Name = "paste", Text = "Paste &Reply", AutoSize = true };
    private readonly TextBox _reply = CreateBox("reply", readOnly: false);

    // step 3
    private readonly TextBox _report = CreateBox("report", readOnly: true);
    private readonly TextBox _note = new()
    {
        Name = "note", Dock = DockStyle.Fill,
        PlaceholderText = "To send it back: what should be different, or your answer to its question"
    };
    private readonly Button _again = new() { Name = "again", Text = "Ask AI Aga&in", AutoSize = true };
    private readonly Button _followUp = new() { Name = "followUp", Text = "Copy &Follow-up", AutoSize = true };

    private readonly Button _back = new() { Name = "back", Text = "< &Back", AutoSize = true };
    private readonly Button _next = new() { Name = "next", Text = "&Next >", AutoSize = true };
    private readonly Button _apply = new() { Name = "apply", Text = "&Apply", AutoSize = true };

    private readonly Font _font = Theme.CreateMonoFont();
    private List<JsonObject>? _sent; // what the AI has been told, up to its last reply
    private CancellationTokenSource? _asking;
    private bool _confirmed; // the user has agreed to the workbook being sent
    private string _wrong = string.Empty; // what the assistant needs to hear about the last check

    /// <summary>The checked result to apply, when the dialog returns OK.</summary>
    public AiEditResult? Result { get; private set; }

    /// <summary>Asks the user whether to send; a test answers for them.</summary>
    internal Func<string, bool> Confirm;

    /// <param name="export">The prompt for a request, with at most so many rows of each table and these topics.</param>
    /// <param name="check">What a reply would change.</param>
    /// <param name="waiting">A reply already on the clipboard, which the first step offers to review.</param>
    public AiWizardDialog(Func<string, int, AiTopics, string> export, Func<string, AiEditResult> check,
        SqlAssistantSettings? settings, string? settingsError, string? waiting = null, HttpClient? client = null)
    {
        _export = export;
        _check = check;
        _settings = settings;
        _client = client;
        Confirm = text => MessageBox.Show(this, text, "Ask AI", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2) == DialogResult.OK;

        Text = "Ask AI";
        ClientSize = new Size(820, 620);
        MinimumSize = new Size(640, 520);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        KeyPreview = true;

        string sends = settings == null
            ? $"{settingsError} Copy Prompt still works."
            : $"Ask AI sends your request and this whole file, rows included, to {new Uri(settings.Url).Host}." +
              (settings.MayLog ? " Its free models may log it: don't send personal or confidential data." : "");

        _ai = new AiRequestBar(null, sends + " Copy Prompt is for your own assistant: copy its reply, then choose Paste Reply.");
        _ai.AddButton(_paste);
        _reply.Font = _report.Font = _font;
        _reply.PlaceholderText = "The reply appears here: from Ask AI, or paste your own assistant's.";

        _steps.TabPages.Add(RequestPage(sends, waiting));
        _steps.TabPages.Add(ReplyPage());
        _steps.TabPages.Add(ReviewPage());

        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        CancelButton = cancel;
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6)
        };
        buttons.Controls.AddRange(new Control[] { cancel, _apply, _next, _back });

        _back.Click += (_, _) => _steps.SelectedIndex--;
        _next.Click += (_, _) => _steps.SelectedIndex++;
        _apply.Click += (_, _) => DialogResult = DialogResult.OK;
        _steps.Selecting += (_, e) =>
            e.Cancel = _asking != null || (e.TabPageIndex == (int)Step.Review && _reply.Text.Trim().Length == 0);
        _steps.SelectedIndexChanged += (_, _) => EnterStep();
        _request.TextChanged += (_, _) => ComposeChanged();
        _sample.CheckedChanged += (_, _) => ComposeChanged();
        _reply.TextChanged += (_, _) => { Result = null; Buttons(); };
        _ai.Ask.Enabled = settings != null;
        _ai.Ask.Click += async (_, _) =>
        {
            if (_asking != null) _asking.Cancel();
            else await AskAsync(null);
        };
        _ai.Copy.Click += (_, _) => CopyPrompt();
        _paste.Click += (_, _) => PasteReply();
        _again.Click += async (_, _) =>
        {
            if (FollowUp() is { } text) await AskAsync(text);
        };
        _followUp.Click += (_, _) => CopyFollowUp();
        KeyDown += (_, e) =>
        {
            if (!e.Control || e.KeyCode != Keys.Enter || Current != Step.Request) return;
            e.SuppressKeyPress = true;
            _next.PerformClick();
        };

        Controls.Add(_steps);
        Controls.Add(buttons);
        ActiveControl = _request;
        FormClosed += (_, _) => _asking?.Cancel();
        Disposed += (_, _) => _font.Dispose();
        ShowSize();
        Buttons();
    }

    // Until the window is shown, a tab control says no page is selected.
    private Step Current => (Step)Math.Max(_steps.SelectedIndex, 0);

    private static TextBox CreateBox(string name, bool readOnly) => new()
    {
        Name = name, Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, MaxLength = 0, ReadOnly = readOnly,
        ScrollBars = ScrollBars.Vertical
    };

    // A column of controls as wide as the page; the one at 'fill' takes the height that is left.
    private static TabPage Page(string title, int fill, params Control[] rows)
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows.Length, Padding = new Padding(8) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < rows.Length; i++)
        {
            layout.RowStyles.Add(i == fill ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(rows[i], 0, i);
        }
        var page = new TabPage(title) { UseVisualStyleBackColor = true };
        page.Controls.Add(layout);
        return page;
    }

    private static Label Say(string text, bool muted = false)
    {
        var label = new Label { Text = text, AutoSize = true, Dock = DockStyle.Fill, UseMnemonic = false, Margin = new Padding(3, 6, 3, 3) };
        if (muted) label.ForeColor = Theme.MutedText;
        return label;
    }

    private static FlowLayoutPanel Line(params Control[] controls)
    {
        var line = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
        line.Controls.AddRange(controls);
        return line;
    }

    private TabPage RequestPage(string sends, string? waiting)
    {
        var rows = new List<Control> { Say("What should the AI do?"), _request };
        rows.Add(Say("Leave these checked unless you are sure your request has nothing to do with them. Unchecking one " +
                     "shortens the reference sent with your tables; your rows are still sent."));
        AddTopic(AiTopics.Links, "&Links between tables");
        AddTopic(AiTopics.Sql, "&SQL() queries and saved reports");
        AddTopic(AiTopics.Analytic, "&Totals, ranks and other calculations across rows");
        AddTopic(AiTopics.External, "&External tables: pulling from a file or URL, and their current settings");
        rows.Add(_sample);
        rows.Add(_size);
        rows.Add(Say(sends, muted: true));

        if (waiting != null)
        {
            var review = new Button { Name = "review", Text = "Re&view It", AutoSize = true };
            review.Click += (_, _) =>
            {
                SetText(_reply, waiting);
                _steps.SelectedIndex = (int)Step.Review;
            };
            rows.Add(Line(Say("A reply with changes is on the clipboard."), review));
        }
        return Page("1. Request", fill: 1, rows.ToArray());

        void AddTopic(AiTopics topic, string text)
        {
            var box = new CheckBox { Text = text, AutoSize = true, Checked = true, Margin = new Padding(3, 1, 3, 1) };
            box.CheckedChanged += (_, _) => ComposeChanged();
            _topics.Add((box, topic));
            rows.Add(box);
        }
    }

    private TabPage ReplyPage()
    {
        var load = new Button { Text = "&Load File...", AutoSize = true };
        load.Click += (_, _) => LoadReply();
        return Page("2. Reply", fill: 1, _ai, _reply, Line(load));
    }

    private TabPage ReviewPage()
    {
        var send = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 3, Margin = new Padding(0) };
        send.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        send.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        send.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        send.Controls.Add(_note, 0, 0);
        send.Controls.Add(_again, 1, 0);
        send.Controls.Add(_followUp, 2, 0);
        return Page("3. Review", fill: 1, Say("Nothing changes until you choose Apply."), _report, send);
    }

    private AiTopics Topics => _topics.Where(t => t.Box.Checked).Aggregate(AiTopics.None, (all, t) => all | t.Topic);

    private string Prompt() => _export(_request.Text, _sample.Checked ? WorkbookExport.SampleRows : int.MaxValue, Topics);

    // What would be sent is no longer what was agreed to, or what the conversation began with.
    private void ComposeChanged()
    {
        _confirmed = false;
        _sent = null;
        if (Current == Step.Request) ShowSize();
    }

    private void ShowSize()
    {
        int length = Prompt().Length;
        bool large = length > WorkbookExport.LargeExport;
        _size.Text = $"To be sent: {length:N0} characters (roughly {length / 4:N0} tokens)." +
                     (large ? " That may be too big for a chat." : "");
        _size.ForeColor = large ? Theme.ErrorText : Theme.MutedText;
    }

    private void Buttons()
    {
        bool busy = _asking != null;
        _back.Enabled = !busy && Current != Step.Request;
        _next.Visible = Current != Step.Review;
        _next.Enabled = !busy && (Current == Step.Request || _reply.Text.Trim().Length > 0);
        _apply.Visible = Current == Step.Review;
        _apply.Enabled = Result != null;
        _paste.Enabled = !busy;
        _again.Enabled = !busy && _settings != null;
    }

    private void EnterStep()
    {
        if (Current == Step.Review) Check();
        else if (Current == Step.Request) ShowSize();
        Buttons();
    }

    private void CopyPrompt() => _ai.CopyPrompt(Prompt(),
        "Prompt copied. Paste it into your assistant, copy its reply, then choose Paste Reply.");

    private void PasteReply()
    {
        string text;
        try
        {
            text = Clipboard.GetText();
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            _ai.Say($"Could not use the clipboard: {ex.Message}", failed: true);
            return;
        }

        // the prompt has example edits in it, so it must not be taken for a reply
        if (text.Trim().Length == 0 || text.Contains(AiGuide.Title, StringComparison.Ordinal))
        {
            _ai.Say("Copy your assistant's reply first, then choose Paste Reply.", failed: true);
            return;
        }
        SetText(_reply, text);
        _steps.SelectedIndex = (int)Step.Review;
    }

    private void LoadReply()
    {
        using var dialog = new OpenFileDialog { Title = "Open the reply", Filter = "Text files (*.txt;*.toml;*.md)|*.txt;*.toml;*.md|All files (*.*)|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            SetText(_reply, File.ReadAllText(dialog.FileName));
            _steps.SelectedIndex = (int)Step.Review;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ai.Say($"Could not read the file: {ex.Message}", failed: true);
        }
    }

    /// <summary>Asks the AI for a first reply, or with <paramref name="followUp"/> for a better one.</summary>
    private async Task AskAsync(string? followUp)
    {
        if (_settings == null || _asking != null) return;
        string prompt = Prompt();
        if (!_confirmed)
        {
            string warning = _settings.MayLog ? "\n\nIts free models may log it: don't send personal or confidential data." : "";
            if (!Confirm($"Send your request and this whole file, rows included ({prompt.Length:N0} characters), to " +
                         $"{new Uri(_settings.Url).Host}?{warning}"))
                return;
            _confirmed = true;
        }

        var messages = new List<JsonObject>(_sent ?? new List<JsonObject> { SqlAssistant.Message("user", prompt) });
        if (followUp != null)
        {
            messages.Add(SqlAssistant.Message("assistant", _reply.Text));
            messages.Add(SqlAssistant.Message("user", followUp));
        }

        _steps.SelectedIndex = (int)Step.Reply; // where the waiting is shown
        using var asking = new CancellationTokenSource();
        _asking = asking;
        _ai.Asking = true;
        _ai.Waiting("Waiting for the AI's reply...");
        Buttons();
        string? reply = null;
        try
        {
            var (got, error) = await SqlAssistant.ChatAsync(_settings,
                new JsonArray(messages.Select(m => (JsonNode)m.DeepClone()).ToArray()), asking.Token, _client, Patience);
            if (IsDisposed || asking.IsCancellationRequested) return;
            if (got == null) _ai.Say($"{error} {SqlAssistant.CopyInstead}", failed: true);
            reply = got;
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed) _ai.Say("Stopped.");
        }
        finally
        {
            _asking = null;
            if (!IsDisposed)
            {
                _ai.Asking = false;
                Buttons();
            }
        }

        if (reply == null || IsDisposed) return;
        _sent = messages;
        _ai.Say(string.Empty);
        _note.Clear();
        SetText(_reply, reply);
        _steps.SelectedIndex = (int)Step.Review;
    }

    private void Check()
    {
        Result = null;
        _wrong = string.Empty;

        // A question or an explanation is not a failed edit: show it, so that it can be answered.
        if (!_reply.Text.Contains("[[edit]]", StringComparison.Ordinal))
        {
            SetText(_report, "The reply makes no changes. It says:\n\n" + _reply.Text);
            return;
        }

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
        Section("New problems the file would have:", result.Problems);
        Section($"Changes ({result.Changes.Count:N0}):", result.Changes);
        if (result.Tables != null && result.Changes.Count == 0)
            report.AppendLine("The edits change nothing.");

        SetText(_report, report.ToString());

        // The assistant knows what it asked for, so it only needs to be told what went wrong.
        _wrong = string.Join("\r\n", result.Errors.Concat(result.Warnings).Concat(result.Problems));
        Result = result.Tables != null && result.Changes.Count > 0 ? result : null;
    }

    /// <summary>What to tell the assistant about its last reply, or null if there is nothing to say yet.</summary>
    private string? FollowUp()
    {
        string note = _note.Text.Trim();
        if (note.Length == 0 && _wrong.Length == 0)
        {
            _note.Focus();
            _note.PlaceholderText = "Say what should be different first";
            return null;
        }

        if (!_reply.Text.Contains("[[edit]]", StringComparison.Ordinal)) return note;
        string text = "None of your edits have been applied.";
        if (_wrong.Length > 0) text += " Checking them found:\r\n" + _wrong;
        if (note.Length > 0) text += "\r\n" + note;
        return text + "\r\nReply with a corrected, complete edit block.";
    }

    private void CopyFollowUp()
    {
        if (FollowUp() is not { } text) return;
        _steps.SelectedIndex = (int)Step.Reply;
        _ai.CopyPrompt(text, "Follow-up copied. Paste it into the same chat, copy the new reply, then choose Paste Reply.");
    }

    /// <summary>A Windows text box only breaks lines at CRLF.</summary>
    private static void SetText(TextBox box, string text) =>
        box.Text = text.ReplaceLineEndings("\r\n");
}
