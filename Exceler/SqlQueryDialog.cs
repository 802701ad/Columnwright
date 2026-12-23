using System.Data;
using System.Data.SQLite;
using System.Text;

namespace Exceler;

internal sealed class SqlQueryDialog : Form
{
    private readonly SQLiteConnection _connection;
    private readonly TextBox _sqlEditor;
    private readonly TabControl _results;
    private readonly Label _status;
    private readonly Font _sqlFont = Theme.CreateMonoFont();

    private const string StarterQuery = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name;";

    // Set to false if the snapshot holds data you don't want pasted into an LLM.
    private static readonly bool IncludeSampleValues = true;

    private readonly TextBox _question = new()
    {
        Dock = DockStyle.Fill,
        PlaceholderText = "Ask a question about your data, such as: total sales by customer"
    };
    private readonly CheckBox _sendSamples = new() { Text = "Send sample &values too", AutoSize = true };
    private readonly Button _askButton = new() { Text = "&Write SQL", AutoSize = true, MinimumSize = new Size(90, 28) };
    private CancellationTokenSource? _asking;

    public SqlQueryDialog(SQLiteConnection connection, Func<IWin32Window, string, bool> saveAsReport)
    {
        _connection = connection;

        Text = "Query with SQL (saved snapshot)";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;
        MinimumSize = new Size(640, 420);
        ClientSize = new Size(900, 620);

        _sqlEditor = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            AcceptsReturn = true,
            AcceptsTab = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = _sqlFont,
            Text = BuildEditorText(connection)
        };

        _results = new TabControl { Dock = DockStyle.Fill };
        _results.TabPages.Add(CreateSnapshotPage());
        _status = new Label
        {
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };

        var executeButton = new Button
        {
            Text = "Run (F5)",
            AutoSize = true,
            MinimumSize = new Size(90, 28)
        };
        executeButton.Click += (_, _) => ExecuteSql();

        var saveButton = new Button
        {
            Text = "Save as &Report...",
            AutoSize = true,
            MinimumSize = new Size(90, 28)
        };
        saveButton.Click += (_, _) =>
        {
            // a selection of part of the text is saved as it is; otherwise the query without the data dictionary
            string selected = _sqlEditor.SelectionLength < _sqlEditor.TextLength ? _sqlEditor.SelectedText.Trim() : string.Empty;
            string sql = selected.Length > 0 ? selected : Reports.WithoutDictionary(_sqlEditor.Text);
            if (sql.Length == 0)
                _status.Text = "Enter a query to save.";
            else if (saveAsReport(this, sql))
                _status.Text = "Saved. Run it from Data > Reports, and save the file to keep it.";
        };

        var closeButton = new Button
        {
            Text = "Close",
            DialogResult = DialogResult.Cancel,
            AutoSize = true,
            MinimumSize = new Size(75, 28)
        };

        var commandBar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Padding = new Padding(0, 4, 0, 0)
        };
        commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        commandBar.Controls.Add(executeButton, 0, 0);
        commandBar.Controls.Add(_status, 1, 0);
        commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        commandBar.Controls.Add(saveButton, 2, 0);
        commandBar.Controls.Add(closeButton, 3, 0);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(8)
        };
        // without this the column grows to fit the note above the editor on one line, past the window's edge
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
        layout.Controls.Add(CreateAskRow(), 0, 0);
        layout.Controls.Add(new Label { Text = "SQL statements", AutoSize = true, Dock = DockStyle.Fill }, 0, 1);
        layout.Controls.Add(_sqlEditor, 0, 2);
        layout.Controls.Add(commandBar, 0, 3);
        layout.Controls.Add(_results, 0, 4);
        Controls.Add(layout);

        AcceptButton = executeButton;
        CancelButton = closeButton;
        Shown += (_, _) =>
        {
            _sqlEditor.Focus();
            _sqlEditor.SelectAll();
            ExecuteSql();
        };
        FormClosed += (_, _) => _asking?.Cancel();
        Disposed += (_, _) => _sqlFont.Dispose();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Enter in the question box asks, rather than pressing the Run button.
        if (keyData == Keys.Enter && _question.Focused)
        {
            if (_asking == null) _askButton.PerformClick();
            return true;
        }
        if (keyData == Keys.F5 || keyData == (Keys.Control | Keys.Enter))
        {
            ExecuteSql();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void ExecuteSql()
    {
        string sql = _sqlEditor.Text.Trim();
        if (sql.Length == 0)
        {
            _status.Text = "Enter a SQL statement to run.";
            _status.ForeColor = Color.FromArgb(185, 35, 35);
            return;
        }

        ClearResults();
        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();

            int resultCount = 0;
            do
            {
                if (reader.FieldCount == 0) continue;

                var table = new DataTable();
                for (int column = 0; column < reader.FieldCount; column++)
                {
                    string name = reader.GetName(column);
                    if (string.IsNullOrEmpty(name)) name = $"Column {column + 1}";
                    string uniqueName = name;
                    int suffix = 2;
                    while (table.Columns.Contains(uniqueName))
                        uniqueName = $"{name} ({suffix++})";
                    table.Columns.Add(uniqueName, typeof(object));
                }

                while (reader.Read())
                {
                    var values = new object[reader.FieldCount];
                    reader.GetValues(values);
                    table.Rows.Add(values);
                }

                var grid = new DataGridView
                {
                    Dock = DockStyle.Fill,
                    ReadOnly = true,
                    AllowUserToAddRows = false,
                    AllowUserToDeleteRows = false,
                    AutoGenerateColumns = true,
                    RowHeadersVisible = false,
                    DataSource = table
                };
                _results.TabPages.Add(new TabPage($"Result {++resultCount}") { Controls = { grid } });
            }
            while (reader.NextResult());

            int affected = reader.RecordsAffected;
            _status.ForeColor = Theme.MutedText;
            _status.Text = resultCount == 0
                ? affected >= 0 ? $"Executed successfully; {affected:N0} row(s) affected." : "Executed successfully."
                : affected >= 0
                    ? $"{resultCount} result set(s); {affected:N0} row(s) affected."
                    : $"{resultCount} result set(s).";
        }
        catch (SQLiteException ex)
        {
            _status.ForeColor = Color.FromArgb(185, 35, 35);
            _status.Text = $"SQL error: {ex.Message}";
        }
    }

    // The editor starts out holding a data dictionary written as "--" comments, followed by a
    // harmless starter query. Because the dictionary is all comments, the text is still valid SQL
    // (F5 works immediately), and because the dialog selects all text on open, Ctrl+C copies the
    // whole dictionary, ready to paste into an LLM along with a question.
    private static string BuildEditorText(SQLiteConnection connection)
    {
        try
        {
            var text = new StringBuilder(DataDictionary.Build(connection, IncludeSampleValues));
            text.AppendLine("-- QUESTION: <replace this with what you want to find out>");
            text.AppendLine();
            text.AppendLine(Reports.StarterMarker);
            return text.Append(StarterQuery).ToString();
        }
        catch (SQLiteException)
        {
            return StarterQuery;
        }
    }

    // The row above the editor that has a query written from a question, without copying and pasting.
    private Control CreateAskRow()
    {
        var (settings, error) = SqlAssistantSettings.Load(SqlAssistantSettings.FilePath);

        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 2,
            Margin = new Padding(0, 0, 0, 6)
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _question.Enabled = _askButton.Enabled = _sendSamples.Enabled = settings != null;
        _askButton.Click += async (_, _) =>
        {
            if (_asking != null) _asking.Cancel();
            else if (settings != null) await AskAsync(settings);
        };

        string warning = settings?.MayLog == true
            ? "Its free models may log them: don't send personal or confidential data. "
            : "";
        var note = new Label
        {
            Text = error ?? $"Sends your question and your table and column names to {new Uri(settings!.Url).Host}. " +
                            warning + "Check the SQL it writes before you run it.",
            AutoSize = true,
            Dock = DockStyle.Fill,
            ForeColor = Theme.MutedText
        };
        row.Controls.Add(_question, 0, 0);
        row.Controls.Add(_sendSamples, 1, 0);
        row.Controls.Add(_askButton, 2, 0);
        row.Controls.Add(note, 0, 1);
        row.SetColumnSpan(note, 3);
        return row;
    }

    private async Task AskAsync(SqlAssistantSettings settings)
    {
        string question = _question.Text.ReplaceLineEndings(" ").Trim();
        if (question.Length == 0)
        {
            ShowStatus("Type a question first.", failed: true);
            return;
        }

        string dictionary;
        try
        {
            dictionary = DataDictionary.Build(_connection, _sendSamples.Checked);
        }
        catch (SQLiteException ex)
        {
            ShowStatus($"SQL error: {ex.Message}", failed: true);
            return;
        }

        using var asking = new CancellationTokenSource();
        _asking = asking;
        _askButton.Text = "Cancel";
        ShowStatus("Asking for a query...", failed: false);
        try
        {
            var answer = await SqlAssistant.AskAsync(settings, dictionary, question, asking.Token);
            if (IsDisposed || asking.IsCancellationRequested) return;
            if (answer.Sql == null)
            {
                ShowStatus(answer.Error!, failed: true);
                MessageBox.Show(this, answer.Error, "Write SQL", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            PutQuery($"-- {question}\r\n{answer.Sql}");
            ShowStatus("Check the query, then press F5 to run it.", failed: false);
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed) ShowStatus("Cancelled.", failed: false);
        }
        finally
        {
            _asking = null;
            if (!IsDisposed) _askButton.Text = "&Write SQL";
        }
    }

    // Replaces the query below the data dictionary, as typing would, so that Ctrl+Z brings the old one back.
    private void PutQuery(string query)
    {
        int marker = _sqlEditor.Text.LastIndexOf(Reports.StarterMarker, StringComparison.Ordinal);
        int start = marker < 0 ? 0 : marker + Reports.StarterMarker.Length;

        _sqlEditor.Focus();
        _sqlEditor.Select(start, _sqlEditor.TextLength - start);
        _sqlEditor.Paste((marker < 0 ? "" : "\r\n") + query); // unlike setting SelectedText, this can be undone
        _sqlEditor.Select(_sqlEditor.TextLength, 0);
        _sqlEditor.ScrollToCaret();
    }

    private void ShowStatus(string text, bool failed)
    {
        _status.ForeColor = failed ? Color.FromArgb(185, 35, 35) : Theme.MutedText;
        _status.Text = text;
    }
    private TabPage CreateSnapshotPage()
    {
        var page = new TabPage("Saved database");
        var tables = SqliteTableStore.Load(_connection);
        if (tables.Count == 0)
        {
            page.Controls.Add(new Label
            {
                Text = "The saved-state snapshot contains no tables.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter
            });
            return page;
        }

        var tableTabs = new TabControl { Dock = DockStyle.Fill };
        foreach (var (name, model) in tables)
        {
            var data = new DataTable();
            for (int column = 0; column < model.ColumnCount; column++)
            {
                string columnName = model.Columns[column].Header;
                string uniqueName = columnName;
                int suffix = 2;
                while (data.Columns.Contains(uniqueName))
                    uniqueName = $"{columnName} ({suffix++})";
                data.Columns.Add(uniqueName, typeof(string));
            }

            for (int row = 0; row < model.RowCount; row++)
            {
                var values = new object[model.ColumnCount];
                for (int column = 0; column < model.ColumnCount; column++)
                    values[column] = model.GetCell(row, column);
                data.Rows.Add(values);
            }

            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = true,
                RowHeadersVisible = false,
                DataSource = data
            };
            tableTabs.TabPages.Add(new TabPage(name) { Controls = { grid } });
        }

        page.Controls.Add(tableTabs);
        return page;
    }

    private void ClearResults()
    {
        while (_results.TabPages.Count > 1)
        {
            TabPage page = _results.TabPages[1];
            _results.TabPages.RemoveAt(1);
            page.Dispose();
        }
    }
}