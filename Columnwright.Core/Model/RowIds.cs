using System.Security.Cryptography;

namespace Columnwright;

/// <summary>
/// The "ID" column every table is given when it is saved, when text is applied to it in the Text view, or when something
/// links to it. Its values are random (version 4) GUIDs drawn from the cryptographic random number generator, so they are
/// neither sequential nor guessable.
/// </summary>
public static class RowIds
{
    public const string ColumnName = "ID";
    private const int ColumnWidth = 280; // room for the 36 characters of a GUID

    public static bool IsIdColumn(string header) => string.Equals(header, ColumnName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Adds the ID column (at the end) if the table has none, and gives every row with a blank ID a new one. An existing
    /// column of that name, in any capitalisation, is used as it is: values already in it are never replaced.
    /// </summary>
    /// <returns>True if the table was changed.</returns>
    public static bool Ensure(GridModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        int column = 0;
        while (column < model.ColumnCount && !IsIdColumn(model.Columns[column].Header))
            column++;

        bool added = column == model.ColumnCount;
        model.BeginUpdate();
        if (added)
            model.AddColumn(ColumnName, ColumnWidth);
        // A starting formula on the ID column builds the ID from the row's data, once. Unused rows are then left
        // without one, so that they get theirs when they have something to build it from.
        string? formula = model.Columns[column].Default;
        bool filled = model.FillBlankCells(column, row =>
        {
            if (formula == null) return NewId();
            if (model.IsBlankRow(row)) return null;
            string id = model.EvaluateDefault(row, column, formula);
            return id.Length == 0 || id == formula ? NewId() : id; // it gave nothing, or an error
        });
        model.EndUpdate();
        return added || filled;
    }

    public static string NewId()
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x40); // version 4
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // RFC 4122 variant
        return new Guid(bytes, bigEndian: true).ToString("D");
    }
}
