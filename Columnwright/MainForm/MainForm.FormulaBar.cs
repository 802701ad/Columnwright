namespace Columnwright
{
    // The formula bar above the grid. It is there for every table that has columns, so that the grid never moves.
    public partial class MainForm
    {
        private FormulaBar _formulaBar = null!;

        private void InitializeFormulaBar()
        {
            _formulaBar = new FormulaBar(_grid) { Dock = DockStyle.Top };
            tabPageGrid.Controls.Add(_formulaBar); // after the grid, which fills what is left
            _formulaBar.ColumnFormulaClicked += () =>
            {
                var model = _grid.Model;
                if (_grid.CurrentRow < model.RowCount && model.IsException(_grid.CurrentRow, _grid.CurrentColumn))
                {
                    _grid.UseColumnFormula();
                    _grid.Focus();
                }
                else PromptColumnSettings(_grid.CurrentColumn);
            };
        }

        private void UpdateFormulaBar()
        {
            bool shown = _document.IsOpen && CurrentModel is { ColumnCount: > 0 };
            if (shown)
            {
                // A formula here is often the whole column's. That is where to change it, unless only this cell is meant.
                var model = _grid.Model;
                int row = _grid.CurrentRow, column = _grid.CurrentColumn;
                bool any = !_grid.IsEditing && row < model.RowCount && column < model.ColumnCount;
                _formulaBar.ShowCell(!any ? string.Empty
                    : model.FollowsColumnFormula(row, column) ? "Change for the whole column"
                    : model.IsException(row, column) ? "Use column formula"
                    : string.Empty);
            }
            _formulaBar.Visible = shown;
        }
    }
}