namespace Columnwright;

/// <param name="Declined">The kinds of validation suggested for the column that the user said no to.</param>
public sealed record GridColumn(string Header, int Width, ColumnFormat? Format = null,
    string? Formula = null, string? Default = null, string? Declined = null)
{
    private const int MinDefaultWidth = 80;
    private const int MaxDefaultWidth = 240;

    /// <summary>A starting width in pixels that fits a header of this length, within sensible bounds.</summary>
    public static int DefaultWidthFor(string header) =>
        Math.Clamp(header.Length * 9 + 24, MinDefaultWidth, MaxDefaultWidth);
}
