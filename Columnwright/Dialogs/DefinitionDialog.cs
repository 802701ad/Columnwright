namespace Columnwright;

/// <summary>What <see cref="DefinitionDialog"/> gave back. <see cref="Shared"/> means "for all tables".</summary>
internal sealed record Definition(string Name, string Formula, bool Shared);

/// <summary>Asks for the name and formula of a named value, custom function or validation.</summary>
internal sealed class DefinitionDialog : Form
{
    private readonly TextBox _name;
    private readonly TextBox _formula;
    private readonly RadioButton? _shared;

    private DefinitionDialog(FormulaKind kind, string title, Definition start,
        Func<Definition, string?> validate, IReadOnlyList<KeyValuePair<string, string>> functions)
    {
        var (nameText, formulaText, example) = kind switch
        {
            FormulaKind.Functions => ("Name:", "Parameters => expression:", "e.g. price, cost => (price - cost) / price"),
            FormulaKind.Validations => ("Message shown when the validation is not met:", "Formula that must be true:",
                "e.g. OnHand >= 0, or COLUMN_SUM(Debit) = COLUMN_SUM(Credit)"),
            _ => ("Name:", "Formula:", "e.g. COLUMN_SUM(Amount), 0.08 or Subtotal * TaxRate. Quote text.")
        };
        bool askScope = kind == FormulaKind.Functions;
        int below = askScope ? 30 : 0;

        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(460, 268 + below);

        var nameLabel = new Label { Text = nameText, Location = new Point(14, 12), AutoSize = true };
        _name = new TextBox { Text = start.Name, Location = new Point(14, 32), Width = 432 };

        var formulaLabel = new Label { Text = formulaText, Location = new Point(14, 66), AutoSize = true, UseMnemonic = false };
        _formula = new TextBox
        {
            Text = start.Formula.Replace("\n", "\r\n"), Location = new Point(14, 86), Size = new Size(432, 58),
            Multiline = true, ScrollBars = ScrollBars.Vertical, Font = Theme.CreateMonoFont()
        };

        var hint = new Label
        {
            Text = example, Location = new Point(14, 148), Size = new Size(432, 36), ForeColor = SystemColors.GrayText,
            UseMnemonic = false
        };

        // Inside a function's parentheses, show how to call it, as the status bar does for a cell.
        void ShowHelp()
        {
            // A function's formula starts after the arrow; a formula elsewhere may or may not start with '='.
            string text = _formula.Text;
            int from = 0;
            if (kind == FormulaKind.Functions && text.IndexOf("=>", StringComparison.Ordinal) is var arrow and >= 0)
                from = arrow + 2;
            else if (text.StartsWith('='))
                from = 1;
            int caret = _formula.SelectionStart - from;
            var help = caret < 0 ? null : FormulaHelp.Describe("=" + text[from..], caret + 1, functions);
            hint.Text = help == null ? example : $"{help.Before}{help.Active}{help.After}   \u2014   {help.Summary}";
        }
        _formula.TextChanged += (_, _) => ShowHelp();
        _formula.KeyUp += (_, _) => ShowHelp();
        _formula.MouseUp += (_, _) => ShowHelp();
        var error = new Label
        {
            Location = new Point(14, 188 + below), Size = new Size(432, 36), ForeColor = Theme.ErrorText, UseMnemonic = false
        };
        _name.TextChanged += (_, _) => error.Text = string.Empty;
        _formula.TextChanged += (_, _) => error.Text = string.Empty;

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(290, 230 + below), Size = new Size(75, 26) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(371, 230 + below), Size = new Size(75, 26) };
        ok.Click += (_, _) =>
        {
            if (validate(Entered) is not { } problem) return;
            error.Text = problem;
            DialogResult = DialogResult.None;
        };

        AcceptButton = ok;
        CancelButton = cancel;
        Controls.AddRange(new Control[] { nameLabel, _name, formulaLabel, _formula, hint });

        if (askScope)
        {
            var scopeLabel = new Label { Text = "Use in:", Location = new Point(14, 190), AutoSize = true };
            var table = new RadioButton { Text = "This &table", Location = new Point(76, 188), AutoSize = true, Checked = !start.Shared };
            _shared = new RadioButton { Text = "&All tables", Location = new Point(186, 188), AutoSize = true, Checked = start.Shared };
            table.CheckedChanged += (_, _) => error.Text = string.Empty;
            Controls.AddRange(new Control[] { scopeLabel, table, _shared });
        }

        Controls.AddRange(new Control[] { error, ok, cancel });
    }

    private Definition Entered =>
        new(_name.Text.Trim(), _formula.Text.Trim().Replace("\r\n", "\n"), _shared?.Checked == true);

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

    public static Definition? ShowPrompt(IWin32Window owner, FormulaKind kind, string title, Definition start,
        Func<Definition, string?> validate, IReadOnlyList<KeyValuePair<string, string>> functions)
    {
        using var dialog = new DefinitionDialog(kind, title, start, validate, functions);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Entered : null;
    }
}
