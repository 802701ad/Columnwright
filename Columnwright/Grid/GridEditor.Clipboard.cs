using System.Runtime.InteropServices;

namespace Columnwright;

// Copying and pasting, one cell or a block.
public sealed partial class GridEditor
{
    /// <summary>
    /// Pastes a block of cells, its first cell on the first one selected, adding the rows it needs. A block that is wider
    /// than the table adds columns too.
    /// </summary>
    internal void PasteBlock(IReadOnlyList<string[]> block)
    {
        CommitEdit();
        if (_model.ColumnCount == 0 || block.Count == 0) return;
        if (!_hasBlock) SettleRow(); // the rows of a block stay as they are seen until it has been pasted into
        block = FitSelection(block);

        int row = _model.RowCount == 0 ? 0 : RowShownAt(Selected.Top), col = Selected.Left;
        int width = block.Max(r => r.Length);
        bool arranged = false;
        // Sorted or filtered, the block goes into the rows as they are shown, and any more at the end of the table.
        int[]? targets = null;
        if (_model.View.IsActive)
        {
            int top = PositionOf(row), shown = _model.View.Count;
            targets = Enumerable.Range(0, block.Count)
                .Select(i => top + i < shown ? RowShownAt(top + i) : _model.RowCount + top + i - shown)
                .ToArray();
        }
        int extra = col + width - _model.ColumnCount;
        PasteResult? result = null;
        if (extra > 0 && RunReversibly != null)
        {
            var model = _model;
            RunReversibly("Paste", () =>
            {
                model.BeginUpdate();
                for (int i = 1; i <= extra; i++)
                    model.AddColumn(model.UnusedName($"Column{model.ColumnCount + 1}"));
                result = model.PasteBlock(row, col, block, targets: targets);
                arranged = model.ArrangeRows();
                model.EndUpdate();
            });
        }
        else
        {
            extra = 0;
            result = _model.PasteBlock(row, col, block, targets: targets);
            if (result.Changes.Count > 0 || result.RowsAdded > 0)
            {
                Record(new Step(row, col, Array.Empty<CellEdit>(), null,
                    Pasted: result.Changes.ToArray(), Appended: result.RowsAdded, Area: PastedArea()));
                arranged = ArrangeRows(withLastStep: true);
                row = _curRow; // where the first row pasted went
            }
            RowsChanged?.Invoke(this, EventArgs.Empty);
        }
        SelectCell(row, col);
        if (!arranged) SelectArea(new Step(row, col, Array.Empty<CellEdit>(), null, Area: PastedArea()));
        CurrentCellChanged?.Invoke(this, EventArgs.Empty);
        if (result != null) Report(result, extra, arranged); // last, so that nothing overwrites it

        (int, int, int)? PastedArea() => (targets?[^1] ?? row + block.Count - 1, Math.Min(col + width, _model.ColumnCount) - 1, block.Count);
    }

    private void Report(PasteResult result, int columnsAdded, bool arranged)
    {
        string message = $"Pasted {result.Changes.Count:N0} cells";
        if (result.RowsAdded > 0) message += $", adding {result.RowsAdded:N0} rows";
        if (columnsAdded > 0) message += $" and {columnsAdded:N0} columns";
        if (arranged) message += $". The rows went to their places by {_model.RowOrder!.Describe()}";
        if (result.Skipped > 0) message += $". {result.Skipped:N0} were not pasted into ID or linked-row columns";
        Notice?.Invoke(message + ". Ctrl+Z undoes it.");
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
        else ApplyEdit(_curRow, _curCol, EditBuffer.Clean(text));
    }

    private static string GetClipboard()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText().TrimEnd('\r', '\n') : string.Empty; }
        catch (ExternalException) { return string.Empty; }
    }
}
