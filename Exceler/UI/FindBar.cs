using System.ComponentModel;

namespace Exceler;

/// <summary>
/// The line above the table tabs that Ctrl+F opens: what to find, how many there are, and the way to the next. It covers
/// nothing and moves nothing, and stays until it is closed.
/// </summary>
internal sealed class FindBar : Control
{
    /// <summary>A small button that leaves the keyboard where it is, so that typing goes on in the box.</summary>
    private sealed class Glyph : Button
    {
        public Glyph(string text, string name)
        {
            SetStyle(ControlStyles.Selectable, false);
            Text = text;
            AccessibleName = name;
            TabStop = false;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            ForeColor = Theme.MutedText;
            UseMnemonic = false;
        }
    }

    private readonly TextBox _box = new() { AccessibleName = "Find", PlaceholderText = "Find" };
    private readonly Glyph _previous = new("\u25B2", "Previous");
    private readonly Glyph _next = new("\u25BC", "Next");
    private readonly Glyph _close = new("\u2715", "Close");
    private readonly Label _count = new() { AutoSize = true, UseMnemonic = false, ForeColor = Theme.MutedText };
    private readonly LinkLabel _elsewhere = new()
    {
        AutoSize = true, TabStop = false, UseMnemonic = false, LinkColor = Theme.MutedText, VisitedLinkColor = Theme.MutedText,
        ActiveLinkColor = Theme.Accent, LinkBehavior = LinkBehavior.AlwaysUnderline
    };
    private readonly ToolTip _toolTip = new();

    public FindBar()
    {
        SetStyle(ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Font = new Font("Segoe UI", 9f);
        BackColor = Theme.ChromeBack;
        Visible = false;
        Controls.AddRange(new Control[] { _box, _previous, _next, _count, _elsewhere, _close });
        Height = _box.PreferredHeight + 8;

        _toolTip.SetToolTip(_previous, "Previous (Shift+Enter)");
        _toolTip.SetToolTip(_next, "Next (Enter)");
        _toolTip.SetToolTip(_close, "Close (Esc)");
        _box.TextChanged += (_, _) => Typed?.Invoke();
        _box.GotFocus += (_, _) => Entered?.Invoke();
        _box.KeyDown += OnBoxKey;
        _previous.Click += (_, _) => StepRequested?.Invoke(false);
        _next.Click += (_, _) => StepRequested?.Invoke(true);
        _close.Click += (_, _) => CloseRequested?.Invoke();
        _elsewhere.LinkClicked += (_, _) => ElsewhereRequested?.Invoke();
    }

    /// <summary>What to find has changed.</summary>
    public event Action? Typed;

    /// <summary>The box was given the keyboard.</summary>
    public event Action? Entered;

    /// <summary>The next one is wanted (true) or the one before.</summary>
    public event Action<bool>? StepRequested;

    /// <summary>The ones in other tables are wanted.</summary>
    public event Action? ElsewhereRequested;

    public event Action? CloseRequested;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Wanted
    {
        get => _box.Text;
        set => _box.Text = value;
    }

    /// <summary>Shows the bar with the keyboard in its box, ready to type over what was looked for last.</summary>
    public void Open()
    {
        Visible = true;
        _box.Focus();
        _box.SelectAll();
    }

    /// <summary>Says how many there are, here and in other tables (blank: nothing to say).</summary>
    public void Tell(string count, string elsewhere)
    {
        if (_count.Text == count && _elsewhere.Text == elsewhere) return;
        _count.Text = count;
        _elsewhere.Text = elsewhere;
        _elsewhere.Visible = elsewhere.Length > 0;
        PerformLayout();
    }

    private void OnBoxKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyData is Keys.Enter or (Keys.Shift | Keys.Enter)) StepRequested?.Invoke(!e.Shift);
        else if (e.KeyData == Keys.Escape) CloseRequested?.Invoke();
        else return;
        e.SuppressKeyPress = true; // no beep
    }

    private int Scaled(int pixels) => pixels * DeviceDpi / 96;

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int gap = Scaled(6), side = _box.Height;
        int Middle(Control c) => (ClientSize.Height - c.Height) / 2;

        // In a narrow window the box gives way, so that the rest stays in reach.
        int rest = 3 * side + 6 * gap + _count.PreferredSize.Width + (_elsewhere.Text.Length > 0 ? _elsewhere.PreferredSize.Width + 2 * gap : 0);
        int x = gap;
        _box.SetBounds(x, Middle(_box), Math.Clamp(ClientSize.Width - rest, Scaled(80), Scaled(240)), side);
        x = _box.Right + gap;
        foreach (var button in new[] { _previous, _next })
        {
            button.SetBounds(x, (ClientSize.Height - side) / 2, side, side);
            x += side;
        }
        x += gap;
        _count.Location = new Point(x, Middle(_count));
        if (_count.Text.Length > 0) x += _count.PreferredSize.Width + 2 * gap;
        _elsewhere.Location = new Point(x, Middle(_elsewhere));
        _close.SetBounds(ClientSize.Width - side - gap, (ClientSize.Height - side) / 2, side, side);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawLine(pen, 0, 0, ClientSize.Width, 0);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _toolTip.Dispose();
            Font.Dispose();
        }
        base.Dispose(disposing);
    }
}