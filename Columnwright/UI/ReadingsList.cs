using System.Globalization;

namespace Columnwright;

/// <summary>
/// Asks how the dates and amounts of incoming data are written, by showing what a value from each such column would become.
/// Where the data doesn't settle it, nothing is chosen until the user does. Shared by importing and External Source.
/// </summary>
internal sealed class ReadingsList : TableLayoutPanel
{
    /// <summary>One way to read a column, as the list shows it.</summary>
    private sealed record Option(Reading How, string Text)
    {
        public override string ToString() => Text;
    }

    private sealed record Line(string Column, bool IsDate, ComboBox Box, Label Mark);

    private readonly List<Line> _lines = new();
    // What was chosen for a column, by the user or in the saved settings, for when the data is read again.
    private readonly Dictionary<string, Reading> _chosen = new(StringComparer.OrdinalIgnoreCase);
    private bool _filling;

    /// <summary>Raised when the user picks a reading.</summary>
    public event EventHandler? Changed;

    public ReadingsList(IReadOnlyList<string>? convert = null)
    {
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        ColumnCount = 4;
        Margin = new Padding(0);
        Visible = false;
        for (int i = 0; i < ColumnCount; i++) ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        foreach (string entry in convert ?? Array.Empty<string>())
            if (ColumnReading.Parse(entry) is { } saved)
                _chosen[saved.Column] = saved.How;
    }

    /// <summary>Entries for <see cref="ExternalSource.Convert"/>. Before any data was shown, those it started with.</summary>
    public IReadOnlyList<string> Convert => _shown
        ? _lines.Where(l => l.Box.SelectedItem is Option { How: not Reading.AsIs })
            .Select(l => ColumnReading.Write(l.Column, ((Option)l.Box.SelectedItem!).How)).ToList()
        : _chosen.Select(c => ColumnReading.Write(c.Key, c.Value)).ToList();

    /// <summary>The first column that someone has still to decide about, or null.</summary>
    public string? Undecided => _lines.FirstOrDefault(l => l.Box.SelectedIndex < 0)?.Column;

    /// <summary>Whether there is anything to ask. (Visible is false for any control until its window is shown.)</summary>
    public bool HasColumns => _lines.Count > 0;

    private bool _shown;

    /// <summary>Lists the columns of <paramref name="feed"/> that hold dates or amounts written in another way.</summary>
    /// <param name="suggest">
    /// Whether to start with what the data points to. If not, columns nobody has decided about are left as they are, for a
    /// source that has been pulled that way already.
    /// </param>
    public void ShowFor(Feed feed, bool suggest)
    {
        _filling = true;
        SuspendLayout();
        foreach (var old in Controls.Cast<Control>().ToList()) old.Dispose();
        Controls.Clear();
        RowStyles.Clear();
        _lines.Clear();
        _shown = true;

        var guesses = ColumnReading.Guess(feed.Columns.Count, feed.Rows).ToDictionary(g => g.Column);
        for (int c = 0; c < feed.Columns.Count; c++)
        {
            string column = feed.Columns[c];
            bool decided = _chosen.TryGetValue(column, out var chosen);
            guesses.TryGetValue(c, out var guess);
            var choices = (guess?.Choices ?? Array.Empty<Reading>()).ToList();
            if (decided && chosen != Reading.AsIs && !choices.Contains(chosen)) choices.Add(chosen);
            if (choices.Count == 0) continue;

            var values = feed.Rows.Select(r => r[c]).Where(v => v.Trim().Length > 0).ToList();
            // The most telling value is one that the choices disagree about.
            string sample = values.FirstOrDefault(v => choices.Select(how => ColumnReading.Read(v, how)).Distinct().Count() > 1)
                ?? values.FirstOrDefault(v => ColumnReading.Read(v, choices[0]) is { } read && read != v)
                ?? values.FirstOrDefault() ?? string.Empty;

            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300, AccessibleName = $"How {column} is written" };
            box.Items.AddRange(choices.Select(how => (object)new Option(how, Describe(sample, how))).ToArray());
            box.Items.Add(new Option(Reading.AsIs, "Leave as text"));
            var start = decided ? chosen : suggest ? guess?.Suggested : Reading.AsIs;
            box.SelectedIndex = start == null ? -1 : box.Items.Cast<Option>().ToList().FindIndex(o => o.How == start);

            var mark = new Label { Text = "Which is it?", ForeColor = Theme.ErrorText, AutoSize = true, Margin = new Padding(3, 7, 3, 3), Visible = box.SelectedIndex < 0 };
            var line = new Line(column, ColumnReading.IsDate(choices[0]), box, mark);
            box.SelectedIndexChanged += (_, _) => Picked(line);
            _lines.Add(line);

            Controls.Add(Say(Short(column), Theme.Text));
            Controls.Add(Say(Short(sample) + "  \u2192", Theme.MutedText));
            Controls.Add(box);
            Controls.Add(mark);
        }
        Visible = _lines.Count > 0;
        ResumeLayout();
        _filling = false;
    }

    private void Picked(Line line)
    {
        line.Mark.Visible = line.Box.SelectedIndex < 0;
        if (_filling || line.Box.SelectedItem is not Option option) return;
        _chosen[line.Column] = option.How;

        // One file is written in one way, so the answer goes for the other columns that wait for one.
        _filling = true;
        foreach (var other in _lines.Where(l => l.IsDate == line.IsDate && l.Box.SelectedIndex < 0))
            other.Box.SelectedIndex = other.Box.Items.Cast<Option>().ToList().FindIndex(o => o.How == option.How);
        _filling = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static Label Say(string text, Color color) => new()
    {
        Text = text, AutoSize = true, UseMnemonic = false, ForeColor = color, Margin = new Padding(3, 7, 9, 3)
    };

    private static string Short(string text)
    {
        text = text.ReplaceLineEndings(" ");
        return text.Length <= 30 ? text : text[..30] + "...";
    }

    /// <summary>What the sample means if it is read this way: a date with its month in letters, or a plain number.</summary>
    private static string Describe(string sample, Reading how)
    {
        string name = ColumnReading.Name(how);
        if (ColumnReading.Read(sample, how) is not { } read)
            return ColumnReading.IsDate(how) ? $"A date, {name}" : $"A number, as in {name}";
        return ColumnReading.IsDate(how) && ColumnFormat.TryReadIso(read, out var date)
            ? $"{date.ToString("d MMMM yyyy", CultureInfo.CurrentCulture)}  ({name})"
            : $"{read}  (as in {name})";
    }
}
