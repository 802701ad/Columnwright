namespace Exceler;

/// <summary>What was chosen: the source, or null to remove it.</summary>
internal sealed record ExternalChoice(ExternalSource? Source);

/// <summary>Sets where a table is pulled from and how its data is read.</summary>
internal static class ExternalSourceDialog
{
    public static ExternalChoice? Prompt(IWin32Window owner, GridModel model)
    {
        const string title = "External Source";
        var current = model.External ?? new ExternalSource { Mode = "purge" };

        using var form = new Form
        {
            Text = title,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            AutoScaleDimensions = new SizeF(7F, 15F),
            AutoScaleMode = AutoScaleMode.Font
        };
        var layout = new TableLayoutPanel
        {
            ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10)
        };

        T Add<T>(string label, T control) where T : Control
        {
            layout.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 7, 12, 3) });
            control.Width = 420;
            layout.Controls.Add(control);
            return control;
        }
        TextBox Box(string label, string text) => Add(label, new TextBox { Text = text });
        ComboBox Choice(string label, string[] items, string selected)
        {
            var combo = Add(label, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
            combo.Items.AddRange(items);
            combo.SelectedItem = items.Contains(selected) ? selected : items[0];
            return combo;
        }
        void Explain(string text) => Add(string.Empty, new Label
        {
            Text = text, AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = SystemColors.GrayText, UseMnemonic = false
        });

        var source = Box("&Source:", current.Source);
        Explain("A URL, or a file path (relative to the database's folder). Start with = for a formula, " +
                "such as =\"feeds/\" || Symbol() || \".json\", using Library functions.");
        var format = Choice("&Format:", ExternalSource.Formats, current.Format);
        var arrangement = Choice("JSON &layout:", ExternalSource.Layouts, current.Layout);
        var rows = Box("&Rows at:", current.Rows);
        Explain("The path to the data, such as Results.series[0].data. Blank: the whole document.");
        var where = Box("&Where:", current.Where);
        var nulls = Box("Bla&nk markers:", string.Join(", ", current.Nulls));
        var key = Box("&Key columns:", string.Join(", ", current.Key));
        var order = Box("&Order by:", string.Join(", ", current.Order));
        var mode = Choice("&Mode:", ExternalSource.Modes, current.Mode);
        Explain("upsert: update rows with the same key, add the rest.  add: add only new keys (all rows without a key).  " +
                "purge: replace the rows, keeping the ID and your own columns where the key matches.");
        var columns = Add("&Columns:", new TextBox
        {
            Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Both, WordWrap = false, Height = 90,
            Font = Theme.CreateMonoFont(),
            Text = string.Join("\r\n", current.Columns.Select(c => $"{c.Key} = {c.Value}"))
        });
        Explain("Optional, one per line: Name = formula over the incoming fields. Blank takes every field.");

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
        var ok = new Button { Text = "OK" };
        var remove = new Button { Text = "Remove Source", AutoSize = true, Enabled = model.External != null };
        buttons.Controls.AddRange(new Control[] { cancel, ok, remove });
        Add(string.Empty, buttons);

        format.SelectedIndexChanged += (_, _) => arrangement.Enabled = (string)format.SelectedItem! == "json";
        arrangement.Enabled = current.Format == "json";

        static List<string> Names(string text) =>
            text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

        ExternalChoice? result = null;
        ok.Click += (_, _) =>
        {
            var made = new List<KeyValuePair<string, string>>();
            string? error = null;
            foreach (string line in columns.Lines.Where(l => l.Trim().Length > 0))
            {
                int equals = line.IndexOf('=');
                string name = equals < 0 ? string.Empty : line[..equals].Trim();
                string formula = equals < 0 ? string.Empty : line[(equals + 1)..].Trim();
                if (name.Length == 0 || formula.Length == 0) error = $"Write each column as Name = formula. Not: {line}";
                else if (made.Any(c => string.Equals(c.Key, name, StringComparison.OrdinalIgnoreCase)))
                    error = $"The column '{name}' is listed twice.";
                else error ??= model.CheckColumnFormula(formula.TrimStart('=')) is { } problem ? $"{name}: {problem}" : null;
                made.Add(new(name, formula));
            }

            var chosen = new ExternalSource
            {
                Source = source.Text.Trim(),
                Format = (string)format.SelectedItem!,
                Layout = (string)arrangement.SelectedItem!,
                Rows = rows.Text.Trim(),
                Where = where.Text.Trim(),
                Nulls = Names(nulls.Text),
                Key = Names(key.Text),
                Order = Names(order.Text),
                Mode = (string)mode.SelectedItem!,
                Columns = made
            };
            chosen = chosen.KeepingFields(model.External);

            error ??= chosen.Check();
            if (error != null)
            {
                MessageBox.Show(form, error, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            result = new ExternalChoice(chosen);
            form.DialogResult = DialogResult.OK;
        };
        remove.Click += (_, _) =>
        {
            result = new ExternalChoice(null);
            form.DialogResult = DialogResult.OK;
        };

        form.Controls.Add(layout);
        form.AutoSize = true;
        form.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        return form.ShowDialog(owner) == DialogResult.OK ? result : null;
    }
}
