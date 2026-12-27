namespace Columnwright;

/// <summary>
/// Shows what is about to be imported when there is something to decide: which sheet, or how dates and amounts are written.
/// </summary>
internal sealed class ImportDialog : Form
{
    /// <summary>Rows shown in the preview; all of them are imported.</summary>
    private const int PreviewRows = 100;

    private readonly Func<string, Feed> _read;
    private readonly ComboBox _sheet = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
    private readonly ReadingsList _readings = new();
    private readonly Label _question = new() { Text = "What do these values mean?", AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false, RowHeadersVisible = false, BackgroundColor = SystemColors.Window, TabStop = false
    };
    private readonly Label _status = new() { AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 9, 3, 3), MaximumSize = new Size(480, 0) };
    private readonly Button _import = new() { Text = "&Import", AutoSize = true };
    private Feed? _raw;

    private ImportDialog(string title, IReadOnlyList<string> sheets, Func<string, Feed> read)
    {
        _read = read;
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(720, 480);
        MinimumSize = new Size(560, 360);

        var top = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0), Visible = sheets.Count > 1 };
        top.Controls.Add(new Label { Text = "&Sheet:", AutoSize = true, Margin = new Padding(3, 7, 9, 3) });
        top.Controls.Add(_sheet);
        _sheet.Items.AddRange(sheets.ToArray<object>());

        // Many columns scroll, so that the preview keeps its room.
        var questions = new Panel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, AutoScroll = true, MaximumSize = new Size(0, 190), Margin = new Padding(0) };
        questions.Controls.Add(_readings);

        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        buttons.Controls.AddRange(new Control[] { _import, cancel });
        var bottom = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0), Dock = DockStyle.Fill };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(_status, 0, 0);
        bottom.Controls.Add(buttons, 1, 0);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(8) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Control[] rows = { top, _question, questions, _grid, bottom };
        for (int i = 0; i < rows.Length; i++)
        {
            layout.RowStyles.Add(rows[i] == _grid ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(rows[i], 0, i);
        }
        Controls.Add(layout);
        AcceptButton = _import;
        CancelButton = cancel;

        _sheet.SelectedIndexChanged += (_, _) => ReadSheet();
        _readings.Changed += (_, _) => ShowRows();
        _import.Click += (_, _) => DialogResult = DialogResult.OK;
        if (sheets.Count > 0) _sheet.SelectedIndex = 0;
        else ReadSheet();
    }

    private void ReadSheet()
    {
        UseWaitCursor = true;
        try
        {
            _raw = _read(_sheet.SelectedItem as string ?? string.Empty);
            _readings.ShowFor(_raw, suggest: true);
            _question.Visible = _readings.HasColumns;
            ShowRows();
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException)
        {
            _raw = null;
            _readings.Visible = _question.Visible = false;
            _grid.Columns.Clear();
            Say(ex.Message, wrong: true);
        }
        finally
        {
            UseWaitCursor = false;
        }
    }

    private Feed? _made;

    /// <summary>The rows as they would be imported. Columns still to be decided about show what is in the file.</summary>
    private void ShowRows()
    {
        if (_raw == null) return;
        _made = _raw.Converted(_readings.Convert);

        _grid.Columns.Clear();
        foreach (string column in _made.Columns)
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = column, Width = 120, SortMode = DataGridViewColumnSortMode.NotSortable,
                FillWeight = 1 // there may be hundreds of columns
            });
        foreach (var row in _made.Rows.Take(PreviewRows))
            _grid.Rows.Add(row.Cast<object>().ToArray());

        string count = _made.Rows.Count > PreviewRows ? $"{_made.Rows.Count:N0} rows, the first {PreviewRows} shown." : $"{_made.Rows.Count:N0} rows.";
        Say(string.Join("\n", _made.Notes.Prepend(count)), wrong: false);
    }

    private void Say(string text, bool wrong)
    {
        _status.Text = text;
        _status.ForeColor = wrong ? Theme.ErrorText : Theme.MutedText;
        _import.Enabled = !wrong && _readings.Undecided == null;
    }

    /// <summary>The rows to import and the sheet they are from, or null if the user would rather not.</summary>
    /// <param name="sheets">The sheets to choose from; none for a file without them.</param>
    /// <param name="read">Gives the rows of a sheet as they are written.</param>
    public static (Feed Feed, string Sheet)? Prompt(IWin32Window owner, string title, IReadOnlyList<string> sheets, Func<string, Feed> read)
    {
        // Nothing to ask: nothing to show either.
        if (sheets.Count <= 1)
        {
            string only = sheets.FirstOrDefault() ?? string.Empty;
            var feed = read(only);
            if (ColumnReading.Guess(feed.Columns.Count, feed.Rows).Count == 0) return (feed, only);
            read = _ => feed;
        }

        using var dialog = new ImportDialog(title, sheets, read);
        return dialog.ShowDialog(owner) == DialogResult.OK && dialog._made is { } made
            ? (made, dialog._sheet.SelectedItem as string ?? string.Empty)
            : null;
    }
}
