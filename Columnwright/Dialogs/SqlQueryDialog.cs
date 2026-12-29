using System.Data;
using System.Data.SQLite;
using System.Text;
using System.Text.RegularExpressions;

namespace Columnwright;

internal sealed class SqlQueryDialog : Form
{
    private readonly SQLiteConnection _connection;
    private readonly TextBox _sqlEditor;
    private readonly TabControl _results;
    private readonly Label _status;
    private readonly Button _chart = new() { AutoSize = true, MinimumSize = new Size(90, 28) };
    private string _ran = string.Empty; // the text whose results are shown
    private readonly Font _sqlFont = Theme.CreateMonoFont();

    private const string StarterQuery = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name;";

    private AiRequestBar _ai = null!; // made with the window
    private CancellationTokenSource? _asking;

    public SqlQueryDialog(SQLiteConnection connection, Func<IWin32Window, string, bool> saveAsReport)
    {
        _connection = connection;

        Text = "Query with SQL (works on a copy)";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        KeyPreview = true;
        MinimumSize = new Size(640, 540);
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
        _chart.Click += (_, _) => ChooseChart();
        _results.SelectedIndexChanged += (_, _) => UpdateChartButton();
        UpdateChartButton();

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
            ColumnCount = 5,
            RowCount = 1,
            Padding = new Padding(0, 4, 0, 0)
        };
        commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        commandBar.Controls.Add(executeButton, 0, 0);
        commandBar.Controls.Add(_status, 1, 0);
        commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        commandBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        commandBar.Controls.Add(_chart, 2, 0);
        commandBar.Controls.Add(saveButton, 3, 0);
        commandBar.Controls.Add(closeButton, 4, 0);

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
            _results.SelectedIndex = 0; // the tables, to begin with
        };
        FormClosed += (_, _) => _asking?.Cancel();
        Disposed += (_, _) => _sqlFont.Dispose();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F5 || keyData == (Keys.Control | Keys.Enter))
        {
            ExecuteSql();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void ExecuteSql()
    {
        // A reply pasted from an assistant may come wrapped in Markdown.
        if (Regex.IsMatch(_sqlEditor.Text, "^```", RegexOptions.Multiline))
            PutQuery(SqlAssistant.ExtractSql(Reports.WithoutDictionary(_sqlEditor.Text)));

        if (string.IsNullOrWhiteSpace(_sqlEditor.Text))
        {
            _status.Text = "Enter a SQL statement to run.";
            _status.ForeColor = Theme.ErrorText;
            return;
        }

        int shown = Math.Max(1, _results.SelectedIndex);
        ClearResults();
        _ran = _sqlEditor.Text;
        try
        {
            int resultCount = 0, affected = -1, statement = -1;
            foreach (var (_, sql, _) in Reports.Split(_ran))
            {
                statement++;
                string? line = ReportCharts.LineOf(sql);
                using var command = _connection.CreateCommand();
                command.CommandText = sql;
                using var reader = command.ExecuteReader();
                do
                {
                    if (reader.FieldCount == 0) continue;
                    string title = $"Result {++resultCount}";
                    var data = Reports.ReadResult(reader);
                    _results.TabPages.Add(new ResultPage(title, data, statement,
                        line == null ? null : ReportCharts.Build(title, line, data)));
                }
                while (reader.NextResult());
                if (reader.RecordsAffected >= 0) affected = Math.Max(affected, 0) + reader.RecordsAffected;
            }

            _status.ForeColor = Theme.MutedText;
            _status.Text = resultCount == 0
                ? affected >= 0 ? $"Executed successfully; {affected:N0} row(s) affected." : "Executed successfully."
                : affected >= 0
                    ? $"{resultCount} result set(s); {affected:N0} row(s) affected."
                    : $"{resultCount} result set(s).";
        }
        catch (SQLiteException ex)
        {
            _status.ForeColor = Theme.ErrorText;
            _status.Text = $"SQL error: {ex.Message}";
        }
        _results.SelectedIndex = Math.Min(shown, _results.TabPages.Count - 1);
        UpdateChartButton();
    }

    private void UpdateChartButton()
    {
        var page = _results.SelectedTab as ResultPage;
        _chart.Enabled = page != null;
        _chart.Text = page?.Chart == null ? "Char&t..." : "Edit Char&t...";
    }

    /// <summary>Asks for the chart of the result shown, and writes it above the statement that gave it.</summary>
    private void ChooseChart()
    {
        if (_results.SelectedTab is not ResultPage page) return;
        _status.ForeColor = Theme.MutedText;
        if (_sqlEditor.Text != _ran)
        {
            _status.Text = "The SQL has changed since it ran. Press F5 first.";
            return;
        }

        string? line = ReportCharts.LineOf(Reports.Split(_ran)[page.Statement].Sql);
        if (!ResultChartDialog.Choose(this, page.Title, page.Data, line, out string? chosen)) return;

        ChangeText(ReportCharts.Put(_ran, page.Statement, chosen));
        _ran = _sqlEditor.Text;
        page.Chart = chosen == null ? null : ReportCharts.Build(page.Title, chosen, page.Data);
        _status.Text = chosen == null ? "Took out the chart line." : "Added the chart to the SQL. Save as Report keeps it.";
        UpdateChartButton();
    }

    // Replaces only what differs, as typing would, so that Ctrl+Z takes it back.
    private void ChangeText(string text)
    {
        string old = _sqlEditor.Text;
        int same = 0, least = Math.Min(old.Length, text.Length);
        while (same < least && old[same] == text[same]) same++;
        int after = 0;
        while (after < least - same && old[^(after + 1)] == text[^(after + 1)]) after++;

        _sqlEditor.Select(same, old.Length - same - after);
        _sqlEditor.Paste(text[same..^after]);
        _sqlEditor.ScrollToCaret();
    }

    // The editor starts out holding a data dictionary written as "--" comments, followed by a
    // harmless starter query. Because the dictionary is all comments, the text is still valid SQL
    // (F5 works immediately), and because the dialog selects all text on open, Ctrl+C copies the
    // whole dictionary. It holds no values: Copy Prompt adds those if asked.
    private static string BuildEditorText(SQLiteConnection connection)
    {
        try
        {
            var text = new StringBuilder(DataDictionary.Build(connection, includeSamples: false));
            text.AppendLine();
            text.AppendLine(Reports.StarterMarker);
            return text.Append(StarterQuery).ToString();
        }
        catch (SQLiteException)
        {
            return StarterQuery;
        }
    }

    // The rows above the editor that have a query written from a question.
    private AiRequestBar CreateAskRow()
    {
        var (settings, error) = AiSettings.Load(AiSettings.FilePath);
        _ai = new AiRequestBar("Ask a question about your data, such as: total sales by customer",
            AiRequestBar.Notice(settings, error,
                "your question, table and column names, column types, keys and row counts",
                "paste its reply into the SQL box"));
        _ai.Ask.Enabled = settings != null;
        _ai.Ask.Click += async (_, _) =>
        {
            if (_asking != null) _asking.Cancel();
            else if (settings != null) await AskAsync(settings);
        };
        _ai.Copy.Click += (_, _) =>
        {
            if (Compose() is { } asked)
                _ai.CopyPrompt(SqlAssistant.Prompt(asked.Dictionary, asked.Question),
                    "Prompt copied. Paste the reply into the SQL box, check it, then press F5.");
        };
        return _ai;
    }

    // What an assistant is to be told, or null after saying why there is nothing to tell it.
    private (string Dictionary, string Question)? Compose()
    {
        string question = _ai.Request.Text.ReplaceLineEndings(" ").Trim();
        if (question.Length == 0)
        {
            _ai.Say("Type a question first.", failed: true);
            return null;
        }

        try
        {
            return (DataDictionary.Build(_connection, _ai.Samples.Checked), question);
        }
        catch (SQLiteException ex)
        {
            _ai.Say($"SQL error: {ex.Message}", failed: true);
            return null;
        }
    }

    private async Task AskAsync(AiSettings settings)
    {
        if (Compose() is not var (dictionary, question)) return;

        using var asking = new CancellationTokenSource();
        _asking = asking;
        _ai.Asking = true;
        _ai.Waiting("Waiting for the AI's query...");
        try
        {
            var answer = await SqlAssistant.AskAsync(settings, dictionary, question, asking.Token);
            if (IsDisposed || asking.IsCancellationRequested) return;
            if (answer.Sql == null)
            {
                _ai.Say(answer.Error!, failed: true);
                return;
            }

            PutQuery($"-- {question}\r\n{answer.Sql}");
            _ai.Say("Check the query, then press F5 to run it.");
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed) _ai.Say("Stopped.");
        }
        finally
        {
            _asking = null;
            if (!IsDisposed) _ai.Asking = false;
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

    private TabPage CreateSnapshotPage()
    {
        var page = new TabPage("Tables");
        var tables = SqliteTableStore.Load(_connection);
        if (tables.Count == 0)
        {
            page.Controls.Add(new Label
            {
                Text = "There are no tables.",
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