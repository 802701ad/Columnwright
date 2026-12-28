namespace Columnwright
{
    // Getting data in, turning a column into a linked table, and summarising linked rows.
    public partial class MainForm
    {
        private void ImportFile()
        {
            using var dialog = new OpenFileDialog
            {
                Title = "Import a file as a new table",
                Filter = "Spreadsheets and CSV (*.xlsx;*.xlsm;*.csv;*.tsv;*.txt)|*.xlsx;*.xlsm;*.csv;*.tsv;*.txt|" +
                         "Excel workbooks (*.xlsx;*.xlsm)|*.xlsx;*.xlsm|CSV files (*.csv;*.tsv;*.txt)|*.csv;*.tsv;*.txt|All files (*.*)|*.*",
                InitialDirectory = GetInitialDialogDirectory()
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                string name = Path.GetFileNameWithoutExtension(dialog.FileName);
                var bytes = CsvImport.ReadFile(dialog.FileName);
                if (XlsxReader.IsWorkbook(bytes)) // whatever the file is called
                {
                    var workbook = new XlsxReader(bytes);
                    var sheets = workbook.Sheets;
                    if (ImportDialog.Prompt(this, $"Import {name}", sheets, sheet => CsvImport.Read(workbook.Read(sheet))) is { } chosen)
                        AddImportedTable(CsvImport.Build(chosen.Feed, typedDates: true), sheets.Count > 1 ? chosen.Sheet : name, "Import");
                    return;
                }

                string text = IncomingData.Decode(bytes);
                char delimiter = Path.GetExtension(dialog.FileName).Equals(".tsv", StringComparison.OrdinalIgnoreCase)
                    ? '\t'
                    : DelimitedText.DetectDelimiter(TextLines.NormalizeNewlines(text));
                ImportText(text, delimiter, name, "Import");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or FormatException)
            {
                MessageBox.Show(this, $"Could not import the file:\n{ex.Message}", "Import",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ImportText(string text, char delimiter, string name, string label)
        {
            var feed = CsvImport.Read(DelimitedText.Parse(text, delimiter));
            if (ImportDialog.Prompt(this, name == "Pasted" ? label : $"{label} {name}", Array.Empty<string>(), _ => feed) is { } chosen)
                AddImportedTable(CsvImport.Build(chosen.Feed), name, label);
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
            ImportText(text, '\t', "Pasted", "Paste as New Table");
        }

        private void AddImportedTable(GridModel model, string wantedName, string label)
        {
            if (!_document.IsOpen)
                ShowDocument(new Document(Array.Empty<TableEntry>()));
            if (!CommitActiveViewToModel()) return;

            string name = CsvImport.TableName(wantedName, _document.Tables.Select(t => t.Name));
            RunReversibly(label, () => AddTable(name, model, select: true));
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

            // Customer most likely belongs in Customers, which may be there already.
            string suggested = header.EndsWith('s') ? header : header + "s";
            var choice = MakeTableDialog.Prompt(this, header, model.DistinctValues(column), suggested, name =>
            {
                if (name.Length == 0) return "Name the table.";
                if (_document.Find(name) is { } existing)
                    return existing.NameColumn >= 0 ? null
                        : $"There is already a table called {name}, without a Name column. Choose another name.";
                return CsvImport.TableName(name, Array.Empty<string>()) == name ? null : $"'{name}' can't be used as a table name.";
            }, model.CountFormulasReferencing(column));
            if (choice == null) return;

            GridModel? target = _document.Find(choice.Table);
            RunReversibly("Make Table", () =>
            {
                if (target == null)
                {
                    target = new GridModel();
                    target.AddColumn(GridModel.NameColumnName);
                    AddTable(choice.Table, target, select: false);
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
