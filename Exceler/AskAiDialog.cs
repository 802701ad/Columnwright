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
        PlaceholderText = "What should the assistant do? (Ctrl+Enter copies)"
    };

    public string Request => _request.Text;

    public AskAiDialog()
    {
        Text = "Ask AI";
        ClientSize = new Size(560, 240);
        MinimumSize = new Size(360, 200);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        KeyPreview = true;

        var copy = new Button { Text = "&Copy", AutoSize = true, DialogResult = DialogResult.OK };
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

        Controls.Add(_request);
        Controls.Add(buttons);
        ActiveControl = _request;
    }
}
