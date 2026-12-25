namespace Exceler
{
    // Ctrl+F. In the Grid view it goes through the cells of the table as they show, and says how many there are in the other
    // tables; in the Text view it goes through the text. Ctrl+H replaces: in cells only what was typed there, in the Text view
    // anything, since formulas are text there.
    public partial class MainForm
    {
        private readonly FindBar _findBar = new() { Dock = DockStyle.Bottom };

        // What each table was found to hold, until it or what is looked for changes.
        private readonly Dictionary<GridModel, ((int, int, int) Stamp, List<long> Found)> _foundIn = new();
        private string _foundWhat = string.Empty;

        // Where the search began: each letter typed looks from there again, so that a word is not run past while it is typed.
        private long? _findFrom;

        private void InitializeFind()
        {
            _findBar.Typed += () =>
            {
                long from = _findFrom ?? FindPlace();
                Find(from, forward: true, orHere: true);
                _findFrom = from;
            };
            _findBar.Entered += () => _findFrom = null;
            _findBar.StepRequested += FindNext;
            _findBar.ElsewhereRequested += FindInNextTable;
            _findBar.CloseRequested += CloseFind;
            _findBar.ReplaceRequested += Replace;
        }

        private void OpenReplace()
        {
            if (!_hasOpenDocument || CurrentModel == null) return;
            if (!IsTextViewActive) _grid.CommitEdit();
            _findBar.OpenToReplace();
            RefreshFind();
        }

        private void Replace(bool all)
        {
            if (!_hasOpenDocument || CurrentModel == null) return;
            if (_findBar.Wanted.Length == 0) OpenFind();
            else if (IsTextViewActive) ReplaceInText(all);
            else ReplaceInCells(all);
        }

        private void ReplaceInCells(bool all)
        {
            _grid.CommitEdit();
            string what = _findBar.Wanted, with = _findBar.With;
            var model = _grid.Model;
            if (all) _grid.SettleRow(); // before the places are listed, which it could change
            var found = FindIn(model);
            if (all)
            {
                int count = _grid.ReplaceIn(found, what, with);
                UpdateStatus();
                if (count > 0) _grid.Focus(); // where Ctrl+Z undoes it
                string kept = Kept(model, what);
                _hint.Text = count > 0 ? $"Replaced in {count:N0} {(count == 1 ? "cell" : "cells")}. {kept}Ctrl+Z undoes it."
                    : found.Count > 0 ? $"Nothing to replace. {kept}" : "Nothing to replace.";
                return;
            }

            // The one that is current; or else the next one is gone to first, so that it is seen before it is changed.
            long place = FindPlace();
            if (model.RowCount > 0 && Finder.Replaced(model, _grid.CurrentRow, _grid.CurrentColumn, what, with) is { } text)
                _grid.SetCurrentCell(text);
            var left = FindIn(model).Where(p => Finder.CellAt(model, p) is var c && Finder.Replaced(model, c.Row, c.Column, what, with) != null).ToList();
            int next = Finder.Step(left, place, forward: true);
            if (next >= 0)
            {
                var (row, column) = Finder.CellAt(model, left[next]);
                _grid.SelectCell(row, column);
            }
            RefreshFind();
            if (next < 0) _hint.Text = $"Nothing more to replace. {Kept(model, what)}";
        }

        /// <summary>
        /// Says which cells still show the text after replacing, because it was not typed there. Results of formulas have
        /// followed the change by then, so most of those are no longer among them.
        /// </summary>
        private string Kept(GridModel model, string what)
        {
            var from = FindIn(model).Select(p => Finder.CellAt(model, p)).Select(c => Finder.ComesFrom(model, c.Row, c.Column, what))
                .OfType<string>().ToList();
            if (from.Count == 0) return string.Empty;
            var kinds = from.Distinct().ToList();
            string list = kinds.Count == 1 ? kinds[0] : string.Join(", ", kinds.SkipLast(1)) + " and " + kinds[^1];
            return $"{from.Count:N0} shown by {list} {(from.Count == 1 ? "stays" : "stay")}. ";
        }

        private void ReplaceInText(bool all)
        {
            string what = _findBar.Wanted, with = _findBar.With, text = _textEditor.Text;
            // Paste, unlike setting the text, is something that Ctrl+Z takes back.
            if (!all)
            {
                if (string.Equals(_textEditor.SelectedText, what, StringComparison.OrdinalIgnoreCase)) _textEditor.Paste(with);
                Find(_textEditor.SelectionStart, forward: true, orHere: true);
                return;
            }

            var found = Finder.InText(text, what);
            if (found.Count > 0)
            {
                int caret = _textEditor.SelectionStart + found.Count(p => p < _textEditor.SelectionStart) * (with.Length - what.Length);
                _textEditor.SelectAll();
                _textEditor.Paste(text.Replace(what, with, StringComparison.OrdinalIgnoreCase));
                _textEditor.Select(Math.Clamp(caret, 0, _textEditor.TextLength), 0);
                _textEditor.ScrollToCaret();
                _textEditor.Focus();
            }
            RefreshFind();
            _hint.Text = found.Count > 0 ? $"Replaced {found.Count:N0}. Ctrl+Z undoes it." : "Nothing to replace.";
        }

        private void OpenFind()
        {
            if (!_hasOpenDocument || CurrentModel == null) return;
            if (!IsTextViewActive) _grid.CommitEdit();
            else if (!_findBar.ContainsFocus && _textEditor.SelectionLength > 0 && !_textEditor.SelectedText.Contains('\n'))
                _findBar.Wanted = _textEditor.SelectedText;
            _findBar.Open();
            RefreshFind();
        }

        private void CloseFind()
        {
            _findBar.Visible = false;
            _findBar.Replacing = false;
            _grid.Highlighted = string.Empty;
            _foundIn.Clear();
            FocusActiveView();
        }

        /// <summary>Goes to the next one, or the one before; asks what to find if nothing was looked for yet.</summary>
        private void FindNext(bool forward)
        {
            if (!_hasOpenDocument || CurrentModel == null) return;
            if (_findBar.Wanted.Length == 0)
            {
                OpenFind();
                return;
            }
            _findBar.Visible = true;
            if (!IsTextViewActive) _grid.CommitEdit();
            // In text, the one right after the caret is the next one, unless it is selected already.
            Find(FindPlace(), forward, orHere: IsTextViewActive && forward && _textEditor.SelectionLength == 0);
        }

        /// <summary>Where the current cell or the caret is, in the order things are found in.</summary>
        private long FindPlace() => IsTextViewActive
            ? _textEditor.SelectionStart
            : Finder.Place(_grid.Model, Math.Max(0, _grid.Model.View.ViewRow(_grid.CurrentRow)), _grid.CurrentColumn);

        private void Find(long from, bool forward, bool orHere)
        {
            _findFrom = null;
            string what = _findBar.Wanted;
            var found = IsTextViewActive ? Finder.InText(_textEditor.Text, what) : FindIn(_grid.Model);
            int at = Finder.Step(found, from, forward, orHere);
            if (at >= 0 && IsTextViewActive)
            {
                _textEditor.Select((int)found[at], what.Length);
                _textEditor.ScrollToCaret();
            }
            else if (at >= 0)
            {
                var (row, column) = Finder.CellAt(_grid.Model, found[at]);
                _grid.SelectCell(row, column);
            }
            RefreshFind();
        }

        private List<long> FindIn(GridModel model)
        {
            if (_foundWhat != _findBar.Wanted) _foundIn.Clear();
            _foundWhat = _findBar.Wanted;
            if (_foundIn.TryGetValue(model, out var known) && known.Stamp == model.ShownStamp) return known.Found;

            var found = Finder.InTable(model, _foundWhat);
            _foundIn[model] = (model.ShownStamp, found); // taken after, since searching may calculate
            return found;
        }

        /// <summary>Goes to the first one in the next table, by the tabs, that has any.</summary>
        private void FindInNextTable()
        {
            int count = _tableTabs.TabCount, here = _tableTabs.SelectedIndex;
            for (int i = 1; i < count; i++)
            {
                int index = (here + i) % count;
                if (_tableTabs.Tabs[index].Tag is not GridModel model || FindIn(model).Count == 0) continue;
                _tableTabs.SelectedIndex = index;
                if (_tableTabs.SelectedIndex == index) Find(0, forward: true, orHere: true);
                return;
            }
        }

        /// <summary>Brings the counts and the marked cells up to date. Costs nothing while the bar is closed or nothing changed.</summary>
        private void RefreshFind()
        {
            if (!_findBar.Visible) return;
            if (!_hasOpenDocument || CurrentModel == null)
            {
                CloseFind();
                return;
            }

            string what = _findBar.Wanted;
            _grid.Highlighted = what;
            if (what.Length == 0)
            {
                _findBar.Tell(string.Empty, string.Empty);
                return;
            }

            if (_foundIn.Count > _tableTabs.TabCount) _foundIn.Clear(); // undo puts other tables in place of these
            bool inText = IsTextViewActive;
            var found = inText ? Finder.InText(_textEditor.Text, what) : FindIn(_grid.Model);
            int at = found.BinarySearch(FindPlace());
            string count = found.Count > 0 ? at >= 0 ? $"{at + 1:N0} of {found.Count:N0}" : $"{found.Count:N0} found"
                : inText ? "Not found"
                : _grid.Model.View.IsFiltered ? "Not in the rows shown"
                : "Not in this table";
            int elsewhere = inText ? 0 : CollectTables().Where(t => t.Model != _grid.Model).Sum(t => FindIn(t.Model).Count);
            _findBar.Tell(count, elsewhere > 0 ? $"{elsewhere:N0} in other tables" : string.Empty);
        }
    }
}