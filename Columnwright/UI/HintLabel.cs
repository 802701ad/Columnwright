namespace Columnwright;

/// <summary>
/// The hint at the right of the status bar. One that is too long for the window loses its end rather than its beginning, and
/// shows whole in a tip.
/// </summary>
internal sealed class HintLabel : ToolStripStatusLabel
{
    private const TextFormatFlags Flags = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                                          TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

    public HintLabel() => Spring = true;

    protected override void OnPaint(PaintEventArgs e) =>
        TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(Point.Empty, Size), ForeColor, Flags);

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        FitTip();
    }

    protected override void OnBoundsChanged()
    {
        base.OnBoundsChanged();
        FitTip();
    }

    private void FitTip()
    {
        string tip = TextRenderer.MeasureText(Text, Font, Size.Empty, Flags & ~TextFormatFlags.EndEllipsis).Width > Width ? Text ?? string.Empty : string.Empty;
        if (ToolTipText != tip) ToolTipText = tip;
    }
}