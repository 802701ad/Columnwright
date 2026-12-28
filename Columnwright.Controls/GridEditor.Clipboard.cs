using System.Runtime.InteropServices;

namespace Columnwright;

// Copying and pasting, one cell or a block.
public partial class GridEditor
{
    /// <summary>
    /// Pastes a block of cells, its first cell on the first one selected. What becomes of rows and columns that don't fit
    /// is up to the source.
    /// </summary>
    public void PasteBlock(IReadOnlyList<string[]> block)
    {
        CommitEdit();
        if (_source.ColumnCount == 0 || block.Count == 0) return;
        if (!_hasBlock) SettleRow(); // the rows of a block stay as they are seen until it has been pasted into
        block = FitSelection(block);

        int row = _source.RowCount == 0 ? 0 : RowShownAt(Selected.Top), col = Selected.Left;
        if (_source.Paste(new GridPaste(row, col, _curRow, _curCol, block)) is not { } pasted) return;

        if (pasted.ReorderedTo != null) ShowArranged(pasted.ReorderedTo);
        if (pasted.RowsChanged) RowsChanged?.Invoke(this, EventArgs.Empty);
        SelectCell(pasted.Row, col);
        SelectArea(pasted.Area);
        OnCurrentCellChanged();
        if (pasted.Notice != null) Notice?.Invoke(pasted.Notice); // last, so that nothing overwrites it
    }
    private static void SetClipboard(string text)
    {
        if (text.Length == 0) return; // Clipboard.SetText throws on empty strings
        PutOnClipboard(text.Replace("\n", "\r\n"));
    }

    private static void PutOnClipboard(string text)
    {
        try { Clipboard.SetText(text); }
        catch (ExternalException) { /* clipboard busy; ignore */ }
    }

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    // What the last Ctrl+C / Ctrl+X copied, a cell or a block, and the clipboard's change counter right afterwards.
    private static string? _copiedSource;
    private static string[][]? _copiedBlock;
    private static uint _copiedSequence;

    /// <summary>
    /// Copies a cell. Other programs receive what the cell shows; pasting into a cell of this grid receives its
    /// source, so a formula copied to another row is still a formula (it refers to columns of its own row).
    /// </summary>
    private static void CopyCell(string display, string source)
    {
        if (source.Length == 0) source = display; // a list of linking rows has no source
        if (source.Length == 0) return; // nothing to copy from an empty cell
        SetClipboard(display.Length > 0 ? display : source);
        KeepCopy(source, null);
    }

    /// <summary>Copies a block in the same way: a table for other programs, the sources for this one.</summary>
    private static void CopyBlock(string display, string[][] sources)
    {
        if (display.Length == 0) return;
        PutOnClipboard(display);
        KeepCopy(null, sources);
    }

    private static void KeepCopy(string? source, string[][]? block)
    {
        (_copiedSource, _copiedBlock) = (source, block);
        _copiedSequence = GetClipboardSequenceNumber();
    }

    /// <summary>Text copied from inside a cell goes back into one cell, however many lines it has.</summary>
    private static void CopyText(string text)
    {
        if (text.Length == 0) return;
        SetClipboard(text);
        KeepCopy(text, null);
    }

    /// <summary>
    /// Ctrl+V. What was copied here goes in as it is. A block of cells (from elsewhere: tabs between cells, a line per row)
    /// is spread over the grid; a single one goes into every selected cell.
    /// </summary>
    private void Paste()
    {
        if (GetClipboardSequenceNumber() == _copiedSequence && (_copiedBlock != null || _copiedSource != null))
        {
            if (_copiedBlock != null) PasteBlock(_copiedBlock);
            else PasteCell(_copiedSource!);
            return;
        }
        string text = GetClipboard();
        if (text.Length == 0) return;

        var block = DelimitedText.Parse(text, '\t');
        if (block.Count > 1 || block[0].Length > 1)
        {
            PasteBlock(block);
            return;
        }
        // A spreadsheet quotes a single cell that holds line breaks; other quotes are part of the text.
        string cell = block[0][0].Contains('\n') ? block[0][0] : text;
        PasteCell(cell);
    }

    private void PasteCell(string text)
    {
        if (_hasBlock) PasteBlock(new[] { new[] { EditBuffer.Clean(text) } });
        else _source.Write(_curRow, _curCol, EditBuffer.Clean(text));
    }

    private static string GetClipboard()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText().TrimEnd('\r', '\n') : string.Empty; }
        catch (ExternalException) { return string.Empty; }
    }
}
