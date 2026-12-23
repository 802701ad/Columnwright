using System.Data;
using System.Data.SQLite;
using System.Globalization;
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
    private const int SampleValueCount = 3;
    private const int SampleValueMaxLength = 40;

    // Set to false if the snapshot holds data you don't want pasted into an LLM.
    private static readonly bool IncludeSampleValues = true;

    private sealed record ColumnInfo(string Name, string Type, bool NotNull, bool PrimaryKey);

    public SqlQueryDialog(SQLiteConnection connection, Func<IWin32Window, string, bool> saveAsReport)
    {
        _connection = connection;

        Text = "Run SQL against saved snapshot";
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
            RowCount = 4,
            Padding = new Padding(8)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
        layout.Controls.Add(new Label { Text = "SQL statements", AutoSize = true, Dock = DockStyle.Fill }, 0, 0);
        layout.Controls.Add(_sqlEditor, 0, 1);
        layout.Controls.Add(commandBar, 0, 2);
        layout.Controls.Add(_results, 0, 3);
        Controls.Add(layout);

        AcceptButton = executeButton;
        CancelButton = closeButton;
        Shown += (_, _) =>
        {
            _sqlEditor.Focus();
            _sqlEditor.SelectAll();
            ExecuteSql();
        };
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
            return BuildDataDictionary(connection) + StarterQuery;
        }
        catch (SQLiteException)
        {
            return StarterQuery;
        }
    }

    private static string BuildDataDictionary(SQLiteConnection connection)
    {
        var objects = new List<(string Name, string Type)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText =
                @"SELECT name, type FROM sqlite_master
                  WHERE type IN ('table', 'view') AND name NOT LIKE 'sqlite\_%' ESCAPE '\'
                  ORDER BY name;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                objects.Add((reader.GetString(0), reader.GetString(1)));
        }

        var text = new StringBuilder();
        text.AppendLine("-- DATA DICTIONARY for a SQLite database.");
        text.AppendLine("-- To get a query from an LLM: paste this whole block, fill in the QUESTION line, and ask for one SQLite query (SQL only).");
        text.AppendLine("-- Rules: use only the tables and columns listed here; double-quote every identifier; values after 'e.g.' are samples, not a full list.");
        text.AppendLine("--");

        foreach (var (name, type) in objects)
        {
            var columns = ReadColumns(connection, name);
            if (columns.Count == 0) continue;

            text.AppendLine($"-- {type.ToUpperInvariant()} {Quote(name)} ({CountRows(connection, name):N0} rows)");

            int nameWidth = columns.Max(c => Quote(c.Name).Length);
            int typeWidth = columns.Max(c => DisplayType(c).Length);
            foreach (var column in columns)
            {
                var notes = new List<string>();
                if (column.PrimaryKey) notes.Add("primary key");
                if (column.NotNull) notes.Add("not null");

                string line = $"--   {Quote(column.Name).PadRight(nameWidth)}  {DisplayType(column).PadRight(typeWidth)}";
                if (notes.Count > 0)
                    line += "  " + string.Join(", ", notes);

                if (IncludeSampleValues)
                {
                    var samples = ReadSamples(connection, name, column.Name);
                    if (samples.Count > 0)
                        line += "  e.g. " + string.Join(", ", samples);
                }

                text.AppendLine(line.TrimEnd());
            }

            foreach (string foreignKey in ReadForeignKeys(connection, name))
                text.AppendLine($"--   foreign key: {foreignKey}");

            text.AppendLine("--");
        }

        text.AppendLine("-- QUESTION: <replace this with what you want to find out>");
        text.AppendLine();
        text.AppendLine(Reports.StarterMarker);
        return text.ToString();
    }

    private static List<ColumnInfo> ReadColumns(SQLiteConnection connection, string table)
    {
        var columns = new List<ColumnInfo>();
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({Quote(table)});";
        using var reader = command.ExecuteReader();
        int nameOrdinal = reader.GetOrdinal("name");
        int typeOrdinal = reader.GetOrdinal("type");
        int notNullOrdinal = reader.GetOrdinal("notnull");
        int pkOrdinal = reader.GetOrdinal("pk");
        while (reader.Read())
        {
            columns.Add(new ColumnInfo(
                reader.GetString(nameOrdinal),
                reader.IsDBNull(typeOrdinal) ? "" : reader.GetString(typeOrdinal),
                reader.GetInt32(notNullOrdinal) != 0,
                reader.GetInt32(pkOrdinal) > 0));
        }
        return columns;
    }

    private static List<string> ReadForeignKeys(SQLiteConnection connection, string table)
    {
        var keys = new List<string>();
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA foreign_key_list({Quote(table)});";
        using var reader = command.ExecuteReader();
        int targetTable = reader.GetOrdinal("table");
        int fromColumn = reader.GetOrdinal("from");
        int toColumn = reader.GetOrdinal("to");
        while (reader.Read())
        {
            string reference = Quote(reader.GetString(targetTable));
            if (!reader.IsDBNull(toColumn))
                reference += "." + Quote(reader.GetString(toColumn));
            keys.Add($"{Quote(reader.GetString(fromColumn))} -> {reference}");
        }
        return keys;
    }

    private static long CountRows(SQLiteConnection connection, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {Quote(table)};";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static List<string> ReadSamples(SQLiteConnection connection, string table, string column)
    {
        var samples = new List<string>();
        using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT DISTINCT {Quote(column)} FROM {Quote(table)} WHERE {Quote(column)} IS NOT NULL LIMIT {SampleValueCount};";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            samples.Add(FormatSample(reader.GetValue(0)));
        return samples;
    }

    private static string FormatSample(object value)
    {
        switch (value)
        {
            case string s:
                s = s.Replace('\r', ' ').Replace('\n', ' ');
                if (s.Length > SampleValueMaxLength)
                    s = s[..SampleValueMaxLength] + "...";
                return "'" + s.Replace("'", "''") + "'";
            case byte[]:
                return "<blob>";
            default:
                return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        }
    }

    private static string DisplayType(ColumnInfo column) =>
        string.IsNullOrWhiteSpace(column.Type) ? "ANY" : column.Type.ToUpperInvariant();

    private static string Quote(string identifier) =>
        "\"" + identifier.Replace("\"", "\"\"") + "\"";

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