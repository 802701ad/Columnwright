using System.Data.SQLite;
using System.Text;

namespace Columnwright;

/// <summary>Picks a saved report, runs it, and charts or exports what it gave.</summary>
internal sealed class ReportsDialog : Form
{
    private readonly Func<SQLiteConnection> _openData;
    private readonly string _exportDirectory;
    private readonly ListBox _list = new() { Dock = DockStyle.Fill, IntegralHeight = false, DisplayMember = nameof(SavedReport.Name) };
    private readonly Label _description = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label _status = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly TabControl _results = new() { Dock = DockStyle.Fill };
    private readonly Button _csv = new() { Text = "Save Tab as &CSV...", AutoSize = true, MinimumSize = new Size(90, 28) };
    private readonly Button _html = new() { Text = "Save Report as &HTML...", AutoSize = true, MinimumSize = new Size(90, 28) };
    private readonly Button _chart = new() { AutoSize = true, MinimumSize = new Size(90, 28) };
    private readonly Func<IWin32Window, SavedReport, string, bool> _save;
    private SavedReport? _report;
    private bool _loading;
    private ReportRun? _run;

    /// <param name="openData">Gives a fresh copy of the data for each run.</param>
    /// <param name="save">Gives a report other SQL; false if that couldn't be done.</param>
    public ReportsDialog(IReadOnlyList<SavedReport> reports, Func<SQLiteConnection> openData, string exportDirectory,
        Func<IWin32Window, SavedReport, string, bool> save)
    {
        _save = save;
        _openData = openData;
        _exportDirectory = exportDirectory;

        Text = "Reports";
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        MinimumSize = new Size(680, 420);
        ClientSize = new Size(960, 620);

        var run = new Button { Text = "&Run again (F5)", AutoSize = true, MinimumSize = new Size(90, 28) };
        run.Click += (_, _) => RunSelected();
        var close = new Button { Text = "Close", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(75, 28) };
        _csv.Click += (_, _) => SaveCsv();
        _html.Click += (_, _) => SaveHtml();
        _chart.Click += (_, _) => ChooseChart();
        _results.SelectedIndexChanged += (_, _) => UpdateButtons();
        CancelButton = close;

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        buttons.Controls.AddRange(new Control[] { run, _chart, _csv, _html, close });

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.Controls.Add(_description, 0, 0);
        right.Controls.Add(_results, 0, 1);
        right.Controls.Add(_status, 0, 2);
        right.Controls.Add(buttons, 0, 3);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(8) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(_list, 0, 0);
        layout.Controls.Add(right, 1, 0);
        Controls.Add(layout);

        foreach (var report in reports)
            _list.Items.Add(report);
        _list.SelectedIndexChanged += (_, _) =>
        {
            if (!_loading) RunSelected();
        };
        Shown += (_, _) =>
        {
            _list.Focus();
            if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        };
        UpdateButtons();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F5)
        {
            RunSelected();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void RunSelected()
    {
        if (_list.SelectedItem is not SavedReport report) return;

        _report = report;
        _description.Text = report.Description;
        foreach (TabPage page in _results.TabPages.Cast<TabPage>().ToList())
            page.Dispose();

        try
        {
            Cursor.Current = Cursors.WaitCursor;
            using var data = _openData();
            _run = Reports.Run(data, report.Sql);
        }
        catch (Exception ex) when (ex is SQLiteException or IOException or UnauthorizedAccessException)
        {
            _run = new ReportRun(Array.Empty<ReportResult>(), ex.Message);
        }
        finally
        {
            Cursor.Current = Cursors.Default;
        }

        foreach (var result in _run.Results)
            _results.TabPages.Add(new ResultPage(result.Title, result.Data, result.Statement, result.Chart));

        _status.ForeColor = _run.Error == null ? Theme.MutedText : Theme.ErrorText;
        _status.Text = _run.Error ?? string.Join("; ", _run.Results.Select(r => $"{r.Title}: {r.Data.Rows.Count:N0} row(s)"));
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        _csv.Enabled = _html.Enabled = _run is { Results.Count: > 0 };
        var page = _results.SelectedTab as ResultPage;
        _chart.Enabled = page != null;
        _chart.Text = page?.Chart == null ? "Char&t..." : "Edit Char&t...";
    }

    /// <summary>Asks for the chart of the result shown, and writes it in the report.</summary>
    private void ChooseChart()
    {
        if (_report is not { } report || _results.SelectedTab is not ResultPage page) return;

        string? line = ReportCharts.LineOf(Reports.Split(report.Sql)[page.Statement].Sql);
        if (!ResultChartDialog.Choose(this, page.Title, page.Data, line, out string? chosen)) return;
        string sql = ReportCharts.Put(report.Sql, page.Statement, chosen);
        if (!_save(this, report, sql)) return;

        int tab = _results.SelectedIndex;
        _loading = true;
        _list.Items[_list.SelectedIndex] = report with { Sql = sql };
        _loading = false;
        RunSelected();
        _results.SelectedIndex = Math.Min(tab, _results.TabPages.Count - 1);
        if (_run?.Error == null) _status.Text = "Changed the report. Save the file to keep it.";
    }

    private void SaveCsv()
    {
        int index = _results.SelectedIndex;
        if (_report == null || _run == null || index < 0) return;
        var result = _run.Results[index];
        // with a byte-order mark, so that Excel reads it as UTF-8
        Save($"{_report.Name} - {result.Title}", "csv", "CSV files (*.csv)|*.csv", Reports.ToCsv(result.Data),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private void SaveHtml()
    {
        if (_report == null || _run == null) return;
        Save(_report.Name, "html", "Web pages (*.html)|*.html", Reports.ToHtml(_report, _run, DateTime.Now),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private void Save(string name, string extension, string filter, string text, Encoding encoding)
    {
        using var dialog = new SaveFileDialog
        {
            Filter = filter,
            DefaultExt = extension,
            InitialDirectory = _exportDirectory,
            FileName = string.Join("_", name.Split(Path.GetInvalidFileNameChars())) + "." + extension
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            File.WriteAllText(dialog.FileName, text, encoding);
            _status.ForeColor = Theme.MutedText;
            _status.Text = $"Saved {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Could not write the file:\n{ex.Message}", "Reports", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
