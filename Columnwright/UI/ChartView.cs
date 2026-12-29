using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace Columnwright;

/// <summary>Draws a chart, says what a bar or point stands for, and tells which was clicked.</summary>
internal sealed class ChartView : Control
{
    private ChartData? _data;
    private IReadOnlyList<ChartShape> _shapes = Array.Empty<ChartShape>();
    private readonly ToolTip _tip = new() { InitialDelay = 100, ReshowDelay = 50 };
    private ChartHit? _under;

    public ChartView()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.White;
    }

    /// <summary>A bar or point was clicked.</summary>
    public event Action<ChartHit>? Picked;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ChartData? Data
    {
        get => _data;
        set
        {
            _data = value;
            _under = null;
            Invalidate();
        }
    }

    /// <summary>Whether the axes are named on screen. A copied picture always names them.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool AxisTitles { get; set; } = true;

    private float Factor => DeviceDpi / 96f;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_data == null) return;
        Draw(e.Graphics, Factor, ClientSize.Width, ClientSize.Height);
    }

    private void Draw(Graphics g, float factor, int width, int height)
    {
        g.ScaleTransform(factor, factor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        using var format = new StringFormat(StringFormat.GenericTypographic);
        format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
        var fonts = new Dictionary<(double, bool), Font>();
        Font FontOf(double size, bool bold)
        {
            if (!fonts.TryGetValue((size, bold), out var font))
                fonts[(size, bold)] = font = new Font("Segoe UI", (float)size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            return font;
        }
        static Color Of(int color) => Color.FromArgb(unchecked((int)0xFF000000) | color);

        try
        {
            _shapes = ChartLayout.Build(_data!, width / factor, height / factor,
                (text, size) => g.MeasureString(text, FontOf(size, false), PointF.Empty, format).Width,
                axisTitles: AxisTitles);

            foreach (var shape in _shapes)
                switch (shape)
                {
                    case ChartRect r:
                        using (var brush = new SolidBrush(Of(r.Color)))
                            g.FillRectangle(brush, (float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);
                        break;
                    case ChartLine l:
                        using (var pen = new Pen(Of(l.Color), (float)l.Thickness))
                            g.DrawLine(pen, (float)l.X1, (float)l.Y1, (float)l.X2, (float)l.Y2);
                        break;
                    case ChartDot d:
                        using (var brush = new SolidBrush(Of(d.Color)))
                            g.FillEllipse(brush, (float)(d.X - d.Radius), (float)(d.Y - d.Radius), (float)d.Radius * 2, (float)d.Radius * 2);
                        break;
                    case ChartText t:
                        var font = FontOf(t.Size, t.Bold);
                        var size = g.MeasureString(t.Text, font, PointF.Empty, format);
                        float x = (float)t.X - (t.Align == ChartAlign.Left ? 0 : t.Align == ChartAlign.Center ? size.Width / 2 : size.Width);
                        using (var brush = new SolidBrush(Of(t.Color)))
                            g.DrawString(t.Text, font, brush, x, (float)t.Y - size.Height / 2, format);
                        break;
                }
        }
        finally
        {
            foreach (var font in fonts.Values) font.Dispose();
        }
    }

    /// <summary>Puts the chart on the clipboard as a picture.</summary>
    public void CopyPicture()
    {
        if (_data == null || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        using var picture = new Bitmap(ClientSize.Width, ClientSize.Height);
        using (var g = Graphics.FromImage(picture))
        {
            g.Clear(BackColor);
            bool shown = AxisTitles;
            AxisTitles = true; // the controls that name them on screen are not in the picture
            Draw(g, Factor, picture.Width, picture.Height);
            AxisTitles = shown;
        }
        Invalidate(); // pointing goes by what was last drawn, which must be what is on screen
        Clipboard.SetImage(picture);
    }

    private ChartHit? HitAt(Point point)
    {
        double x = point.X / Factor, y = point.Y / Factor;
        for (int i = _shapes.Count - 1; i >= 0; i--)
            switch (_shapes[i])
            {
                // a very small bar is still given something to point at
                case ChartRect { Hit: { } hit } r when x >= r.X && x <= r.X + Math.Max(r.Width, 4) &&
                                                       y >= Math.Min(r.Y, r.Y + r.Height - 4) && y <= r.Y + Math.Max(r.Height, 1):
                    return hit;
                case ChartDot { Hit: { } hit } d when Math.Abs(x - d.X) <= d.Radius + 3 && Math.Abs(y - d.Y) <= d.Radius + 3:
                    return hit;
            }
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = HitAt(e.Location);
        if (Equals(hit, _under)) return;
        _under = hit;
        Cursor = hit != null && Picked != null ? Cursors.Hand : Cursors.Default;
        if (hit == null) _tip.Hide(this);
        else _tip.Show(hit.Tip, this, e.X + 14, e.Y + 14);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _under = null;
        _tip.Hide(this);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && HitAt(e.Location) is { } hit) Picked?.Invoke(hit);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }
}
