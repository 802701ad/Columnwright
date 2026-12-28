namespace Columnwright;

/// <summary>
/// The icons on the tabs of the tables with a special job: "fx" for the shared functions, small bars for the saved
/// reports.
/// </summary>
internal static class TabMarks
{
    public static TabMark? Of(string name) =>
        FunctionLibrary.IsLibrary(name) ? new TabMark(DrawFunctions, $"{name}: functions shared by every table") :
        Reports.IsReports(name) ? new TabMark(DrawReports, $"{name}: saved queries") :
        null;

    private static void DrawFunctions(Graphics g, Rectangle rect, Font barFont, Color accent)
    {
        using var font = new Font(barFont.FontFamily, 8f, FontStyle.Italic | FontStyle.Bold);
        TextRenderer.DrawText(g, "fx", font, Rectangle.Inflate(rect, 3, 3), accent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
            TextFormatFlags.PreserveGraphicsClipping);
    }

    private static void DrawReports(Graphics g, Rectangle rect, Font barFont, Color accent)
    {
        using var brush = new SolidBrush(accent);
        g.FillRectangle(brush, rect.X + 1, rect.Y + 6, 2, 5);
        g.FillRectangle(brush, rect.X + 5, rect.Y + 1, 2, 10);
        g.FillRectangle(brush, rect.X + 9, rect.Y + 4, 2, 7);
    }
}
