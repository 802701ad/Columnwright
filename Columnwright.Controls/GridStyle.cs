namespace Columnwright;

/// <summary>The colours of the grid and the tab bar. Make one with other values to change them.</summary>
public sealed class GridStyle
{
    public static GridStyle Default { get; } = new();

    public const string MonoFontFamily = "Consolas";
    public const float MonoFontSize = 10.5f;

    /// <summary>The fixed-pitch font the grid starts with; its cell editor assumes a fixed pitch.</summary>
    public static Font CreateMonoFont() => new(MonoFontFamily, MonoFontSize);

    /// <summary>Grid lines and bar borders.</summary>
    public Color Border { get; init; } = Color.FromArgb(218, 220, 224);

    /// <summary>Background of header strips and the sheet tab bar.</summary>
    public Color ChromeBack { get; init; } = Color.FromArgb(243, 244, 246);

    /// <summary>A header of the current cell or selection.</summary>
    public Color ActiveHeaderBack { get; init; } = Color.FromArgb(214, 228, 247);

    public Color Accent { get; init; } = Color.FromArgb(0, 120, 212);

    /// <summary>Selected text, in a cell being edited.</summary>
    public Color Selection { get; init; } = Color.FromArgb(173, 214, 255);

    /// <summary>Secondary text: headers and inactive tabs.</summary>
    public Color MutedText { get; init; } = Color.FromArgb(60, 64, 67);

    /// <summary>Primary text.</summary>
    public Color Text { get; init; } = Color.FromArgb(32, 33, 36);

    public Color FormulaText { get; init; } = Color.FromArgb(0, 90, 158);
    public Color ErrorText { get; init; } = Color.FromArgb(192, 0, 0);
    public Color WaitingText { get; init; } = Color.FromArgb(112, 117, 122);
    public Color LinkText { get; init; } = Color.FromArgb(0, 118, 110);
    public Color ChipBack { get; init; } = Color.FromArgb(218, 241, 238);
    public Color BrokenLinkBack { get; init; } = Color.FromArgb(253, 226, 226);

    /// <summary>Row numbers while sorted or filtered, as spreadsheets do.</summary>
    public Color ViewRowNumber { get; init; } = Color.FromArgb(0, 90, 190);

    /// <summary>A cell that differs from what its column would have there.</summary>
    public Color OverrideBack { get; init; } = Color.FromArgb(255, 241, 204);
    public Color OverrideMark { get; init; } = Color.FromArgb(214, 124, 0);

    /// <summary>A cell with the text that is being searched for.</summary>
    public Color FoundBack { get; init; } = Color.FromArgb(255, 235, 100);

    /// <summary>The header and cells of the column that says what each row is.</summary>
    public Color TitleHeaderBack { get; init; } = Color.FromArgb(94, 53, 177);
    public Color TitleBack { get; init; } = Color.FromArgb(243, 238, 252);

    /// <summary>The row numbers of rows marked as wrong.</summary>
    public Color FlagBack { get; init; } = Color.FromArgb(196, 0, 0);
}
