using System.Data.SQLite;
using CsToml;
using CsToml.Error;

namespace Columnwright
{
    public partial class MainForm : Form
    {
        private const string BaseTitle = "Columnwright";
        private const string DefaultHint = "Type or F2: edit   =: formula";
        private const string EditingHint = "Enter: done   Esc: cancel   Ctrl+F2: in a window";
        private const string TextHint = "Edit the table as text; switch to Grid or save to apply the changes";
        private const string OpenFileFilter = // which also shows files with the old extensions, .xlrs and .xlrz
            "Columnwright files (*.clrs;*.clrz;*.sqlite;*.db;*.sqlite3)|" +
            "*.clrs;*.clrz;*.xlrs;*.xlrz;*.sqlite;*.db;*.sqlite3|" +
            "Columnwright SQLite (*.clrs;*.sqlite;*.db;*.sqlite3)|*.clrs;*.xlrs;*.sqlite;*.db;*.sqlite3|" +
            "Columnwright TOML archive (*.clrz)|*.clrz;*.xlrz|" +
            "All files (*.*)|*.*";
        private const string SaveFileFilter =
            "Columnwright SQLite (*.clrs)|*.clrs|" +
            "Columnwright TOML archive (*.clrz)|*.clrz|" +
            "SQLite databases (*.sqlite;*.db;*.sqlite3)|*.sqlite;*.db;*.sqlite3|" +
            "All files (*.*)|*.*";

        private readonly TableGrid _grid = new() { Dock = DockStyle.Fill };
        private readonly SheetTabBar _tableTabs = new() { Dock = DockStyle.Bottom, ItemName = "table", MarkOf = TabMarks.Of };
        private readonly ValidationBanner _validationBanner = new() { Dock = DockStyle.Top };
        private readonly FormulasPanel _formulasPanel = new();
        private readonly Splitter _formulasSplitter = new() { Dock = DockStyle.Right, Width = 4, MinSize = 180, MinExtra = 240 };
        private TabControl PerspectiveTabs;
        private TabPage tabPageGrid;
        private TabPage tabPageText;
        private readonly TextBox _textEditor;
        private readonly Font _textEditorFont = Theme.CreateMonoFont();
        private readonly ToolStripMenuItem _runSqlButton;
        private readonly ContextMenuStrip _gridContextMenu = new();

        private readonly ToolStripStatusLabel _position = new();
        private readonly HintLabel _hint = new() { Text = DefaultHint };

        // While a formula is typed, the hint line shows how to call the function at the caret, with the argument being
        // typed in bold. One label can't mix fonts, so it is three labels side by side: before, the active part, after.
        private readonly ToolStripStatusLabel _helpBefore = new() { Visible = false, Margin = System.Windows.Forms.Padding.Empty, Padding = System.Windows.Forms.Padding.Empty };
        private readonly ToolStripStatusLabel _helpActive = new() { Visible = false, Margin = System.Windows.Forms.Padding.Empty, Padding = System.Windows.Forms.Padding.Empty, ForeColor = Theme.FormulaText };
        private readonly ToolStripStatusLabel _helpAfter = new()
        {
            Visible = false, Spring = true, TextAlign = ContentAlignment.MiddleLeft, Margin = System.Windows.Forms.Padding.Empty, Padding = System.Windows.Forms.Padding.Empty
        };
        private Font? _helpBoldFont;

        private Document _document = Document.Closed();
        private bool _textDirty;
        private bool _suppressTextChanged;
        private bool _updatingTabs;
        private UserGuideDialog? _userGuideDialog;

        /// <summary>The model of the selected table tab, or null when there is none.</summary>
        private GridModel? CurrentModel => _tableTabs.SelectedTab?.Tag as GridModel;

        private bool IsTextViewActive => PerspectiveTabs.SelectedTab == tabPageText;

        /// <param name="recover">The recovery copy to open, for a window that another one has started for it.</param>
        public MainForm(string? filePath = null, string? recover = null)
        {
            Text = BaseTitle;
            Icon = new Icon(typeof(MainForm), "Columnwright.ico");
            ClientSize = new Size(960, 600);
            StartPosition = FormStartPosition.CenterScreen;

            _textEditor = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                AcceptsReturn = true,
                AcceptsTab = true,
                MaxLength = 0,
                BorderStyle = BorderStyle.None,
                Font = _textEditorFont,
                HideSelection = false, // what Find has found shows while the keyboard is in its bar
                BackColor = Color.White,
                ForeColor = Theme.Text
            };
            _textEditor.TextChanged += OnTextEditorTextChanged;
            _textEditor.KeyDown += (_, e) =>
            {
                if (e.Control && e.KeyCode == Keys.A)
                {
                    _textEditor.SelectAll();
                    e.SuppressKeyPress = true;
                }
            };

            tabPageGrid = new TabPage("Grid") { Padding = new Padding(0) };
            tabPageGrid.Controls.Add(_grid);
            InitializeFormulaBar(); // right above the column headers
            InitializeOrderBar();

            tabPageText = new TabPage("Text") { Padding = new Padding(0) };
            tabPageText.Controls.Add(_textEditor);

            PerspectiveTabs = new TabControl
            {
                Dock = DockStyle.Fill
            };
            PerspectiveTabs.TabPages.Add(tabPageGrid);
            PerspectiveTabs.TabPages.Add(tabPageText);
            PerspectiveTabs.Selecting += PerspectiveTabs_Selecting;
            PerspectiveTabs.SelectedIndexChanged += PerspectiveTabs_SelectedIndexChanged;

            _tableTabs.TabSelecting += TableTabs_Selecting;
            _tableTabs.SelectedIndexChanged += (_, _) =>
            {
                if (!_updatingTabs) ShowSelectedTable();
            };
            _tableTabs.NewTabRequested += (_, _) => CreateNewTable();
            _tableTabs.DeleteTabRequested += (_, e) => DeleteTable(e.Index);
            _tableTabs.TabRenameRequested += TableTabs_TabRenameRequested;
            _tableTabs.TabsReordering += (_, _) => Remember("move table");
            _tableTabs.TabsReordered += (_, _) =>
            {
                _document.Reorder(_tableTabs.Tabs.Select(tab => (GridModel)tab.Tag!));
                _document.MarkDirty();
                FocusActiveView();
            };

            var status = new StatusStrip { ShowItemToolTips = true };
            status.Items.Add(_position);
            status.Items.Add(_hint);
            status.Items.Add(_helpBefore);
            status.Items.Add(_helpActive);
            status.Items.Add(_helpAfter);
            _helpBoldFont = new Font(Font, FontStyle.Bold);
            _helpActive.Font = _helpBoldFont;

            // Fill control first, edge-docked controls afterward.
            Controls.Add(PerspectiveTabs);
            Controls.Add(_formulasSplitter); // left of the formulas panel
            Controls.Add(_formulasPanel);
            Controls.Add(_validationBanner); // under the menu, above both views of the table
            MainMenuStrip = CreateMenu();
            // The one command worth a click of its own, on the menu bar so that it takes no row from the table.
            _runSqlButton = new ToolStripMenuItem("\u25B6 Run SQL (F9)", null, (_, _) => ExecuteSql()) { Enabled = false };
            MainMenuStrip.Items.Add(_runSqlButton);
            Controls.Add(MainMenuStrip);
            Controls.Add(_findBar); // above the tabs
            Controls.Add(_tableTabs);
            Controls.Add(status);

            _formulasSplitter.Visible = _formulasPanel.Expanded;
            _formulasPanel.ExpandedChanged += (_, _) => _formulasSplitter.Visible = _formulasPanel.Expanded;
            _formulasPanel.AddRequested += (_, kind) => AddFromPanel(kind);
            _formulasPanel.EditRequested += (_, item) => EditFromPanel(item);
            _formulasPanel.DeleteRequested += (_, item) => DeleteFromPanel(item);
            _formulasPanel.SuggestValidationsRequested += (_, _) => SuggestValidations();
            _formulasPanel.PullRequested += (_, _) => PullCurrentTable();

            _grid.CurrentCellChanged += (_, _) => UpdateStatus();
            _grid.SelectionChanged += (_, _) => UpdateStatusText();
            _grid.EditingChanged += (_, _) => UpdateStatus();
            _grid.EditTextChanged += (_, _) => UpdateStatus();
            _grid.ColumnContextMenuRequested += Grid_ColumnContextMenuRequested;
            _grid.HeaderClicked += OnHeaderClicked;
            _grid.HeaderClickTakenBack += TakeBackHeaderClick;
            _grid.RenameColumn = RenameColumn;
            _grid.RowsChanged += OnGridRowsChanged;
            _grid.GoToRequested += GoToRow;
            _grid.EditRowRequested += (_, _) => EditRow();
            _grid.EditInWindowRequested += EditCellInWindow;
            _grid.Notice += message => _hint.Text = message;
            InitializeUndo();
            InitializeFind();
            InitializeRecovery(recover);

            Disposed += (_, _) =>
            {
                _textEditorFont.Dispose();
                _helpBoldFont?.Dispose();
                _gridContextMenu.Dispose();
            };

            // Like any document program: the file it was asked to open, otherwise a new untitled one.
            if (filePath == null || !TryOpenFile(filePath))
                NewDocument();

            UpdateFileUiState();
            UpdateStatus();
            ActiveControl = _grid;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Control | Keys.N:
                    NewDocument();
                    return true;
                case Keys.Control | Keys.O:
                    OpenDocument();
                    return true;
                case Keys.Control | Keys.S:
                    SaveDocument();
                    return true;
                case Keys.Control | Keys.Shift | Keys.S:
                    SaveDocumentAs();
                    return true;
                case Keys.Control | Keys.W:
                    CloseDocument();
                    return true;
                case Keys.F4:
                    if (_document.IsOpen) _formulasPanel.Expanded = !_formulasPanel.Expanded;
                    return true;
                case Keys.F9:
                    ExecuteSql();
                    return true;
                case Keys.F1:
                    ShowUserGuide();
                    return true;
                case Keys.Control | Keys.Shift | Keys.U:
                    if (!IsTextViewActive) _formulaBar.ToggleExpanded();
                    return true;
                case Keys.Control | Keys.F:
                    OpenFind();
                    return true;
                case Keys.Control | Keys.H:
                    OpenReplace();
                    return true;
                case Keys.F3:
                case Keys.Shift | Keys.F3:
                    FindNext(forward: keyData == Keys.F3);
                    return true;
                // Whatever has the focus: the panel, say, after a value was changed there.
                case Keys.Control | Keys.Z or Keys.Control | Keys.Y when _document.IsOpen && !IsTextViewActive && !IsTypingInBox():
                    _grid.PerformKey(keyData);
                    return true;
                // Taken here, before the Grid / Text tab control can use them to switch views.
                case Keys.Control | Keys.PageUp:
                    SelectAdjacentTable(-1);
                    return true;
                case Keys.Control | Keys.PageDown:
                    SelectAdjacentTable(1);
                    return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>Goes to the table before or after the selected one; stops at the ends.</summary>
        private void SelectAdjacentTable(int step)
        {
            int index = _tableTabs.SelectedIndex + step;
            if (!_document.IsOpen || index < 0 || index >= _tableTabs.TabCount) return;
            if (!CommitActiveViewToModel()) return;

            _tableTabs.SelectedIndex = index;
            FocusActiveView();
        }

        private void ShowUserGuide()
        {
            if (_userGuideDialog is { IsDisposed: false })
            {
                if (_userGuideDialog.WindowState == FormWindowState.Minimized)
                    _userGuideDialog.WindowState = FormWindowState.Normal;
                _userGuideDialog.BringToFront();
                _userGuideDialog.Activate();
                return;
            }

            _userGuideDialog = new UserGuideDialog();
            _userGuideDialog.FormClosed += (_, _) => _userGuideDialog = null;
            _userGuideDialog.Show(this);
        }

        private void ShowAbout()
        {
            using var dialog = new AboutDialog();
            dialog.ShowDialog(this);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_pulling || !ConfirmDiscardOrSave())
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        private void PerspectiveTabs_Selecting(object? sender, TabControlCancelEventArgs e)
        {
            if (e.TabPage == tabPageGrid && _textDirty && !SyncTextToModelIfDirty())
                e.Cancel = true;
        }

        private void PerspectiveTabs_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (IsTextViewActive)
            {
                _grid.CommitEdit();
                _grid.SettleRow();
                RefreshTextViewFromModel();
                _textEditor.Focus();
            }
            else
            {
                _grid.Focus();
            }
            UpdateStatus();
        }

        private void TableTabs_Selecting(object? sender, TabSelectingEventArgs e)
        {
            if (_updatingTabs) return;
            if (IsTextViewActive && _textDirty && !SyncTextToModelIfDirty())
                e.Cancel = true;
        }

        private void TableTabs_TabRenameRequested(object? sender, TabRenameEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.NewName))
            {
                MessageBox.Show(this, "Table name cannot be empty.", "Invalid table name",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                e.Cancel = true;
                return;
            }

            if (e.NewName.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "Table names starting with 'sqlite_' are reserved by SQLite.", "Invalid table name",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                e.Cancel = true;
                return;
            }

            if (_document.Find(e.NewName) is { } holder && holder != _tableTabs.Tabs[e.Index].Tag)
            {
                MessageBox.Show(this, $"A table named \"{e.NewName}\" already exists.", "Duplicate table name",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                e.Cancel = true;
                return;
            }

            // An edit waiting in the Text view still has the old name, so it goes in first.
            if (!CommitActiveViewToModel())
            {
                e.Cancel = true;
                return;
            }
            RunReversibly($"rename table \"{e.OldName}\"", () =>
            {
                var tab = _tableTabs.Tabs[e.Index];
                _document.Rename((GridModel)tab.Tag!, e.NewName);
                tab.Name = e.NewName;
            });
            _grid.Invalidate();
        }

        private void OnTextEditorTextChanged(object? sender, EventArgs e)
        {
            if (_suppressTextChanged || !_document.IsOpen) return;
            _textDirty = true;
            _document.MarkDirty();
            UpdateStatus();
        }

        private void NewDocument()
        {
            if (!ConfirmDiscardOrSave()) return;

            ShowDocument(new Document(new[] { new TableEntry("Sheet1", CreateBlankSheetModel()) }));
            FocusActiveView();
        }

        private void OpenDocument()
        {
            using var dialog = new OpenFileDialog
            {
                Title = "Open file",
                Filter = OpenFileFilter,
                DefaultExt = FileTypes.Database,
                CheckFileExists = true,
                InitialDirectory = GetInitialDialogDirectory()
            };

            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            if (!ConfirmDiscardOrSave()) return;

            if (TryOpenFile(dialog.FileName))
                FocusActiveView();
        }

        /// <summary>Opens a file as the current document; says why and returns false when it can't be read.</summary>
        private bool TryOpenFile(string path)
        {
            try
            {
                ShowDocument(Document.Open(path));
                RememberFile(path);
                WarnIfForeign();
                return true;
            }
            catch (Exception ex) when (ex is SQLiteException or IOException or UnauthorizedAccessException or InvalidDataException or FormatException or CsTomlSerializeException or ArgumentException or NotSupportedException)
            {
                MessageBox.Show(this, $"Could not open the file:\n{ex.Message}", "Open error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        private bool SaveDocument()
        {
            if (!_document.IsOpen) return false;
            if (!CommitActiveViewToModel()) return false;

            if (_document.FilePath is not { } path)
                return SaveDocumentAs();
            return _document.IsForeign ? SaveForeignFile() : WriteDocument(path);
        }

        private bool SaveDocumentAs()
        {
            if (!_document.IsOpen) return false;
            if (!CommitActiveViewToModel()) return false;

            using var dialog = new SaveFileDialog
            {
                Title = "Save file",
                Filter = SaveFileFilter,
                FilterIndex = _document.IsArchive ? 2 : 1,
                DefaultExt = _document.IsArchive ? FileTypes.Archive : FileTypes.Database,
                AddExtension = true,
                OverwritePrompt = true,
                InitialDirectory = GetInitialDialogDirectory(),
                FileName = FileTypes.NameToOffer(_document.FilePath != null ? _document.Name : "Untitled" + FileTypes.Database)
            };

            if (dialog.ShowDialog(this) != DialogResult.OK) return false;

            return _document.IsForeign && _document.IsFile(dialog.FileName) ? SaveForeignFile() : WriteDocument(dialog.FileName);
        }

        private bool CloseDocument()
        {
            if (!_document.IsOpen) return true;
            if (!ConfirmDiscardOrSave()) return false;

            ShowDocument(Document.Closed());
            return true;
        }

        private bool ConfirmDiscardOrSave()
        {
            if (!_document.IsOpen) return true;
            if (!IsTextViewActive)
                _grid.CommitEdit();
            if (!_document.IsDirty) return true;

            var result = MessageBox.Show(
                this,
                $"Save changes to \"{_document.Name}\"?",
                "Unsaved changes",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Warning);

            return result switch
            {
                DialogResult.Yes => SaveDocument(),
                DialogResult.No => true,
                _ => false
            };
        }

        private bool CommitActiveViewToModel()
        {
            if (!_document.IsOpen) return true;
            if (IsTextViewActive)
                return SyncTextToModelIfDirty();

            _grid.CommitEdit();
            return true;
        }

        private bool SyncTextToModelIfDirty()
        {
            if (!_textDirty) return true;
            if (_tableTabs.SelectedTab is not { Tag: GridModel currentModel } selectedTab)
            {
                _textDirty = false;
                return true;
            }

            try
            {
                var updatedModel = GridTomlSerializer.Deserialize(_textEditor.Text, currentModel);
                bool redrawText = false;
                RunReversibly("text edit", () =>
                {
                    _document.Replace(currentModel, updatedModel);
                    selectedTab.Tag = updatedModel;
                    bool rearranged = updatedModel.ArrangeRows();
                    _grid.Model = updatedModel;
                    _textDirty = false;
                    redrawText = RowIds.Ensure(updatedModel) || rearranged;
                }, refreshText: false); // the caret stays where it is
                // If the text view stays open (e.g. on save), it has to show the new IDs, or applying it again
                // after a further edit would generate different ones. It shows the rows in their order too.
                if (redrawText && IsTextViewActive)
                    RefreshTextViewInPlace();
                return true;
            }
            catch (Exception ex) when (ex is CsTomlSerializeException or CsTomlException or FormatException)
            {
                MessageBox.Show(this,
                    $"The text can't be read as a table:\n{GridTomlSerializer.FormatErrorMessage(ex)}",
                    "Text view",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return false;
            }
        }

        private void RefreshTextViewFromModel()
        {
            _suppressTextChanged = true;
            try
            {
                if (!_document.IsOpen || CurrentModel is not { } model)
                {
                    _textEditor.Text = string.Empty;
                    _textEditor.ReadOnly = true;
                }
                else
                {
                    _textEditor.ReadOnly = false;
                    // Looking at the text changes nothing: a table without IDs gets them when text is applied, or on saving.
                    _textEditor.Text = GridTomlSerializer.Serialize(model);
                    _textEditor.SelectionStart = 0;
                    _textEditor.SelectionLength = 0;
                }
                _textDirty = false;
            }
            finally
            {
                _suppressTextChanged = false;
            }
        }

        /// <summary>
        /// Shows the table's text again after IDs were added to it, with the caret still in the same row. An ID is the last
        /// line of a row, so within the row nothing before it moves.
        /// </summary>
        private void RefreshTextViewInPlace()
        {
            const string rowStart = "[[rows]]";
            string before = _textEditor.Text;
            int caret = _textEditor.SelectionStart, start = 0, rows = 0;
            for (int i = 0; (i = before.IndexOf(rowStart, i, StringComparison.Ordinal)) >= 0 && i <= caret; i += rowStart.Length)
            {
                start = i;
                rows++;
            }

            RefreshTextViewFromModel();
            string after = _textEditor.Text;
            int at = 0;
            for (int n = 0; n < rows; n++)
            {
                int next = after.IndexOf(rowStart, n == 0 ? 0 : at + rowStart.Length, StringComparison.Ordinal);
                if (next < 0) break;
                at = next;
            }
            _textEditor.Select(Math.Min(at + caret - start, after.Length), 0);
            _textEditor.ScrollToCaret();
        }

        private void FocusActiveView()
        {
            if (IsTextViewActive)
                _textEditor.Focus();
            else
                _grid.Focus();
        }

        private void CreateNewTable()
        {
            if (!_document.IsOpen) return;
            if (!CommitActiveViewToModel()) return;

            RunReversibly("new table", () => AddTable(_document.UnusedName(), CreateBlankSheetModel(), select: true));
            FocusActiveView();
        }

        private void DeleteTable(int index)
        {
            if (!_document.IsOpen || index < 0 || index >= _tableTabs.TabCount) return;

            var tab = _tableTabs.Tabs[index];
            var model = tab.Tag as GridModel;

            bool selected = index == _tableTabs.SelectedIndex;
            // Deleting another table redraws the Text view, so text not yet applied to this one goes in first.
            if (!selected && !CommitActiveViewToModel()) return;
            if (selected && !IsTextViewActive)
                _grid.CommitEdit();

            // Always asked: a whole table is a lot to lose, and the Text view has no Ctrl+Z for it.
            string question = model != null && TableHasData(model)
                ? $"Delete table \"{tab.Name}\" and all its data?"
                : $"Delete table \"{tab.Name}\"?";
            if ((model?.CountLinkColumnsHere() ?? 0) > 0)
                question += $"\n\nOther columns link to \"{tab.Name}\" and will be broken.";
            if (MessageBox.Show(this, question, "Delete table", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            // Text not applied to the table being deleted goes with it.
            if (selected)
                _textDirty = false;

            string name = tab.Name;
            RunReversibly($"delete table \"{name}\"", () =>
            {
                // Looked up again: applying the text above can replace a model, but not move a tab.
                _document.Remove((GridModel)_tableTabs.Tabs[index].Tag!);
                _tableTabs.RemoveTabAt(index);
            });
            FocusActiveView();
            _hint.Text = IsTextViewActive
                ? $"Deleted table \"{name}\"."
                : $"Deleted table \"{name}\". Ctrl+Z brings it back.";
        }

        private void PromptAndInsertColumn(int insertIndex, string title)
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;

            insertIndex = Math.Clamp(insertIndex, 0, model.ColumnCount);
            var choice = ColumnDialog.Prompt(this, model, -1, title, SuggestNewColumnName(model),
                candidate => ValidateColumnName(model, candidate, existingIndex: -1));
            if (choice == null) return;

            RunReversibly($"add column \"{choice.Name}\"", () =>
            {
                model.InsertColumn(insertIndex, choice.Name);
                ApplyColumnChoice(model, insertIndex, choice);
                AddOtherEnd(model, choice);
            });
            _grid.SelectColumn(insertIndex);
            FocusActiveView();
            AskForOrder(model, model.Columns[insertIndex].Formula);
        }

        private void PromptColumnSettings(int columnIndex)
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            if (columnIndex < 0 || columnIndex >= model.ColumnCount) return;

            var before = model.Columns[columnIndex];
            var choice = ColumnDialog.Prompt(this, model, columnIndex, $"Column Settings - {before.Header}", before.Header,
                candidate => ValidateColumnName(model, candidate, existingIndex: columnIndex));
            if (choice == null) return;

            bool renamed = !string.Equals(choice.Name, before.Header, StringComparison.Ordinal);
            bool changed = renamed || choice.Format != before.Format || choice.Formula != before.Formula ||
                           choice.Default != before.Default || !choice.KeepExceptions;
            if (!changed) return;

            RunReversibly(renamed ? $"rename column \"{before.Header}\"" : $"settings of column \"{before.Header}\"", () =>
            {
                // A formula or default left as it was is taken after the rename, which may have rewritten it.
                if (renamed) model.RenameColumn(columnIndex, choice.Name);
                var after = model.Columns[columnIndex];
                if (choice.Formula == before.Formula) choice = choice with { Formula = after.Formula };
                if (choice.Default == before.Default) choice = choice with { Default = after.Default };

                ApplyColumnChoice(model, columnIndex, choice);
                AddOtherEnd(model, choice);
            });
            FocusActiveView();
            if (choice.Formula != before.Formula) AskForOrder(model, model.Columns[columnIndex].Formula);
        }

        /// <summary>Gives a column the name typed in its header. False if it can't have it, once the user has been told why.</summary>
        private bool RenameColumn(int column, string name)
        {
            if (CurrentModel is not { } model || column >= model.ColumnCount) return true;
            var before = model.Columns[column];
            string? error = ValidateColumnName(model, name, existingIndex: column);
            if (error == null && model.IsChips(column) && (GridModel.IsNameColumn(name) || RowIds.IsIdColumn(name)))
                error = "The Name and ID columns can't be links.";
            if (error == null && RowIds.IsIdColumn(name) &&
                (before.Formula != null || before.Default is { } start && !FormulaSyntax.IsFormula(start)))
                error = "The ID column can't follow a formula or start with fixed text.";
            if (error != null)
            {
                MessageBox.Show(this, error, "Rename column", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            RunReversibly($"rename column \"{before.Header}\"", () => model.RenameColumn(column, name));
            return true;
        }

        /// <summary>Adds, to the table just linked to, the column listing the rows that link there.</summary>
        private void AddOtherEnd(GridModel model, ColumnChoice choice)
        {
            // Links are by ID, so the rows that can be linked to need theirs.
            if (choice.Format is { IsLink: true } wanted && model.LinkTargetNamed(wanted.Format) is { } linked)
                RowIds.Ensure(linked);
            if (choice.OtherEnd is not { } name || choice.Format is not { IsLink: true } format) return;
            int link = model.ResolveColumn(choice.Name);
            var target = model.LinkTarget(link);
            string via = model.Columns[link].Header; // the insert below moves columns if the table links to itself
            if (target == null) return;

            int at = target.IdColumn == target.ColumnCount - 1 && target.IdColumn >= 0 ? target.IdColumn : target.ColumnCount;
            target.InsertColumn(at, name);
            target.SetColumnFormat(at, ColumnFormat.Backlinks(model.TableName, via));
            RowIds.Ensure(target); // the links to it are by ID
        }

        private static void ApplyColumnChoice(GridModel model, int column, ColumnChoice choice)
        {
            model.SetColumnFormat(column, choice.Format);
            model.SetColumnRules(column, choice.Formula, choice.Default, choice.KeepExceptions, choice.WriteIntoFollowers);
        }

        private void DeleteColumn(int columnIndex)
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            if (columnIndex < 0 || columnIndex >= model.ColumnCount) return;

            if (model.ColumnCount <= 1)
            {
                MessageBox.Show(
                    this,
                    "This is the table's only column. Delete the table instead.",
                    "Delete column",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            string columnName = model.Columns[columnIndex].Header;
            if (columnIndex == model.NameColumn && model.CountLinkColumnsHere() > 0)
            {
                MessageBox.Show(this, "Other columns link to this table, so it needs its Name column.", "Delete column",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var uses = model.CountUsesOf(columnIndex);
            if (ColumnHasData(model, columnIndex) || uses.Any)
            {
                string message = $"Delete column \"{columnName}\" and all its values?";
                void Warn(int count, string one, string many)
                {
                    if (count > 0) message += "\n\n" + (count == 1 ? $"1 {one} until it is fixed." : $"{count:N0} {many} until they are fixed.");
                }
                Warn(uses.Cells, "formula cell refers to this column and will show #NAME?", "formula cells refer to this column and will show #NAME?");
                Warn(uses.Rules, "column's formula or default refers to this column and won't work", "columns' formulas or defaults refer to this column and won't work");
                Warn(uses.Validations, "validation refers to this column and will fail", "validations refer to this column and will fail");
                Warn(uses.Values, "value refers to this column and will show #NAME?", "values refer to this column and will show #NAME?");
                Warn(uses.Functions, "function looks up this column and won't work", "functions look up this column and won't work");
                Warn(uses.Charts, "chart draws this column or goes by it and will stop working", "charts draw this column or go by it and will stop working");
                Warn(uses.OtherTables, "formula in another table looks up this column and won't work", "formulas in other tables look up this column and won't work");

                var confirm = MessageBox.Show(
                    this,
                    message,
                    "Delete column",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (confirm != DialogResult.Yes) return;
            }

            RunReversibly($"delete column \"{columnName}\"", () => model.RemoveColumn(columnIndex));
            _hint.Text = IsTextViewActive
                ? $"Deleted column \"{columnName}\"."
                : $"Deleted column \"{columnName}\". Ctrl+Z brings it back.";
        }

        private void Grid_ColumnContextMenuRequested(object? sender, ColumnContextMenuEventArgs e)
        {
            if (!_document.IsOpen || CurrentModel is not { } model)
                return;

            _gridContextMenu.Items.Clear();

            if (e.RowIndex >= 0)
            {
                AddRowMenuItems(_gridContextMenu.Items, model, onRow: true);
                if (e.ColumnIndex < 0) // the row number: only row commands
                {
                    _gridContextMenu.Show(_grid, e.Location);
                    return;
                }
                _gridContextMenu.Items.Add(new ToolStripSeparator());
                if (e.ColumnIndex < model.ColumnCount && _grid.EditsAsText)
                {
                    _gridContextMenu.Items.Add(new ToolStripMenuItem("Edit Cell in Window...", null, (_, _) => EditCellInWindow())
                        { ShortcutKeyDisplayString = "Ctrl+F2" });
                    _gridContextMenu.Items.Add(new ToolStripSeparator());
                }
            }

            if (e.ColumnIndex >= 0 && e.ColumnIndex < model.ColumnCount)
            {
                int col = e.ColumnIndex;
                string colName = model.Columns[col].Header;

                _gridContextMenu.Items.Add(new ToolStripMenuItem("Insert Column Before...", null,
                    (_, _) => PromptAndInsertColumn(col, "Insert Column Before")));
                _gridContextMenu.Items.Add(new ToolStripMenuItem("Insert Column After...", null,
                    (_, _) => PromptAndInsertColumn(col + 1, "Insert Column After")));
                _gridContextMenu.Items.Add(new ToolStripMenuItem("Add Column...", null,
                    (_, _) => PromptAndInsertColumn(model.ColumnCount, "Add Column")));
                _gridContextMenu.Items.Add(new ToolStripMenuItem("Rename Column", null, (_, _) => _grid.BeginRename(col)));
                _gridContextMenu.Items.Add(new ToolStripMenuItem("Column Settings...", null,
                    (_, _) => PromptColumnSettings(col)));
                if (e.RowIndex >= 0 && e.RowIndex < model.RowCount)
                    foreach (var item in model.LinkItems(e.RowIndex, col).Where(i => i.Row >= 0).Take(12))
                        _gridContextMenu.Items.Add(new ToolStripMenuItem("Go to " + item.Text.Replace("&", "&&"), null,
                            (_, _) => _grid.Follow(item)));
                if (e.RowIndex >= 0 && e.RowIndex < model.RowCount && model.IsException(e.RowIndex, col))
                    _gridContextMenu.Items.Add(new ToolStripMenuItem("Use Column Formula", null,
                        (_, _) => { _grid.SelectCell(e.RowIndex, col); _grid.UseColumnFormula(); }));
                _gridContextMenu.Items.Add(new ToolStripMenuItem("Total This Column", null,
                    (_, _) => TotalColumn(col)));
                // of all the columns selected, when this is one of them
                var (_, left, right) = _grid.SelectedCells();
                _gridContextMenu.Items.Add(new ToolStripMenuItem("Chart...", null, (_, _) =>
                    NewChart(col >= left && col <= right ? Enumerable.Range(left, right - left + 1).ToList() : new[] { col })));
                if (model.CheckExtractable(col) == null)
                    _gridContextMenu.Items.Add(new ToolStripMenuItem("Make a Table from This Column...", null,
                        (_, _) => MakeTableFromColumn(col)));
                AddLinkSummaryItems(_gridContextMenu.Items, model, col);
                _gridContextMenu.Items.Add(new ToolStripSeparator());
                AddViewMenuItems(_gridContextMenu.Items, model, col);
                _gridContextMenu.Items.Add(new ToolStripSeparator());

                var deleteItem = new ToolStripMenuItem($"Delete Column \"{colName.Replace("&", "&&")}\"", null,
                    (_, _) => DeleteColumn(col))
                {
                    Enabled = model.ColumnCount > 1
                };
                _gridContextMenu.Items.Add(deleteItem);
            }
            else
            {
                if (!e.IsHeader)
                    AddRowMenuItems(_gridContextMenu.Items, model, onRow: false);
                _gridContextMenu.Items.Add(new ToolStripMenuItem("Add Column...", null,
                    (_, _) => PromptAndInsertColumn(model.ColumnCount, "Add Column")));
            }

            _gridContextMenu.Show(_grid, e.Location);
        }

        /// <summary>
        /// Commits the active view first (applying the text replaces the model, and can show a syntax
        /// error), then returns the selected table's model. False if there is no table or the text is invalid.
        /// </summary>
        private bool TryCommitAndGetActiveModel(out GridModel model)
        {
            model = null!;
            if (!_document.IsOpen || CurrentModel == null)
                return false;
            if (!CommitActiveViewToModel())
                return false;
            if (CurrentModel is not { } currentModel)
                return false;

            model = currentModel;
            return true;
        }

        private static string SuggestNewColumnName(GridModel model)
        {
            for (int i = 1; ; i++)
            {
                string candidate = $"Column{i}";
                if (!ColumnExists(model, candidate, excludeIndex: -1) && !model.HasValue(candidate))
                    return candidate;
            }
        }

        private static string? ValidateColumnName(GridModel model, string candidate, int existingIndex)
        {
            if (existingIndex >= 0 && existingIndex == model.NameColumn && !GridModel.IsNameColumn(candidate.Trim()) &&
                model.CountLinkColumnsHere() > 0)
                return "Other columns link to this table, so it needs its Name column.";
            if (string.IsNullOrWhiteSpace(candidate))
                return "Column name cannot be empty.";
            if (ColumnExists(model, candidate, excludeIndex: existingIndex))
                return $"A column named \"{candidate}\" already exists.";
            if (model.HasValue(candidate))
                return $"A value is already named \"{candidate}\".";
            return null;
        }

        private static bool ColumnExists(GridModel model, string name, int excludeIndex)
        {
            for (int c = 0; c < model.ColumnCount; c++)
            {
                if (c != excludeIndex && string.Equals(model.Columns[c].Header, name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool TableHasData(GridModel model)
        {
            if (model.ValueDefinitions.Count > 0) return true;
            for (int r = 0; r < model.RowCount; r++)
            {
                for (int c = 0; c < model.ColumnCount; c++)
                {
                    // IDs are filled in automatically, so on their own they don't count as data.
                    if (model.ColumnCount > 1 && RowIds.IsIdColumn(model.Columns[c].Header) && Guid.TryParse(model.GetCell(r, c), out _))
                        continue;
                    if (!string.IsNullOrEmpty(model.GetCell(r, c)))
                        return true;
                }
            }
            return false;
        }

        private static bool ColumnHasData(GridModel model, int columnIndex)
        {
            for (int r = 0; r < model.RowCount; r++)
            {
                if (!string.IsNullOrEmpty(model.GetSource(r, columnIndex)))
                    return true;
            }
            return false;
        }

        private void OpenSqlDialog()
        {
            if (!_document.IsOpen || !CommitActiveViewToModel()) return;

            try
            {
                ExecuteSqlQuietly();
                using var snapshot = _document.CreateSqlSnapshot();
                using var dialog = new SqlQueryDialog(snapshot, SaveAsReport);
                dialog.ShowDialog(this);
            }
            catch (Exception ex) when (ex is SQLiteException or IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, $"Could not create the SQL snapshot:\n{ex.Message}", "SQL snapshot error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>Runs the SQL() queries. Their answers are shown, not stored, so the document is not changed.</summary>
        private void ExecuteSql()
        {
            if (!_document.IsOpen || !CommitActiveViewToModel()) return;

            SqlExecutionResult result;
            try
            {
                Cursor.Current = Cursors.WaitCursor;
                result = SqlExecution.Run(_document.Tables);
            }
            catch (SQLiteException ex)
            {
                MessageBox.Show(this, $"Could not run the queries:\n{ex.Message}", "Run SQL",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            finally
            {
                Cursor.Current = Cursors.Default;
            }

            if (IsTextViewActive)
                RefreshTextViewFromModel();
            UpdateStatus();

            if (result.Queries == 0)
                MessageBox.Show(this, "There are no SQL() formulas to run.", "Run SQL",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            else
                _hint.Text = result.Describe();
        }

        private bool WriteDocument(string path, bool overwriteChanges = false)
        {
            try
            {
                // Before any other question. Saving looks once more, in case it changes while those are being answered.
                if (!overwriteChanges && _document.IsFile(path) && _document.HasFileChanged()) return SaveChangedFile(path);
                // Another program's own file is left as it is.
                if (!PutTablesInOrder(ask: !(_document.IsForeign && _document.IsFile(path)))) return false;
                EnsureRowIds();
                if (!ConfirmSaveDespiteFailures()) return false;
                _document.Save(path, overwriteChanges);
                RememberFile(path);
                UpdateFileUiState();
                return true;
            }
            catch (FileChangedException)
            {
                return SaveChangedFile(path);
            }
            catch (Exception ex) when (ex is SQLiteException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                MessageBox.Show(this, $"Could not save the file:\n{ex.Message}", "Save error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        /// <summary>Save, when another window or program has saved the file since it was opened here: asks whose changes to keep.</summary>
        private bool SaveChangedFile(string path)
        {
            var copy = new TaskDialogButton("Save a Copy...");
            var overwrite = new TaskDialogButton("Overwrite");
            var choice = Ask($"{_document.Name} has changed since you opened it",
                "Another window or program has saved it. Saving now would replace those changes with yours.\n\n" +
                "Save a copy to keep both.", copy, overwrite, TaskDialogButton.Cancel);

            if (choice == copy) return SaveCopy();
            return choice == overwrite && WriteDocument(path, overwriteChanges: true);
        }

        /// <summary>When any table fails a validation, asks whether to save it all the same.</summary>
        private bool ConfirmSaveDespiteFailures()
        {
            const int maxLines = 12;
            var lines = _document.Tables
                .SelectMany(t => t.Model.GetValidationReport().Failures.Select(f => $"{t.Name} - {f.Describe()}"))
                .ToList();
            if (lines.Count == 0) return true;

            string list = string.Join("\n", lines.Take(maxLines));
            if (lines.Count > maxLines) list += $"\n...and {lines.Count - maxLines} more.";
            return MessageBox.Show(this, $"Some validations are not met:\n\n{list}\n\nSave anyway?", "Validation",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        /// <summary>Gives every table its ID column and values before it is written.</summary>
        private void EnsureRowIds()
        {
            if (!_document.EnsureRowIds()) return;
            if (IsTextViewActive)
                RefreshTextViewInPlace();
            UpdateStatus();
        }

        /// <summary>Opens this document in the window, in place of the one there.</summary>
        private void ShowDocument(Document document)
        {
            DiscardRecovery();
            CloseChartWindows();
            _grid.CancelEdit();
            _grid.ClearUndo();
            _document.DirtyChanged -= UpdateFileUiState;
            _document.CellChanged -= OnCellChanged;
            _document = document;
            _document.DirtyChanged += UpdateFileUiState;
            _document.CellChanged += OnCellChanged;
            ShowTables(selected: 0);
        }

        /// <summary>Makes the tabs those of the document's tables.</summary>
        private void ShowTables(int selected)
        {
            _updatingTabs = true;
            try
            {
                _grid.CancelEdit();
                _tableTabs.SetTabs(_document.Tables.Select(t => (t.Name, (object?)t.Model)), Math.Max(selected, 0));
                _textDirty = false;
            }
            finally
            {
                _updatingTabs = false;
            }

            ShowSelectedTable();
        }

        /// <summary>Adds a table to the document, and a tab for it.</summary>
        private void AddTable(string name, GridModel table, bool select)
        {
            _document.Add(name, table);
            _tableTabs.AddTab(name, table, select);
        }

        private void GoToRow(string table, int row)
        {
            for (int i = 0; i < _tableTabs.TabCount; i++)
                if (string.Equals(_tableTabs.Tabs[i].Name, table, StringComparison.OrdinalIgnoreCase))
                {
                    _tableTabs.SelectedIndex = i;
                    if (_tableTabs.SelectedIndex == i && !IsTextViewActive)
                    {
                        _grid.SelectCell(row, Math.Max(0, _grid.Model.NameColumn));
                        FocusActiveView();
                    }
                    return;
                }
        }

        private void OnCellChanged(object? sender, CellChangedEventArgs e)
        {
            UpdateStatus();
            if (sender is GridModel model && e.Row < model.RowCount && e.Column < model.ColumnCount)
            {
                AskForOrder(model, model.GetEffectiveSource(e.Row, e.Column), e.Row);
                // Just typed: said once the current cell has moved on, which rewrites the status bar.
                if (_grid.IsEditing && ReferenceEquals(model, _grid.Model) && IsHandleCreated &&
                    LoneColumnHint(model, model.GetEffectiveSource(e.Row, e.Column)) is { } hint)
                    BeginInvoke(() => _hint.Text = hint);
            }
        }

        private static string? LoneColumnHint(GridModel model, string source) =>
            FormulaHelp.DescribeLoneColumn(source, name => model.ResolveColumn(name) >= 0);

        private string GetInitialDialogDirectory()
        {
            return _document.Folder is { } folder && Directory.Exists(folder)
                ? folder
                : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        private void ShowSelectedTable()
        {
            _grid.Model = CurrentModel ?? new GridModel();
            _findFrom = null;
            if (IsTextViewActive)
                RefreshTextViewFromModel();
            else
                _textDirty = false;
            UpdateFileUiState();
            UpdateStatus();
        }

        private void UpdateFileUiState()
        {
            _tableTabs.AllowCreate = _document.IsOpen;
            _formulasPanel.Enabled = _document.IsOpen && CurrentModel != null;

            if (!_document.IsDirty) DiscardRecovery();
            Text = _document.IsOpen ? $"{_document.Name}{(_document.IsDirty ? "*" : "")} - {BaseTitle}" : BaseTitle;
        }

        private void UpdateStatus()
        {
            UpdateStatusText();
            // Greyed out while there is nothing for it to run. Each model caches its answer until it changes.
            _runSqlButton.Enabled = _document.IsOpen && _document.Tables.Any(t => t.Model.UsesSql);
            // Checking is cached by the model, so this costs nothing until something changes.
            _validationBanner.Show(CurrentModel?.GetValidationReport() ?? ValidationReport.Passed);

            // Values are cached by the model too, and the panel only redraws a list that differs.
            RefreshFormulasPanel();
            UpdateOrderBar();
            UpdateFormulaBar();
            RefreshFind();

            // Typing a formula: show how to call the function the caret is in (or that the name isn't a function).
            SignatureHelp? help = null;
            if (_document.IsOpen && _tableTabs.TabCount > 0 && !IsTextViewActive && _grid.IsEditing)
                help = _grid.PickNote != null ? null
                    : FormulaHelp.Describe(_grid.EditText, _grid.EditCaret, _grid.Model.EffectiveFunctionDefinitions);
            ShowHelp(help);
        }

        /// <summary>Shows the signature help in place of the usual hint, or brings the usual hint back when there is none.</summary>
        private void ShowHelp(SignatureHelp? help)
        {
            bool show = help != null;
            _hint.Visible = !show;
            _helpBefore.Visible = show;
            _helpAfter.Visible = show;
            _helpActive.Visible = show && help!.Active.Length > 0;
            if (help == null) return;

            // Non-breaking spaces, so the three pieces keep their spacing where they meet.
            static string Fixed(string text) => text.Replace(' ', '\u00A0');
            _helpBefore.Text = Fixed(help.Before);
            _helpActive.Text = Fixed(help.Active);
            _helpAfter.Text = Fixed(help.After) + "   \u2014   " + help.Summary;
        }

        private void UpdateStatusText()
        {
            if (!_document.IsOpen)
            {
                _position.Text = "No file open";
                _hint.Text = "Choose New or Open on the File menu to get started.";
                return;
            }

            if (_tableTabs.TabCount == 0)
            {
                _position.Text = "No tables";
                _hint.Text = "Click + at the bottom to create a new table.";
                return;
            }

            var model = _grid.Model;
            if (IsTextViewActive)
            {
                _position.Text = $"Text view ({model.RowCount:N0} rows, {model.ColumnCount} columns){(_textDirty ? "   [modified]" : "")}";
                _hint.Text = TextHint;
                return;
            }

            _hint.Text = _grid.IsEditing ? EditingHint : DefaultHint;
            if (model.RowCount == 0 || model.ColumnCount == 0)
            {
                _position.Text = model.ColumnCount > 0 ? $"0 rows, {model.ColumnCount} columns" : "Empty table";
                return;
            }

            var view = model.View;
            string shown = !view.IsActive ? ""
                : view.IsFiltered ? $"   [{view.Count:N0} of {model.RowCount:N0} rows shown]"
                : "   [sorted]";
            if (_grid.HasBlock && !_grid.IsEditing) // what several cells add up to, where one cell shows its formula
            {
                var (rows, left, right) = _grid.SelectedCells();
                _position.Text = (rows.Length == 1 ? $"Row {rows[0] + 1:N0}" : $"{rows.Length:N0} rows") + ", " +
                                 (left == right ? model.Columns[left].Header : $"{right - left + 1:N0} columns") + shown;
                _hint.Text = model.Summarize(rows, left, right).Describe();
                return;
            }

            string column = model.Columns[_grid.CurrentColumn].Header;
            _position.Text = $"Row {_grid.CurrentRow + 1:N0}, {column}{(_grid.IsEditing ? "   [editing]" : "")}{shown}";

            if (_grid.PickNote is { } note)
                _hint.Text = note;
            else if (_grid.CanPick)
                _hint.Text = "Click a cell to use it in the formula, or type a column's name.   Esc: cancel";
            else if (FormulaHint(model) is { } formulaHint)
                _hint.Text = formulaHint;
        }

        /// <summary>
        /// For a formula cell that isn't being edited: what went wrong if it shows an error, or which other rows it reads. The
        /// formula itself is in the formula bar.
        /// </summary>
        private string? FormulaHint(GridModel model)
        {
            int row = _grid.CurrentRow, column = _grid.CurrentColumn;
            if (_grid.IsEditing || !model.IsFormula(row, column)) return null;

            if (model.IsWaiting(row, column)) return "Not run yet: choose Data > Run SQL (F9)";
            if (model.GetCellError(row, column) is { } error) return $"{model.GetCell(row, column)}  {error}";
            return LoneColumnHint(model, model.GetEffectiveSource(row, column)) ?? model.DescribeSources(row, column);
        }

        private static GridModel CreateBlankSheetModel()
        {
            const int columnCount = 10;
            const int rowCount = 100;

            var model = new GridModel();
            model.BeginUpdate();
            for (int c = 0; c < columnCount; c++)
                model.AddColumn($"Column{c + 1}", 12); // not A, B, C: that would promise cells called A1

            var emptyRow = new string[columnCount];
            for (int r = 0; r < rowCount; r++)
                model.AddRow(emptyRow);
            model.EndUpdate();
            return model;
        }
    }
}
