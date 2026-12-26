namespace Columnwright;

/// <param name="Declined">The kinds of validation suggested for the column that the user said no to.</param>
/// <param name="Width">
/// The width chosen for the column, in characters, which is saved with it; null if it goes by what the column holds
/// (see <see cref="GridModel.GetColumnWidth"/>).
/// </param>
public sealed record GridColumn(string Header, ColumnFormat? Format = null,
    string? Formula = null, string? Default = null, string? Declined = null, int? Width = null)
{
    public const int MaxWidth = 255;
}
