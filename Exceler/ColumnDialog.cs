using System.Globalization;

namespace Exceler;

/// <summary>What was chosen in the <see cref="ColumnDialog"/>.</summary>
internal sealed record ColumnChoice(
    string Name, ColumnFormat? Format, string? Formula, string? Default, bool KeepExceptions, bool WriteIntoFollowers);

/// <summary>
/// Everything about a column in one place: its name, how it is shown, and what blank cells and new rows get. It only asks;
/// the caller applies the choice.
/// </summary>
internal sealed class ColumnDialog : Form
{
    private const string CustomExample = "dd mmm yyyy";
    private const int Left1 = 14, Left2 = 110, Wide = 336;

    private readonly TextBox _name;
    private readonly ComboBox _format;
    private readonly TextBox _custom, _symbol;
    private readonly NumericUpDown _decimals;
    private readonly ComboBox _function;
    private readonly RadioButton _blank, _follow, _start;
    private readonly TextBox _text;
    private readonly CheckBox _keep, _write;
    private readonly ColumnFormat? _initialFormat;

    private ColumnDialog(GridModel model, int column, string title, string suggestedName, Func<string, string?> checkName)
    {
        var current = column >= 0 ? model.Columns[column] : new GridColumn(suggestedName, 0);
        bool isId = RowIds.IsIdColumn(current.Header) && column >= 0;
        _initialFormat = current.Format;

        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(460, 446);

        var nameLabel = new Label { Text = "&Name:", Location = new Point(Left1, 17), AutoSize = true };
        _name = new TextBox { Location = new Point(Left2, 14), Width = Wide, Text = current.Header };

        var formatLabel = new Label { Text = "&Shown as:", Location = new Point(Left1, 49), AutoSize = true };
        _format = new ComboBox { Location = new Point(Left2, 46), Width = Wide, DropDownStyle = ComboBoxStyle.DropDownList };
        _format.Items.AddRange(new object[]
            { "General (as typed)", "Short date (local)", "Long date (local)", "ISO date (yyyy-mm-dd)", "Custom date",
              "Currency", "Custom function" });
        _custom = new TextBox { Location = new Point(Left2, 76), Width = Wide, Text = CustomExample };
        var symbolLabel = new Label { Text = "Symbol:", Location = new Point(Left2, 79), AutoSize = true };
        _symbol = new TextBox
        {
            Location = new Point(Left2 + 58, 76), Width = 70, Text = CultureInfo.CurrentCulture.NumberFormat.CurrencySymbol
        };
        var decimalsLabel = new Label { Text = "Decimals:", Location = new Point(Left2 + 150, 79), AutoSize = true };
        _decimals = new NumericUpDown
        {
            Location = new Point(Left2 + 218, 76), Width = 50, Maximum = 10,
            Value = CultureInfo.CurrentCulture.NumberFormat.CurrencyDecimalDigits
        };
        _function = new ComboBox { Location = new Point(Left2, 76), Width = Wide, DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (var (name, _) in model.EffectiveFunctionDefinitions)
            if (model.CanFormatWith(name)) _function.Items.Add(name);
        var shownPreview = new Label { Location = new Point(Left2, 104), Size = new Size(Wide, 18), UseMnemonic = false };

        var group = new Label { Text = "Blank cells and new rows", Location = new Point(Left1, 140), AutoSize = true };
        _blank = new RadioButton { Text = "Stay &blank", Location = new Point(Left1 + 10, 162), AutoSize = true };
        _follow = new RadioButton { Text = "Follow a &formula", Location = new Point(Left1 + 10, 186), AutoSize = true };
        _start = new RadioButton { Text = "Start with a &value", Location = new Point(Left1 + 10, 210), AutoSize = true };
        _text = new TextBox
        {
            Location = new Point(Left1 + 28, 236), Size = new Size(404, 48), Multiline = true, AcceptsReturn = false,
            ScrollBars = ScrollBars.Vertical, Font = Theme.CreateMonoFont()
        };
        var explain = new Label
        {
            Location = new Point(Left1 + 28, 288), Size = new Size(404, 36), ForeColor = SystemColors.GrayText,
            UseMnemonic = false
        };
        var preview = new Label { Location = new Point(Left1 + 28, 326), Size = new Size(404, 34), UseMnemonic = false };
        var exceptions = new Label { Location = new Point(Left1, 366), Size = new Size(432, 18), UseMnemonic = false };
        _keep = new CheckBox { Text = "&Keep them as exceptions", Location = new Point(Left1 + 10, 384), AutoSize = true, Checked = true };
        _write = new CheckBox
        {
            Text = "&Write the old formula into the cells that were following it",
            Location = new Point(Left1 + 10, 372), AutoSize = true, Checked = true
        };

        var ok = new Button { Text = "OK", Location = new Point(290, 410), Size = new Size(75, 26) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(371, 410), Size = new Size(75, 26) };

        var format = current.Format;
        _format.SelectedIndex = format switch
        {
            { IsCurrency: true } => 5,
            { IsFunction: true } => 6,
            { IsDate: true } => format.Format.ToLowerInvariant() switch
            {
                ColumnFormat.ShortDate or "" => 1,
                ColumnFormat.LongDate => 2,
                ColumnFormat.IsoDate => 3,
                _ => 4
            },
            _ => 0
        };
        if (_format.SelectedIndex == 4) _custom.Text = format!.Format;
        if (format is { IsCurrency: true })
        {
            (_symbol.Text, int places) = format.CurrencyParts;
            _decimals.Value = places;
        }
        if (format is { IsFunction: true })
        {
            // Kept in the list even if it no longer works, so that opening the dialog does not lose it.
            if (!_function.Items.Contains(format.Format)) _function.Items.Add(format.Format);
            _function.SelectedItem = format.Format;
        }
        else if (_function.Items.Count > 0) _function.SelectedIndex = 0;

        // The first value in the column, to show what the format makes of it.
        string? sample = column < 0 ? null : Enumerable.Range(0, model.RowCount)
            .Select(r => model.GetCell(r, column)).FirstOrDefault(v => v.Length > 0);

        void ShowSample()
        {
            string value = sample ?? (_format.SelectedIndex is >= 1 and <= 4
                ? DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : "1234.5");
            shownPreview.Text = _format.SelectedIndex switch
            {
                0 => string.Empty,
                6 when _function.SelectedItem is not string => "No custom function takes one value yet.",
                6 => model.ApplyDisplayFunction((string)_function.SelectedItem!, value) is var (shown, problem) && problem != null
                    ? problem
                    : $"{value}  is shown as  {shown}",
                _ => $"{value}  is shown as  {Format?.Show(value, CultureInfo.CurrentCulture)}"
            };
        }

        // Each choice remembers its own text, so trying the other one doesn't lose it.
        string formulaText = current.Formula ?? (column >= 0 ? model.CommonFormula(column) : null) ?? "=";
        string defaultText = current.Default ?? string.Empty;
        _follow.Checked = current.Formula != null;
        _start.Checked = current.Default != null;
        _blank.Checked = !_follow.Checked && !_start.Checked;
        _text.Text = ForTextBox(_follow.Checked ? formulaText : defaultText);
        _follow.Enabled = _start.Enabled = !isId;

        bool loading = false;

        void Refresh()
        {
            _custom.Visible = _format.SelectedIndex == 4;
            symbolLabel.Visible = _symbol.Visible = decimalsLabel.Visible = _decimals.Visible = _format.SelectedIndex == 5;
            _function.Visible = _format.SelectedIndex == 6;
            ShowSample();
            _text.Enabled = !_blank.Checked;

            int count = 0;
            preview.Text = string.Empty;
            if (_follow.Checked)
            {
                explain.Text = "A blank cell shows the formula's result, and changing the formula changes every one of them.";
                string text = _text.Text.Trim().TrimStart('=');
                if (text.Length > 0)
                {
                    string? problem = model.CheckColumnFormula(text);
                    if (problem != null) preview.Text = problem;
                    else if (model.PreviewFormula(text) is { } result) preview.Text = "First row:  " + result;
                    if (column >= 0 && problem == null) count = model.CountExceptions(column, text);
                }
            }
            else if (_start.Checked)
            {
                explain.Text = "Copied into a row when you first type in it; existing rows are not changed. " +
                               "A formula such as =TODAY() is worked out once, at that moment.";
            }
            else
            {
                explain.Text = string.Empty;
            }

            bool removing = !_follow.Checked && current.Formula != null;
            exceptions.Visible = _keep.Visible = count > 0;
            exceptions.Text = count == 1 ? "1 cell differs from this formula." : $"{count:N0} cells differ from this formula.";
            _write.Visible = removing;
        }

        void Switch(RadioButton button)
        {
            if (!button.Checked) return;
            loading = true;
            _text.Text = button == _follow ? ForTextBox(formulaText) : button == _start ? ForTextBox(defaultText) : string.Empty;
            loading = false;
            Refresh();
        }

        _format.SelectedIndexChanged += (_, _) => Refresh();
        _custom.TextChanged += (_, _) => ShowSample();
        _symbol.TextChanged += (_, _) => ShowSample();
        _decimals.ValueChanged += (_, _) => ShowSample();
        _function.SelectedIndexChanged += (_, _) => ShowSample();
        _blank.CheckedChanged += (_, _) => Switch(_blank);
        _follow.CheckedChanged += (_, _) => Switch(_follow);
        _start.CheckedChanged += (_, _) => Switch(_start);
        _text.TextChanged += (_, _) =>
        {
            if (loading) return;
            if (_follow.Checked) formulaText = _text.Text;
            else if (_start.Checked) defaultText = _text.Text;
            Refresh();
        };
        Refresh();

        ok.Click += (_, _) =>
        {
            string? error = checkName(_name.Text);
            if (error == null && _follow.Checked) error = model.CheckColumnFormula(_text.Text.Trim().TrimStart('='));
            if (error == null && RowIds.IsIdColumn(_name.Text) && !_blank.Checked)
                error = "The ID column can't have a formula or a default value.";
            if (error == null && _format.SelectedIndex == 4 && _custom.Text.Trim().Length == 0)
                error = "Enter the custom date format.";
            if (error == null && _format.SelectedIndex == 5 && _symbol.Text.Trim().Length == 0)
                error = "Enter the currency symbol.";
            if (error == null && _format.SelectedIndex == 6 && _function.SelectedItem == null)
                error = "Choose a function. It can be one from the Library, or one in this table's [functions], that takes one value.";
            if (error != null)
            {
                MessageBox.Show(this, error, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            DialogResult = DialogResult.OK;
        };

        AcceptButton = ok;
        CancelButton = cancel;
        Controls.AddRange(new Control[]
        {
            nameLabel, _name, formatLabel, _format, _custom, symbolLabel, _symbol, decimalsLabel, _decimals, _function,
            shownPreview, group, _blank, _follow, _start, _text, explain, preview,
            exceptions, _keep, _write, ok, cancel
        });
    }

    private static string ForTextBox(string text) => text.Replace("\n", "\r\n");

    // A type this version doesn't know shows as General; leaving it that way keeps it.
    private ColumnFormat? Format => _format.SelectedIndex switch
    {
        1 => ColumnFormat.Date(ColumnFormat.ShortDate),
        2 => ColumnFormat.Date(ColumnFormat.LongDate),
        3 => ColumnFormat.Date(ColumnFormat.IsoDate),
        4 => ColumnFormat.Date(_custom.Text.Trim()),
        5 => ColumnFormat.Currency(_symbol.Text.Trim(), (int)_decimals.Value),
        6 => _function.SelectedItem is string name ? ColumnFormat.Function(name) : null,
        _ => _initialFormat is { IsDate: false, IsCurrency: false, IsFunction: false } ? _initialFormat : null
    };

    private ColumnChoice Choice()
    {

        string text = _text.Text.Replace("\r\n", "\n");
        return new ColumnChoice(
            _name.Text.Trim(),
            Format,
            _follow.Checked ? GridModel.NormalizeColumnFormula(text) : null,
            _start.Checked && text.Length > 0 ? text : null,
            _keep.Checked,
            _write.Checked);
    }

    /// <summary>
    /// Asks about an existing column, or with <paramref name="column"/> -1 about one to be added. Null if cancelled.
    /// </summary>
    public static ColumnChoice? Prompt(IWin32Window owner, GridModel model, int column, string title,
        string suggestedName, Func<string, string?> checkName)
    {
        using var dialog = new ColumnDialog(model, column, title, suggestedName, checkName);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Choice() : null;
    }
}
