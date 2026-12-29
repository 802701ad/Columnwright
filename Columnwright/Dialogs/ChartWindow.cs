namespace Columnwright;

/// <summary>
/// One chart of a table, staying open beside the grid and following its changes. What is chosen at the top is drawn at
/// once, and becomes part of the table with Save. Each axis's columns are chosen beside that axis; Ctrl+Z takes a
/// choice back.
/// </summary>
internal sealed class ChartWindow : Form
{
    private const int MaxRowsListed = 1000;
    private const string None = "(none)", Automatic = "(automatic)";

    private readonly Func<GridModel?> _find;
    private readonly Func<string> _tableName;
    private readonly Func<string?, string, ChartDefinition, bool> _save;
    private readonly Action<string> _delete;
    private readonly Action<GridModel, int, string> _goToRow;

    private readonly TextBox _name = new() { Width = 220 };
    private readonly ComboBox _type = Choice(90, ChartDefinition.Types);
    private readonly ComboBox _x = Choice(150);
    private readonly Button _y = new() { Size = new Size(150, 27), AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ContextMenuStrip _yMenu = new() { ShowImageMargin = false, ShowCheckMargin = true };
    private readonly ComboBox _split = Choice(130);
    private readonly ComboBox _order = Choice(130);
    private readonly Label _orderLabel = Caption("order");
    private static readonly (string Key, string Text)[] OrderNames =
    {
        ("calendar", "Calendar order"), ("largest", "Largest first"), ("smallest", "Smallest first"), ("name", "A to Z"),
        ("table", "As in the table")
    };
    private readonly ComboBox _total = Choice(80, ChartDefinition.Totals);
    private readonly ComboBox _dates = Choice(100, new[] { Automatic }.Concat(ChartDefinition.DateGroups).ToArray());
    private readonly CheckBox _stacked = new() { Text = "Stacked", AutoSize = true, Margin = new Padding(8, 6, 3, 3) };
    private readonly TextBox _where = new() { Width = 280, PlaceholderText = "for example: Amount > 100" };
    private readonly Button _filter = new() { Text = "&Filter", AutoSize = true, Margin = new Padding(16, 3, 3, 3) };
    private readonly ContextMenuStrip _filterMenu = new() { ShowImageMargin = false, ShowCheckMargin = true };
    private readonly Button _moreButton = new() { AutoSize = true };
    private readonly FlowLayoutPanel _more = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 0, 6, 0), Visible = false };
    private readonly Label _splitLabel = Caption("split by"), _totalLabel = Caption("total"), _datesLabel = Caption("dates");
    private readonly Label _nameLabel = Caption("name");
    private readonly Button _saveButton = new() { AutoSize = true };
    private readonly Button _deleteButton = new() { Text = "&Delete", AutoSize = true };
    private readonly ChartView _view = new() { Dock = DockStyle.Fill, AxisTitles = false, Margin = Padding.Empty };
    // What goes up and what goes across sit where they show: at the side and under the chart. Bars swap them.
    private readonly FlowLayoutPanel _side = Spot(FlowDirection.TopDown, new Size(170, 0));
    private readonly FlowLayoutPanel _under = Spot(FlowDirection.LeftToRight, Size.Empty);
    private readonly Label _sideLabel = Caption(string.Empty), _underLabel = Caption(string.Empty);
    private readonly Label _table = Caption(string.Empty);
    private readonly Button _undo = new() { Text = "&Undo", AutoSize = true, Visible = false };
    private readonly Stack<ChartDefinition> _before = new();  // the chart as it was before each choice
    private List<string> _headers = new();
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
    private string _orderShown = string.Empty;
    private bool _named;                      // the name was typed, so it no longer follows what is drawn
    private (GridModel?, (int, int, int), object?) _seen;

    /// <param name="find">The table as it is now, or null when it is gone.</param>
    /// <param name="save">Puts the chart in the table, in place of the one named first; false if that didn't happen.</param>
    public ChartWindow(Func<GridModel?> find, Func<string> tableName, string name, ChartDefinition chart, bool isNew,
        Func<string?, string, ChartDefinition, bool> save, Action<string> delete, Action<GridModel, int, string> goToRow)
    {
        _find = find;
        _tableName = tableName;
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
        bar.Controls.AddRange(new Control[] { _table, _type, _filter, _moreButton, _undo });
        _more.Controls.AddRange(new Control[] { _splitLabel, _split, _totalLabel, _total, _datesLabel, _dates, _stacked, Caption("where"), _where });

        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2, Padding = new Padding(6, 2, 6, 4) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var hint = new Label { Text = "Click a bar or point to see its rows", AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText };
        var keep = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        keep.Controls.AddRange(new Control[] { copy, _nameLabel, _name, _saveButton, _deleteButton });
        bottom.Controls.Add(hint, 0, 0);
        bottom.Controls.Add(keep, 1, 0);

        var frame = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = Color.White };
        frame.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        frame.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        frame.Controls.Add(_side, 0, 0);
        frame.Controls.Add(_view, 1, 0);
        frame.Controls.Add(_under, 1, 1);
        _parts.Panel1.Controls.Add(frame);
        _parts.Panel2.Controls.Add(_rows);
        _parts.Panel2.Controls.Add(_rowsLabel);
        // Docking is applied from the last control to the first.
        Controls.AddRange(new Control[] { _parts, bottom, _more, bar });

        _moreButton.Click += (_, _) =>
        {
            _more.Visible = !_more.Visible;
            UpdateBoxes();
        };
        _filter.Click += (_, _) => ShowFilterMenu();
        _undo.Click += (_, _) => Undo();
        // A chart that is chosen by a typed condition shows it: it would be a puzzle otherwise.
        _more.Visible = chart.Where.Length > 0;
        _view.Picked += ShowRows;
        _rows.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _find() is { } model && _rows.Rows[e.RowIndex].Tag is int row && row < model.RowCount)
                _goToRow(model, row, _chart.X);
        };

        foreach (var box in new[] { _type, _x, _split, _total, _dates, _order })
            box.SelectedIndexChanged += (_, _) => Chosen();
        _stacked.CheckedChanged += (_, _) => Chosen();
        _where.Leave += (_, _) => Chosen();
        _where.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            Chosen();
        };
        _name.TextChanged += (_, _) =>
        {
            if (_name.Focused) _named = true;
            UpdateButtons();
        };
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

    private static FlowLayoutPanel Spot(FlowDirection direction, Size least) => new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = direction, WrapContents = false,
        Anchor = AnchorStyles.None, MinimumSize = least, Margin = new Padding(3)
    };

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

        _table.Text = _tableName().Replace("&", "&&");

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
                if (!changed && !_chart.Equals(kept.Value))
                {
                    _chart = kept.Value;
                    _before.Clear(); // changed from outside, so these no longer lead anywhere
                }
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
        // Earlier choices name columns as they were called then.
        if (!headers.SequenceEqual(_headers)) _before.Clear();
        _headers = headers;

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

        Change(model, _chart with
        {
            Type = _type.SelectedItem as string ?? _chart.Type,
            X = _x.SelectedItem as string ?? _chart.X,
            Y = _yMenu.Items.Cast<ToolStripMenuItem>().Where(i => i.Checked).Select(i => (string)i.Tag!).ToList(),
            Split = _split.SelectedItem is string split && split != None ? split : string.Empty,
            Total = _total.SelectedItem as string ?? _chart.Total,
            Dates = _dates.SelectedItem is string dates && dates != Automatic ? dates : string.Empty,
            Stacked = _stacked.Checked,
            Order = OrderChosen(),
            Where = _where.Text.Trim()
        });
    }

    /// <summary>The order picked in the list; unchanged while it only shows what the chart does by itself.</summary>
    private string OrderChosen()
    {
        if (_order.SelectedItem is not string text || text == _orderShown) return _chart.Order;
        string key = OrderNames.First(o => o.Text == text).Key;
        return key == "calendar" ? string.Empty : key;
    }

    /// <summary>Offers an order where the names along the bottom have one to choose, showing the one in use.</summary>
    private void ShowOrder()
    {
        var data = _view.Data;
        _orderLabel.Visible = _order.Visible = data?.Order != null;
        if (data?.Order is not { } order) return;

        bool loading = _loading;
        _loading = true;
        var offered = OrderNames.Where(o => o.Key != "calendar" || data.HasCalendarNames).Select(o => o.Text).ToArray();
        if (!_order.Items.Cast<string>().SequenceEqual(offered))
        {
            _order.Items.Clear();
            _order.Items.AddRange(offered);
        }
        _order.SelectedItem = _orderShown = OrderNames.First(o => o.Key == order).Text;
        _loading = loading;
    }

    private void Change(GridModel model, ChartDefinition chart)
    {
        if (chart.Equals(_chart)) return;

        _before.Push(_chart);
        _chart = chart;
        _touched = true;
        if (_savedName == null && !_named) _name.Text = model.SuggestChartName(chart);
        UpdateBoxes();
        Draw(model);
    }

    /// <summary>Takes the last choice back. A chart kept in the table stays as it is there until Save.</summary>
    private void Undo()
    {
        if (_find() is not { } model || !_before.TryPop(out var chart)) return;

        _chart = chart;
        _touched = _savedName != null || _before.Count > 0;
        if (_savedName == null && !_named) _name.Text = model.SuggestChartName(chart);
        Fill(model);
        _where.Text = chart.Where; // Fill leaves a box being typed in alone
        Draw(model);
    }

    /// <summary>Puts each axis's control beside the axis it chooses for.</summary>
    private void PlaceAxisControls()
    {
        bool sideways = _chart.Type == "bar";
        Control side = sideways ? _x : _y, under = sideways ? _y : _x;
        // The order goes wherever the names are.
        var names = sideways ? _side : _under;
        _sideLabel.Text = sideways ? "down the side" : "up";
        _underLabel.Text = "across";
        if (side.Parent == _side && under.Parent == _under) return;

        _side.Controls.Clear();
        _under.Controls.Clear();
        _side.Controls.AddRange(new[] { _sideLabel, side });
        _under.Controls.AddRange(new[] { _underLabel, under });
        names.Controls.AddRange(new Control[] { _orderLabel, _order });
    }

    /// <summary>The columns, ticked where the chart is filtered by them; each opens a list of its values.</summary>
    private void ShowFilterMenu()
    {
        if (_find() is not { } model) return;

        _filterMenu.Items.Clear();
        foreach (int c in Enumerable.Range(0, model.ColumnCount).Where(c => c != model.IdColumn && !model.IsBacklinks(c)))
        {
            string header = model.Columns[c].Header;
            _filterMenu.Items.Add(new ToolStripMenuItem(header.Replace("&", "&&") + "...", null, (_, _) => FilterBy(header))
            {
                Checked = _chart.Only.Any(f => model.ResolveColumn(f.Column) == c)
            });
        }
        if (_chart.Only.Count > 0)
        {
            _filterMenu.Items.Add(new ToolStripSeparator());
            _filterMenu.Items.Add(new ToolStripMenuItem("Show all rows", null, (_, _) =>
            {
                if (_find() is { } now) Change(now, _chart with { Only = Array.Empty<ChartFilter>() });
            }));
        }
        _filterMenu.Show(_filter, new Point(0, _filter.Height));
    }

    private void FilterBy(string header)
    {
        if (_find() is not { } model || model.ResolveColumn(header) is var column && column < 0) return;

        var choices = model.ChartFilterChoices(_chart, column);
        var kept = choices.Where(v => v.Kept).Select(v => v.Shown).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!FilterDialog.Choose(this, header, choices.Select(v => v.Shown).ToList(), kept.Contains, out var chosen)) return;

        // The dialog stays up while the table can be changed under it by nothing, but look again to be safe.
        if (_find() is { } now && now.ResolveColumn(header) is var at && at >= 0)
            Change(now, now.FilterChart(_chart, at, chosen));
    }

    private void UpdateBoxes()
    {
        var model = _find();
        bool scatter = _chart.Type == "scatter";
        _y.Text = (_chart.Y.Count == 0 ? "(number of rows)" : string.Join(", ", _chart.Y).Replace("&", "&&")) + "  ▾";
        PlaceAxisControls();
        _undo.Visible = _before.Count > 0;
        _filter.Text = _chart.Only.Count == 0 ? "&Filter  ▾" : $"&Filter ({_chart.Only.Count})  ▾";

        // Only the settings that make a difference to this chart are offered.
        bool dates = !scatter && model != null && model.ResolveColumn(_chart.X) is var x && x >= 0 &&
                     model.Columns[x].Format?.IsDate == true;
        _totalLabel.Visible = _total.Visible = !scatter;
        _datesLabel.Visible = _dates.Visible = dates || (!scatter && (_chart.Dates.Length > 0 || LooksDated(model)));
        _stacked.Visible = _chart.Type is "column" or "bar" && (_chart.Split.Length > 0 || _chart.Y.Count > 1);

        int set = new[] { _chart.Split.Length > 0, _chart.Total != "sum", _chart.Dates.Length > 0, _chart.Stacked, _chart.Where.Length > 0 }
            .Count(s => s);
        _moreButton.Text = _more.Visible ? "Fewer options" : set == 0 ? "&More options" : $"&More options ({set} set)";
        UpdateButtons();
    }

    /// <summary>True when the column along the bottom holds dates, whether or not it is formatted as one.</summary>
    private bool LooksDated(GridModel? model)
    {
        if (model == null || model.ResolveColumn(_chart.X) is var x && x < 0) return false;
        var first = Enumerable.Range(0, model.RowCount).Select(r => model.GetCell(r, x)).FirstOrDefault(v => v.Length > 0);
        return first != null && ChartX.Of(first, first, false).IsDate;
    }

    private void UpdateButtons()
    {
        bool kept = _savedName != null;
        _nameLabel.Visible = _name.Visible = _deleteButton.Visible = kept;
        _saveButton.Text = kept ? "&Save" : "&Keep This Chart";
        _saveButton.Enabled = _name.Text.Trim().Length > 0 && (!kept || Changed);
    }
    private void Draw(GridModel model)
    {
        _view.Data = model.BuildChart(_name.Text.Trim(), _chart);
        ShowOrder();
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
        if (e.KeyData == (Keys.Control | Keys.Z) && !_where.Focused && !_name.Focused) // a text box has its own
        {
            e.SuppressKeyPress = true;
            Undo();
            return;
        }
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
            _filterMenu.Dispose();
        }
        base.Dispose(disposing);
    }
}
