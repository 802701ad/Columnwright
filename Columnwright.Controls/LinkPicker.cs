namespace Columnwright;

/// <summary>
/// The list that drops down from a link cell: type to narrow it, Enter or a click to choose. Where the cell can hold
/// several rows the list stays open and each choice is ticked or unticked. It only reports what was chosen; the grid
/// applies it.
/// </summary>
internal sealed class LinkPicker : ToolStripDropDown
{
    private sealed record Entry(string? Id, string Text, string? NewName = null)
    {
        public override string ToString() => Text;
    }

    private readonly TextBox _filter;
    private readonly ListBox _list;
    private readonly List<GridChoice> _choices;
    private readonly HashSet<string> _chosen;
    private readonly bool _several;
    private readonly string _table;
    private readonly Func<string, string?>? _add;

    /// <summary>
    /// Raised with the ID chosen (empty to clear a cell that holds one row), and whether it is now wanted.
    /// </summary>
    public event Action<string, bool>? Chosen;

    /// <summary>Tab: move on to the next column.</summary>
    public event Action? MoveOn;

    /// <param name="chosen">The IDs the cell holds now.</param>
    /// <param name="add">Adds a row of the given name and returns its ID; null if rows can't be added by name.</param>
    public LinkPicker(string table, IReadOnlyList<GridChoice> choices, IEnumerable<string> chosen, bool several,
        Func<string, string?>? add, string typed, int width)
    {
        _table = table;
        _choices = choices.ToList();
        _chosen = new HashSet<string>(chosen, StringComparer.OrdinalIgnoreCase);
        _several = several;
        _add = add;

        width = Math.Max(width, 320);
        _filter = new TextBox
        {
            Location = new Point(2, 2), Width = width - 4, Font = GridStyle.CreateMonoFont(), Text = typed,
            PlaceholderText = $"Search {table}"
        };
        _list = new ListBox
        {
            Location = new Point(2, _filter.Bottom + 2), Size = new Size(width - 4, 200), IntegralHeight = false,
            Font = GridStyle.CreateMonoFont(), HorizontalScrollbar = true
        };
        var panel = new Panel { Size = new Size(width, _list.Bottom + 2), BackColor = SystemColors.Window };
        panel.Controls.Add(_filter);
        panel.Controls.Add(_list);

        Padding = Padding.Empty;
        Items.Add(new ToolStripControlHost(panel)
        {
            Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = panel.Size
        });

        Fill();
        if (typed.Length == 0)
        {
            int current = _list.Items.Cast<Entry>().ToList().FindIndex(e => e.Id != null && _chosen.Contains(e.Id));
            if (current >= 0) _list.SelectedIndex = current;
        }

        _filter.TextChanged += (_, _) => Fill();
        _filter.PreviewKeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Tab or Keys.Enter or Keys.Escape) e.IsInputKey = true;
        };
        _filter.KeyDown += OnFilterKey;
        _list.MouseClick += (_, e) =>
        {
            if (_list.IndexFromPoint(e.Location) >= 0) Accept();
        };
        Opened += (_, _) =>
        {
            _filter.Focus();
            _filter.SelectionStart = _filter.TextLength;
        };
    }

    private void Fill()
    {
        string text = _filter.Text.Trim();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var choice in _choices.Where(c => text.Length == 0 ||
                     c.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase) ||
                     c.Detail.Contains(text, StringComparison.CurrentCultureIgnoreCase))
                 // Names that start with what was typed come first.
                 .OrderBy(c => c.Name.StartsWith(text, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1))
        {
            string name = choice.Name.Replace('\n', ' ');
            string tick = !_several ? string.Empty : _chosen.Contains(choice.Id) ? "\u2611 " : "\u2610 ";
            _list.Items.Add(new Entry(choice.Id,
                tick + (choice.Detail.Length == 0 ? name : $"{name}    \u2014  {choice.Detail}")));
        }

        if (text.Length == 0 && !_several)
            _list.Items.Add(new Entry(string.Empty, "(none)"));
        else if (text.Length > 0 && _add != null &&
                 !_choices.Any(c => string.Equals(c.Name, text, StringComparison.CurrentCultureIgnoreCase)))
            _list.Items.Add(new Entry(null, $"+ Add \"{text}\" to {_table}", text));

        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        _list.EndUpdate();
    }

    private void OnFilterKey(object? sender, KeyEventArgs e)
    {
        int step = e.KeyCode switch { Keys.Down => 1, Keys.Up => -1, Keys.PageDown => 10, Keys.PageUp => -10, _ => 0 };
        if (step != 0 && _list.Items.Count > 0)
            _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + step, 0, _list.Items.Count - 1);
        else if (e.KeyCode == Keys.Enter)
            Accept();
        else if (e.KeyCode == Keys.Tab)
        {
            // Takes what was searched for, but never unticks anything on the way out.
            bool take = !_several || (_filter.Text.Trim().Length > 0 &&
                        _list.SelectedItem is Entry entry && (entry.Id == null || !_chosen.Contains(entry.Id)));
            if (take) Accept();
            Close();
            MoveOn?.Invoke();
        }
        else if (e.KeyCode == Keys.Escape)
            Close();
        else
            return;
        e.Handled = e.SuppressKeyPress = true;
    }

    private void Accept()
    {
        if (_list.SelectedItem is not Entry entry) return;
        string? id = entry.Id;
        if (id == null)
        {
            id = _add?.Invoke(entry.NewName!);
            if (id != null) _choices.Add(new GridChoice(id, entry.NewName!, string.Empty));
        }
        if (id == null) return;

        if (!_several)
        {
            Close();
            Chosen?.Invoke(id, true);
            return;
        }

        bool wanted = !_chosen.Remove(id);
        if (wanted) _chosen.Add(id);
        Chosen?.Invoke(id, wanted);

        int at = _list.SelectedIndex;
        if (_filter.TextLength > 0)
            _filter.Clear(); // ready for the next search
        else
        {
            Fill();
            if (at < _list.Items.Count) _list.SelectedIndex = at;
        }
    }
}
