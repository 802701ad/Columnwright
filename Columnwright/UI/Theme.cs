namespace Columnwright;

/// <summary>Colors and fonts shared by the custom controls and the main form.</summary>
internal static class Theme
{
    public const string MonoFontFamily = "Consolas";
    public const float MonoFontSize = 10.5f;

    /// <summary>Grid lines and bar borders.</summary>
    public static readonly Color Border = Color.FromArgb(218, 220, 224);

    /// <summary>Background of header strips and the sheet tab bar.</summary>
    public static readonly Color ChromeBack = Color.FromArgb(243, 244, 246);

    public static readonly Color Accent = Color.FromArgb(0, 120, 212);

    /// <summary>Secondary text: headers and inactive tabs.</summary>
    public static readonly Color MutedText = Color.FromArgb(60, 64, 67);

    /// <summary>Primary text.</summary>
    public static readonly Color Text = Color.FromArgb(32, 33, 36);

    /// <summary>The result of a formula cell.</summary>
    public static readonly Color FormulaText = Color.FromArgb(0, 90, 158);

    public static readonly Color ViewRowNumber = Color.FromArgb(0, 90, 190); // while sorted or filtered, as spreadsheets do

    /// <summary>A formula cell that shows an error (#NAME?, #DIV/0!, #CYCLE!, ...).</summary>
    public static readonly Color ErrorText = Color.FromArgb(192, 0, 0);

    /// <summary>A formula cell whose query has not been run yet (#SQL?): nothing is wrong, so it isn't red.</summary>
    public static readonly Color WaitingText = Color.FromArgb(112, 117, 122);

    /// <summary>A cell that does not follow its column's formula.</summary>
    public static readonly Color ExceptionBack = Color.FromArgb(255, 241, 204);

    public static readonly Color ExceptionMark = Color.FromArgb(214, 124, 0);

    /// <summary>A cell with the text that Find is looking for.</summary>
    public static readonly Color FoundBack = Color.FromArgb(255, 235, 100);

    /// <summary>The header and cells of the reserved Name column.</summary>
    public static readonly Color NameHeaderBack = Color.FromArgb(94, 53, 177);

    public static readonly Color NameBack = Color.FromArgb(243, 238, 252);

    /// <summary>A link to a row of another table, and the background of one that leads nowhere.</summary>
    public static readonly Color LinkText = Color.FromArgb(0, 118, 110);

    public static readonly Color ChipBack = Color.FromArgb(218, 241, 238);

    public static readonly Color BrokenLinkBack = Color.FromArgb(253, 226, 226);

    /// <summary>The validation banner, and the row numbers of rows that break a validation.</summary>
    public static readonly Color ValidationBack = Color.FromArgb(196, 0, 0);

    /// <summary>The fixed-pitch font used for cell text and the Text view (the cell editor assumes monospace).</summary>
    public static Font CreateMonoFont() => new(MonoFontFamily, MonoFontSize);
}
