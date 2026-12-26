namespace Columnwright;

/// <summary>What was chosen in the <see cref="MakeTableDialog"/>: the table's name, and the row name for each value.</summary>
internal sealed record MakeTableChoice(string Table, IReadOnlyDictionary<string, string> Names);

/// <summary>
/// Asks what to call the table made from a column, and shows every value with the name its row will get, so that
/// different spellings of one thing can be merged by giving them the same name. It only asks.
/// </summary>
internal sealed class MakeTableDialog : Form
{
    private readonly TextBox _name;
    private readonly DataGridView _values;
    private readonly Label _summary;

    private MakeTableDialog(string column, IReadOnlyList<ColumnValue> values, string suggestedName,
        Func<string, string?> checkName, int formulasUsingColumn)
    {
        Text = $"Make a Table from {column}";
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(520, 480);
        MinimumSize = new Size(440, 360);

        var intro = new Label
        {
            Text = $"Each name below becomes one row of a new table, and {column} becomes a link to it. " +
                   "To merge spellings of the same thing, give them the same name.",
            Location = new Point(12, 10), Size = new Size(496, 34), UseMnemonic = false,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        var nameLabel = new Label { Text = "&Table:", Location = new Point(12, 53), AutoSize = true };
        _name = new TextBox { Location = new Point(66, 50), Width = 220, Text = suggestedName };

        _values = new DataGridView
        {
            Location = new Point(12, 82), Size = new Size(496, 320),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2, BackgroundColor = Color.White
        };
        _values.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Typed as", ReadOnly = true, FillWeight = 42 });
        _values.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Rows", ReadOnly = true, FillWeight = 12 });
        _values.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Name in the new table", FillWeight = 46 });
        // Suggested merges come first, side by side, so they can be checked.
        var groups = values.GroupBy(v => v.Suggested, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count() > 1);
        foreach (var group in groups)
            foreach (var value in group)
            {
                int row = _values.Rows.Add(value.Text.Replace('\n', ' '), value.Count, value.Suggested);
                _values.Rows[row].Tag = value.Text;
                if (group.Count() > 1) _values.Rows[row].DefaultCellStyle.BackColor = Theme.ExceptionBack;
            }

        _summary = new Label
        {
            Location = new Point(12, 408), Size = new Size(496, 32), UseMnemonic = false,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };
        void Summarise()
        {
            int rows = Names().Values.Distinct(StringComparer.OrdinalIgnoreCase).Count();
            _summary.Text = $"{values.Count:N0} spellings will make {rows:N0} rows." +
                (formulasUsingColumn == 0 ? string.Empty
                    : $" {formulasUsingColumn:N0} formulas use {column}; afterwards they see row IDs, not names.");
        }
        _values.CellValueChanged += (_, _) => Summarise();
        Summarise();

        var ok = new Button
        {
            Text = "Make Table", Location = new Point(338, 444), Size = new Size(90, 26),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right
        };
        var cancel = new Button
        {
            Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(433, 444), Size = new Size(75, 26),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right
        };
        ok.Click += (_, _) =>
        {
            _values.EndEdit();
            if (checkName(_name.Text.Trim()) is { } error)
            {
                MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            DialogResult = DialogResult.OK;
        };

        AcceptButton = ok;
        CancelButton = cancel;
        Controls.AddRange(new Control[] { intro, nameLabel, _name, _values, _summary, ok, cancel });
    }

    /// <summary>The name for each spelling; a name left empty keeps the spelling.</summary>
    private Dictionary<string, string> Names() =>
        _values.Rows.Cast<DataGridViewRow>().ToDictionary(
            r => (string)r.Tag!,
            r => r.Cells[2].Value?.ToString()?.Trim() is { Length: > 0 } name ? name : (string)r.Tag!,
            StringComparer.OrdinalIgnoreCase);

    public static MakeTableChoice? Prompt(IWin32Window owner, string column, IReadOnlyList<ColumnValue> values,
        string suggestedName, Func<string, string?> checkName, int formulasUsingColumn)
    {
        using var dialog = new MakeTableDialog(column, values, suggestedName, checkName, formulasUsingColumn);
        return dialog.ShowDialog(owner) == DialogResult.OK
            ? new MakeTableChoice(dialog._name.Text.Trim(), dialog.Names())
            : null;
    }
}
