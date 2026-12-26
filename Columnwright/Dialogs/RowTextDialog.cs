namespace Columnwright;

/// <summary>Edits one row as text, one <c>column = value</c> entry per cell, in the Text view's format.</summary>
internal sealed class RowTextDialog : Form
{
    private readonly GridModel _model;
    private readonly TextBox _input;
    private readonly Label _errorLabel;
    private readonly Font _font = Theme.CreateMonoFont();

    /// <summary>The row's values once OK is pressed: one per column, null where the text left the column out.</summary>
    public string?[] Values { get; private set; } = Array.Empty<string?>();

    public RowTextDialog(GridModel model, string title, string text)
    {
        _model = model;

        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(640, 420);
        MinimumSize = new Size(420, 260);
        Padding = new Padding(10);

        _input = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            AcceptsReturn = true,
            AcceptsTab = true,
            MaxLength = 0,
            Font = _font,
            Text = text
        };
        _input.TextChanged += (_, _) => _errorLabel!.Text = string.Empty;

        var hint = new Label
        {
            Dock = DockStyle.Top,
            Height = 24,
            ForeColor = Theme.MutedText,
            Text = "One line per cell: column = \"value\". Formulas start with =.   Ctrl+Enter: OK"
        };

        _errorLabel = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 40,
            Padding = new Padding(0, 4, 0, 0),
            ForeColor = Theme.ErrorText,
            UseMnemonic = false,
            AutoEllipsis = true
        };

        var okButton = new Button { Text = "OK", Size = new Size(80, 28) };
        okButton.Click += (_, _) => Accept();
        var cancelButton = new Button { Text = "Cancel", Size = new Size(80, 28), DialogResult = DialogResult.Cancel };

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true
        };
        buttons.Controls.Add(cancelButton);
        buttons.Controls.Add(okButton);

        CancelButton = cancelButton;

        // Fill control first, edge-docked controls afterward.
        Controls.Add(_input);
        Controls.Add(hint);
        Controls.Add(_errorLabel);
        Controls.Add(buttons);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _font.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _input.Focus();
        // The caret starts inside the first value's quotes, ready to type.
        int quote = _input.Text.IndexOf("= \"", StringComparison.Ordinal);
        _input.Select(quote < 0 ? 0 : quote + 3, 0);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.Enter))
        {
            Accept();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void Accept()
    {
        try
        {
            Values = GridTomlSerializer.DeserializeRow(_input.Text, _model);
        }
        catch (FormatException ex)
        {
            _errorLabel.Text = ex.Message;
            _input.Focus();
            return;
        }
        DialogResult = DialogResult.OK;
    }
}
