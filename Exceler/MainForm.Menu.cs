namespace Exceler
{
    // The menu bar. Shortcuts are shown here but handled where they always were (the form and the grid), so that a key
    // means the same thing whether a cell, the Text view or a dialog has the focus.
    public partial class MainForm
    {
        private MenuStrip CreateMenu()
        {
            bool Open() => _hasOpenDocument;
            bool HasTable() => _hasOpenDocument && CurrentModel != null;
            bool HasColumn() => HasTable() && CurrentModel!.ColumnCount > 0;
            bool InGrid() => HasColumn() && !IsTextViewActive;
            bool OnRow() => InGrid() && CurrentModel!.RowCount > 0;

            var file = DropDown("&File",
                Item("&New", NewDocument, "Ctrl+N"),
                Item("New from Sa&mples", NewFromSamples),
                Item("&Open...", OpenDocument, "Ctrl+O"),
                _recentMenu,
                Item("&Import CSV...", ImportCsv),
                new ToolStripSeparator(),
                Item("&Save", () => SaveDocument(), "Ctrl+S", Open),
                Item("Save &As...", () => SaveDocumentAs(), "Ctrl+Shift+S", Open),
                new ToolStripSeparator(),
                Item("&Close", () => CloseDocument(), "Ctrl+W", Open),
                Item("E&xit", Close, "Alt+F4"));

            // Read again at each opening: another window may have added to the list.
            file.DropDownOpening += (_, _) =>
            {
                RefreshRecentMenu();
                _recentMenu.Enabled = _recentMenu.HasDropDownItems;
            };

            var edit = DropDown("&Edit",
                Item("&Undo", () => EditCommand(Keys.Control | Keys.Z, _textEditor.Undo), "Ctrl+Z", CanUndo),
                Item("&Redo", _grid.Redo, "Ctrl+Y", CanRedo),
                new ToolStripSeparator(),
                Item("Cu&t", () => EditCommand(Keys.Control | Keys.X, _textEditor.Cut), "Ctrl+X", HasColumn),
                Item("&Copy", () => EditCommand(Keys.Control | Keys.C, _textEditor.Copy), "Ctrl+C", HasColumn),
                Item("&Paste", () => EditCommand(Keys.Control | Keys.V, _textEditor.Paste), "Ctrl+V", HasColumn),
                Item("Paste as New Ta&ble", PasteAsNewTable),
                Item("C&lear", () => EditCommand(Keys.Delete, () => _textEditor.SelectedText = string.Empty), "Del", HasColumn),
                new ToolStripSeparator(),
                Item("Fill &Down", () => _grid.PerformKey(Keys.Control | Keys.D), "Ctrl+D", OnRow),
                Item("Select &All", () => EditCommand(Keys.Control | Keys.A, _textEditor.SelectAll), "Ctrl+A", HasColumn),
                new ToolStripSeparator(),
                Item("&Find...", OpenFind, "Ctrl+F", HasColumn),
                Item("Find &Next", () => FindNext(forward: true), "F3", HasColumn));

            var deleteRows = Item("De&lete Row", DeleteRow, "Ctrl+-", OnRow);
            var table = DropDown("&Table",
                Item("&New Table", CreateNewTable, enabled: Open),
                Item("&Rename Table...", () => _tableTabs.BeginRename(_tableTabs.SelectedIndex), enabled: HasTable),
                Item("&Delete Table", () => DeleteTable(_tableTabs.SelectedIndex), enabled: HasTable),
                new ToolStripSeparator(),
                Item("Insert Row Abo&ve", InsertRowAbove, "Ctrl+Shift+Enter", OnRow),
                Item("Insert Row Belo&w", InsertRowBelow, "Ctrl+Enter", OnRow),
                Item("Add Row at &End", AddRowAtEnd, enabled: InGrid),
                Item("Edit Row as Te&xt...", EditRowAsText, "Shift+F2", OnRow),
                Item("New Row a&s Text...", NewRowAsText, enabled: InGrid),
                deleteRows,
                new ToolStripSeparator(),
                Item("&Add Column...",() => PromptAndInsertColumn(int.MaxValue, "Add Column"), enabled: HasTable),
                Item("Insert Column &Before...", () => PromptAndInsertColumn(_grid.CurrentColumn, "Insert Column Before"), enabled: InGrid),
                Item("Insert Column A&fter...", () => PromptAndInsertColumn(_grid.CurrentColumn + 1, "Insert Column After"), enabled: InGrid),
                Item("Column Settin&gs...", () => PromptColumnSettings(_grid.CurrentColumn), enabled: InGrid),
                Item("Row &Order...", ChooseOrder, enabled: HasColumn),
                Item("External Sourc&e...", PromptExternalSource, enabled: HasTable),
                Item("&Total This Column", () => TotalColumn(_grid.CurrentColumn), enabled: InGrid),
                Item("Add &Value...", AddValue, enabled: HasTable),
                Item("Add F&unction...", AddFunction, enabled: HasTable),
                Item("Add Val&idation...", AddValidation, enabled: HasTable),
                Item("Suggest Validations wit&h AI...", SuggestValidations, enabled: HasTable),
                Item("&Make a Table from This Column...", () => MakeTableFromColumn(_grid.CurrentColumn), enabled: InGrid),
                new ToolStripSeparator(),
                Item("Delete &Column", () => DeleteColumn(_grid.CurrentColumn), enabled: () => InGrid() && CurrentModel!.ColumnCount > 1));
            table.DropDownOpening += (_, _) => deleteRows.Text = DeleteRowsText("De&lete Row", "De&lete {0} Rows");

            var data = DropDown("&Data",
                Item("Sort &Ascending", () => SortColumn(_grid.CurrentColumn, false), enabled: InGrid),
                Item("Sort &Descending", () => SortColumn(_grid.CurrentColumn, true), enabled: InGrid),
                Item("F&ilter Column...", () => FilterColumn(_grid.CurrentColumn), enabled: InGrid),
                Item("&Clear Sort and Filters", () => ChangeView(_grid.CurrentColumn, v => v.Clear()),
                    enabled: () => InGrid() && CurrentModel!.View.IsActive),
                new ToolStripSeparator(),
                Item("&Pull Current Table", PullCurrentTable, enabled: () => HasTable() && CurrentModel!.External != null),
                Item("Pull A&ll", PullAll, enabled: Open),
                new ToolStripSeparator(),
                Item("Run &SQL", ExecuteSql, "F9", Open),
                Item("&Query with SQL...", OpenSqlDialog, enabled: Open),
                Item("&Reports...", OpenReports, enabled: Open),
                Item("Export &for Reporting...", ExportForReporting, enabled: Open),
                new ToolStripSeparator(),
                Item("As&k AI...", AskAi, enabled: Open),
                Item("Export for A&I...", ExportForAi, enabled: Open));

            var view = DropDown("&View",
                Item("&Grid", () => PerspectiveTabs.SelectedTab = tabPageGrid),
                Item("&Text", () => PerspectiveTabs.SelectedTab = tabPageText),
                new ToolStripSeparator(),
                Item("&Formulas Panel", () => _formulasPanel.Expanded = !_formulasPanel.Expanded, "F4", Open),
                Item("Expand Formula &Bar", () => _formulaBar.ToggleExpanded(), "Ctrl+Shift+U", InGrid));
            view.DropDownOpening += (_, _) => ((ToolStripMenuItem)view.DropDownItems[^1]).Checked = _formulaBar.IsExpanded;

            var help = DropDown("&Help",
                Item("&User Guide", ShowUserGuide, "F1"));

            var menu = new MenuStrip { Dock = DockStyle.Top };
            menu.Items.AddRange(new ToolStripItem[] { file, edit, table, data, view, help });
            return menu;
        }

        private static ToolStripMenuItem Item(string text, Action onClick, string? shortcut = null, Func<bool>? enabled = null) =>
            new(text, null, (_, _) => onClick()) { ShortcutKeyDisplayString = shortcut, Tag = enabled };

        /// <summary>A top-level menu; its items are enabled or disabled as it opens.</summary>
        private static ToolStripMenuItem DropDown(string text, params ToolStripItem[] items)
        {
            var menu = new ToolStripMenuItem(text);
            menu.DropDownItems.AddRange(items);
            menu.DropDownOpening += (_, _) =>
            {
                foreach (ToolStripItem item in menu.DropDownItems)
                    if (item.Tag is Func<bool> enabled)
                        item.Enabled = enabled();
            };
            // Re-enabled once closed, so a state from the last opening never lingers.
            menu.DropDownClosed += (_, _) =>
            {
                foreach (ToolStripItem item in menu.DropDownItems)
                    item.Enabled = true;
            };
            return menu;
        }

        /// <summary>Sends an Edit command to whichever view is showing.</summary>
        private void EditCommand(Keys gridKey, Action inText)
        {
            if (IsTextViewActive)
                inText();
            else
                _grid.PerformKey(gridKey);
        }

        private void NewFromSamples()
        {
            if (!ConfirmDiscardOrSave()) return;

            SetTables(SampleTables.Create(), filePath: null);
            FocusActiveView();
        }
    }
}
