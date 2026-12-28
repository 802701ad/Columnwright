namespace Columnwright;

/// <summary>Colors and fonts shared by the custom controls and the main form.</summary>
internal static class Theme
{
    public const string MonoFontFamily = GridStyle.MonoFontFamily;
    public const float MonoFontSize = GridStyle.MonoFontSize;

    /// <summary>Grid lines and bar borders.</summary>
    public static readonly Color Border = GridStyle.Default.Border;

    /// <summary>Background of header strips and the sheet tab bar.</summary>
    public static readonly Color ChromeBack = GridStyle.Default.ChromeBack;

    public static readonly Color Accent = GridStyle.Default.Accent;

    /// <summary>Secondary text: headers and inactive tabs.</summary>
    public static readonly Color MutedText = GridStyle.Default.MutedText;

    /// <summary>Primary text.</summary>
    public static readonly Color Text = GridStyle.Default.Text;

    /// <summary>The result of a formula cell.</summary>
    public static readonly Color FormulaText = GridStyle.Default.FormulaText;

    public static readonly Color ViewRowNumber = GridStyle.Default.ViewRowNumber; // while sorted or filtered, as spreadsheets do

    /// <summary>A formula cell that shows an error (#NAME?, #DIV/0!, #CYCLE!, ...).</summary>
    public static readonly Color ErrorText = GridStyle.Default.ErrorText;

    /// <summary>A formula cell whose query has not been run yet (#SQL?): nothing is wrong, so it isn't red.</summary>
    public static readonly Color WaitingText = GridStyle.Default.WaitingText;

    /// <summary>A cell that does not follow its column's formula.</summary>
    public static readonly Color ExceptionBack = GridStyle.Default.OverrideBack;

    public static readonly Color ExceptionMark = GridStyle.Default.OverrideMark;

    /// <summary>A cell with the text that Find is looking for.</summary>
    public static readonly Color FoundBack = GridStyle.Default.FoundBack;

    /// <summary>The header and cells of the reserved Name column.</summary>
    public static readonly Color NameHeaderBack = GridStyle.Default.TitleHeaderBack;

    public static readonly Color NameBack = GridStyle.Default.TitleBack;

    /// <summary>A link to a row of another table, and the background of one that leads nowhere.</summary>
    public static readonly Color LinkText = GridStyle.Default.LinkText;

    public static readonly Color ChipBack = GridStyle.Default.ChipBack;

    public static readonly Color BrokenLinkBack = GridStyle.Default.BrokenLinkBack;

    /// <summary>The validation banner, and the row numbers of rows that break a validation.</summary>
    public static readonly Color ValidationBack = GridStyle.Default.FlagBack;

    /// <summary>The fixed-pitch font used for cell text and the Text view (the cell editor assumes monospace).</summary>
    public static Font CreateMonoFont() => GridStyle.CreateMonoFont();
}
