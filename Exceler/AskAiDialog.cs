namespace Exceler;

/// <summary>Takes what the user wants to ask, to be copied along with the guide and the workbook.</summary>
internal sealed class AskAiDialog : Form
{
    private readonly TextBox _request = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ScrollBars = ScrollBars.Vertical,
        AcceptsReturn = true,
        MaxLength = 0,
        PlaceholderText = "What should your assistant do? (Ctrl+Enter copies)"
    };

    private readonly List<(CheckBox Box, AiTopics Topic)> _topics = new();

    public string Request => _request.Text;

    /// <summary>The optional parts of the guide to send: those left checked.</summary>
    public AiTopics Topics => _topics.Where(t => t.Box.Checked).Aggregate(AiTopics.None, (all, t) => all | t.Topic);

    public AskAiDialog()
    {
        Text = "Copy Prompt for AI";
        ClientSize = new Size(560, 420);
        MinimumSize = new Size(440, 400);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        KeyPreview = true;

        var copy = new Button { Text = "Cop&y Prompt", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        CancelButton = cancel;
        KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                DialogResult = DialogResult.OK;
            }
        };

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
        buttons.Controls.AddRange(new Control[] { cancel, copy });

        var options = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1,
            Padding = new Padding(6, 6, 6, 0)
        };
        options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        options.Controls.Add(new Label
        {
            Text = "Your request is copied with all your tables and a short reference, to paste into your own assistant. Leave these checked " +
                   "unless you are sure your request has nothing to do with them. Unchecking one shortens the reference; " +
                   "your rows are still sent.",
            AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(3, 0, 3, 6)
        });
        AddTopic(AiTopics.Links, "&Links between tables");
        AddTopic(AiTopics.Sql, "&SQL() queries and saved reports");
        AddTopic(AiTopics.Analytic, "&Totals, ranks and other calculations across rows");
        AddTopic(AiTopics.External, "&External tables: pulling from a file or URL, and their current settings");

        void AddTopic(AiTopics topic, string text)
        {
            var box = new CheckBox { Text = text, AutoSize = true, Checked = true, Margin = new Padding(3, 1, 3, 1) };
            _topics.Add((box, topic));
            options.Controls.Add(box);
        }

        Controls.Add(_request);
        Controls.Add(options);
        Controls.Add(buttons);
        ActiveControl = _request;
    }
}
