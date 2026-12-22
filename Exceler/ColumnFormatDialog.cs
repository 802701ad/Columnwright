using System.Globalization;

namespace Exceler;

/// <summary>Asks how a column is to be shown, with a preview. It changes no cells.</summary>
internal sealed class ColumnFormatDialog : Form
{
    private const string CustomExample = "dd mmm yyyy";

    private readonly ComboBox _type;
    private readonly ComboBox _format;
    private readonly TextBox _custom;
    private readonly ColumnFormat? _initial;

    private ColumnFormatDialog(string column, ColumnFormat? initial, string sample)
    {
        _initial = initial;

        Text = $"Column Format - {column}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleDimensions = new SizeF(7F, 15F);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(380, 232);

        var typeLabel = new Label { Text = "Type:", Location = new Point(14, 17), AutoSize = true };
        _type = new ComboBox { Location = new Point(100, 14), Width = 266, DropDownStyle = ComboBoxStyle.DropDownList };
        _type.Items.AddRange(new object[] { "Text (as typed)", "Date" });

        var formatLabel = new Label { Text = "Show as:", Location = new Point(14, 49), AutoSize = true };
        _format = new ComboBox { Location = new Point(100, 46), Width = 266, DropDownStyle = ComboBoxStyle.DropDownList };
        _format.Items.AddRange(new object[] { "Short date (local)", "Long date (local)", "ISO (yyyy-mm-dd)", "Custom" });

        var customLabel = new Label { Text = "Custom:", Location = new Point(14, 81), AutoSize = true };
        _custom = new TextBox { Location = new Point(100, 78), Width = 266, Text = CustomExample };

        var preview = new Label { Location = new Point(14, 116), Size = new Size(352, 20), UseMnemonic = false };
        var hint = new Label
        {
            Text = "Only the display changes. Dates are stored as yyyy-mm-dd, and a local date typed into the column is " +
                   "stored that way.",
            Location = new Point(14, 140), Size = new Size(352, 40), ForeColor = SystemColors.GrayText
        };

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(210, 194), Size = new Size(75, 26) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(291, 194), Size = new Size(75, 26) };

        _type.SelectedIndex = initial?.IsDate == true ? 1 : 0;
        string current = initial?.IsDate == true ? initial.Format : ColumnFormat.ShortDate;
        _format.SelectedIndex = current.ToLowerInvariant() switch
        {
            ColumnFormat.ShortDate or "" => 0,
            ColumnFormat.LongDate => 1,
            ColumnFormat.IsoDate => 2,
            _ => 3
        };
        if (_format.SelectedIndex == 3) _custom.Text = current;

        void Refresh()
        {
            bool date = _type.SelectedIndex == 1;
            _format.Enabled = date;
            _custom.Enabled = date && _format.SelectedIndex == 3;
            preview.Text = "Preview:  " + (Selected?.Show(sample, CultureInfo.CurrentCulture) ?? sample);
            ok.Enabled = !_custom.Enabled || _custom.Text.Trim().Length > 0;
        }
        _type.SelectedIndexChanged += (_, _) => Refresh();
        _format.SelectedIndexChanged += (_, _) => Refresh();
        _custom.TextChanged += (_, _) => Refresh();
        Refresh();

        AcceptButton = ok;
        CancelButton = cancel;
        Controls.AddRange(new Control[]
            { typeLabel, _type, formatLabel, _format, customLabel, _custom, preview, hint, ok, cancel });
    }

    private ColumnFormat? Selected
    {
        get
        {
            // A type this version doesn't know shows as Text; leaving it that way keeps it.
            if (_type.SelectedIndex != 1) return _initial is { IsDate: false } ? _initial : null;

            return ColumnFormat.Date(_format.SelectedIndex switch
            {
                0 => ColumnFormat.ShortDate,
                1 => ColumnFormat.LongDate,
                2 => ColumnFormat.IsoDate,
                _ => _custom.Text.Trim()
            });
        }
    }

    /// <summary>False if cancelled; otherwise <paramref name="format"/> is the choice, null for plain text.</summary>
    public static bool TryPrompt(
        IWin32Window owner, string column, ColumnFormat? initial, string sample, out ColumnFormat? format)
    {
        using var dialog = new ColumnFormatDialog(column, initial, sample);
        bool accepted = dialog.ShowDialog(owner) == DialogResult.OK;
        format = accepted ? dialog.Selected : initial;
        return accepted;
    }
}
