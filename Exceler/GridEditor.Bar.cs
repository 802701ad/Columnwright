using System.ComponentModel;

namespace Exceler;

// What the formula bar and the window for a long text need of the grid. The bar shows the same edit as the cell; the only difference is where the caret is
// drawn, and that up and down go by the bar's lines.
public sealed partial class GridEditor
{
    private bool _editingInBar;

    internal int CharWidth => _charW;
    internal int LineHeight => _lineH;

    /// <summary>True while the caret is in the formula bar rather than in the cell.</summary>
    [Browsable(false)] internal bool EditingInBar => _editing && _editingInBar;

    [Browsable(false)] internal bool CaretShows => _caretVisible && Focused;

    /// <summary>The part of <see cref="EditText"/> that is selected.</summary>
    [Browsable(false)] internal (int From, int To) EditSelection => (SelStart, SelEnd);

    /// <summary>The caret appeared or disappeared.</summary>
    internal event Action? CaretBlinked;

    /// <summary>Where the caret goes in the bar, a line up (-1) or down (1).</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<int, int>? StepInBar { get; set; }

    /// <summary>
    /// What is being typed; otherwise what editing the cell would start with. A link shows names, as in its cell: what is
    /// stored are IDs, and it is changed by choosing from a list.
    /// </summary>
    [Browsable(false)]
    internal string TextInBar =>
        _editing ? _text
        : PicksLink || _model.IsBacklinks(_curCol) ? _model.GetDisplay(_curRow, _curCol)
        : _model.GetEffectiveSource(_curRow, _curCol);

    /// <summary>Edits the current cell with the caret in the bar. False if it isn't edited as text.</summary>
    internal bool EditInBar()
    {
        Focus();
        BeginEdit(replace: false);
        if (!_editing) return false;
        _arrowsPick = false; // the arrows move the caret that was just placed
        PutCaretInBar(true);
        return true;
    }

    /// <summary>False for a link cell, whose rows are chosen from a list.</summary>
    [Browsable(false)] internal bool EditsAsText => !PicksLink;

    /// <summary>An edit that was put aside.</summary>
    internal sealed record Draft(string Text, int Anchor, int Caret, bool InBar, bool ArrowsPick);

    /// <summary>Puts the edit in progress aside, leaving the cell as it was. Null if there is none.</summary>
    internal Draft? SetEditAside()
    {
        if (!_editing) return null;
        var draft = new Draft(_text, _anchor, _caret, _editingInBar, _arrowsPick);
        CancelEdit();
        return draft;
    }

    /// <summary>Goes on with an edit of the current cell that was put aside.</summary>
    internal void ResumeEdit(Draft draft)
    {
        BeginEdit(replace: false);
        if (!_editing) return;
        if (_text != draft.Text) ReplaceRange(0, _text.Length, draft.Text);
        _arrowsPick = draft.ArrowsPick;
        PutCaretInBar(draft.InBar);
        SetCaret(draft.Anchor, false);
        SetCaret(draft.Caret, true);
    }

    internal void PlaceCaret(int index, bool extend) => SetCaret(index, extend);

    /// <summary>Selects the word, number or run of symbols at a place in the text.</summary>
    internal void SelectWord(int index)
    {
        if (_text.Length == 0) return;
        int at = Math.Clamp(index, 0, _text.Length - 1), kind = CharClass(_text[at]), end = at + 1;
        while (at > 0 && CharClass(_text[at - 1]) == kind) at--;
        while (end < _text.Length && CharClass(_text[end]) == kind) end++;
        _anchor = at;
        SetCaret(end, true);
    }

    private void PutCaretInBar(bool inBar)
    {
        if (_editingInBar == inBar) return;
        _editingInBar = inBar;
        Invalidate();
        CaretBlinked?.Invoke();
    }
}