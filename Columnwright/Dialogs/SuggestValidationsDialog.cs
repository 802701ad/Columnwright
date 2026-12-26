namespace Columnwright;

/// <summary>Has validations suggested for a table; the user talks them over and picks the ones to add.</summary>
internal sealed class SuggestValidationsDialog : Form
{
    private const int RowsShown = 10;

    private readonly GridModel _model;
    private readonly ValidationAssistant _assistant;
    private readonly bool _canAsk; // false if the AI settings can't be used
    private readonly AiRequestBar _ai;
    private readonly Button _paste = new() { Name = "paste", Text = "Paste &Reply", AutoSize = true };
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, MultiSelect = false,
        HideSelection = false
    };
    private readonly TextBox _detail = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical
    };

    private readonly TextBox _comment = new()
    {
        Dock = DockStyle.Fill,
        PlaceholderText = "Answer the AI, or say what's wrong with the selected validation"
    };
    private readonly Button _send = new() { Text = "Se&nd", AutoSize = true, Enabled = false };
    private readonly Button _add = new() { Text = "&Add checked", AutoSize = true, Enabled = false };
    private CancellationTokenSource? _asking;

    /// <summary>The validations to add, when the dialog returns OK.</summary>
    public IReadOnlyList<ValidationProposal> Chosen =>
        _list.CheckedItems.Cast<ListViewItem>().Select(i => (ValidationProposal)i.Tag!).ToList();

    public SuggestValidationsDialog(IReadOnlyList<TableEntry> tables, string tableName)
    {
        _model = tables.First(t => t.Name == tableName).Model;
        var (settings, settingsError) = AiSettings.Load(AiSettings.FilePath);
        _assistant = new ValidationAssistant(settings, tables, tableName);
        _canAsk = settings != null;
        _ai = new AiRequestBar("Optional: anything the AI should know, such as: these are customer invoices",
            AiRequestBar.Notice(settings, settingsError,
                "what you type, column names and settings, formulas, values, validations and other tables' column names",
                "copy its reply, then choose Paste Reply"));
        _ai.AddButton(_paste);

        Text = $"Suggest validations for {tableName}";
        ClientSize = new Size(820, 620);
        MinimumSize = new Size(620, 480);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ShowIcon = false;
        MinimizeBox = false;

        _list.Columns.Add("Validation", LogicalToDeviceUnits(520));
        _list.Columns.Add("On your data", LogicalToDeviceUnits(200));
        _list.SelectedIndexChanged += (_, _) => ShowDetail();
        _list.ItemCheck += (_, e) =>
        {
            // a validation that can't work can't be added
            if (((ValidationProposal)_list.Items[e.Index].Tag!).Error != null) e.NewValue = CheckState.Unchecked;
        };
        _list.ItemChecked += (_, _) => _add.Enabled = _asking == null && _list.CheckedItems.Count > 0;

        _ai.Ask.Enabled = _canAsk;
        _ai.Ask.Click += async (_, _) =>
        {
            if (_asking != null) _asking.Cancel();
            else await AskAsync(cancel => _assistant.SuggestAsync(_ai.Request.Text, _ai.Samples.Checked, cancel));
        };
        _ai.Copy.Click += (_, _) => _ai.CopyPrompt(_assistant.Prompt(_ai.Request.Text, _ai.Samples.Checked),
            "Prompt copied. Copy your assistant's reply, then choose Paste Reply.");
        _paste.Click += (_, _) => PasteReply();
        _send.Click += async (_, _) =>
        {
            string comment = _comment.Text.Trim();
            if (comment.Length == 0 || _asking != null) return;
            string? about = Selected?.Name;
            await AskAsync(cancel => _assistant.ReviseAsync(comment, about, cancel));
        };

        var cancelButton = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        _add.Click += (_, _) => DialogResult = DialogResult.OK;
        CancelButton = cancelButton;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 5, Padding = new Padding(8) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach (var style in new[]
        {
            new RowStyle(SizeType.AutoSize), new RowStyle(SizeType.Percent, 55), new RowStyle(SizeType.Percent, 45),
            new RowStyle(SizeType.AutoSize), new RowStyle(SizeType.AutoSize)
        })
            layout.RowStyles.Add(style);

        void Across(Control control, int row)
        {
            layout.Controls.Add(control, 0, row);
            layout.SetColumnSpan(control, 2);
        }

        Across(_ai, 0);
        Across(_list, 1);
        Across(_detail, 2);
        layout.Controls.Add(_comment, 0, 3);
        layout.Controls.Add(_send, 1, 3);

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.AddRange(new Control[] { cancelButton, _add });
        Across(buttons, 4);
        Controls.Add(layout);

        ActiveControl = _ai.Request;
        FormClosed += (_, _) => _asking?.Cancel();
    }

    private ValidationProposal? Selected => _list.SelectedItems.Count == 0 ? null : (ValidationProposal)_list.SelectedItems[0].Tag!;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Enter && _comment.Focused)
        {
            if (_asking == null) _send.PerformClick();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private async Task AskAsync(Func<CancellationToken, Task<string?>> ask)
    {
        using var asking = new CancellationTokenSource();
        _asking = asking;
        _ai.Asking = true;
        _paste.Enabled = _send.Enabled = _add.Enabled = false;
        _ai.Waiting("Waiting for the AI's validations...");
        try
        {
            string? error = await ask(asking.Token);
            if (IsDisposed || asking.IsCancellationRequested) return;
            if (error != null)
            {
                _ai.Say($"{error} {AiClient.CopyInstead}", failed: true);
                return;
            }
            ShowProposals();
            _comment.Clear();
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed) _ai.Say("Stopped.");
        }
        finally
        {
            _asking = null;
            if (!IsDisposed)
            {
                _ai.Asking = false;
                EnableButtons();
            }
        }
    }

    private void PasteReply()
    {
        string reply;
        try
        {
            reply = Clipboard.GetText();
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            _ai.Say($"Could not use the clipboard: {ex.Message}", failed: true);
            return;
        }

        if (_assistant.Accept(reply) is { } error)
        {
            _ai.Say(error, failed: true);
            return;
        }
        ShowProposals();
        EnableButtons();
    }

    private void EnableButtons()
    {
        _paste.Enabled = true;
        _send.Enabled = _canAsk && (_list.Items.Count > 0 || _assistant.Note.Length > 0);
        _add.Enabled = _list.CheckedItems.Count > 0;
    }

    private void ShowProposals()
    {
        var ticked = Chosen.Select(p => (p.Name, p.Formula)).ToHashSet();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var validation in _assistant.Proposals)
        {
            string result = validation.Error != null ? "Can't be used"
                : validation.TableFails ? "Not met"
                : validation.FailingRows.Count == 0 ? "Met"
                : validation.FailingRows.Count == 1 ? "1 row fails"
                : $"{validation.FailingRows.Count:N0} rows fail";
            var item = new ListViewItem(new[] { validation.Name, result }) { Tag = validation };
            if (validation.Error != null) item.ForeColor = Theme.ErrorText;
            _list.Items.Add(item);
            item.Checked = ticked.Contains((validation.Name, validation.Formula)); // a revised validation is to be looked at again
        }
        _list.EndUpdate();
        _detail.Clear();

        _ai.Say(_assistant.Note.Length > 0 ? _assistant.Note
            : _list.Items.Count == 0 ? "No validations were suggested." : "Check the validations you want.");
    }

    // The failing rows are shown from the user's own table; they are not sent anywhere.
    private void ShowDetail()
    {
        if (Selected is not { } validation)
        {
            _detail.Clear();
            return;
        }

        var lines = new List<string> { validation.Name, "", validation.Formula, "", validation.Reason };
        if (validation.Error != null) lines.AddRange(new[] { "", validation.Error });
        if (validation.FailingRows.Count > 0)
        {
            lines.AddRange(new[] { "", "Rows that fail:" });
            foreach (int row in validation.FailingRows.Take(RowsShown))
                lines.Add($"{row + 1}:  " + string.Join(",  ", Enumerable.Range(0, _model.ColumnCount)
                    .Where(c => c != _model.IdColumn)
                    .Select(c => $"{_model.Columns[c].Header} = {_model.GetCell(row, c)}")));
            if (validation.FailingRows.Count > RowsShown) lines.Add($"and {validation.FailingRows.Count - RowsShown:N0} more");
        }
        _detail.Text = string.Join("\r\n", lines);
    }
}
