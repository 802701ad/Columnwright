namespace Columnwright;

/// <summary>
/// Edits one row as a form, with a box for each column: a large one where the column holds long text, and a list to
/// choose from where it links to other rows.
/// </summary>
internal sealed class RowDialog : Form
{
    private const int LongLines = 6; // of a box for long text, and the most that another grows to

    private static Size s_size; // as it was left, for the next row

    private readonly GridModel _model;
    private readonly int _row;
    private readonly int _startColumn;
    private readonly Font _font = Theme.CreateMonoFont();
    private readonly Panel _scroll;
    private readonly TableLayoutPanel _fields;
    private readonly ToolTip _tip = new();

    // For each column that can be changed, what its box holds now if that differs from what it held, and else null.
    private readonly List<(int Column, Func<string?> Changed)> _changes = new();
    private readonly List<(TextBox Box, int Column, bool Long)> _boxes = new();
    private Control? _start;

    /// <summary>The cells that were changed, once OK is pressed.</summary>
    public IReadOnlyList<(int Column, string Text)> Changes => _changes
        .Select(c => (c.Column, Text: c.Changed()))
        .Where(c => c.Text != null)
        .Select(c => (c.Column, c.Text!))
        .ToList();

    /// <param name="column">The column whose box is ready to type in.</param>
    public RowDialog(GridModel model, int row, int column)
    {
        _model = model;
        _row = row;
        _startColumn = column;

        Text = $"Row {row + 1:N0}";
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(720, 520);
        MinimumSize = new Size(460, 300);
        Padding = new Padding(10);

        _fields = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2
        };
        _fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        _scroll.Controls.Add(_fields);

        var okButton = new Button { Text = "OK", Size = new Size(80, 28), DialogResult = DialogResult.OK };
        var cancelButton = new Button { Text = "Cancel", Size = new Size(80, 28), DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false };
        buttons.Controls.Add(okButton);
        buttons.Controls.Add(cancelButton);
        var hint = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Theme.MutedText,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
            Text = "Ctrl+Enter: OK   Ctrl+F2: larger box   Shift+Enter: new line"
        };
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(0, 8, 0, 0) };
        bottom.Controls.Add(hint);
        bottom.Controls.Add(buttons);
        CancelButton = cancelButton;

        SuspendLayout();
        // The count is asked each time: listing the rows of the table itself may give it an ID column.
        for (int c = 0; c < model.ColumnCount; c++)
            AddField(c);

        // Fill control first, edge-docked controls afterward.
        Controls.Add(_scroll);
        Controls.Add(bottom);
        ResumeLayout(false);
    }

    private void AddField(int column)
    {
        var label = new Label
        {
            Text = _model.Columns[column].Header,
            AutoSize = true,
            MaximumSize = new Size(180, 0),
            UseMnemonic = false,
            Margin = new Padding(0, 7, 8, 0)
        };

        Control editor;
        if (RowIds.IsIdColumn(_model.Columns[column].Header))
            editor = Fixed(_model.GetSource(_row, column));
        else if (_model.IsChips(column) && !_model.IsFormula(_row, column) && _model.ListedTable(column) != null)
            editor = _model.TakesSeveral(column) ? CheckList(column) : DropDown(column);
        else if (_model.IsBacklinks(column))
            editor = Fixed(_model.GetCell(_row, column));
        else
            editor = Box(column);

        editor.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        editor.Margin = new Padding(0, 3, 4, 3);

        int at = _fields.RowCount++;
        _fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        label.Anchor = AnchorStyles.Left | AnchorStyles.Top;
        _fields.Controls.Add(label, 0, at);
        _fields.Controls.Add(editor, 1, at);

        if (column == _startColumn && editor.TabStop) _start = editor;
    }

    /// <summary>What is only there to be read: an ID, or a list that can't be changed from here.</summary>
    private TextBox Fixed(string text) => new()
    {
        Text = text,
        Font = _font,
        ReadOnly = true,
        TabStop = false
    };

    private TextBox Box(int column)
    {
        string original = _model.GetEffectiveSource(_row, column); // a formula is edited as typed, not as its result
        var box = new TextBox
        {
            Multiline = true,
            AcceptsReturn = true,
            MaxLength = 0,
            Font = _font,
            Text = InBox(original)
        };
        if (FormulaSyntax.IsFormula(original))
        {
            box.ForeColor = Theme.FormulaText;
            _tip.SetToolTip(box, $"Result: {_model.GetCell(_row, column)}");
        }

        bool isLong = GridModel.IsLongText(original) || _model.HoldsLongText(column);
        box.TextChanged += (_, _) => Fit(box, isLong);
        box.SizeChanged += (_, _) => Fit(box, isLong); // a narrower box wraps into more lines
        _boxes.Add((box, column, isLong));
        _changes.Add((column, () =>
        {
            string text = TextLines.NormalizeNewlines(box.Text);
            return text == TextLines.NormalizeNewlines(original) ? null : text;
        }));
        return box;
    }

    private ComboBox DropDown(int column)
    {
        var (choices, chosen) = Choices(column);
        string original = chosen.FirstOrDefault() ?? string.Empty;
        var list = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        list.Items.Add(new Choice(string.Empty, "(none)"));
        list.Items.AddRange(choices.ToArray<object>());
        list.SelectedIndex = original.Length == 0 ? 0 : 1 + choices.FindIndex(c => Same(c.Id, original));
        // Turning the wheel to scroll the form must not choose another row on the way.
        list.MouseWheel += (_, e) =>
        {
            if (list.DroppedDown || e is not HandledMouseEventArgs wheel) return;
            wheel.Handled = true;
        };
        _changes.Add((column, () =>
            list.SelectedItem is Choice choice && !Same(choice.Id, original) ? choice.Id : null));
        return list;
    }

    private CheckedListBox CheckList(int column)
    {
        var (choices, chosen) = Choices(column);
        var list = new CheckedListBox { CheckOnClick = true, IntegralHeight = false, Height = 90 };
        foreach (var choice in choices)
            list.Items.Add(choice, chosen.Any(id => Same(id, choice.Id)));
        _changes.Add((column, () =>
        {
            var now = list.CheckedItems.Cast<Choice>().Select(c => c.Id).ToList();
            if (now.Count == chosen.Count && now.All(id => chosen.Any(o => Same(o, id)))) return null;
            // Those that were there stay in their order, and new ones follow.
            var kept = chosen.Where(id => now.Any(n => Same(n, id)));
            return string.Join(", ", kept.Concat(now.Where(id => !chosen.Any(o => Same(o, id)))));
        }));
        return list;
    }

    /// <summary>The rows that a link cell can list, and the IDs of those it does.</summary>
    private (List<Choice> Choices, List<string> Chosen) Choices(int column)
    {
        var choices = _model.LinkChoices(column, _row)
            .Select(c => new Choice(c.Id, c.Detail.Length > 0 ? $"{c.Name}   ({c.Detail})" : c.Name))
            .ToList();
        var items = _model.LinkItems(_row, column);
        // A link that leads nowhere stays in the list, so that it is not lost by pressing OK.
        foreach (var item in items)
            if (!choices.Any(c => Same(c.Id, item.Id)))
                choices.Add(new Choice(item.Id, item.Text));
        return (choices, items.Select(i => i.Id).ToList());
    }

    private sealed record Choice(string Id, string Label)
    {
        public override string ToString() => Label.ReplaceLineEndings(" ");
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string InBox(string text) => TextLines.NormalizeNewlines(text).Replace("\n", "\r\n");

    /// <summary>Makes a box as tall as it should be: a long one stays large, others grow with what they hold.</summary>
    private void Fit(TextBox box, bool isLong)
    {
        int lines = LongLines;
        if (!isLong)
            lines = box.IsHandleCreated
                ? Math.Clamp(box.GetLineFromCharIndex(box.TextLength) + 1, 1, LongLines)
                : 1;
        int height = lines * _font.Height + 8;
        var bars = isLong || lines == LongLines ? ScrollBars.Vertical : ScrollBars.None;
        if (box.ScrollBars != bars) box.ScrollBars = bars;
        if (box.Height != height) box.Height = height;
    }

    /// <summary>Goes on with the focused box in a window of its own.</summary>
    private void Enlarge(TextBox box, int column)
    {
        string text = TextLines.NormalizeNewlines(box.Text);
        using var dialog = new CellTextDialog($"Row {_row + 1:N0}, {_model.Columns[column].Header}", text,
            (text.Length, text.Length), _model.EffectiveFunctionDefinitions);
        if (dialog.ShowDialog(this) == DialogResult.OK) box.Text = InBox(dialog.Value);
        box.Focus();
        box.Select(box.TextLength, 0);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var at = _boxes.FindIndex(b => b.Box.Focused);
        switch (keyData)
        {
            case Keys.Control | Keys.Enter:
                DialogResult = DialogResult.OK;
                return true;
            case Keys.Control | Keys.F2 when at >= 0:
                Enlarge(_boxes[at].Box, _boxes[at].Column);
                return true;
            // In a box for long text Enter starts a line; in another it goes to the next one.
            case Keys.Enter when at >= 0 && !_boxes[at].Long:
                SelectNextControl(_boxes[at].Box, true, true, true, true);
                return true;
            case Keys.Control | Keys.A when at >= 0:
                _boxes[at].Box.SelectAll();
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnLoad(EventArgs e)
    {
        if (!s_size.IsEmpty) Size = s_size; // before it is centred
        base.OnLoad(e);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        foreach (var (box, _, isLong) in _boxes) Fit(box, isLong); // lines can be counted now
        if (_start != null)
        {
            _start.Focus();
            _scroll.ScrollControlIntoView(_start);
            if (_start is TextBox text) text.Select(text.TextLength, 0);
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        s_size = WindowState == FormWindowState.Normal ? Size : RestoreBounds.Size;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _font.Dispose();
            _tip.Dispose();
        }
        base.Dispose(disposing);
    }
}
