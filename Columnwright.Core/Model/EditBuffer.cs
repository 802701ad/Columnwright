namespace Columnwright;

/// <summary>
/// The text of a cell while it is being edited, with its caret and selection: what typing, deleting and the arrow keys do
/// to them. It knows nothing of keys, pixels or scrolling, which are the grid's.
/// </summary>
/// <remarks>
/// Lines are separated by '\n'. A place in the text is the number of characters before it, so it runs from 0 to the
/// length. The selection is what lies between the anchor, where it was begun, and the caret.
/// </remarks>
internal sealed class EditBuffer
{
    private int _wantedColumn; // where Up and Down try to go, remembered through shorter lines

    public string Text { get; private set; } = string.Empty;
    public int Caret { get; private set; }
    public int Anchor { get; private set; }
    public int LineCount { get; private set; } = 1;

    public int SelectionStart => Math.Min(Caret, Anchor);
    public int SelectionEnd => Math.Max(Caret, Anchor);
    public bool HasSelection => Caret != Anchor;
    public string SelectedText => Text[SelectionStart..SelectionEnd];

    /// <summary>The line the caret is on, counted from 0.</summary>
    public int CaretLine => TextLines.CountLines(Text[..Caret]) - 1;

    /// <summary>How many characters of its line are before the caret.</summary>
    public int CaretColumn => Caret - LineStart(Caret);

    /// <summary>Text as a cell can hold it: line breaks as '\n', and spaces for tabs, so that every character is as wide.</summary>
    public static string Clean(string text) => TextLines.NormalizeNewlines(text).Replace('\t', ' ');

    /// <summary>Begins with another text, taken as it is, and the caret at its end.</summary>
    public void Start(string text)
    {
        SetText(text);
        MoveTo(text.Length, extend: false);
    }

    // ── moving the caret ────────────────────────────────────────────────

    /// <summary>Moves the caret to a place, or the nearest there is. With <paramref name="extend"/>, the anchor stays.</summary>
    public void MoveTo(int index, bool extend)
    {
        Caret = Math.Clamp(index, 0, Text.Length);
        if (!extend) Anchor = Caret;
        _wantedColumn = CaretColumn;
    }

    /// <summary>A character or a word to the left. A selection that isn't extended is left at its beginning instead.</summary>
    public void MoveLeft(bool byWord, bool extend) =>
        MoveTo(!extend && HasSelection ? SelectionStart : byWord ? WordLeft(Caret) : Caret - 1, extend);

    /// <summary>A character or a word to the right. A selection that isn't extended is left at its end instead.</summary>
    public void MoveRight(bool byWord, bool extend) =>
        MoveTo(!extend && HasSelection ? SelectionEnd : byWord ? WordRight(Caret) : Caret + 1, extend);

    public void MoveToLineStart(bool extend) => MoveTo(LineStart(Caret), extend);
    public void MoveToLineEnd(bool extend) => MoveTo(LineEnd(Caret), extend);

    /// <summary>Moves the caret a number of lines down (or up, if negative). False, doing nothing, if there is no such line.</summary>
    public bool MoveLines(int lines, bool extend)
    {
        int target = CaretLine + lines;
        if (target < 0 || target >= LineCount) return false;

        int wanted = _wantedColumn;
        MoveTo(IndexAt(target, wanted), extend);
        _wantedColumn = wanted;
        return true;
    }

    public void SelectAll()
    {
        Anchor = 0;
        MoveTo(Text.Length, extend: true);
    }

    /// <summary>Selects the word, number or run of symbols at a place. False if there is no text.</summary>
    public bool SelectWord(int index)
    {
        if (Text.Length == 0) return false;
        int start = Math.Clamp(index, 0, Text.Length - 1), end = start + 1;
        var kind = KindOf(Text[start]);
        while (start > 0 && KindOf(Text[start - 1]) == kind) start--;
        while (end < Text.Length && KindOf(Text[end]) == kind) end++;
        Anchor = start;
        MoveTo(end, extend: true);
        return true;
    }

    // ── changing the text ───────────────────────────────────────────────

    /// <summary>Puts text, once <see cref="Clean"/>, in place of what is between two places, and the caret after it.</summary>
    public void Replace(int start, int end, string text)
    {
        text = Clean(text);
        SetText(Text[..start] + text + Text[end..]);
        MoveTo(start + text.Length, extend: false);
    }

    /// <summary>Types or pastes text: at the caret, or in place of the selection.</summary>
    public void Insert(string text) => Replace(SelectionStart, SelectionEnd, text);

    /// <summary>Takes out the selection, or the character or word before the caret. False if there is nothing to take out.</summary>
    public bool DeleteBack(bool byWord)
    {
        if (HasSelection) Insert(string.Empty);
        else if (Caret > 0) Replace(byWord ? WordLeft(Caret) : Caret - 1, Caret, string.Empty);
        else return false;
        return true;
    }

    /// <summary>Takes out the selection, or the character or word after the caret. False if there is nothing to take out.</summary>
    public bool DeleteForward(bool byWord)
    {
        if (HasSelection) Insert(string.Empty);
        else if (Caret < Text.Length) Replace(Caret, byWord ? WordRight(Caret) : Caret + 1, string.Empty);
        else return false;
        return true;
    }

    private void SetText(string text)
    {
        Text = text;
        LineCount = TextLines.CountLines(text);
    }

    // ── lines and words ─────────────────────────────────────────────────

    /// <summary>The place at a line and column, both counted from 0, or the nearest there is.</summary>
    public int IndexAt(int line, int column)
    {
        int start = 0;
        for (int i = Math.Min(line, LineCount - 1); i > 0; i--) start = Text.IndexOf('\n', start) + 1;
        return start + Math.Clamp(column, 0, LineEnd(start) - start);
    }

    private int LineStart(int index) => index == 0 ? 0 : Text.LastIndexOf('\n', index - 1) + 1;

    private int LineEnd(int index)
    {
        int end = Text.IndexOf('\n', index);
        return end < 0 ? Text.Length : end;
    }

    // Moving by words goes over spaces first, then over characters of one kind.
    private enum Kind { Space, Word, Symbol }

    private static Kind KindOf(char c) =>
        char.IsWhiteSpace(c) ? Kind.Space : char.IsLetterOrDigit(c) || c == '_' ? Kind.Word : Kind.Symbol;

    private int WordLeft(int index)
    {
        while (index > 0 && KindOf(Text[index - 1]) == Kind.Space) index--;
        if (index == 0) return 0;
        var kind = KindOf(Text[index - 1]);
        while (index > 0 && KindOf(Text[index - 1]) == kind) index--;
        return index;
    }

    private int WordRight(int index)
    {
        while (index < Text.Length && KindOf(Text[index]) == Kind.Space) index++;
        if (index == Text.Length) return index;
        var kind = KindOf(Text[index]);
        while (index < Text.Length && KindOf(Text[index]) == kind) index++;
        return index;
    }
}
