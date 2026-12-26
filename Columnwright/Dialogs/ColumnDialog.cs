using System.Globalization;

namespace Columnwright;

/// <summary>What was chosen in the <see cref="ColumnDialog"/>.</summary>
internal sealed record ColumnChoice(
    string Name, ColumnFormat? Format, string? Formula, string? Default, bool KeepExceptions, bool WriteIntoFollowers,
    string? OtherEnd = null);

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
    private readonly ComboBox _function, _table, _incoming;
    private readonly (string Table, string Column)[] _incomingLinks;
    private readonly CheckBox _otherEnd, _mutual;
    private readonly TextBox _otherName;
    private readonly RadioButton _blank, _follow, _start;
    private readonly TextBox _text;
    private readonly CheckBox _keep, _write;
    private readonly ColumnFormat? _initialFormat;
    private readonly string _ownTable;

    private ColumnDialog(GridModel model, int column, string title, string suggestedName, Func<string, string?> checkName)
    {
        var current = column >= 0 ? model.Columns[column] : new GridColumn(suggestedName, 0);
        bool isId = RowIds.IsIdColumn(current.Header) && column >= 0;
        _initialFormat = current.Format;
        _ownTable = model.TableName;

        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(460, 470);

        var nameLabel = new Label { Text = "&Name:", Location = new Point(Left1, 17), AutoSize = true };
        _name = new TextBox { Location = new Point(Left2, 14), Width = 150, Text = current.Header };
        var reserved = new Label
        {
            Text = "Reserved: links to this table show it.", Location = new Point(Left2 + 156, 10), Size = new Size(180, 32),
            ForeColor = Theme.NameHeaderBack
        };

        var formatLabel = new Label { Text = "&Shown as:", Location = new Point(Left1, 49), AutoSize = true };
        _format = new ComboBox { Location = new Point(Left2, 46), Width = Wide, DropDownStyle = ComboBoxStyle.DropDownList };
        _format.Items.AddRange(new object[]
            { "General (as typed)", "Short date (local)", "Long date (local)", "ISO date (yyyy-mm-dd)", "Custom date",
              "Currency", "Custom function", "Link to a table", "Rows that link here", "Link to several rows" });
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
        _table = new ComboBox { Location = new Point(Left2, 76), Width = Wide, DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (string name in model.LinkableTables) _table.Items.Add(name);
        _incoming = new ComboBox { Location = new Point(Left2, 76), Width = Wide, DropDownStyle = ComboBoxStyle.DropDownList };
        _incomingLinks = model.IncomingLinks.ToArray();
        foreach (var (table, via) in _incomingLinks) _incoming.Items.Add($"{table}, by their {via}");
        _otherEnd = new CheckBox { Location = new Point(Left2, 119), AutoSize = true };
        _otherName = new TextBox { Location = new Point(Left2 + 216, 117), Width = 120 };
        _mutual = new CheckBox { Text = "Same at both ends (like friends)", Location = new Point(Left2, 142), AutoSize = true };
        var shownPreview = new Label { Location = new Point(Left2, 104), Size = new Size(Wide, 18), UseMnemonic = false };

        var group = new Label { Text = "Blank cells and new rows", Location = new Point(Left1, 164), AutoSize = true };
        _blank = new RadioButton { Text = "Stay &blank", Location = new Point(Left1 + 10, 186), AutoSize = true };
        _follow = new RadioButton { Text = "Follow a &formula", Location = new Point(Left1 + 10, 210), AutoSize = true };
        _start = new RadioButton { Text = "Start with a &value", Location = new Point(Left1 + 10, 234), AutoSize = true };
        _text = new TextBox
        {
            Location = new Point(Left1 + 28, 260), Size = new Size(404, 48), Multiline = true, AcceptsReturn = false,
            ScrollBars = ScrollBars.Vertical, Font = Theme.CreateMonoFont()
        };
        var explain = new Label
        {
            Location = new Point(Left1 + 28, 312), Size = new Size(404, 36), ForeColor = SystemColors.GrayText,
            UseMnemonic = false
        };
        var preview = new Label { Location = new Point(Left1 + 28, 350), Size = new Size(404, 34), UseMnemonic = false };
        var exceptions = new Label { Location = new Point(Left1, 390), Size = new Size(432, 18), UseMnemonic = false };
        _keep = new CheckBox { Text = "&Keep them as exceptions", Location = new Point(Left1 + 10, 408), AutoSize = true, Checked = true };
        _write = new CheckBox
        {
            Text = "&Write the old formula into the cells that were following it",
            Location = new Point(Left1 + 10, 396), AutoSize = true, Checked = true
        };

        var ok = new Button { Text = "OK", Location = new Point(290, 434), Size = new Size(75, 26) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(371, 434), Size = new Size(75, 26) };

        var format = current.Format;
        _format.SelectedIndex = format switch
        {
            { IsCurrency: true } => 5,
            { IsFunction: true } => 6,
            { IsMultiLink: true } => 9,
            { IsLink: true } => 7,
            { IsBacklinks: true } => 8,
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

        if (format is { IsLink: true })
        {
            if (!_table.Items.Contains(format.Format)) _table.Items.Add(format.Format);
            _table.SelectedItem = format.Format;
        }
        else
        {
            // A column called Customer most likely links to Customers.
            var likely = _table.Items.Cast<string>()
                .FirstOrDefault(t => t.StartsWith(current.Header, StringComparison.OrdinalIgnoreCase));
            if (likely != null) _table.SelectedItem = likely;
            else if (_table.Items.Count > 0) _table.SelectedIndex = 0;
        }

        _mutual.Checked = format is { IsMutual: true };

        if (format is { IsBacklinks: true })
        {
            var (table, via) = format.BacklinkParts;
            _incoming.SelectedIndex = Array.FindIndex(_incomingLinks, l => l.Table == table && l.Column == via);
        }
        else if (_incoming.Items.Count > 0) _incoming.SelectedIndex = 0;

        // Offered when a link is being set up and the other table does not list it yet.
        void OfferOtherEnd(bool reset)
        {
            var target = _table.SelectedItem as string;
            bool link = _format.SelectedIndex is 7 or 9;
            bool toSelf = target != null && target == model.TableName;
            _mutual.Visible = _format.SelectedIndex == 9 && toSelf;
            bool offer = link && target != null && model.TableName.Length > 0 && !(_mutual.Checked && toSelf && _format.SelectedIndex == 9) &&
                         !(current.Format is { IsLink: true } && current.Format.Format == target);
            _otherEnd.Visible = offer;
            _otherName.Visible = offer && _otherEnd.Checked;
            if (!reset) return;
            _otherEnd.Text = $"Also list them on {target}, in";
            _otherEnd.Checked = offer;
            _otherName.Text = toSelf ? _name.Text.Trim() + " of" : model.TableName;
            _otherName.Visible = offer;
        }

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
                7 => _table.Items.Count == 0
                    ? "No table has a Name column yet."
                    : "Cells hold a row's ID and show its Name.",
                9 => _table.Items.Count == 0 ? "No table has a Name column yet." : "Cells can hold any number of rows.",
                8 => _incoming.Items.Count == 0 ? "No column links to this table yet." : "Lists the rows that link here. Edits change those rows.",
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
        _follow.Enabled = !isId; // an ID may start with a formula, but not follow one

        bool loading = false;

        void Refresh()
        {
            _custom.Visible = _format.SelectedIndex == 4;
            symbolLabel.Visible = _symbol.Visible = decimalsLabel.Visible = _decimals.Visible = _format.SelectedIndex == 5;
            _function.Visible = _format.SelectedIndex == 6;
            _table.Visible = _format.SelectedIndex is 7 or 9;
            _incoming.Visible = _format.SelectedIndex == 8;
            bool listOnly = _format.SelectedIndex == 8 || (_format.SelectedIndex == 9 && _mutual.Checked && _mutual.Visible);
            _follow.Enabled = !isId && !listOnly;
            _start.Enabled = !listOnly;
            if (listOnly) _blank.Checked = true;
            OfferOtherEnd(reset: false);
            reserved.Visible = GridModel.IsNameColumn(_name.Text.Trim());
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
        _name.TextChanged += (_, _) => Refresh();
        _table.SelectedIndexChanged += (_, _) => OfferOtherEnd(reset: true);
        _format.SelectedIndexChanged += (_, _) => OfferOtherEnd(reset: true);
        _mutual.CheckedChanged += (_, _) => Refresh();
        _otherEnd.CheckedChanged += (_, _) => _otherName.Visible = _otherEnd.Visible && _otherEnd.Checked;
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
        OfferOtherEnd(reset: true);

        ok.Click += (_, _) =>
        {
            string? error = checkName(_name.Text);
            if (error == null && _follow.Checked) error = model.CheckColumnFormula(_text.Text.Trim().TrimStart('='));
            if (error == null && RowIds.IsIdColumn(_name.Text) &&
                (_follow.Checked || (_start.Checked && !_text.Text.TrimStart().StartsWith('='))))
                error = "The ID column can start with a formula such as =Series || \"|\" || Date, but can't follow one or start with fixed text.";
            if (error == null && _format.SelectedIndex == 4 && _custom.Text.Trim().Length == 0)
                error = "Enter the custom date format.";
            if (error == null && _format.SelectedIndex == 5 && _symbol.Text.Trim().Length == 0)
                error = "Enter the currency symbol.";
            if (error == null && _format.SelectedIndex == 6 && _function.SelectedItem == null)
                error = "Choose a function. It can be one from the Library, or one in this table's [functions], that takes one value.";
            if (error == null && _format.SelectedIndex is 7 or 9)
                error = _table.SelectedItem == null
                    ? "Choose a table to link to. A table needs a Name column to be linked to."
                    : GridModel.IsNameColumn(_name.Text.Trim()) || RowIds.IsIdColumn(_name.Text.Trim())
                        ? "The Name and ID columns can't be links."
                        : null;
            if (error == null && _format.SelectedIndex == 8)
            {
                if (_incoming.SelectedIndex < 0) error = "Choose which links to list.";
                else if (column >= 0 && current.Format?.IsBacklinks != true &&
                         Enumerable.Range(0, model.RowCount).Any(r => model.GetSource(r, column).Length > 0))
                    error = "This column holds values. Use an empty or new column to list linking rows.";
            }
            if (error == null && OffersOtherEnd && _table.SelectedItem is string linked && model.LinkTargetNamed(linked) is { } other)
            {
                string wanted = _otherName.Text.Trim();
                if (wanted.Length == 0) error = $"Name the column to add to {linked}.";
                else if (other.ResolveColumn(wanted) >= 0 || GridModel.IsNameColumn(wanted) ||
                         (other == model && string.Equals(wanted, _name.Text.Trim(), StringComparison.OrdinalIgnoreCase)))
                    error = $"{linked} already has a column called '{wanted}'. Choose another name for the list.";
            }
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
            nameLabel, _name, formatLabel, _format, _custom, symbolLabel, _symbol, decimalsLabel, _decimals, _function, _table, _incoming, _otherEnd, _otherName, _mutual, reserved,
            shownPreview, group, _blank, _follow, _start, _text, explain, preview,
            exceptions, _keep, _write, ok, cancel
        });
    }

    /// <summary>The list on the other table is wanted. Goes by the settings, as nothing is visible once closed.</summary>
    private bool OffersOtherEnd =>
        _format.SelectedIndex is 7 or 9 && _otherEnd.Checked &&
        !(_format.SelectedIndex == 9 && _mutual.Checked && _table.SelectedItem as string == _ownTable);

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
        7 => _table.SelectedItem is string table ? ColumnFormat.Link(table) : null,
        9 => _table.SelectedItem is string many
            ? ColumnFormat.Link(many, several: true, mutual: _mutual.Checked && many == _ownTable)
            : null,
        8 => _incoming.SelectedIndex >= 0
            ? ColumnFormat.Backlinks(_incomingLinks[_incoming.SelectedIndex].Table, _incomingLinks[_incoming.SelectedIndex].Column)
            : null,
        _ => _initialFormat is
            { IsDate: false, IsCurrency: false, IsFunction: false, IsLink: false, IsBacklinks: false } ? _initialFormat : null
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
            _write.Checked,
            OffersOtherEnd && _otherName.Text.Trim().Length > 0 ? _otherName.Text.Trim() : null);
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
