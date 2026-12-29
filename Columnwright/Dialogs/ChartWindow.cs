namespace Columnwright;

/// <summary>
/// One chart of a table, staying open beside the grid and following its changes. What is chosen at the top is drawn at
/// once, and becomes part of the table with Save.
/// </summary>
internal sealed class ChartWindow : Form
{
    private const int MaxRowsListed = 1000;
    private const string None = "(none)", Automatic = "(automatic)";

    private readonly Func<GridModel?> _find;
    private readonly Func<string?, string, ChartDefinition, bool> _save;
    private readonly Action<string> _delete;
    private readonly Action<GridModel, int, string> _goToRow;

    private readonly TextBox _name = new() { Width = 220 };
    private readonly ComboBox _type = Choice(90, ChartDefinition.Types);
    private readonly ComboBox _x = Choice(150);
    private readonly Button _y = new() { AutoSize = true, MinimumSize = new Size(150, 0), TextAlign = ContentAlignment.MiddleLeft };
    private readonly ContextMenuStrip _yMenu = new() { ShowImageMargin = false, ShowCheckMargin = true };
    private readonly ComboBox _split = Choice(130);
    private readonly ComboBox _total = Choice(80, ChartDefinition.Totals);
    private readonly ComboBox _dates = Choice(100, new[] { Automatic }.Concat(ChartDefinition.DateGroups).ToArray());
    private readonly CheckBox _stacked = new() { Text = "Stacked", AutoSize = true, Margin = new Padding(8, 6, 3, 3) };
    private readonly TextBox _where = new() { Width = 520, PlaceholderText = "all rows. For some: Region = \"East\" AND Year = 2026" };
    private readonly Button _saveButton = new() { Text = "&Save", AutoSize = true };
    private readonly Button _deleteButton = new() { Text = "&Delete", AutoSize = true };
    private readonly ChartView _view = new() { Dock = DockStyle.Fill };
    private readonly Label _rowsLabel = new() { Dock = DockStyle.Top, Height = 22, TextAlign = ContentAlignment.MiddleLeft };
    private readonly DataGridView _rows = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = Color.White
    };
    private readonly SplitContainer _parts = new() { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, Panel2Collapsed = true };
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 400 };

    private string? _savedName;               // null: not part of the table (yet)
    private ChartDefinition _savedChart;
    private ChartDefinition _chart;
    private bool _touched;                    // a new chart was changed
    private bool _loading;
    private (GridModel?, (int, int, int), object?) _seen;

    /// <param name="find">The table as it is now, or null when it is gone.</param>
    /// <param name="save">Puts the chart in the table, in place of the one named first; false if that didn't happen.</param>
    public ChartWindow(Func<GridModel?> find, string name, ChartDefinition chart, bool isNew,
        Func<string?, string, ChartDefinition, bool> save, Action<string> delete, Action<GridModel, int, string> goToRow)
    {
        _find = find;
        _save = save;
        _delete = delete;
        _goToRow = goToRow;
        _savedName = isNew ? null : name;
        _savedChart = _chart = chart;
        _name.Text = name;

        Text = "Chart";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ShowIcon = false;
        KeyPreview = true;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(900, 600);
        MinimumSize = new Size(560, 380);

        var copy = new Button { Text = "&Copy Picture", AutoSize = true };
        copy.Click += (_, _) => _view.CopyPicture();
        _saveButton.Click += (_, _) => Save();
        _deleteButton.Click += (_, _) => Delete();

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 6, 6, 0) };
        bar.Controls.AddRange(new Control[]
        {
            Caption("Chart"), _type, Caption("of"), _y, Caption("by"), _x, Caption("split by"), _split,
            Caption("total"), _total
        });
        bar.SetFlowBreak(_total, true);
        bar.Controls.AddRange(new Control[] { Caption("dates"), _dates, _stacked, Caption("where"), _where });
        bar.SetFlowBreak(_where, true);
        bar.Controls.AddRange(new Control[] { Caption("name"), _name, _saveButton, _deleteButton, copy });

        _parts.Panel1.Controls.Add(_view);
        _parts.Panel2.Controls.Add(_rows);
        _parts.Panel2.Controls.Add(_rowsLabel);
        Controls.Add(_parts);
        Controls.Add(bar);

        _view.Picked += ShowRows;
        _rows.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _find() is { } model && _rows.Rows[e.RowIndex].Tag is int row && row < model.RowCount)
                _goToRow(model, row, _chart.X);
        };

        foreach (var box in new[] { _type, _x, _split, _total, _dates })
            box.SelectedIndexChanged += (_, _) => Chosen();
        _stacked.CheckedChanged += (_, _) => Chosen();
        _where.Leave += (_, _) => Chosen();
        _where.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            Chosen();
        };
        _name.TextChanged += (_, _) => UpdateButtons();
        _y.Click += (_, _) => _yMenu.Show(_y, new Point(0, _y.Height));
        _yMenu.Closing += (_, e) =>
        {
            if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true; // several can be ticked
        };

        _watch.Tick += (_, _) => Follow();
        Shown += (_, _) => _watch.Start();
        Follow();
    }

    /// <summary>The name of the chart this window has open, if it is part of the table.</summary>
    public string? ChartName => _savedName;

    /// <summary>The table the window draws.</summary>
    public GridModel? Model => _find();

    private bool Changed => _savedName == null
        ? _touched
        : _name.Text.Trim() != _savedName || !_chart.Equals(_savedChart);

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(6, 7, 0, 0) };

    private static ComboBox Choice(int width, IReadOnlyList<string>? items = null)
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = width };
        if (items != null) box.Items.AddRange(items.ToArray<object>());
        return box;
    }

    /// <summary>Draws the chart again if the table, or the chart kept in it, has changed.</summary>
    private void Follow()
    {
        if (_find() is not { } model)
        {
            _watch.Stop();
            _touched = false;
            _savedName = null;
            Close();
            return;
        }

        var seen = (model, model.ShownStamp, (object?)model.ChartDefinitions);
        if (Equals(seen, _seen)) return;
        _seen = seen;

        if (_savedName != null)
        {
            bool changed = Changed;
            var kept = model.ChartDefinitions.FirstOrDefault(c => c.Key == _savedName);
            if (kept.Value == null) _savedName = null; // taken out, by Ctrl+Z perhaps: what is shown can be saved again
            else
            {
                _savedChart = kept.Value;
                if (!changed) _chart = kept.Value;
            }
        }
        Fill(model);
        Draw(model);
    }

    /// <summary>Makes the boxes show the chart, with the columns the table has now.</summary>
    private void Fill(GridModel model)
    {
        _loading = true;
        var headers = Enumerable.Range(0, model.ColumnCount)
            .Where(c => c != model.IdColumn && !model.IsBacklinks(c))
            .Select(c => model.Columns[c].Header)
            .ToList();

        static void Offer(ComboBox box, IEnumerable<string> items, string chosen)
        {
            var list = items.ToList();
            if (chosen.Length > 0 && !list.Contains(chosen)) list.Add(chosen);
            if (!box.Items.Cast<string>().SequenceEqual(list))
            {
                box.Items.Clear();
                box.Items.AddRange(list.ToArray<object>());
            }
            box.SelectedItem = chosen;
        }

        _type.SelectedItem = _chart.Type;
        Offer(_x, headers, _chart.X);
        Offer(_split, headers.Prepend(None), _chart.Split.Length == 0 ? None : _chart.Split);
        _total.SelectedItem = _chart.Total;
        _dates.SelectedItem = _chart.Dates.Length == 0 ? Automatic : _chart.Dates;
        _stacked.Checked = _chart.Stacked;
        if (!_where.Focused) _where.Text = _chart.Where;

        _yMenu.Items.Clear();
        foreach (string header in headers.Union(_chart.Y))
        {
            var item = new ToolStripMenuItem(header.Replace("&", "&&"))
            {
                Checked = _chart.Y.Contains(header), CheckOnClick = true, Tag = header
            };
            item.CheckedChanged += (_, _) => Chosen();
            _yMenu.Items.Add(item);
        }
        _loading = false;
        UpdateBoxes();
    }

    /// <summary>Something was chosen: the chart is what the boxes say.</summary>
    private void Chosen()
    {
        if (_loading || _find() is not { } model) return;

        var chart = _chart with
        {
            Type = _type.SelectedItem as string ?? _chart.Type,
            X = _x.SelectedItem as string ?? _chart.X,
            Y = _yMenu.Items.Cast<ToolStripMenuItem>().Where(i => i.Checked).Select(i => (string)i.Tag!).ToList(),
            Split = _split.SelectedItem is string split && split != None ? split : string.Empty,
            Total = _total.SelectedItem as string ?? _chart.Total,
            Dates = _dates.SelectedItem is string dates && dates != Automatic ? dates : string.Empty,
            Stacked = _stacked.Checked,
            Where = _where.Text.Trim()
        };
        if (chart.Equals(_chart)) return;

        _chart = chart;
        _touched = true;
        UpdateBoxes();
        Draw(model);
    }

    private void UpdateBoxes()
    {
        bool scatter = _chart.Type == "scatter";
        _y.Text = (_chart.Y.Count == 0 ? "(number of rows)" : string.Join(", ", _chart.Y).Replace("&", "&&")) + "  ▾";
        _total.Enabled = !scatter;
        _dates.Enabled = !scatter;
        _stacked.Enabled = _chart.Type is "column" or "bar";
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        _saveButton.Enabled = _name.Text.Trim().Length > 0 && (_savedName == null || Changed);
        _deleteButton.Enabled = _savedName != null;
    }

    private void Draw(GridModel model)
    {
        _view.Data = model.BuildChart(_name.Text.Trim(), _chart);
        Text = $"Chart - {_name.Text.Trim()}";
        _parts.Panel2Collapsed = true; // the rows listed were those of the chart as it was
    }

    private void ShowRows(ChartHit hit)
    {
        if (_find() is not { } model) return;

        var columns = Enumerable.Range(0, model.ColumnCount).Where(c => c != model.IdColumn).ToList();
        _rows.Columns.Clear();
        foreach (int c in columns)
            _rows.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = model.Columns[c].Header });
        foreach (int row in hit.Rows.Where(r => r < model.RowCount).Order().Take(MaxRowsListed))
        {
            int at = _rows.Rows.Add(columns.Select(c => (object)model.GetDisplay(row, c)).ToArray());
            _rows.Rows[at].Tag = row;
        }
        _rowsLabel.Text = $"  {hit.Tip.ReplaceLineEndings("  ·  ")}  —  {hit.Rows.Count:N0} row(s). Double-click one to go to it.";
        if (_parts.Panel2Collapsed)
        {
            _parts.Panel2Collapsed = false;
            _parts.SplitterDistance = _parts.Height * 2 / 3;
        }
    }

    private bool Save()
    {
        Chosen(); // the condition may still be in its box
        string name = _name.Text.Trim();
        if (name.Length == 0 || !_save(_savedName, name, _chart)) return false;

        _savedName = name;
        _savedChart = _chart;
        _touched = false;
        _seen = default;
        Follow();
        UpdateButtons();
        return true;
    }

    private void Delete()
    {
        if (_savedName is not { } name) return;
        _delete(name);
        _savedName = null;
        _touched = false;
        Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode != Keys.Escape) return;
        e.SuppressKeyPress = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.CloseReason != CloseReason.UserClosing || !Changed) return;

        var answer = MessageBox.Show(this, $"Save the chart \"{_name.Text.Trim()}\" in the table?", "Chart",
            MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (answer == DialogResult.Cancel || (answer == DialogResult.Yes && !Save())) e.Cancel = true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _watch.Dispose();
            _yMenu.Dispose();
        }
        base.Dispose(disposing);
    }
}
