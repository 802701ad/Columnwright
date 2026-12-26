namespace Columnwright
{
    // Sorting and filtering what the grid shows. The table itself is not changed, so none of this marks it unsaved.
    public partial class MainForm
    {
        private RowView? _viewBeforeClick; // how the rows showed before the last click on a header

        private void SortColumn(int column, bool descending)
        {
            ChangeView(column, view => view.Sort(column, descending));
            NoteSort();
        }

        /// <summary>Sorts by the column clicked on, the other way round, or no more (see <see cref="RowView.ClickSort"/>).</summary>
        private void OnHeaderClicked(int column, bool add)
        {
            if (CurrentModel is { } model)
            {
                _viewBeforeClick = new RowView(model);
                _viewBeforeClick.CopyFrom(model.View);
            }
            ChangeView(column, view => view.ClickSort(column, add), stay: true);
            NoteSort();
        }

        /// <summary>The click was the start of a double-click, to rename the column, so the rows go back to how they were.</summary>
        private void TakeBackHeaderClick()
        {
            if (_viewBeforeClick is { } before) ChangeView(_grid.CurrentColumn, view => view.CopyFrom(before), stay: true);
            _viewBeforeClick = null;
        }

        private void NoteSort()
        {
            // Nothing changes, but "the previous row" is no longer the one above, which is worth saying. A declared order is
            // named in the bar above the grid.
            if (CurrentModel is not { View.IsSorted: true } model) return;
            var functions = model.FunctionsInTableOrder();
            if (functions.Count > 0)
                _hint.Text = $"Results are unchanged: {string.Join(", ", functions)} {(functions.Count == 1 ? "goes" : "go")} by the order of the table, not this sort.";
        }

        private void FilterColumn(int column)
        {
            if (!TryCommitAndGetActiveModel(out var model) || column < 0 || column >= model.ColumnCount) return;

            var view = model.View;
            if (!FilterDialog.Choose(this, model.Columns[column].Header, view.FilterChoices(column),
                    value => view.Keeps(column, value), out var kept))
                return;
            ChangeView(column, v => v.Filter(column, kept));
        }

        private void ChangeView(int column, Action<RowView> change, bool stay = false)
        {
            if (!TryCommitAndGetActiveModel(out var model) || column >= model.ColumnCount) return;
            _grid.ChangeView(change, stay);
            UpdateStatus();
            FocusActiveView();
        }

        private void AddViewMenuItems(ToolStripItemCollection items, GridModel model, int column)
        {
            var view = model.View;
            items.Add(new ToolStripMenuItem("Sort Ascending", null, (_, _) => SortColumn(column, false))
                { Checked = view.SortDirection(column) == false });
            items.Add(new ToolStripMenuItem("Sort Descending", null, (_, _) => SortColumn(column, true))
                { Checked = view.SortDirection(column) == true });
            items.Add(new ToolStripMenuItem("Filter...", null, (_, _) => FilterColumn(column))
                { Checked = view.IsColumnFiltered(column) });
            if (view.IsColumnFiltered(column))
                items.Add(new ToolStripMenuItem("Clear This Filter", null,
                    (_, _) => ChangeView(column, v => v.Filter(column, null))));
            if (view.IsActive)
            {
                items.Add(new ToolStripMenuItem("Reapply Sort and Filter", null,
                    (_, _) => ChangeView(column, v => v.Apply())));
                items.Add(new ToolStripMenuItem("Clear Sort and Filters", null,
                    (_, _) => ChangeView(column, v => v.Clear())));
            }
        }
    }
}
