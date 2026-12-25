namespace Exceler
{
    // Ctrl+F. In the Grid view it goes through the cells of the table as they show, and says how many there are in the other
    // tables; in the Text view it goes through the text.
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