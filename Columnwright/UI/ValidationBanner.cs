namespace Columnwright;

/// <summary>
/// The big red banner shown over a table that does not meet its validations: a heading, then one line per broken
/// validation. It hides itself when every validation is met.
/// </summary>
internal sealed class ValidationBanner : Control
{
    private const int MaxValidations = 5;
    private const int Inset = 12;

    private const TextFormatFlags LineFlags =
        TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    private readonly Font _headingFont = new("Segoe UI", 16f, FontStyle.Bold);
    private readonly Font _lineFont = new("Segoe UI", 10.5f, FontStyle.Bold);
    private readonly ToolTip _toolTip = new() { AutoPopDelay = 30_000 };
    private string _heading = string.Empty;
    private List<string> _lines = new();

    public ValidationBanner()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        BackColor = Theme.ValidationBack;
        ForeColor = Color.White;
        Visible = false;
    }

    public void Show(ValidationReport report)
    {
        int count = report.Failures.Count;
        string heading = count == 0 ? string.Empty
            : count == 1 ? "\u26A0  VALIDATION FAILED"
            : $"\u26A0  {count} VALIDATIONS FAILED";
        var lines = report.Failures.Take(MaxValidations).Select(f => f.Describe().Replace('\n', ' ')).ToList();
        if (count > MaxValidations) lines.Add($"...and {count - MaxValidations} more");

        if (heading == _heading && lines.SequenceEqual(_lines)) return;
        _heading = heading;
        _lines = lines;

        // The tip has every validation and its formula, for what doesn't fit on the banner.
        _toolTip.SetToolTip(this, string.Join("\n", report.Failures.Select(f => $"{f.Describe()}\n    {f.Formula}")));
        Height = 2 * Inset + _headingFont.Height + _lines.Count * _lineFont.Height;
        Visible = count > 0;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int width = Math.Max(0, ClientSize.Width - 2 * Inset);
        int y = Inset;
        TextRenderer.DrawText(e.Graphics, _heading, _headingFont, new Rectangle(Inset, y, width, _headingFont.Height), ForeColor, LineFlags);
        y += _headingFont.Height;
        foreach (string line in _lines)
        {
            TextRenderer.DrawText(e.Graphics, line, _lineFont, new Rectangle(Inset, y, width, _lineFont.Height), ForeColor, LineFlags);
            y += _lineFont.Height;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _headingFont.Dispose();
            _lineFont.Dispose();
            _toolTip.Dispose();
        }
        base.Dispose(disposing);
    }
}
