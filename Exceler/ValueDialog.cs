namespace Exceler;

/// <summary>Asks for the name and formula of a named value.</summary>
internal sealed class ValueDialog : Form
{
    private readonly TextBox _name;
    private readonly TextBox _formula;

    private const string Example = "e.g. COLUMN_SUM(Amount), 0.08 or Subtotal * TaxRate. Quote text.";

    private ValueDialog(string title, string name, string formula, Func<string, string, string?> validate,
        IReadOnlyList<KeyValuePair<string, string>> functions)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(460, 268);

        var nameLabel = new Label { Text = "Name:", Location = new Point(14, 12), AutoSize = true };
        _name = new TextBox { Text = name, Location = new Point(14, 32), Width = 432 };

        var formulaLabel = new Label { Text = "Formula:", Location = new Point(14, 66), AutoSize = true };
        _formula = new TextBox
        {
            Text = formula.Replace("\n", "\r\n"), Location = new Point(14, 86), Size = new Size(432, 58),
            Multiline = true, ScrollBars = ScrollBars.Vertical, Font = Theme.CreateMonoFont()
        };

        var hint = new Label
        {
            Text = Example, Location = new Point(14, 148), Size = new Size(432, 36), ForeColor = SystemColors.GrayText,
            UseMnemonic = false
        };

        // Inside a function's parentheses, show how to call it, as the status bar does for a cell.
        void ShowHelp()
        {
            string text = _formula.Text;
            int equals = text.StartsWith('=') ? 0 : 1;
            var help = FormulaHelp.Describe(equals == 0 ? text : "=" + text, _formula.SelectionStart + equals, functions);
            hint.Text = help == null ? Example : $"{help.Before}{help.Active}{help.After}   \u2014   {help.Summary}";
        }
        _formula.TextChanged += (_, _) => ShowHelp();
        _formula.KeyUp += (_, _) => ShowHelp();
        _formula.MouseUp += (_, _) => ShowHelp();
        var error = new Label { Location = new Point(14, 188), Size = new Size(432, 36), ForeColor = Theme.ErrorText };
        _name.TextChanged += (_, _) => error.Text = string.Empty;
        _formula.TextChanged += (_, _) => error.Text = string.Empty;

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(290, 230), Size = new Size(75, 26) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(371, 230), Size = new Size(75, 26) };
        ok.Click += (_, _) =>
        {
            if (validate(EnteredName, EnteredFormula) is not { } problem) return;
            error.Text = problem;
            DialogResult = DialogResult.None;
        };

        AcceptButton = ok;
        CancelButton = cancel;
        Controls.AddRange(new Control[] { nameLabel, _name, formulaLabel, _formula, hint, error, ok, cancel });
    }

    private string EnteredName => _name.Text.Trim();

    private string EnteredFormula => _formula.Text.Trim().Replace("\r\n", "\n");

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        (_name.TextLength == 0 ? _name : _formula).Focus();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _formula.Font.Dispose();
        base.Dispose(disposing);
    }

    public static (string Name, string Formula)? ShowPrompt(
        IWin32Window owner, string title, string name, string formula, Func<string, string, string?> validate,
        IReadOnlyList<KeyValuePair<string, string>> functions)
    {
        using var dialog = new ValueDialog(title, name, formula, validate, functions);
        return dialog.ShowDialog(owner) == DialogResult.OK ? (dialog.EnteredName, dialog.EnteredFormula) : null;
    }
}
