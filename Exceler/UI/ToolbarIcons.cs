using System.Drawing.Drawing2D;

namespace Exceler;

/// <summary>
/// The 16x16 toolbar icons, drawn with GDI+ so no image resources are needed.
/// The caller owns each returned bitmap and must dispose it.
/// </summary>
internal static class ToolbarIcons
{
    private const int IconSize = 16;

    private static readonly Color Green = Color.FromArgb(46, 160, 67);
    private static readonly Color Red = Color.FromArgb(200, 55, 55);

    public static Bitmap CreateNew() => Draw(g =>
    {
        var page = new Point[] { new(3, 1), new(10, 1), new(13, 4), new(13, 14), new(3, 14) };
        using var fill = new SolidBrush(Color.White);
        using var border = new Pen(Color.FromArgb(80, 90, 100));
        g.FillPolygon(fill, page);
        g.DrawPolygon(border, page);
        g.DrawLines(border, new Point[] { new(10, 1), new(10, 4), new(13, 4) });
    });

    public static Bitmap CreateOpen() => Draw(g =>
    {
        var back = new Point[] { new(1, 3), new(6, 3), new(8, 5), new(14, 5), new(14, 13), new(1, 13) };
        using var backBrush = new SolidBrush(Color.FromArgb(245, 200, 75));
        using var frontBrush = new SolidBrush(Color.FromArgb(252, 222, 120));
        using var pen = new Pen(Color.FromArgb(165, 120, 30));
        g.FillPolygon(backBrush, back);
        g.DrawPolygon(pen, back);
        g.FillRectangle(frontBrush, 2, 7, 13, 6);
        g.DrawRectangle(pen, 2, 7, 12, 6);
    });

    public static Bitmap CreateSave() => Draw(DrawDisk);

    public static Bitmap CreateSaveAs() => Draw(g =>
    {
        DrawDisk(g);
        DrawBadge(g, Green, plus: true);
    });

    public static Bitmap CreateClose() => Draw(g =>
    {
        using var pen = new Pen(Color.FromArgb(180, 50, 50), 2f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        g.DrawLine(pen, 4, 4, 12, 12);
        g.DrawLine(pen, 12, 4, 4, 12);
    });

    public static Bitmap CreateAddColumn() => Draw(g =>
    {
        DrawColumn(g);
        DrawBadge(g, Green, plus: true);
    });

    public static Bitmap CreateDropColumn() => Draw(g =>
    {
        DrawColumn(g);
        DrawBadge(g, Red, plus: false);
    });

    // ── building blocks ─────────────────────────────────────────────────

    private static Bitmap Draw(Action<Graphics> paint)
    {
        var bmp = new Bitmap(IconSize, IconSize);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        paint(g);
        return bmp;
    }

    private static void DrawDisk(Graphics g)
    {
        using var bodyBrush = new SolidBrush(Color.FromArgb(40, 115, 195));
        using var border = new Pen(Color.FromArgb(25, 75, 135));
        using var white = new SolidBrush(Color.White);
        g.FillRectangle(bodyBrush, 2, 2, 12, 12);
        g.DrawRectangle(border, 2, 2, 12, 12);
        g.FillRectangle(white, 4, 2, 7, 4);
        g.FillRectangle(white, 4, 9, 8, 5);
    }

    /// <summary>A table column: blue header cell above a few rows.</summary>
    private static void DrawColumn(Graphics g)
    {
        using var fill = new SolidBrush(Color.White);
        using var header = new SolidBrush(Color.FromArgb(40, 115, 195));
        using var border = new Pen(Color.FromArgb(80, 90, 100));
        using var rule = new Pen(Color.FromArgb(190, 196, 204));
        g.FillRectangle(fill, 2, 1, 8, 13);
        g.FillRectangle(header, 3, 2, 7, 3);
        g.DrawRectangle(border, 2, 1, 8, 13);
        g.DrawLine(rule, 3, 8, 9, 8);
        g.DrawLine(rule, 3, 11, 9, 11);
    }

    /// <summary>A small round "+" or "-" badge in the bottom-right corner.</summary>
    private static void DrawBadge(Graphics g, Color color, bool plus)
    {
        using var badge = new SolidBrush(color);
        using var pen = new Pen(Color.White, 1.5f);
        g.FillEllipse(badge, 8, 8, 7, 7);
        g.DrawLine(pen, 9.5f, 11.5f, 13.5f, 11.5f);
        if (plus)
            g.DrawLine(pen, 11.5f, 9.5f, 11.5f, 13.5f);
    }
}
