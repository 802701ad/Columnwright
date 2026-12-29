namespace Columnwright
{
    // Charts of tables, each in a window of its own that stays open beside the grid.
    public partial class MainForm
    {
        private readonly List<ChartWindow> _chartWindows = new();

        /// <summary>A chart of the columns given, or of those selected in the grid.</summary>
        private void NewChart(IReadOnlyList<int>? columns = null)
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;

            if (columns == null)
            {
                var (_, left, right) = _grid.SelectedCells();
                columns = IsTextViewActive || model.ColumnCount == 0
                    ? Array.Empty<int>()
                    : Enumerable.Range(left, right - left + 1).ToList();
            }

            var chart = model.SuggestChart(columns);
            // What the grid is filtered to is likely what is to be drawn. From here on the two are independent.
            var (where, all) = model.WhereFromFilter();
            chart = chart with { Where = where };
            ShowChart(model, model.SuggestChartName(chart), chart, isNew: true);
            if (!all) _hint.Text = "Not every filter could be written as a condition; check the chart's “where”.";
        }

        private void OpenChart(string name)
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            if (model.ChartDefinitions.FirstOrDefault(c => c.Key == name).Value is not { } chart) return;

            if (_chartWindows.FirstOrDefault(w => w.ChartName == name && w.Model == model) is { } open)
                open.Activate();
            else
                ShowChart(model, name, chart, isNew: false);
        }

        private void ShowChart(GridModel model, string name, ChartDefinition chart, bool isNew)
        {
            var document = _document;
            var last = model;
            string table = document.Tables.First(t => t.Model == model).Name;

            // Undo and the Text view put another model in a table's place, and a table can be renamed.
            GridModel? Find()
            {
                if (_document != document) return null;
                var entry = document.Tables.FirstOrDefault(t => t.Model == last)
                    ?? document.Tables.FirstOrDefault(t => string.Equals(t.Name, table, StringComparison.OrdinalIgnoreCase));
                if (entry == null) return null;
                table = entry.Name;
                return last = entry.Model;
            }

            bool Save(string? existing, string newName, ChartDefinition saved)
            {
                if (!CommitActiveViewToModel() || Find() is not { } target) return false;
                if (newName != existing && target.ChartDefinitions.Any(c =>
                        string.Equals(c.Key, newName, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(c.Key, existing, StringComparison.OrdinalIgnoreCase)))
                {
                    MessageBox.Show(this, $"This table already has a chart called \"{newName}\".", "Chart",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return false;
                }
                RunReversibly($"save chart \"{newName}\"", () => target.DefineChart(newName, saved, existing));
                return true;
            }

            void Delete(string gone)
            {
                if (!CommitActiveViewToModel() || Find() is not { } target) return;
                RunReversibly($"delete chart \"{gone}\"", () => target.RemoveChart(gone));
                _hint.Text = $"Deleted chart \"{gone}\". Ctrl+Z brings it back.";
            }

            var window = new ChartWindow(Find, name, chart, isNew, Save, Delete, ShowChartRow);
            _chartWindows.Add(window);
            window.FormClosed += (_, _) => _chartWindows.Remove(window);
            window.Show(this);
        }

        /// <summary>Goes to a row that a chart drew.</summary>
        private void ShowChartRow(GridModel model, int row, string column)
        {
            int index = _tableTabs.Tabs.ToList().FindIndex(tab => ReferenceEquals(tab.Tag, model));
            if (index < 0) return;
            _tableTabs.SelectedIndex = index;
            PerspectiveTabs.SelectedTab = tabPageGrid;
            if (_tableTabs.SelectedIndex != index || IsTextViewActive || row >= _grid.Model.RowCount) return;

            _grid.Model.View.Reveal(row);
            _grid.SelectCell(row, Math.Max(0, _grid.Model.ResolveColumn(column)));
            Activate();
            FocusActiveView();
        }

        private void CloseChartWindows()
        {
            foreach (var window in _chartWindows.ToList()) window.Dispose();
            _chartWindows.Clear();
        }

        /// <summary>The menu that leads to a new chart and to the current table's own.</summary>
        private ToolStripMenuItem ChartsMenu()
        {
            var menu = new ToolStripMenuItem("C&harts") { Tag = (Func<bool>)(() => _document.IsOpen && CurrentModel != null) };
            menu.DropDownItems.Add(new ToolStripMenuItem("New Chart..."));
            menu.DropDownOpening += (_, _) =>
            {
                menu.DropDownItems.Clear();
                menu.DropDownItems.Add(new ToolStripMenuItem("&New Chart...", null, (_, _) => NewChart()));
                if (CurrentModel is not { ChartDefinitions.Count: > 0 } model) return;
                menu.DropDownItems.Add(new ToolStripSeparator());
                foreach (var (name, _) in model.ChartDefinitions)
                    menu.DropDownItems.Add(new ToolStripMenuItem(name.Replace("&", "&&"), null, (_, _) => OpenChart(name)));
            };
            return menu;
        }
    }
}
