using System.Data;

namespace Columnwright;

/// <summary>
/// Chooses the chart of a query's result. What is chosen is drawn at once; the caller keeps it as a chart line in the SQL.
/// </summary>
internal sealed class ResultChartDialog : Form
{
    private const string None = "(none)";

    private readonly DataTable _data;
    private readonly string _title;
    private readonly ComboBox _type = Choice(90);
    private readonly ComboBox _x = Choice(150);
    private readonly Button _y = new() { Size = new Size(150, 27), AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ContextMenuStrip _yMenu = new() { ShowImageMargin = false, ShowCheckMargin = true };
    private readonly ComboBox _split = Choice(130);
    private readonly ComboBox _total = Choice(80);
    private readonly Label _totalLabel = ChartFrame.Caption("total");
    private readonly CheckBox _stacked = new() { Text = "Stacked", AutoSize = true, Margin = new Padding(8, 6, 3, 3) };
    private readonly Button _moreButton = new() { AutoSize = true };
    private readonly FlowLayoutPanel _more = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 0, 6, 0), Visible = false };
    private readonly ChartFrame _frame = new();
    private ChartDefinition _chart;
    private bool _loading;

    private ResultChartDialog(string title, DataTable data, string? line)
    {
        _data = data;
        _title = title;
        // A line that can't be read is started over.
        _chart = line != null && ReportCharts.Parse(line) is { Problem: null } parsed
            ? ReportCharts.Resolve(parsed.Chart, data)
            : ReportCharts.Suggest(data);

        Text = $"Chart - {title}";
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(820, 540);
        MinimumSize = new Size(520, 360);

        var keep = new Button { Text = "&Keep This Chart", DialogResult = DialogResult.OK, AutoSize = true };
        var remove = new Button { Text = "&Remove Chart", DialogResult = DialogResult.No, AutoSize = true, Visible = line != null };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        AcceptButton = keep;
        CancelButton = cancel;

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 6, 6, 0) };
        bar.Controls.AddRange(new Control[] { _type, _moreButton });
        _more.Controls.AddRange(new Control[] { ChartFrame.Caption("split by"), _split, _totalLabel, _total, _stacked });

        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2, Padding = new Padding(6, 2, 6, 4) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var hint = new Label { Text = "In the order of the rows", AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText };
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        buttons.Controls.AddRange(new Control[] { keep, remove, cancel });
        bottom.Controls.Add(hint, 0, 0);
        bottom.Controls.Add(buttons, 1, 0);

        // Docking is applied from the last control to the first.
        Controls.AddRange(new Control[] { _frame, bottom, _more, bar });

        var names = data.Columns.Cast<DataColumn>().Select(c => c.ColumnName).Where(ReportCharts.CanName).ToList();
        _type.Items.AddRange(ChartDefinition.Types);
        _total.Items.AddRange(ChartDefinition.Totals);
        // A column that the query no longer gives stays listed, or the box would claim another.
        _x.Items.AddRange(names.Union(new[] { _chart.X }).ToArray<object>());
        _split.Items.AddRange(names.Prepend(None).Union(new[] { _chart.Split }.Where(s => s.Length > 0)).ToArray<object>());
        foreach (string name in ReportCharts.NumberColumns(data).Where(ReportCharts.CanName).Union(_chart.Y))
        {
            var item = new ToolStripMenuItem(name.Replace("&", "&&")) { Tag = name };
            item.Click += (_, _) => ToggleY(name);
            _yMenu.Items.Add(item);
        }
        _y.Enabled = _yMenu.Items.Count > 0;

        foreach (var box in new[] { _type, _x, _split, _total })
            box.SelectedIndexChanged += (_, _) => Chosen();
        _stacked.CheckedChanged += (_, _) => Chosen();
        _y.Click += (_, _) => _yMenu.Show(_y, new Point(0, _y.Height));
        _yMenu.Closing += (_, e) =>
        {
            if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true; // several can be ticked
        };
        _moreButton.Click += (_, _) =>
        {
            _more.Visible = !_more.Visible;
            ShowChart();
        };
        ShowChart();
    }

    /// <summary>Asks for the chart of a result.</summary>
    /// <param name="line">Its chart line now, or null.</param>
    /// <param name="chosen">The line it is to have; null to have no chart.</param>
    /// <returns>False if nothing is to change.</returns>
    public static bool Choose(IWin32Window owner, string title, DataTable data, string? line, out string? chosen)
    {
        using var dialog = new ResultChartDialog(title, data, line);
        var answer = dialog.ShowDialog(owner);
        chosen = answer == DialogResult.OK ? ReportCharts.Write(dialog._chart) : null;
        return answer != DialogResult.Cancel && chosen != line;
    }

    private static ComboBox Choice(int width) => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = width };

    private void Chosen()
    {
        if (_loading) return;
        string split = _split.SelectedItem is string s && s != None ? s : string.Empty;
        _chart = _chart with
        {
            Type = (string)_type.SelectedItem!,
            X = (string)_x.SelectedItem!,
            Y = split.Length > 0 ? _chart.Y.Take(1).ToList() : _chart.Y, // each part is a series, so there is room for one
            Split = split,
            Total = (string)_total.SelectedItem!,
            Stacked = _stacked.Checked
        };
        ShowChart();
    }

    private void ToggleY(string name)
    {
        List<string> y;
        if (_chart.Split.Length > 0) y = new List<string> { name };
        else if (!_chart.Y.Contains(name)) y = _chart.Y.Append(name).ToList();
        else if (_chart.Y.Count > 1) y = _chart.Y.Where(n => n != name).ToList();
        else return; // there is always something to draw

        // Counting was only for want of a column.
        _chart = _chart with { Y = y, Total = _chart.Y.Count == 0 ? "sum" : _chart.Total };
        ShowChart();
    }

    private void ShowChart()
    {
        _loading = true;
        _type.SelectedItem = _chart.Type;
        _x.SelectedItem = _chart.X;
        _split.SelectedItem = _chart.Split.Length == 0 ? None : _chart.Split;
        _total.SelectedItem = _chart.Total;
        _stacked.Checked = _chart.Stacked;
        foreach (ToolStripMenuItem item in _yMenu.Items)
            item.Checked = _chart.Y.Contains((string)item.Tag!);
        _loading = false;

        _y.Text = (_chart.Y.Count == 0 ? "(number of rows)" : string.Join(", ", _chart.Y).Replace("&", "&&")) + "  ▾";
        _frame.Place(_chart.Type == "bar", _x, _y);

        // Only the settings that make a difference to this chart are offered.
        _totalLabel.Visible = _total.Visible = _chart.Type != "scatter" && _chart.Y.Count > 0;
        _stacked.Visible = _chart.Type is "column" or "bar" && (_chart.Split.Length > 0 || _chart.Y.Count > 1);
        int set = new[] { _chart.Split.Length > 0, _total.Visible && _chart.Total != "sum", _chart.Stacked }.Count(s => s);
        _moreButton.Text = _more.Visible ? "Fewer options" : set == 0 ? "&More options" : $"&More options ({set} set)";

        _frame.View.Data = ReportCharts.Build(_title, _chart, _data);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _yMenu.Dispose();
        base.Dispose(disposing);
    }
}
