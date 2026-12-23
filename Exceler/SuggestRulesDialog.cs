namespace Exceler;

/// <summary>Has validation rules suggested for a table; the user talks them over and picks the ones to add.</summary>
internal sealed class SuggestRulesDialog : Form
{
    private const int RowsShown = 10;

    private readonly GridModel _model;
    private readonly RuleAssistant? _assistant;
    private readonly TextBox _hint = new()
    {
        Dock = DockStyle.Fill,
        PlaceholderText = "Anything it should know? Such as: these are customer invoices"
    };
    private readonly CheckBox _samples = new() { Text = "Send sample &values too", AutoSize = true };
    private readonly Button _suggest = new() { Text = "&Suggest", AutoSize = true };
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, MultiSelect = false,
        HideSelection = false
    };
    private readonly TextBox _detail = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical
    };
    private readonly Label _status = new() { Dock = DockStyle.Fill, AutoSize = true };
    private readonly TextBox _comment = new()
    {
        Dock = DockStyle.Fill,
        PlaceholderText = "Answer it, or say what's wrong with the selected rule"
    };
    private readonly Button _send = new() { Text = "Se&nd", AutoSize = true, Enabled = false };
    private readonly Button _add = new() { Text = "&Add checked", AutoSize = true, Enabled = false };
    private CancellationTokenSource? _asking;

    /// <summary>The rules to add, when the dialog returns OK.</summary>
    public IReadOnlyList<RuleProposal> Chosen =>
        _list.CheckedItems.Cast<ListViewItem>().Select(i => (RuleProposal)i.Tag!).ToList();

    public SuggestRulesDialog(IReadOnlyList<TableEntry> tables, string tableName)
    {
        _model = tables.First(t => t.Name == tableName).Model;
        var (settings, settingsError) = SqlAssistantSettings.Load(SqlAssistantSettings.FilePath);
        if (settings != null) _assistant = new RuleAssistant(settings, tables, tableName);

        Text = $"Suggest rules for {tableName}";
        ClientSize = new Size(820, 620);
        MinimumSize = new Size(620, 480);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;

        _list.Columns.Add("Rule", LogicalToDeviceUnits(520));
        _list.Columns.Add("On your data", LogicalToDeviceUnits(200));
        _list.SelectedIndexChanged += (_, _) => ShowDetail();
        _list.ItemCheck += (_, e) =>
        {
            // a rule that can't work can't be added
            if (((RuleProposal)_list.Items[e.Index].Tag!).Error != null) e.NewValue = CheckState.Unchecked;
        };
        _list.ItemChecked += (_, _) => _add.Enabled = _asking == null && _list.CheckedItems.Count > 0;

        _suggest.Enabled = _assistant != null;
        _suggest.Click += async (_, _) =>
        {
            if (_asking != null) _asking.Cancel();
            else await AskAsync(cancel => _assistant!.SuggestAsync(_hint.Text, _samples.Checked, cancel));
        };
        _send.Click += async (_, _) =>
        {
            string comment = _comment.Text.Trim();
            if (comment.Length == 0 || _asking != null) return;
            string? about = Selected?.Name;
            await AskAsync(cancel => _assistant!.ReviseAsync(comment, about, cancel));
        };

        var cancelButton = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        _add.Click += (_, _) => DialogResult = DialogResult.OK;
        CancelButton = cancelButton;

        string note = settingsError ??
            $"Sends your column names, column settings, formulas and rules to {new Uri(settings!.Url).Host}. " +
            (settings.MayLog ? "Its free models may log them: don't send personal or confidential data." : "");

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 7, Padding = new Padding(8) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach (var style in new[]
        {
            new RowStyle(SizeType.AutoSize), new RowStyle(SizeType.AutoSize), new RowStyle(SizeType.Percent, 55),
            new RowStyle(SizeType.Percent, 45), new RowStyle(SizeType.AutoSize), new RowStyle(SizeType.AutoSize),
            new RowStyle(SizeType.AutoSize)
        })
            layout.RowStyles.Add(style);

        void Across(Control control, int row)
        {
            layout.Controls.Add(control, 0, row);
            layout.SetColumnSpan(control, 3);
        }

        layout.Controls.Add(_hint, 0, 0);
        layout.Controls.Add(_samples, 1, 0);
        layout.Controls.Add(_suggest, 2, 0);
        Across(new Label { Text = note, AutoSize = true, Dock = DockStyle.Fill, ForeColor = Theme.MutedText }, 1);
        Across(_list, 2);
        Across(_detail, 3);
        Across(_status, 4);
        layout.Controls.Add(_comment, 0, 5);
        layout.SetColumnSpan(_comment, 2);
        layout.Controls.Add(_send, 2, 5);

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.AddRange(new Control[] { cancelButton, _add });
        Across(buttons, 6);
        Controls.Add(layout);

        ActiveControl = _hint;
        FormClosed += (_, _) => _asking?.Cancel();
    }

    private RuleProposal? Selected => _list.SelectedItems.Count == 0 ? null : (RuleProposal)_list.SelectedItems[0].Tag!;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Enter && (_hint.Focused || _comment.Focused))
        {
            if (_asking == null) (_hint.Focused ? _suggest : _send).PerformClick();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private async Task AskAsync(Func<CancellationToken, Task<string?>> ask)
    {
        using var asking = new CancellationTokenSource();
        _asking = asking;
        _suggest.Text = "Cancel";
        _send.Enabled = _add.Enabled = false;
        ShowStatus("Asking, and checking what comes back...", failed: false);
        try
        {
            string? error = await ask(asking.Token);
            if (IsDisposed || asking.IsCancellationRequested) return;
            if (error != null)
            {
                ShowStatus(error + " You can also ask your own assistant with Data > Ask AI.", failed: true);
                return;
            }
            ShowProposals();
            _comment.Clear();
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed) ShowStatus("Cancelled.", failed: false);
        }
        finally
        {
            _asking = null;
            if (!IsDisposed)
            {
                _suggest.Text = "&Suggest";
                _send.Enabled = _list.Items.Count > 0 || _assistant!.Note.Length > 0;
                _add.Enabled = _list.CheckedItems.Count > 0;
            }
        }
    }

    private void ShowProposals()
    {
        var ticked = Chosen.Select(p => (p.Name, p.Formula)).ToHashSet();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var rule in _assistant!.Proposals)
        {
            string result = rule.Error != null ? "Can't be used"
                : rule.TableFails ? "Not met"
                : rule.FailingRows.Count == 0 ? "Met"
                : rule.FailingRows.Count == 1 ? "1 row fails"
                : $"{rule.FailingRows.Count:N0} rows fail";
            var item = new ListViewItem(new[] { rule.Name, result }) { Tag = rule };
            if (rule.Error != null) item.ForeColor = Theme.ErrorText;
            _list.Items.Add(item);
            item.Checked = ticked.Contains((rule.Name, rule.Formula)); // a revised rule is to be looked at again
        }
        _list.EndUpdate();
        _detail.Clear();

        ShowStatus(_assistant.Note.Length > 0 ? _assistant.Note
            : _list.Items.Count == 0 ? "No rules were suggested." : "Check the rules you want.", failed: false);
    }

    // The failing rows are shown from the user's own table; they are not sent anywhere.
    private void ShowDetail()
    {
        if (Selected is not { } rule)
        {
            _detail.Clear();
            return;
        }

        var lines = new List<string> { rule.Name, "", rule.Formula, "", rule.Reason };
        if (rule.Error != null) lines.AddRange(new[] { "", rule.Error });
        if (rule.FailingRows.Count > 0)
        {
            lines.AddRange(new[] { "", "Rows that fail:" });
            foreach (int row in rule.FailingRows.Take(RowsShown))
                lines.Add($"{row + 1}:  " + string.Join(",  ", Enumerable.Range(0, _model.ColumnCount)
                    .Where(c => c != _model.IdColumn)
                    .Select(c => $"{_model.Columns[c].Header} = {_model.GetCell(row, c)}")));
            if (rule.FailingRows.Count > RowsShown) lines.Add($"and {rule.FailingRows.Count - RowsShown:N0} more");
        }
        _detail.Text = string.Join("\r\n", lines);
    }

    private void ShowStatus(string text, bool failed)
    {
        _status.ForeColor = failed ? Theme.ErrorText : Theme.MutedText;
        _status.Text = text;
    }
}
