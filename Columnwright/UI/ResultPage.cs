using System.ComponentModel;
using System.Data;

namespace Columnwright;

/// <summary>The tab of one result of a query: its rows, under its chart if it has one.</summary>
internal sealed class ResultPage : TabPage
{
    private readonly DataGridView _grid;
    private ChartData? _chart;

    /// <param name="statement">Which of the script's statements gave it, as <see cref="Reports.Split"/> counts them.</param>
    public ResultPage(string title, DataTable data, int statement, ChartData? chart)
        : base(title.Replace("&", "&&")) // a & in a tab's text would be taken as an access key mark
    {
        Title = title;
        Data = data;
        Statement = statement;
        _grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            DataSource = data
        };
        Controls.Add(_grid);
        Chart = chart;
    }

    public string Title { get; }
    public DataTable Data { get; }
    public int Statement { get; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ChartData? Chart
    {
        get => _chart;
        set
        {
            _chart = value;
            _grid.Parent = null; // it is kept, whatever it was in
            foreach (Control old in Controls.Cast<Control>().ToList())
                old.Dispose();
            if (value == null)
            {
                Controls.Add(_grid);
                return;
            }

            var parts = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            parts.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
            parts.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
            parts.Controls.Add(new ChartView { Dock = DockStyle.Fill, Data = value with { Title = string.Empty } }, 0, 0);
            parts.Controls.Add(_grid, 0, 1);
            Controls.Add(parts);
        }
    }
}
