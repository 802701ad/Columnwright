namespace Columnwright;

/// <summary>A chart with the controls that choose its axes beside them: what goes up at the side, what goes across under it.</summary>
internal sealed class ChartFrame : TableLayoutPanel
{
    private readonly FlowLayoutPanel _side = Spot(FlowDirection.TopDown, new Size(170, 0));
    private readonly FlowLayoutPanel _under = Spot(FlowDirection.LeftToRight, Size.Empty);
    private readonly Label _sideLabel = Caption(string.Empty), _underLabel = Caption(string.Empty);

    public ChartFrame()
    {
        Dock = DockStyle.Fill;
        ColumnCount = RowCount = 2;
        BackColor = Color.White;
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(_side, 0, 0);
        Controls.Add(View, 1, 0);
        Controls.Add(_under, 1, 1);
    }

    public ChartView View { get; } = new() { Dock = DockStyle.Fill, AxisTitles = false, Margin = Padding.Empty };

    public static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(6, 7, 0, 0) };

    private static FlowLayoutPanel Spot(FlowDirection direction, Size least) => new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = direction, WrapContents = false,
        Anchor = AnchorStyles.None, MinimumSize = least, Margin = new Padding(3)
    };

    /// <summary>Puts each control beside the axis it chooses for.</summary>
    /// <param name="sideways">A bar chart, whose names run down the side.</param>
    /// <param name="withNames">Controls that go wherever the names are.</param>
    public void Place(bool sideways, Control x, Control y, params Control[] withNames)
    {
        Control side = sideways ? x : y, under = sideways ? y : x;
        _sideLabel.Text = sideways ? "down the side" : "up";
        _underLabel.Text = "across";
        if (side.Parent == _side && under.Parent == _under) return;

        _side.Controls.Clear();
        _under.Controls.Clear();
        _side.Controls.AddRange(new[] { _sideLabel, side });
        _under.Controls.AddRange(new[] { _underLabel, under });
        (sideways ? _side : _under).Controls.AddRange(withNames);
    }
}
