using System.Runtime.CompilerServices;

namespace Columnwright
{
    // The order each table is declared to be in (see TableOrder). It is suggested in the bar above the grid from the start,
    // asked for when a formula depends on it, and asked for at the latest when the workbook is saved. Once it is settled,
    // the bar suggests validations, one at a time (see GridModel.ValidationGuess.cs).
    public partial class MainForm
    {
        private readonly OrderBar _orderBar = new() { Dock = DockStyle.Top };
        private readonly ConditionalWeakTable<GridModel, object> _askedOrder = new(); // tables whose formulas have led to the question
        private bool _askingOrder;

        private void InitializeOrderBar()
        {
            tabPageGrid.Controls.Add(_orderBar); // after the grid, which fills what is left
            _orderBar.Chosen += OnOrderAction;
        }

        /// <summary>The functions of the Library and the texts of reports are looked up by name; their order means nothing.</summary>
        private static bool TakesOrder(string table) => !FunctionLibrary.IsLibrary(table) && !Reports.IsReports(table);

        private void UpdateOrderBar()
        {
            bool shown = _document.IsOpen && CurrentModel is { ColumnCount: > 0 } model && ReferenceEquals(model, _grid.Model) &&
                         _tableTabs.SelectedTab is { } tab && TakesOrder(tab.Name);
            _orderBar.Show(shown ? OrderStatus.Of(CurrentModel!, _grid.HasLooseRow) : null);
        }

        private void OnOrderAction(OrderAction action, OrderStatus status)
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            switch (action)
            {
                case OrderAction.Accept when status.Order is { } order && model.RowOrder == null:
                    DeclareOrder(model, order);
                    break;
                case OrderAction.Choose:
                    ChooseOrder();
                    break;
                case OrderAction.Arrange:
                    _grid.ArrangeRows();
                    AfterRowsMoved();
                    _hint.Text = "The rows are in order. Ctrl+Z puts them back.";
                    break;
                case OrderAction.ClearSort:
                    _grid.ChangeView(view => view.ClearSort());
                    UpdateStatus();
                    break;
                case OrderAction.UseSort:
                    ChooseOrder(OrderOfSort(model));
                    break;
                case OrderAction.GoTo when status.Row >= 0:
                    _grid.SelectCell(status.Row, _grid.CurrentColumn);
                    break;
                case OrderAction.GoToException when status.Validation is { } asked:
                    int next = asked.Exceptions.FirstOrDefault(row => row > _grid.CurrentRow, asked.Exceptions[0]);
                    _grid.SelectCell(next, asked.Column);
                    break;
                case OrderAction.AcceptValidation when status.Validation is { } asked && model.CheckValidation(asked.Name, asked.Formula, null) == null:
                    RunReversibly($"add validation \"{asked.Name}\"", () => model.DefineValidation(asked.Name, asked.Formula));
                    _hint.Text = $"Added the validation \"{asked.Name}\" (F4 lists them). Ctrl+Z undoes it.";
                    break;
                case OrderAction.DeclineValidation when status.Validation is { } asked:
                    RunReversibly($"no to \"{asked.Name}\"", () => model.DeclineValidation(asked));
                    _hint.Text = $"\"{asked.Name}\" won't be suggested again. Ctrl+Z undoes it.";
                    break;
                case OrderAction.EditValidation when status.Validation is { } asked:
                    PromptForValidation(model, "Add Validation", asked.Name, asked.Formula, existing: null);
                    break;
            }
            FocusActiveView();
        }

        /// <summary>The order the table is sorted by for now, with what decided before for the rows it leaves equal.</summary>
        private static TableOrder OrderOfSort(GridModel model)
        {
            var sorts = model.View.Sorts;
            var sorted = sorts.Select(s => model.Columns[s.Column].Header).ToList();
            var before = model.RowOrder ?? model.GuessRowOrder()?.Order;
            var by = sorted.Concat(before?.By.Where(name => !sorted.Contains(name)) ?? Array.Empty<string>()).Take(3).ToList();
            return new TableOrder
            {
                By = by,
                LastFirst = sorts[0].Descending,
                First = before?.First,
                Numbered = before is { Numbered: true } && by[^1] == before.By[^1]
            };
        }

        /// <summary>Table > Row Order: opens the dialog, on the order the table has or seems to have.</summary>
        private void ChooseOrder() => ChooseOrder(null);

        private void ChooseOrder(TableOrder? start, string? reason = null)
        {
            if (_askingOrder || !TryCommitAndGetActiveModel(out var model) || model.ColumnCount == 0) return;
            _askingOrder = true;
            try
            {
                _grid.SettleRow();
                if (OrderDialog.Prompt(this, model, start ?? model.RowOrder ?? model.SuggestRowOrder(), reason) is { } order)
                    DeclareOrder(model, order);
            }
            finally
            {
                _askingOrder = false;
            }
            UpdateStatus();
            FocusActiveView();
        }

        private void DeclareOrder(GridModel model, TableOrder order)
        {
            RunReversibly("Table Order", () =>
            {
                KeepColumn(() =>
                {
                    if (model.View.IsSorted) _grid.ChangeView(view => view.ClearSort());
                    model.DeclareRowOrder(order);
                });
            });
            _hint.Text = $"The table goes by {order.Describe()}. Ctrl+Z undoes it.";
        }

        /// <summary>Stays in the same column when one for the row numbers is added in front of it.</summary>
        private void KeepColumn(Action change)
        {
            var model = _grid.Model;
            string? column = _grid.CurrentColumn < model.ColumnCount ? model.Columns[_grid.CurrentColumn].Header : null;
            change();
            if (column != null && ReferenceEquals(model, _grid.Model) && model.ResolveColumn(column) is var at && at >= 0)
                _grid.SelectColumn(at);
        }

        /// <summary>After a formula was entered: if it goes by the order of the table and nobody has chosen one, asks.</summary>
        private void AskForOrder(GridModel model, string? formula)
        {
            if (formula == null || model.RowOrder != null || _askingOrder || !IsHandleCreated ||
                _askedOrder.TryGetValue(model, out _) || CurrentModel != model ||
                _tableTabs.SelectedTab is not { } tab || !TakesOrder(tab.Name)) return;
            var functions = model.FunctionsGoingByRows(formula);
            if (functions.Count == 0) return;

            _askedOrder.Add(model, new object()); // once; after that the bar goes on asking
            BeginInvoke(() => // when the edit is over and the current cell has moved on
            {
                if (CurrentModel == model && model.RowOrder == null)
                    ChooseOrder(null, $"{functions[0]} looks at other rows, so this table needs an order.");
            });
        }

        private void AfterRowsMoved()
        {
            _document.MarkDirty();
            if (IsTextViewActive) RefreshTextViewFromModel();
            UpdateStatus();
        }

        /// <summary>
        /// Before saving: asks for the order of every table that has none, and puts the rows of the others in theirs.
        /// Returns false if the user cancels the save.
        /// </summary>
        private bool PutTablesInOrder(bool ask)
        {
            var tables = _document.Tables;
            _grid.SettleRow();
            var open = tables.Where(t => t.Model.RowOrder == null && TakesOrder(t.Name) && HasSeveralRows(t.Model)).ToList();
            if (ask && open.Count > 0)
            {
                if (SaveOrdersDialog.Prompt(this, open) is not { } orders)
                {
                    UpdateStatus();
                    return false;
                }
                if (orders.Count > 0)
                    RunReversibly("order of the tables", () => KeepColumn(() =>
                    {
                        foreach (var (table, order) in orders)
                        {
                            if (ReferenceEquals(table.Model, _grid.Model) && table.Model.View.IsSorted) _grid.ChangeView(view => view.ClearSort());
                            table.Model.DeclareRowOrder(order);
                        }
                    }));
            }

            if (_grid.ArrangeRows()) AfterRowsMoved();
            var others = tables.Where(t => !ReferenceEquals(t.Model, _grid.Model) && t.Model.NeedsArranging).ToList();
            if (others.Count > 0)
                RunReversibly("put the rows in order", () => others.ForEach(t => t.Model.ArrangeRows()));
            return true;
        }

        private static bool HasSeveralRows(GridModel model) =>
            Enumerable.Range(0, model.RowCount).Where(r => !model.IsBlankRow(r)).Skip(1).Any();
    }
}