namespace Columnwright;

/// <summary>Chooses which of a column's values to show: a search box over a checked list.</summary>
internal sealed class FilterDialog : Form
{
    private const string BlankLabel = "(Blank)";

    private readonly List<string> _values;
    private readonly HashSet<string> _checked;
    private readonly TextBox _search = new() { Dock = DockStyle.Top, PlaceholderText = "Search, or >100, <=5, <>done" };
    private readonly CheckedListBox _list = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
    private readonly Button _ok = new() { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
    private List<string> _shown = new();
    private bool _filling;

    private FilterDialog(string column, List<string> values, Func<string, bool> isChecked)
    {
        _values = values;
        _checked = new HashSet<string>(values.Where(isChecked), StringComparer.OrdinalIgnoreCase);

        Text = $"Filter {column}";
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(320, 400);
        MinimumSize = new Size(300, 280);
        Padding = new Padding(10);

        var all = new Button { Text = "Select All", AutoSize = true };
        var none = new Button { Text = "Select None", AutoSize = true };
        all.Click += (_, _) => CheckShown(true);
        none.Click += (_, _) => CheckShown(false);
        var selection = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        selection.Controls.AddRange(new Control[] { all, none });

        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.AddRange(new Control[] { cancel, _ok });

        AcceptButton = _ok;
        CancelButton = cancel;

        // Docking is applied from the last control to the first.
        Controls.AddRange(new Control[] { _list, selection, _search, buttons });

        _search.TextChanged += (_, _) => Fill();
        _list.ItemCheck += (_, e) =>
        {
            if (_filling) return;
            if (e.NewValue == CheckState.Checked) _checked.Add(_shown[e.Index]);
            else _checked.Remove(_shown[e.Index]);
            _ok.Enabled = _shown.Any(_checked.Contains);
        };
        Fill();
    }

    private void Fill()
    {
        _filling = true;
        _shown = _values.Where(v => RowView.Matches(v, _search.Text)).ToList();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var value in _shown)
            _list.Items.Add(value.Length == 0 ? BlankLabel : value.ReplaceLineEndings(" "), _checked.Contains(value));
        _list.EndUpdate();
        _ok.Enabled = _shown.Any(_checked.Contains);
        _filling = false;
    }

    private void CheckShown(bool value)
    {
        for (int i = 0; i < _list.Items.Count; i++)
            _list.SetItemChecked(i, value);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _search.Focus();
    }

    /// <summary>
    /// Returns false if cancelled. <paramref name="kept"/> is the values to show: those checked among the ones the
    /// search finds, or null when that is all of them, which means no filter.
    /// </summary>
    public static bool Choose(IWin32Window owner, string column, List<string> values, Func<string, bool> isChecked,
        out IReadOnlyList<string>? kept)
    {
        using var dialog = new FilterDialog(column, values, isChecked);
        kept = null;
        if (dialog.ShowDialog(owner) != DialogResult.OK) return false;
        var chosen = dialog._shown.Where(dialog._checked.Contains).ToList();
        if (chosen.Count < values.Count) kept = chosen;
        return true;
    }
}
