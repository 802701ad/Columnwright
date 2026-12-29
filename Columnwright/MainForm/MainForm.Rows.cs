namespace Columnwright
{
    // Adding rows, and editing a row as text.
    public partial class MainForm
    {
        private void InsertRow(int index)
        {
            if (!TryCommitAndGetActiveModel(out _)) return;
            _grid.InsertRow(index);
            FocusActiveView();
        }

        private void AddRowAtEnd() => InsertRow(int.MaxValue);

        private void InsertRowAbove() => InsertRowBeside(above: true);

        private void InsertRowBelow() => InsertRowBeside(above: false);

        private void InsertRowBeside(bool above)
        {
            if (!TryCommitAndGetActiveModel(out _)) return;
            _grid.InsertRowBeside(above);
            FocusActiveView();
        }

        /// <summary>The name of the command says how many rows it is about to take out.</summary>
        private string DeleteRowsText(string one, string many) =>
            _grid.SelectedRowCount is var n && n > 1 ? string.Format(many, n.ToString("N0")) : one;

        private void DeleteRow()
        {
            if (!TryCommitAndGetActiveModel(out _)) return;
            _grid.DeleteRows();
            UpdateStatus();
            FocusActiveView();
        }

        /// <summary>
        /// Edits the current cell in a window. What has been typed in the cell so far goes along, and if the window is
        /// cancelled the typing goes on in the cell from where it was.
        /// </summary>
        private void EditCellInWindow()
        {
            if (!_document.IsOpen || IsTextViewActive || CurrentModel is not { RowCount: > 0, ColumnCount: > 0 } model) return;
            if (!_grid.EditsAsText)
            {
                FocusActiveView();
                _grid.BeginEdit(); // opens the list
                return;
            }

            if (!_grid.IsEditing) _grid.CommitEdit(); // a column being renamed
            int row = _grid.CurrentRow, col = _grid.CurrentColumn;
            var draft = _grid.SetEditAside();
            string text = draft?.Text ?? model.GetEffectiveSource(row, col);
            var selection = draft == null ? (text.Length, text.Length)
                : (Math.Min(draft.Anchor, draft.Caret), Math.Max(draft.Anchor, draft.Caret));

            using var dialog = new CellTextDialog($"Row {row + 1:N0}, {model.Columns[col].Header}", text, selection, model.EffectiveFunctionDefinitions);
            bool accepted = dialog.ShowDialog(this) == DialogResult.OK;
            FocusActiveView();
            if (accepted) _grid.SetCurrentCell(dialog.Value);
            else if (draft != null) _grid.ResumeEdit(draft);
            UpdateStatus();
        }

        /// <summary>Edits the current row as a form. Cancel changes nothing.</summary>
        private void EditRow()
        {
            if (!TryCommitAndGetActiveModel(out var model) || model.RowCount == 0 || model.ColumnCount == 0) return;

            int row = _grid.CurrentRow;
            using var dialog = new RowDialog(model, row, _grid.CurrentColumn);
            bool accepted = dialog.ShowDialog(this) == DialogResult.OK;
            FocusActiveView();
            if (accepted) _grid.EditRow(row, dialog.Changes);
            UpdateStatus();
        }

        private void EditRowAsText()
        {
            if (!TryCommitAndGetActiveModel(out var model) || model.RowCount == 0 || model.ColumnCount == 0) return;

            int row = _grid.CurrentRow;
            var current = new string[model.ColumnCount];
            for (int c = 0; c < current.Length; c++)
                current[c] = model.GetSource(row, c);
            var headers = model.Columns.Select(column => column.Header).ToList();

            using var dialog = new RowTextDialog(model, $"Row {row + 1:N0} as text",
                GridTomlSerializer.SerializeRow(headers, current));
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            // A line that was removed clears its cell, except the ID, which other rows may be looking up.
            var values = dialog.Values
                .Select((value, c) => value ?? (RowIds.IsIdColumn(headers[c]) ? current[c] : string.Empty))
                .ToArray();
            _grid.SetRow(row, values);
            UpdateStatus();
            FocusActiveView();
        }

        /// <summary>Composes a new row as text and inserts it below the current one. Cancel adds nothing.</summary>
        private void NewRowAsText()
        {
            if (!TryCommitAndGetActiveModel(out var model) || model.ColumnCount == 0) return;

            int index = model.RowCount == 0 ? 0 : _grid.CurrentRow + 1;
            var start = model.NewRowValues(model.RowCount == 0 ? -1 : _grid.CurrentRow);

            // The ID is left out: it is generated when the table is saved.
            var shown = Enumerable.Range(0, model.ColumnCount)
                .Where(c => !RowIds.IsIdColumn(model.Columns[c].Header))
                .ToList();
            string text = GridTomlSerializer.SerializeRow(
                shown.Select(c => model.Columns[c].Header).ToList(),
                shown.Select(c => start[c]).ToList());

            using var dialog = new RowTextDialog(model, $"New row {index + 1:N0} as text", text);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            _grid.InsertRow(index, dialog.Values.Select(value => value ?? string.Empty).ToArray());
            FocusActiveView();
        }

        private void OnGridRowsChanged(object? sender, EventArgs e)
        {
            if (CurrentModel is { } model && model == _document.Library)
                _document.RefreshLibrary();
            _document.MarkDirty();
            UpdateStatus();
        }

        private void AddRowMenuItems(ToolStripItemCollection items, GridModel model, bool onRow)
        {
            if (onRow)
            {
                items.Add(new ToolStripMenuItem("Insert Row Above", null, (_, _) => InsertRowAbove())
                    { ShortcutKeyDisplayString = "Ctrl+Shift+Enter" });
                items.Add(new ToolStripMenuItem("Insert Row Below", null, (_, _) => InsertRowBelow())
                    { ShortcutKeyDisplayString = "Ctrl+Enter" });
                items.Add(new ToolStripMenuItem("Edit Row...", null, (_, _) => EditRow())
                    { ShortcutKeyDisplayString = "Shift+F2" });
                items.Add(new ToolStripMenuItem("Edit Row as Text...", null, (_, _) => EditRowAsText()));
                items.Add(new ToolStripMenuItem(DeleteRowsText("Delete Row", "Delete {0} Rows"), null, (_, _) => DeleteRow())
                    { ShortcutKeyDisplayString = "Ctrl+-" });
            }
            else
            {
                items.Add(new ToolStripMenuItem("Add Row at End", null, (_, _) => AddRowAtEnd())
                    { Enabled = model.ColumnCount > 0 });
            }
            items.Add(new ToolStripMenuItem("New Row as Text...", null, (_, _) => NewRowAsText())
                { Enabled = model.ColumnCount > 0 });
        }
    }
}
