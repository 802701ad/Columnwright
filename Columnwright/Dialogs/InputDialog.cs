namespace Columnwright;

internal sealed class InputDialog : Form
{
    private readonly TextBox _input;
    private readonly Label _errorLabel;
    private readonly Func<string, string?>? _validate;

    private InputDialog(string title, string prompt, string initialValue, Func<string, string?>? validate)
    {
        _validate = validate;

        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(340, 128);

        var promptLabel = new Label
        {
            Text = prompt,
            Location = new Point(14, 14),
            AutoSize = true
        };

        _input = new TextBox
        {
            Text = initialValue,
            Location = new Point(14, 36),
            Width = 312,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        _input.TextChanged += (_, _) => _errorLabel!.Text = string.Empty;

        _errorLabel = new Label
        {
            Location = new Point(14, 63),
            Size = new Size(312, 18),
            ForeColor = Color.FromArgb(185, 35, 35),
            AutoEllipsis = true
        };

        var okButton = new Button
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            Location = new Point(170, 90),
            Size = new Size(75, 26),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right
        };
        okButton.Click += OkButton_Click;

        var cancelButton = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Location = new Point(251, 90),
            Size = new Size(75, 26),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right
        };

        AcceptButton = okButton;
        CancelButton = cancelButton;

        Controls.AddRange(new Control[] { promptLabel, _input, _errorLabel, okButton, cancelButton });
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _input.Focus();
        _input.SelectAll();
    }

    private void OkButton_Click(object? sender, EventArgs e)
    {
        string value = _input.Text.Trim();
        if (_validate != null)
        {
            string? error = _validate(value);
            if (!string.IsNullOrEmpty(error))
            {
                _errorLabel.Text = error;
                DialogResult = DialogResult.None;
                _input.Focus();
                _input.SelectAll();
                return;
            }
        }
    }

    public static string? ShowPrompt(
        IWin32Window owner,
        string title,
        string prompt,
        string initialValue,
        Func<string, string?>? validate = null)
    {
        using var dialog = new InputDialog(title, prompt, initialValue, validate);
        return dialog.ShowDialog(owner) == DialogResult.OK
            ? dialog._input.Text.Trim()
            : null;
    }
}
