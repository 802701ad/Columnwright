namespace Exceler;

/// <summary>
/// The collapsible panel on the right listing the table's named values. It only shows and asks: the owner supplies the
/// results and carries out Add, Edit and Delete.
/// </summary>
internal sealed class ValuesPanel : UserControl
{
    private const int CollapsedWidth = 26;
    private const int DefaultWidth = 330;

    private readonly Panel _body = new() { Dock = DockStyle.Fill };
    private readonly Button _expand;
    private readonly ListView _list;
    private readonly Button _edit;
    private readonly Button _delete;
    private readonly ToolTip _toolTip = new();
    private IReadOnlyList<ValueResult> _results = Array.Empty<ValueResult>();
    private int _expandedWidth;
    private bool _expanded;

    public event EventHandler? AddRequested;
    public event EventHandler<string>? EditRequested;
    public event EventHandler<string>? DeleteRequested;
    public event EventHandler? ExpandedChanged;

    public ValuesPanel()
    {
        Dock = DockStyle.Right;

        _expand = new Button { Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, TabStop = false };
        _expand.FlatAppearance.BorderSize = 0;
        _expand.Paint += PaintCollapsed;
        _expand.Click += (_, _) => Expanded = true;
        _expand.AccessibleName = "Show values";
        _toolTip.SetToolTip(_expand, "Show the table's values (F4)");

        var header = new Panel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(28) };
        var title = new Label
        {
            Text = "Values", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Font, FontStyle.Bold), Padding = new Padding(4, 0, 0, 0)
        };
        var collapse = new Button
        {
            Text = "\u00BB", Dock = DockStyle.Right, Width = LogicalToDeviceUnits(28), FlatStyle = FlatStyle.Flat,
            AccessibleName = "Hide values"
        };
        collapse.FlatAppearance.BorderSize = 0;
        collapse.Click += (_, _) => Expanded = false;
        _toolTip.SetToolTip(collapse, "Hide (F4)");
        header.Controls.Add(title);
        header.Controls.Add(collapse);

        _list = new ListView
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
            ShowItemToolTips = true, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        _list.Columns.Add("Name", LogicalToDeviceUnits(100));
        _list.Columns.Add("Value", LogicalToDeviceUnits(90), HorizontalAlignment.Right);
        _list.Columns.Add("Formula", LogicalToDeviceUnits(130));
        _list.SizeChanged += (_, _) => FitFormulaColumn();
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.DoubleClick += (_, _) => Raise(EditRequested);
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Enter or Keys.F2) Raise(EditRequested);
            else if (e.KeyCode == Keys.Delete) Raise(DeleteRequested);
            else return;
            e.Handled = e.SuppressKeyPress = true;
        };

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(2) };
        var add = new Button { Text = "Add...", AutoSize = true };
        _edit = new Button { Text = "Edit...", AutoSize = true };
        _delete = new Button { Text = "Delete", AutoSize = true };
        add.Click += (_, _) => AddRequested?.Invoke(this, EventArgs.Empty);
        _edit.Click += (_, _) => Raise(EditRequested);
        _delete.Click += (_, _) => Raise(DeleteRequested);
        buttons.Controls.AddRange(new Control[] { add, _edit, _delete });

        _body.Controls.Add(_list);
        _body.Controls.Add(header);
        _body.Controls.Add(buttons);
        Controls.Add(_body);
        Controls.Add(_expand);

        _expandedWidth = LogicalToDeviceUnits(DefaultWidth);
        ApplyExpanded();
        UpdateButtons();
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Expanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value) return;
            if (_expanded) _expandedWidth = Width; // keep the width the user dragged it to
            _expanded = value;
            ApplyExpanded();
            ExpandedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Shows these values. Does nothing when they are what is already shown, so it can be called freely.</summary>
    public void ShowValues(IReadOnlyList<ValueResult> results)
    {
        if (_results.SequenceEqual(results)) return;
        _results = results;

        string? selected = SelectedName;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var value in results)
        {
            var item = new ListViewItem(new[] { value.Name, value.Display, OneLine(value.Formula) })
            {
                Name = value.Name,
                ToolTipText = string.Join(Environment.NewLine,
                    new[] { $"{value.Name} = {value.Formula}", value.Error ?? value.Display, value.Warning }.Where(s => s != null))
            };
            if (value.Error != null) item.ForeColor = Theme.ErrorText;
            else if (value.Warning != null) item.ForeColor = SystemColors.GrayText;
            _list.Items.Add(item);
        }
        if (selected != null) Select(selected);
        _list.EndUpdate();
        FitFormulaColumn(); // a vertical scrollbar may have come or gone
        UpdateButtons();
        _expand.Invalidate(); // the collapsed strip shows how many there are
    }

    public void Select(string name)
    {
        foreach (ListViewItem item in _list.Items)
        {
            if (!string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            item.Selected = item.Focused = true;
            item.EnsureVisible();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>Gives the formula whatever width the name and value leave, so there is no sideways scrolling.</summary>
    private void FitFormulaColumn()
    {
        int rest = _list.ClientSize.Width - _list.Columns[0].Width - _list.Columns[1].Width;
        _list.Columns[2].Width = Math.Max(LogicalToDeviceUnits(90), rest);
    }

    private string? SelectedName => _list.SelectedItems.Count == 0 ? null : _list.SelectedItems[0].Name;

    private void Raise(EventHandler<string>? handler)
    {
        if (SelectedName is { } name) handler?.Invoke(this, name);
    }

    private void UpdateButtons() => _edit.Enabled = _delete.Enabled = SelectedName != null;

    private void ApplyExpanded()
    {
        _body.Visible = _expanded;
        _expand.Visible = !_expanded;
        Width = _expanded ? _expandedWidth : LogicalToDeviceUnits(CollapsedWidth);
    }

    private void PaintCollapsed(object? sender, PaintEventArgs e)
    {
        string text = _results.Count == 0 ? "\u00AB Values" : $"\u00AB Values ({_results.Count})";
        var g = e.Graphics;
        var state = g.Save();
        g.TranslateTransform(_expand.Width, LogicalToDeviceUnits(8));
        g.RotateTransform(90);
        using var brush = new SolidBrush(ForeColor);
        g.DrawString(text, Font, brush, 0, (_expand.Width - Font.Height) / 2f);
        g.Restore(state);
    }

    private static string OneLine(string text) => text.Replace('\n', ' ');
}
