namespace Columnwright;

/// <summary>
/// Asks which columns decide the order of a table, showing what that means with the table's own rows. It only asks: the
/// caller declares the order.
/// </summary>
internal sealed class OrderDialog : Form
{
    private const int Levels = 3;
    private const string AsEntered = "The order I enter them in";
    private const string Nothing = "(nothing)";

    private readonly GridModel _model;
    private readonly string _numberColumn; // what "the order I enter them in" is kept in
    private readonly ComboBox[] _by = new ComboBox[Levels];
    private readonly Label _question = new() { AutoSize = false, UseMnemonic = false };
    private readonly RadioButton _continues = new() { AutoSize = true, UseMnemonic = false };
    private readonly RadioButton _restarts = new() { AutoSize = true, UseMnemonic = false };
    private readonly ComboBox _groups = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label _firstLabel = new() { AutoSize = true, UseMnemonic = false };
    private readonly ComboBox _first = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox _lastFirst = new() { Text = "&Show the last rows first (formulas still count from the first)", AutoSize = true };
    private readonly Label _effect = new() { AutoSize = false, UseMnemonic = false, ForeColor = Theme.MutedText };
    private readonly Button _ok = new() { Text = "Use This Order" };
    private bool _filling;

    private sealed record Group(IReadOnlyList<string> Columns)
    {
        public override string ToString() => string.Join(" and ", Columns);
    }

    private OrderDialog(GridModel model, TableOrder start, string? reason)
    {
        _model = model;
        _numberColumn = start.Numbered ? start.By[^1]
            : model.RowNumberColumn is var c && c >= 0 ? model.Columns[c].Header
            : model.NewRowNumberName();

        Text = $"Order of {model.TableName}";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(500, 392);

        var intro = new Label
        {
            Text = (reason == null ? string.Empty : reason + "\n") +
                   "What decides which row comes first? If one column has the same value in several rows, add another.",
            Location = new Point(12, 12), Size = new Size(476, 52), UseMnemonic = false
        };
        Controls.Add(intro);

        string[] labels = { "Rows go &by:", "&then by:", "th&en by:" };
        var names = Enumerable.Range(0, model.ColumnCount)
            .Where(i => model.WhyNotOrderBy(i) == null && model.Columns[i].Header != _numberColumn)
            .Select(i => (object)model.Columns[i].Header).ToArray();
        for (int i = 0; i < Levels; i++)
        {
            int y = 72 + i * 30;
            Controls.Add(new Label { Text = labels[i], Location = new Point(12, y + 3), AutoSize = true });
            _by[i] = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(100, y), Width = 240 };
            if (i > 0) _by[i].Items.Add(Nothing);
            _by[i].Items.AddRange(names);
            _by[i].Items.Add(AsEntered);
            _by[i].SelectedItem = i >= start.By.Count ? Nothing
                : start.Numbered && i == start.By.Count - 1 ? AsEntered
                : start.By[i];
            if (_by[i].SelectedIndex < 0) _by[i].SelectedIndex = 0;
            _by[i].SelectedIndexChanged += (_, _) => Changed(columns: true);
            Controls.Add(_by[i]);
        }

        _firstLabel.Location = new Point(12, 167);
        _first.Location = new Point(140, 164);
        _first.Width = 140;
        _question.Location = new Point(12, 198);
        _question.Size = new Size(476, 18);
        _continues.Location = new Point(24, 218);
        _restarts.Location = new Point(24, 243);
        _groups.Location = new Point(250, 241);
        _groups.Width = 200;
        _lastFirst.Location = new Point(12, 278);
        _lastFirst.Checked = start.LastFirst;
        _effect.Location = new Point(12, 306);
        _effect.Size = new Size(476, 48);
        _ok.SetBounds(284, 358, 120, 26);
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(410, 358, 78, 26) };

        _first.SelectedIndexChanged += (_, _) => Changed(columns: false);
        _groups.SelectedIndexChanged += (_, _) => Changed(columns: false);
        _continues.CheckedChanged += (_, _) => Changed(columns: false);
        _lastFirst.CheckedChanged += (_, _) => Changed(columns: false);
        _ok.Click += (_, _) => DialogResult = DialogResult.OK;

        AcceptButton = _ok;
        CancelButton = cancel;
        Controls.AddRange(new Control[] { _firstLabel, _first, _question, _continues, _restarts, _groups, _lastFirst, _effect, _ok, cancel });

        FillChoices(start);
        Describe();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // Where everything goes when all of it is asked, scaled for this screen by now.
        _firstHeight = _question.Top - _firstLabel.Top;
        _questionHeight = _lastFirst.Top - _question.Top;
        _shownFirst = _shownQuestion = true;
        CloseGaps();
    }

    private int _firstHeight, _questionHeight;
    private bool _shownFirst, _shownQuestion;

    /// <summary>Moves things up over what isn't asked for these columns, and back when it is.</summary>
    private void CloseGaps()
    {
        if (_firstHeight == 0) return; // not laid out yet
        bool first = _first.Enabled, question = _groups.Items.Count > 0;
        int forFirst = first == _shownFirst ? 0 : first ? _firstHeight : -_firstHeight;
        int forQuestion = question == _shownQuestion ? 0 : question ? _questionHeight : -_questionHeight;
        (_shownFirst, _shownQuestion) = (first, question);

        foreach (Control control in new Control[] { _question, _continues, _restarts, _groups }) control.Top += forFirst;
        foreach (Control control in new Control[] { _lastFirst, _effect, _ok, (Control)CancelButton! }) control.Top += forFirst + forQuestion;
        ClientSize = new Size(ClientSize.Width, ClientSize.Height + forFirst + forQuestion);
    }

    /// <summary>The columns chosen, in turn, stopping at the first "nothing" or "the order I enter them in".</summary>
    private (List<string> By, bool Numbered) Columns()
    {
        var by = new List<string>();
        foreach (var box in _by)
        {
            string choice = (string)box.SelectedItem!;
            if (choice == Nothing) break;
            if (choice == AsEntered)
            {
                by.Add(_numberColumn);
                return (by, true);
            }
            by.Add(choice);
        }
        return (by, false);
    }

    private TableOrder Order()
    {
        var (by, numbered) = Columns();
        return new TableOrder
        {
            By = by,
            Numbered = numbered,
            Separate = _restarts.Checked && _groups.SelectedItem is Group group ? group.Columns : Array.Empty<string>(),
            First = _first.Enabled && _first.SelectedIndex > 0 ? (string)_first.SelectedItem! : null,
            LastFirst = _lastFirst.Checked
        };
    }

    private void Changed(bool columns)
    {
        if (_filling) return;
        if (columns) FillChoices(null);
        Describe();
    }

    /// <summary>Offers what can be asked about the columns chosen. The answers are those of an order, or stay as they were.</summary>
    private void FillChoices(TableOrder? order)
    {
        _filling = true;
        var (by, numbered) = Columns();

        for (int i = 1; i < Levels; i++) _by[i].Enabled = i <= by.Count && !(numbered && i >= by.Count);

        // Which value a year or a week starts with, for columns of their names.
        var cycle = by.Select(name => _model.ResolveColumn(name)).Where(c => c >= 0).Select(_model.CycleOf).FirstOrDefault(c => c != null);
        string? first = order != null ? order.First : _first.SelectedItem as string;
        _first.Items.Clear();
        if (cycle != null) _first.Items.AddRange(cycle.ToArray());
        _firstLabel.Text = cycle == null ? string.Empty : cycle.Count == 12 ? "The year starts in:" : "The week starts on:";
        _first.Enabled = _first.Visible = _firstLabel.Visible = cycle != null;
        if (cycle != null) _first.SelectedIndex = Math.Max(0, cycle.ToList().FindIndex(n => n.Equals(first, StringComparison.OrdinalIgnoreCase)));

        // What could be a sequence of its own: the columns before the last, or another that holds the same words again and again.
        var groups = new List<Group>();
        for (int i = 1; i < by.Count; i++) groups.Add(new Group(by.Take(i).ToList()));
        groups.AddRange(Enumerable.Range(0, _model.ColumnCount).Where(_model.HoldsGroups)
            .Select(c => new Group(new[] { _model.Columns[c].Header }))
            .Where(g => !by.Contains(g.Columns[0])));
        string? wanted = order == null ? _groups.SelectedItem?.ToString()
            : order.Separate.Count > 0 ? new Group(order.Separate).ToString() : null;
        if (order is { Separate.Count: > 0 } && groups.All(g => g.ToString() != wanted)) groups.Add(new Group(order.Separate));

        _groups.Items.Clear();
        _groups.Items.AddRange(groups.ToArray<object>());
        int chosen = groups.FindIndex(g => g.ToString() == wanted);
        if (groups.Count > 0) _groups.SelectedIndex = Math.Max(0, chosen);
        bool restarts = groups.Count > 0 && (order != null ? order.Separate.Count > 0 : _restarts.Checked && chosen >= 0);
        _restarts.Checked = restarts;
        _continues.Checked = !restarts;
        foreach (Control control in new Control[] { _question, _continues, _restarts, _groups }) control.Visible = groups.Count > 0;
        CloseGaps();
        _filling = false;
    }

    /// <summary>Asks about the rows themselves, and says what the choice does to them.</summary>
    private void Describe()
    {
        var order = Order();
        // The column of row numbers may be still to be added.
        bool adding = order.Numbered && _model.ResolveColumn(_numberColumn) < 0;
        var check = adding ? order with { By = order.By.SkipLast(1).ToList() } : order;
        if (check.By.Count > 0 && _model.CheckRowOrder(check) is { } problem)
        {
            _effect.Text = problem;
            _effect.ForeColor = Theme.ErrorText;
            _ok.Enabled = false;
            return;
        }
        _ok.Enabled = true;

        if (_groups.SelectedItem is Group group)
        {
            var boundary = _model.OrderBoundary(order, group.Columns);
            _question.Text = boundary is { } b
                ? $"What is the row before {Short(b.Row)}?"
                : $"Do the rows go straight on from one {group} to the next?";
            _continues.Text = boundary is { } before ? Short(before.Before) : "Yes";
            _restarts.Text = boundary != null ? "None. It starts over for each" : "No. It starts over for each";
            _groups.Left = _restarts.Right + 6;
        }

        int moving = _model.RowsOutOfPlace(order);
        var problems = _model.OrderProblems(order);
        string text = moving == 0 ? "The rows are in this order already."
            : moving == 1 ? "One row will move."
            : $"{moving:N0} rows will move.";
        if (adding)
            text = $"A column called {_numberColumn} will number the rows as you enter them. " + (moving == 0 ? string.Empty : text);
        else if (problems.Count > 0)
            text += $" {problems[0].Text}{(problems.Count > 1 ? $", and {problems.Count - 1:N0} more like it" : string.Empty)}, " +
                    "which leaves the order open. Another column could settle it.";
        _effect.Text = text;
        _effect.ForeColor = problems.Count > 0 && !order.Numbered ? Theme.ExceptionMark : Theme.MutedText;
    }

    private static string Short(string text) => text.Length <= 50 ? text : text[..50] + "...";

    /// <summary>Asks for an order, starting with one. <paramref name="reason"/> is a sentence saying why it is needed now.</summary>
    public static TableOrder? Prompt(IWin32Window owner, GridModel model, TableOrder start, string? reason = null)
    {
        using var dialog = new OrderDialog(model, start, reason);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Order() : null;
    }
}

/// <summary>
/// Before a workbook is saved: the tables nobody has given an order, each with the one it seems to have, to agree to or to
/// change.
/// </summary>
internal sealed class SaveOrdersDialog : Form
{
    private readonly List<(TableEntry Table, TableOrder Order)> _orders;

    private SaveOrdersDialog(IReadOnlyList<TableEntry> tables)
    {
        _orders = tables.Select(t => (t, t.Model.SuggestRowOrder())).ToList();

        Text = "Order of the Tables";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        const int rowHeight = 46, most = 7;
        int listHeight = Math.Min(tables.Count, most) * rowHeight + 4;
        ClientSize = new Size(560, 62 + listHeight + 48);

        Controls.Add(new Label
        {
            Text = (tables.Count == 1 ? "This table has no order yet. " : "These tables have no order yet. ") +
                   "Is this what decides which row comes first? The rows are saved in this order, and formulas that look at other rows go by it.",
            Location = new Point(12, 12), Size = new Size(536, 40), UseMnemonic = false
        });

        var list = new Panel
        {
            Location = new Point(12, 58), Size = new Size(536, listHeight), AutoScroll = true, BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };
        var bold = new Font(Font, FontStyle.Bold);
        Disposed += (_, _) => bold.Dispose();
        for (int i = 0; i < _orders.Count; i++)
        {
            int at = i;
            int y = i * rowHeight;
            var name = new Label { Text = _orders[i].Table.Name, Font = bold, Location = new Point(8, y + 5), Size = new Size(400, 17), AutoEllipsis = true, UseMnemonic = false };
            var order = new Label { Location = new Point(8, y + 23), Size = new Size(400, 17), AutoEllipsis = true, UseMnemonic = false };
            var change = new Button { Text = "Change...", Location = new Point(420, y + 9), Size = new Size(84, 26) };
            void Describe() => order.Text = Explain(_orders[at].Table.Model, _orders[at].Order);
            change.Click += (_, _) =>
            {
                if (OrderDialog.Prompt(this, _orders[at].Table.Model, _orders[at].Order) is not { } chosen) return;
                _orders[at] = (_orders[at].Table, chosen);
                Describe();
            };
            Describe();
            list.Controls.AddRange(new Control[] { name, order, change });
        }

        var save = new Button { Text = "&Save", DialogResult = DialogResult.OK, Bounds = new Rectangle(388, ClientSize.Height - 38, 78, 26) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(470, ClientSize.Height - 38, 78, 26) };
        AcceptButton = save;
        CancelButton = cancel;
        Controls.AddRange(new Control[] { list, save, cancel });
        ActiveControl = save;
    }

    private static string Explain(GridModel model, TableOrder order)
    {
        if (order is { Numbered: true, By.Count: 1 })
            return $"As you entered them, numbered in the column {order.By[0]}";
        int moving = model.RowsOutOfPlace(order);
        return "By " + order.Describe() + (moving == 0 ? string.Empty : moving == 1 ? " (one row will move)" : $" ({moving:N0} rows will move)");
    }

    /// <summary>Returns the order for each table, or null if the user would rather not save now.</summary>
    public static IReadOnlyList<(TableEntry Table, TableOrder Order)>? Prompt(IWin32Window owner, IReadOnlyList<TableEntry> tables)
    {
        using var dialog = new SaveOrdersDialog(tables);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog._orders : null;
    }
}