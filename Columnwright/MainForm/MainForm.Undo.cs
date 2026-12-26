namespace Columnwright
{
    // Undo and redo. To the user there is one list of changes, and Ctrl+Z takes back the latest. Here it is in two parts:
    // the grid takes back edits of cells and rows one by one, and a change to columns, tables or formulas is taken back by
    // returning to a copy of the workbook made just before it, which the document keeps (see Document.cs). Each copy has
    // with it the cell edits that came before, so the grid's steps are always the ones since the last such change.
    //
    // Everything that changes the workbook other than through the grid has to go through RunReversibly, or Ctrl+Z would
    // pass over it and lose it.
    public partial class MainForm
    {
        /// <summary>How the workbook was being looked at, to go back to along with it.</summary>
        private sealed record ViewState(int Selected, int Row, int Column, EditHistory.Kept Edits);

        private void InitializeUndo()
        {
            _grid.RunReversibly = (label, change) => RunReversibly(label, change);
            _grid.Recorded += () => _document.ForgetRedo();
            _grid.NothingToUndo += (_, _) => GoBack();
            _grid.NothingToRedo += (_, _) => GoForward();
            _grid.HistoryLost += () =>
            {
                if (!_document.IsChanging) _document.ForgetHistory();
            };
            _grid.ShowTable = table =>
            {
                int index = _tableTabs.Tabs.ToList().FindIndex(tab => ReferenceEquals(tab.Tag, table));
                if (index < 0) return false;
                _tableTabs.SelectedIndex = index;
                return true;
            };
        }

        private bool CanUndo() => _document.IsOpen &&
            (IsTextViewActive ? _textEditor.CanUndo : !_grid.IsEditing && (_grid.CanUndo || _document.CanUndo));

        private bool CanRedo() => _document.IsOpen && !IsTextViewActive && !_grid.IsEditing && (_grid.CanRedo || _document.CanRedo);

        /// <summary>Makes a change that Ctrl+Z takes back in one go.</summary>
        /// <param name="label">What the change is called when it is undone.</param>
        private void RunReversibly(string label, Action change, bool refreshText = true)
        {
            if (_document.IsChanging) // part of a larger one
            {
                change();
                return;
            }

            FinishEdits();
            try
            {
                _document.Change(label, change, TakeView);
            }
            finally
            {
                _grid.ClearUndo();
            }
            if (refreshText && IsTextViewActive) RefreshTextViewFromModel();
            UpdateFileUiState();
            UpdateStatus();
        }

        /// <summary>Keeps a copy of the workbook, which is about to change.</summary>
        private void Remember(string label)
        {
            FinishEdits();
            _document.Remember(label, TakeView);
        }

        private void FinishEdits()
        {
            _grid.CommitEdit();
            _grid.SettleRow();
            _grid.ForgetRedo();
        }

        /// <summary>Takes over the grid's cell edits, now about the tables that <paramref name="copyOf"/> gives.</summary>
        private object TakeView(Func<GridModel, GridModel> copyOf)
        {
            foreach (var table in _document.Tables)
                if (_askedOrder.TryGetValue(table.Model, out var asked)) _askedOrder.AddOrUpdate(copyOf(table.Model), asked);
            return new ViewState(_tableTabs.SelectedIndex, _grid.CurrentRow, _grid.CurrentColumn, _grid.TakeHistory(copyOf));
        }

        private void GoBack()
        {
            if (IsTextViewActive || _document.Undo(() => TakeView(table => table)) is not { } to) return;
            Return((ViewState)to.View);
            _hint.Text = $"Undid: {to.Label}.";
        }

        private void GoForward()
        {
            if (IsTextViewActive || _document.Redo(() => TakeView(table => table)) is not { } to) return;
            Return((ViewState)to.View);
            _hint.Text = $"Redid: {to.Label}.";
        }

        private void Return(ViewState to)
        {
            ShowTables(to.Selected);
            _grid.PutHistory(to.Edits);
            if (_grid.Model.RowCount > 0) _grid.SelectCell(to.Row, to.Column);
            else _grid.SelectColumn(to.Column);
            FocusActiveView();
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
