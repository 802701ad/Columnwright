namespace Columnwright;

/// <summary>What the panel lists.</summary>
internal enum FormulaKind { Values, Functions, Validations, External }

/// <summary>A validation as the panel shows it.</summary>
internal sealed record ValidationInfo(string Name, string Formula, string Status, string? Problem);

/// <summary>An entry of one of the panel's lists. A function is <see cref="Shared"/> when it is in the library.</summary>
internal sealed record PanelItem(FormulaKind Kind, string Name, bool Shared = false);

/// <summary>
/// The collapsible panel on the right with a tab each for the table's named values, the functions its formulas can
/// call, its validations, and the external source it is pulled from. It only shows and asks: the owner supplies the contents and carries out Add, Edit and
/// Delete.
/// </summary>
internal sealed class FormulasPanel : UserControl
{
    private const int CollapsedWidth = 26;
    private const int DefaultWidth = 360;

    private readonly Panel _body = new() { Dock = DockStyle.Fill };
    private readonly Button _expand;
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, ShowToolTips = true };
    private readonly ListView[] _lists = new ListView[4];
    private readonly Button _add;
    private readonly Button _edit;
    private readonly Button _pull = new() { Text = "Pull", AutoSize = true };
    private IReadOnlyList<(string Setting, string Value)> _external = Array.Empty<(string, string)>();
    private readonly Button _delete;
    private readonly Button _suggest = new() { Text = "Suggest with AI...", AutoSize = true };
    private readonly ToolTip _toolTip = new();
    private IReadOnlyList<ValueResult> _values = Array.Empty<ValueResult>();
    private IReadOnlyList<KnownFunction> _functions = Array.Empty<KnownFunction>();
    private IReadOnlyList<ValidationInfo> _validations = Array.Empty<ValidationInfo>();
    private int _expandedWidth;
    private bool _expanded;

    public event EventHandler<FormulaKind>? AddRequested;
    public event EventHandler<PanelItem>? EditRequested;
    public event EventHandler<PanelItem>? DeleteRequested;
    public event EventHandler? ExpandedChanged;
    public event EventHandler? SuggestValidationsRequested;
    public event EventHandler? PullRequested;

    public FormulasPanel()
    {
        Dock = DockStyle.Right;

        _expand = new Button { Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, TabStop = false };
        _expand.FlatAppearance.BorderSize = 0;
        _expand.Paint += PaintCollapsed;
        _expand.Click += (_, _) => Expanded = true;
        _expand.AccessibleName = "Show values, functions, validations and the external source";
        _toolTip.SetToolTip(_expand, "Show the table's values, functions, validations and external source (F4)");

        var header = new Panel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(28) };
        var title = new Label
        {
            Text = "Formulas", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Font, FontStyle.Bold), Padding = new Padding(4, 0, 0, 0)
        };
        var collapse = new Button
        {
            Text = "\u00BB", Dock = DockStyle.Right, Width = LogicalToDeviceUnits(28), FlatStyle = FlatStyle.Flat,
            AccessibleName = "Hide the panel"
        };
        collapse.FlatAppearance.BorderSize = 0;
        collapse.Click += (_, _) => Expanded = false;
        _toolTip.SetToolTip(collapse, "Hide (F4)");
        header.Controls.Add(title);
        header.Controls.Add(collapse);

        AddTab(FormulaKind.Values, "Totals and other results for the whole table",
            ("Name", 110, HorizontalAlignment.Left), ("Value", 90, HorizontalAlignment.Right), ("Formula", 130, HorizontalAlignment.Left));
        AddTab(FormulaKind.Functions, "Your own functions, for this table or for all tables",
            ("Name", 130, HorizontalAlignment.Left), ("Used in", 75, HorizontalAlignment.Left), ("Definition", 130, HorizontalAlignment.Left));
        AddTab(FormulaKind.Validations, "Validations the table has to meet",
            ("Message", 150, HorizontalAlignment.Left), ("Status", 90, HorizontalAlignment.Left), ("Formula", 130, HorizontalAlignment.Left));
        AddTab(FormulaKind.External, "Where the table's rows are pulled from",
            ("Setting", 100, HorizontalAlignment.Left), ("Value", 230, HorizontalAlignment.Left));
        _tabs.SelectedIndexChanged += (_, _) => { FitLastColumn(CurrentList); UpdateButtons(); };

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(2) };
        _add = new Button { Text = "Add...", AutoSize = true };
        _edit = new Button { Text = "Edit...", AutoSize = true };
        _delete = new Button { Text = "Delete", AutoSize = true };
        _add.Click += (_, _) => AddRequested?.Invoke(this, Kind);
        _edit.Click += (_, _) => Raise(EditRequested);
        _delete.Click += (_, _) => Raise(DeleteRequested);
        _suggest.Click += (_, _) => SuggestValidationsRequested?.Invoke(this, EventArgs.Empty);
        _pull.Click += (_, _) => PullRequested?.Invoke(this, EventArgs.Empty);
        _toolTip.SetToolTip(_pull, "Read the source and update the table");
        _toolTip.SetToolTip(_suggest, "Have AI suggest validations for this table");
        buttons.Controls.AddRange(new Control[] { _add, _edit, _delete, _suggest, _pull });

        _body.Controls.Add(_tabs);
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

    private FormulaKind Kind => (FormulaKind)Math.Max(0, _tabs.SelectedIndex);

    private ListView CurrentList => _lists[(int)Kind];

    /// <summary>Shows these. A list whose contents are what it already shows is left alone, so this can be called freely.</summary>
    public void ShowContents(IReadOnlyList<ValueResult> values, IReadOnlyList<KnownFunction> functions, IReadOnlyList<ValidationInfo> validations,
        IReadOnlyList<(string Setting, string Value)> external)
    {
        if (!_values.SequenceEqual(values))
        {
            _values = values;
            Fill(FormulaKind.Values, values.Select(v => Row(
                new PanelItem(FormulaKind.Values, v.Name),
                new[] { v.Name, v.Display, OneLine(v.Formula) },
                Lines($"{v.Name} = {v.Formula}", v.Error ?? v.Display, v.Warning),
                v.Waiting ? Theme.WaitingText : v.Error != null ? Theme.ErrorText : v.Warning != null ? SystemColors.GrayText : null)));
        }

        if (!_functions.SequenceEqual(functions))
        {
            _functions = functions;
            Fill(FormulaKind.Functions, functions.Select(f => Row(
                new PanelItem(FormulaKind.Functions, f.Name, f.Shared),
                new[] { f.Name, f.Shared ? "All tables" : "This table", OneLine(f.Definition) },
                Lines($"{f.Name} = {f.Definition}", f.Error,
                    f.Replaced ? "This table has its own function of this name, which is used instead" : null),
                f.Error != null ? Theme.ErrorText : f.Replaced ? SystemColors.GrayText : null)));
        }

        if (!_validations.SequenceEqual(validations))
        {
            _validations = validations;
            Fill(FormulaKind.Validations, validations.Select(r => Row(
                new PanelItem(FormulaKind.Validations, r.Name),
                new[] { r.Name, r.Status, OneLine(r.Formula) },
                Lines(r.Name, r.Formula, r.Problem),
                r.Problem != null ? Theme.ErrorText : null)));
        }

        if (!_external.SequenceEqual(external))
        {
            _external = external;
            Fill(FormulaKind.External, external.Select(e => Row(
                new PanelItem(FormulaKind.External, e.Setting),
                new[] { e.Setting, OneLine(e.Value) }, e.Value, null)));
        }

        UpdateButtons();
        _expand.Invalidate(); // the collapsed strip shows how many there are
    }

    /// <summary>Turns to the entry's tab and selects it.</summary>
    public void Select(PanelItem wanted)
    {
        _tabs.SelectedIndex = (int)wanted.Kind;
        SelectIn(_lists[(int)wanted.Kind], wanted);
    }

    public void Select(FormulaKind kind) => _tabs.SelectedIndex = (int)kind;

    protected override void Dispose(bool disposing)
    {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }

    private void AddTab(FormulaKind kind, string toolTip, params (string Title, int Width, HorizontalAlignment Align)[] columns)
    {
        var list = new ListView
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false,
            ShowItemToolTips = true, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        foreach (var (title, width, align) in columns)
            list.Columns.Add(title, LogicalToDeviceUnits(width), align);
        list.SizeChanged += (_, _) => FitLastColumn(list);
        list.SelectedIndexChanged += (_, _) => UpdateButtons();
        list.DoubleClick += (_, _) => Raise(EditRequested);
        list.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Enter or Keys.F2) Raise(EditRequested);
            else if (e.KeyCode == Keys.Delete) Raise(DeleteRequested);
            else return;
            e.Handled = e.SuppressKeyPress = true;
        };

        _lists[(int)kind] = list;
        var page = new TabPage(kind.ToString()) { ToolTipText = toolTip, Padding = new Padding(0) };
        page.Controls.Add(list);
        _tabs.TabPages.Add(page);
    }

    private static ListViewItem Row(PanelItem key, string[] cells, string toolTip, Color? colour)
    {
        var item = new ListViewItem(cells) { Tag = key, ToolTipText = toolTip };
        if (colour is { } c) item.ForeColor = c;
        return item;
    }

    private void Fill(FormulaKind kind, IEnumerable<ListViewItem> items)
    {
        var list = _lists[(int)kind];
        var selected = Selected(list);
        list.BeginUpdate();
        list.Items.Clear();
        list.Items.AddRange(items.ToArray());
        if (selected != null) SelectIn(list, selected);
        list.EndUpdate();
        FitLastColumn(list); // a vertical scrollbar may have come or gone
    }

    private static void SelectIn(ListView list, PanelItem wanted)
    {
        foreach (ListViewItem item in list.Items)
        {
            var key = (PanelItem)item.Tag!;
            if (key.Shared != wanted.Shared || !string.Equals(key.Name, wanted.Name, StringComparison.OrdinalIgnoreCase)) continue;
            item.Selected = item.Focused = true;
            item.EnsureVisible();
            return;
        }
    }

    /// <summary>Gives the formula whatever width the other columns leave, so there is no sideways scrolling.</summary>
    private void FitLastColumn(ListView list)
    {
        int last = list.Columns.Count - 1;
        int rest = list.ClientSize.Width - list.Columns.Cast<ColumnHeader>().Take(last).Sum(c => c.Width);
        list.Columns[last].Width = Math.Max(LogicalToDeviceUnits(90), rest);
    }

    private static PanelItem? Selected(ListView list) =>
        list.SelectedItems.Count == 0 ? null : (PanelItem)list.SelectedItems[0].Tag!;

    private void Raise(EventHandler<PanelItem>? handler)
    {
        // The external source is one thing, so its buttons need no row to be selected.
        var item = Selected(CurrentList) ?? (Kind == FormulaKind.External && _external.Count > 0
            ? new PanelItem(FormulaKind.External, string.Empty)
            : null);
        if (item != null) handler?.Invoke(this, item);
    }

    private void UpdateButtons()
    {
        bool external = Kind == FormulaKind.External;
        _edit.Enabled = _delete.Enabled = external ? _external.Count > 0 : Selected(CurrentList) != null;
        _add.Enabled = !external || _external.Count == 0; // a table has one source
        _pull.Visible = external;
        _pull.Enabled = _external.Count > 0;
        _suggest.Visible = Kind == FormulaKind.Validations;
    }

    private void ApplyExpanded()
    {
        _body.Visible = _expanded;
        _expand.Visible = !_expanded;
        Width = _expanded ? _expandedWidth : LogicalToDeviceUnits(CollapsedWidth);
    }

    private void PaintCollapsed(object? sender, PaintEventArgs e)
    {
        static string Count(string title, int n) => n == 0 ? title : $"{title} ({n})";

        // Shared functions are there in every table, so only the table's own are counted.
        string text = $"\u00AB {Count("Values", _values.Count)}  \u00B7  {Count("Functions", _functions.Count(f => !f.Shared))}" +
            $"  \u00B7  {Count("Validations", _validations.Count)}  \u00B7  External{(_external.Count > 0 ? " (set)" : "")}";
        var g = e.Graphics;
        var state = g.Save();
        g.TranslateTransform(_expand.Width, LogicalToDeviceUnits(8));
        g.RotateTransform(90);
        using var brush = new SolidBrush(ForeColor);
        g.DrawString(text, Font, brush, 0, (_expand.Width - Font.Height) / 2f);
        g.Restore(state);
    }

    private static string Lines(params string?[] lines) =>
        string.Join(Environment.NewLine, lines.Where(s => s != null));

    private static string OneLine(string text) => text.Replace('\n', ' ');
}
