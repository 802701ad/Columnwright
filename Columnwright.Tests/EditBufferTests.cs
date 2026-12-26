namespace Columnwright;

/// <summary>What typing, deleting and moving the caret do to the text of a cell being edited.</summary>
internal static class EditBufferTests
{
    // Texts are written with '|' for the caret and '^' for the other end of the selection, and '/' for a line break.
    private static EditBuffer From(string marked)
    {
        marked = marked.Replace('/', '\n');
        var edit = new EditBuffer();
        edit.Start(marked.Replace("|", "").Replace("^", ""));
        int caret = marked.Replace("^", "").IndexOf('|'), anchor = marked.Replace("|", "").IndexOf('^');
        edit.MoveTo(anchor < 0 ? caret : anchor, extend: false);
        edit.MoveTo(caret, extend: true);
        return edit;
    }

    private static string Show(EditBuffer edit)
    {
        string text = edit.Text.Insert(edit.Caret, "|");
        if (edit.HasSelection) text = text.Insert(edit.Anchor + (edit.Anchor > edit.Caret ? 1 : 0), "^");
        return text.Replace('\n', '/');
    }

    public static void Run(Action<string, object?, object?> check)
    {
        void Does(string name, string before, Action<EditBuffer> action, string after)
        {
            var edit = From(before);
            action(edit);
            check($"edit: {name}", Show(edit), after);
        }

        var fresh = new EditBuffer();
        fresh.Start("a\nbc");
        check("edit: starts at the end", Show(fresh), "a/bc|");
        check("edit: line and column of the caret", $"{fresh.CaretLine} {fresh.CaretColumn} {fresh.LineCount}", "1 2 2");
        fresh.Start("");
        check("edit: starts empty", $"{Show(fresh)} {fresh.CaretLine} {fresh.LineCount}", "| 0 1");

        // typing
        Does("type at the caret", "ab|c", e => e.Insert("x"), "abx|c");
        Does("type over a selection", "a^bc|d", e => e.Insert("x"), "ax|d");
        Does("type over one made backwards", "a|bc^d", e => e.Insert("x"), "ax|d");
        Does("paste lines and tabs", "a|b", e => e.Insert("1\r\n2\t3\r4"), "a1/2 3/4|b");
        Does("replace a part", "=LAG(Qty|)", e => e.Replace(5, 8, "Price"), "=LAG(Price|)");

        // deleting
        Does("backspace", "ab|c", e => e.DeleteBack(false), "a|c");
        Does("backspace joins lines", "ab/|c", e => e.DeleteBack(false), "ab|c");
        Does("backspace a selection", "a^bc|d", e => e.DeleteBack(true), "a|d");
        Does("backspace a word", "Unit price |", e => e.DeleteBack(true), "Unit |");
        Does("delete", "a|bc", e => e.DeleteForward(false), "a|c");
        Does("delete a word", "a| (b", e => e.DeleteForward(true), "a|b");
        check("edit: nothing before the start", From("|ab").DeleteBack(false), false);
        check("edit: nothing after the end", From("ab|").DeleteForward(true), false);

        // moving
        Does("left", "ab|c", e => e.MoveLeft(false, false), "a|bc");
        Does("left stops at the start", "|abc", e => e.MoveLeft(false, false), "|abc");
        Does("left, extending", "ab|c", e => e.MoveLeft(false, true), "a|b^c");
        Does("left leaves a selection at its start", "a^bc|d", e => e.MoveLeft(false, false), "a|bcd");
        Does("right leaves a selection at its end", "a|bc^d", e => e.MoveRight(false, false), "abc|d");
        Does("a word left", "=SUM(Unit_price|)", e => e.MoveLeft(true, false), "=SUM(|Unit_price)");
        Does("a word left over spaces", "one two  |", e => e.MoveLeft(true, false), "one |two  ");
        Does("a word right", "|one  two", e => e.MoveRight(true, false), "one|  two");
        Does("symbols go together", "a|>=b", e => e.MoveRight(true, false), "a>=|b");
        Does("line start", "ab/cd|e/f", e => e.MoveToLineStart(false), "ab/|cde/f");
        Does("line end, extending", "ab/c|de/f", e => e.MoveToLineEnd(true), "ab/c^de|/f");

        // up and down
        Does("down", "a|b/cd", e => e.MoveLines(1, false), "ab/c|d");
        Does("down to a shorter line", "abc|/d/efg", e => e.MoveLines(1, false), "abc/d|/efg");
        Does("down remembers the column", "abc|/d/efg", e => { e.MoveLines(1, false); e.MoveLines(1, false); }, "abc/d/efg|");
        Does("moving sideways forgets it", "abc|/d/efg", e => { e.MoveLines(1, false); e.MoveLeft(false, false); e.MoveLines(1, false); },
            "abc/d/|efg");
        Does("up, extending", "ab/c|d", e => e.MoveLines(-1, true), "a|b/c^d");
        check("edit: no line above", From("a|b/c").MoveLines(-1, false), false);
        check("edit: no line below", From("ab/|c").MoveLines(1, false), false);

        // selecting
        Does("select all", "a/b|c", e => e.SelectAll(), "^a/bc|");
        Does("select a word", "|=Qty*2", e => e.SelectWord(2), "=^Qty|*2");
        Does("select the last word from past the end", "|a bc", e => e.SelectWord(99), "a ^bc|");
        check("edit: no word to select", From("|").SelectWord(0), false);
        check("edit: selected text", From("a^b/c|d").SelectedText, "b\nc");

        // places
        var lines = From("|ab/c//def");
        check("edit: places", string.Join(" ", new[] { (0, 1), (1, 0), (1, 9), (2, 5), (3, 2), (9, 1), (-2, 1), (0, -4) }
            .Select(p => lines.IndexAt(p.Item1, p.Item2))), "1 3 4 5 8 7 1 0");
    }
}
