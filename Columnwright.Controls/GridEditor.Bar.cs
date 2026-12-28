using System.ComponentModel;

namespace Columnwright;

// What the formula bar and the window for a long text need of the grid. The bar shows the same edit as the cell; the only difference is where the caret is
// drawn, and that up and down go by the bar's lines.
public partial class GridEditor
{
    private bool _editingInBar;

    public int CharWidth => _charW;
    public int LineHeight => _lineH;

    /// <summary>True while the caret is in the formula bar rather than in the cell.</summary>
    [Browsable(false)] public bool EditingInBar => _editing && _editingInBar;

    [Browsable(false)] public bool CaretShows => _caretVisible && Focused;

    /// <summary>The part of <see cref="EditText"/> that is selected.</summary>
    [Browsable(false)] public (int From, int To) EditSelection => (_edit.SelectionStart, _edit.SelectionEnd);

    /// <summary>The caret appeared or disappeared.</summary>
    public event Action? CaretBlinked;

    /// <summary>Where the caret goes in the bar, a line up (-1) or down (1).</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<int, int>? StepInBar { get; set; }

    /// <summary>
    /// What is being typed; otherwise what editing the cell would start with. A cell chosen from a list shows what it
    /// shows in the grid.
    /// </summary>
    [Browsable(false)]
    public string TextInBar =>
        _editing ? _edit.Text
        : PicksFromList || _source.ShowsResultOnly(_curCol) ? _source.GetText(_curRow, _curCol)
        : _source.GetEditText(_curRow, _curCol);

    /// <summary>Edits the current cell with the caret in the bar. False if it isn't edited as text.</summary>
    public bool EditInBar()
    {
        Focus();
        BeginEdit(replace: false);
        if (!_editing) return false;
        _arrowsPick = false; // the arrows move the caret that was just placed
        PutCaretInBar(true);
        return true;
    }

    /// <summary>False for a cell that is chosen from a list.</summary>
    [Browsable(false)] public bool EditsAsText => !PicksFromList;

    /// <summary>An edit that was put aside.</summary>
    public sealed record Draft(string Text, int Anchor, int Caret, bool InBar, bool ArrowsPick);

    /// <summary>Puts the edit in progress aside, leaving the cell as it was. Null if there is none.</summary>
    public Draft? SetEditAside()
    {
        if (!_editing) return null;
        var draft = new Draft(_edit.Text, _edit.Anchor, _edit.Caret, _editingInBar, _arrowsPick);
        CancelEdit();
        return draft;
    }

    /// <summary>Goes on with an edit of the current cell that was put aside.</summary>
    public void ResumeEdit(Draft draft)
    {
        BeginEdit(replace: false);
        if (!_editing) return;
        if (_edit.Text != draft.Text) ReplaceRange(0, _edit.Text.Length, draft.Text);
        _arrowsPick = draft.ArrowsPick;
        PutCaretInBar(draft.InBar);
        SetCaret(draft.Anchor, false);
        SetCaret(draft.Caret, true);
    }

    public void PlaceCaret(int index, bool extend) => SetCaret(index, extend);

    /// <summary>Selects the word, number or run of symbols at a place in the text.</summary>
    public void SelectWord(int index)
    {
        if (_edit.SelectWord(index)) AfterCaretMoved();
    }

    private void PutCaretInBar(bool inBar)
    {
        if (_editingInBar == inBar) return;
        _editingInBar = inBar;
        Invalidate();
        CaretBlinked?.Invoke();
    }
}