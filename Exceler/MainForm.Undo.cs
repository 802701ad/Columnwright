namespace Exceler
{
    // Undo and redo. To the user there is one list of changes, and Ctrl+Z takes back the latest. Here it is in two parts:
    // the grid takes back edits of cells and rows one by one, and a change to columns, tables or formulas is taken back by
    // returning to a copy of the workbook made just before it. Each copy has with it the cell edits that came before, so
    // the grid's steps are always the ones since the last such change.
    //
    // Everything that changes the workbook other than through the grid has to go through RunReversibly, or Ctrl+Z would
    // pass over it and lose it.
    public partial class MainForm
    {
        private sealed record Snapshot(string Label, IReadOnlyList<TableEntry> Tables, int Selected, int Row, int Column,
            GridEditor.History Edits)
        {
            /// <summary>True if the workbook as it was here is not what the file holds.</summary>
            public bool Dirty { get; set; }
        }

        private readonly ChangeHistory<Snapshot> _changes = new();
        private bool _changing;

        private void InitializeUndo()
        {
            _grid.RunReversibly = (label, change) => RunReversibly(label, change);
            _grid.Recorded += _changes.ForgetRedo;
            _grid.NothingToUndo += (_, _) => GoBack();
            _grid.NothingToRedo += (_, _) => GoForward();
            _grid.HistoryLost += () =>
            {
                if (!_changing) _changes.Clear();
            };
            _grid.ShowTable = table =>
            {
                int index = _tableTabs.Tabs.ToList().FindIndex(tab => ReferenceEquals(tab.Tag, table));
                if (index < 0) return false;
                _tableTabs.SelectedIndex = index;
                return true;
            };
        }

        private bool CanUndo() => _hasOpenDocument &&
            (IsTextViewActive ? _textEditor.CanUndo : !_grid.IsEditing && (_grid.CanUndo || _changes.CanUndo));

        private bool CanRedo() => _hasOpenDocument && !IsTextViewActive && !_grid.IsEditing && (_grid.CanRedo || _changes.CanRedo);

        /// <summary>Makes a change that Ctrl+Z takes back in one go.</summary>
        /// <param name="label">What the change is called when it is undone.</param>
        private void RunReversibly(string label, Action change, bool refreshText = true)
        {
            if (_changing) // part of a larger one
            {
                change();
                return;
            }

            Remember(label);
            _changing = true;
            try
            {
                change();
                RefreshLibrary();
            }
            finally
            {
                _changing = false;
                _grid.ClearUndo();
                MarkDirty();
            }
            if (refreshText && IsTextViewActive) RefreshTextViewFromModel();
            UpdateFileUiState();
            UpdateStatus();
        }

        /// <summary>Keeps a copy of the workbook, which is about to change.</summary>
        private void Remember(string label)
        {
            _grid.CommitEdit();
            _grid.SettleRow();
            _grid.ForgetRedo();

            var copies = new Dictionary<GridModel, GridModel>();
            var tables = CollectTables().Select(t =>
            {
                var copy = t.Model.Clone();
                copy.View.CopyFrom(t.Model.View);
                if (_askedOrder.TryGetValue(t.Model, out var asked)) _askedOrder.Add(copy, asked);
                copies.Add(t.Model, copy);
                return new TableEntry(t.Name, copy);
            }).ToList();
            _changes.Add(new Snapshot(label, tables, _tableTabs.SelectedIndex, _grid.CurrentRow, _grid.CurrentColumn,
                _grid.TakeHistory(table => copies.GetValueOrDefault(table, table))) { Dirty = _isDirty });
        }

        /// <summary>The workbook as it is. No copy is needed, since other tables are about to take its place.</summary>
        private Snapshot Current(string label) =>
            new(label, CollectTables(), _tableTabs.SelectedIndex, _grid.CurrentRow, _grid.CurrentColumn, _grid.TakeHistory())
                { Dirty = _isDirty };

        private void GoBack()
        {
            if (IsTextViewActive) return;
            if (_changes.Undo(before => Current(before.Label)) is not { } to) return;
            Return(to);
            _hint.Text = $"Undid: {to.Label}.";
        }

        private void GoForward()
        {
            if (IsTextViewActive) return;
            if (_changes.Redo(after => Current(after.Label)) is not { } to) return;
            Return(to);
            _hint.Text = $"Redid: {to.Label}.";
        }

        private void Return(Snapshot to)
        {
            ShowTables(to.Tables, to.Selected);
            to.Edits.PutInto(_grid);
            if (_grid.Model.RowCount > 0) _grid.SelectCell(to.Row, to.Column);
            else _grid.SelectColumn(to.Column);
            _isDirty = to.Dirty;
            UpdateFileUiState();
            FocusActiveView();
        }

        private void ForgetChanges()
        {
            _changes.Clear();
            _grid.ClearUndo();
        }

        /// <summary>True while the focus is in a text box, which has an undo of its own.</summary>
        private bool IsTypingInBox()
        {
            Control? control = ActiveControl;
            while (control is ContainerControl { ActiveControl: { } inner }) control = inner;
            return control is TextBoxBase;
        }
    }
}
