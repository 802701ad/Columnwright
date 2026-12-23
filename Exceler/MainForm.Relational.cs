namespace Exceler
{
    // Getting data in, turning a column into a linked table, and summarising linked rows. These change tables and columns,
    // which cell undo can't take back, so a copy of the workbook is kept until the next change: Ctrl+Z returns to it.
    public partial class MainForm
    {
        private sealed record Restore(string Label, IReadOnlyList<TableEntry> Tables, int Selected, bool WasDirty);

        private Restore? _restore;

        private void RunReversibly(string label, Action change)
        {
            var restore = new Restore(label,
                CollectTables().Select(t => new TableEntry(t.Name, t.Model.Clone())).ToList(),
                _tableTabs.SelectedIndex, _isDirty);
            change();
            RefreshLibrary();
            _grid.ClearUndo(); // older cell edits would be undone first, on top of the new structure
            if (IsTextViewActive) RefreshTextViewFromModel();
            MarkDirty();
            _restore = restore; // after MarkDirty, which drops the copy on any later change
            UpdateFileUiState();
            UpdateStatus();
        }

        private void UndoStructureChange()
        {
            if (_restore is not { } restore || IsTextViewActive) return;
            _restore = null;
            SetTables(restore.Tables, _currentFilePath);
            if (restore.Selected >= 0) _tableTabs.SelectedIndex = restore.Selected;
            _isDirty = restore.WasDirty;
            UpdateFileUiState();
            FocusActiveView();
            _hint.Text = $"Undid: {restore.Label}.";
        }

        private void ImportCsv()
        {
            using var dialog = new OpenFileDialog
            {
                Title = "Import a CSV file",
                Filter = "CSV files (*.csv;*.tsv;*.txt)|*.csv;*.tsv;*.txt|All files (*.*)|*.*",
                InitialDirectory = GetInitialDialogDirectory()
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                string text = CsvImport.Decode(File.ReadAllBytes(dialog.FileName));
                char delimiter = Path.GetExtension(dialog.FileName).Equals(".tsv", StringComparison.OrdinalIgnoreCase)
                    ? '\t'
                    : DelimitedText.DetectDelimiter(text);
                AddImportedTable(CsvImport.Build(DelimitedText.Parse(text, delimiter)),
                    Path.GetFileNameWithoutExtension(dialog.FileName), "Import CSV");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                MessageBox.Show(this, $"Could not import the file:\n{ex.Message}", "Import CSV",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>A block copied from a spreadsheet, headings included, as a table of its own.</summary>
        private void PasteAsNewTable()
        {
            string text = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
            if (text.Trim().Length == 0)
            {
                MessageBox.Show(this, "Copy some cells, with their headings, first.", "Paste as New Table",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            AddImportedTable(CsvImport.Build(DelimitedText.Parse(text, '\t')), "Pasted", "Paste as New Table");
        }

        private void AddImportedTable(GridModel model, string wantedName, string label)
        {
            if (!_hasOpenDocument)
                SetTables(Array.Empty<TableEntry>(), filePath: null);
            if (!CommitActiveViewToModel()) return;

            string name = CsvImport.TableName(wantedName, CollectTables().Select(t => t.Name));
            RunReversibly(label, () =>
            {
                AttachModel(model);
                _tableTabs.AddTab(name, model, select: true);
            });
            FocusActiveView();
            _hint.Text = $"Added {name}: {model.RowCount:N0} rows. Ctrl+Z undoes it.";
        }

        private void MakeTableFromColumn(int column)
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            if (column < 0 || column >= model.ColumnCount) return;

            const string title = "Make a Table from This Column";
            if (model.CheckExtractable(column) is { } problem)
            {
                MessageBox.Show(this, problem, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string header = model.Columns[column].Header;
            var tables = CollectTables();
            GridModel? Named(string name) =>
                tables.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))?.Model;

            // Customer most likely belongs in Customers, which may be there already.
            string suggested = header.EndsWith('s') ? header : header + "s";
            var choice = MakeTableDialog.Prompt(this, header, model.DistinctValues(column), suggested, name =>
            {
                if (name.Length == 0) return "Name the table.";
                if (Named(name) is { } existing)
                    return existing.NameColumn >= 0 ? null
                        : $"There is already a table called {name}, without a Name column. Choose another name.";
                return CsvImport.TableName(name, Array.Empty<string>()) == name ? null : $"'{name}' can't be used as a table name.";
            }, model.CountFormulasReferencing(column));
            if (choice == null) return;

            GridModel? target = Named(choice.Table);
            RunReversibly("Make Table", () =>
            {
                if (target == null)
                {
                    target = new GridModel();
                    target.AddColumn(GridModel.NameColumnName, 220);
                    AttachModel(target);
                    _tableTabs.AddTab(choice.Table, target, select: false);
                    RefreshLibrary(); // names the table, so that it can be linked to
                }
                GridModel.ExtractInto(model, column, target, choice.Names);
            });
            _grid.Invalidate();
            _hint.Text = $"{header} now links to {target!.TableName}. Ctrl+Z undoes it.";
        }

        private void SummariseLinks(int column, string? total)
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;

            int added = -1;
            RunReversibly(total == null ? "Count Linked Rows" : "Total Linked Rows",
                () => added = model.AddLinkSummary(column, total));
            if (!IsTextViewActive) _grid.SelectColumn(added);
            FocusActiveView();
            _hint.Text = $"Added {model.Columns[added].Header}. Ctrl+Z undoes it.";
        }

        /// <summary>The column menu's commands for a list of linked rows.</summary>
        private void AddLinkSummaryItems(ToolStripItemCollection items, GridModel model, int column)
        {
            if (!model.IsBacklinks(column) && !model.IsMultiLink(column)) return;

            items.Add(new ToolStripMenuItem("Count Linked Rows", null, (_, _) => SummariseLinks(column, null)));
            var totals = model.TotallableColumns(column);
            if (totals.Count == 0) return;

            var menu = new ToolStripMenuItem("Total Linked Rows");
            foreach (string name in totals)
                menu.DropDownItems.Add(new ToolStripMenuItem(name.Replace("&", "&&"), null, (_, _) => SummariseLinks(column, name)));
            items.Add(menu);
        }
    }
}
