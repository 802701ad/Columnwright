namespace Columnwright;

/// <summary>
/// The line above the grid with the order of the table: "Order ↑ Year ↑ Month  Change". It is always there, so it is kept
/// quiet: grey words, the columns a little darker, and links that light up only under the pointer. When the order is
/// settled it may go on to suggest a validation.
/// </summary>
internal sealed class OrderBar : Control
{
    private const TextFormatFlags Flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                                          TextFormatFlags.VerticalCenter;

    private static readonly Color Quiet = Color.FromArgb(104, 109, 114);
    private static readonly Color Attention = Color.FromArgb(150, 82, 0); // dark enough to read on the light bar

    private readonly ToolTip _toolTip = new() { AutoPopDelay = 30_000 };
    private readonly List<LinkLabel> _links = new();
    private readonly List<(OrderPart Part, Rectangle Box)> _texts = new();
    private OrderStatus? _status;

    public OrderBar()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Font = new Font("Segoe UI", 9f);
        Height = Font.Height + 10;
        BackColor = Theme.ChromeBack;
        Visible = false;
    }

    /// <summary>One of the links was clicked.</summary>
    public event Action<OrderAction, OrderStatus>? Chosen;

    /// <summary>Shows a status; null hides the bar.</summary>
    public void Show(OrderStatus? status)
    {
        bool same = _status != null && status != null && _status.Urgent == status.Urgent && _status.Parts.SequenceEqual(status.Parts);
        if (status != null && _status?.Tip != status.Tip) _toolTip.SetToolTip(this, status.Tip);
        if (status == null || same)
        {
            _status = status;
            Visible = status != null;
            return;
        }

        var links = status.Parts.Where(p => p.Kind == OrderPartKind.Link).ToList();
        SuspendLayout();
        _status = status;
        while (_links.Count < links.Count) _links.Add(NewLink());
        for (int i = 0; i < _links.Count; i++)
        {
            _links[i].Visible = i < links.Count;
            if (i >= links.Count) continue;
            _links[i].Text = links[i].Text;
            _links[i].Tag = links[i].Action;
        }
        ResumeLayout();
        Visible = true; // only now: showing it lays it out, which needs the links
        PerformLayout();
    }

    private LinkLabel NewLink()
    {
        var link = new LinkLabel
        {
            AutoSize = true, TabStop = false, UseMnemonic = false, Margin = Padding.Empty,
            LinkColor = Quiet, VisitedLinkColor = Quiet, ActiveLinkColor = Theme.Accent, LinkBehavior = LinkBehavior.AlwaysUnderline
        };
        link.MouseEnter += (_, _) => link.LinkColor = Theme.Accent;
        link.MouseLeave += (_, _) => link.LinkColor = Quiet;
        link.LinkClicked += (_, _) =>
        {
            link.LinkColor = Quiet; // it may move away from under the pointer
            if (_status is { } status && link.Tag is OrderAction action) Chosen?.Invoke(action, status);
        };
        Controls.Add(link);
        return link;
    }

    private int Scaled(int pixels) => pixels * DeviceDpi / 96;

    private int WidthOf(string text) => TextRenderer.MeasureText(text, Font, Size.Empty, Flags).Width;

    private int ArrowWidth(OrderPart part) => part.Kind == OrderPartKind.Column ? WidthOf(part.Arrow) + Scaled(3) : 0;

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        _texts.Clear();
        if (_status == null) return;

        // Pieces that belong together are close; what is a matter of its own stands apart.
        var parts = _status.Parts;
        var gaps = parts.Select((p, i) => Scaled(i == 0 ? 10 : p.Apart ? 28 : p.Kind == OrderPartKind.Link ? 14 : 9)).ToArray();
        int link = 0;
        var widths = parts.Select(p => p.Kind == OrderPartKind.Link ? _links[link++].PreferredSize.Width : ArrowWidth(p) + WidthOf(p.Text)).ToArray();

        // Without room for everything, the longest texts give way, so that the links stay in reach.
        int excess = gaps.Sum() + widths.Sum() + Scaled(10) - ClientSize.Width, least = Scaled(40);
        while (excess > 0)
        {
            int longest = Enumerable.Range(0, parts.Count)
                .Where(i => parts[i].Kind != OrderPartKind.Link && widths[i] > least)
                .DefaultIfEmpty(-1).MaxBy(i => i < 0 ? 0 : widths[i]);
            if (longest < 0) break;
            int cut = Math.Min(Math.Min(excess, widths[longest] - least), Scaled(20));
            widths[longest] -= cut;
            excess -= cut;
        }

        int x = 0;
        link = 0;
        for (int i = 0; i < parts.Count; i++)
        {
            x += gaps[i];
            if (parts[i].Kind == OrderPartKind.Link)
            {
                var label = _links[link++];
                label.Location = new Point(x, (ClientSize.Height - label.Height) / 2);
            }
            else _texts.Add((parts[i], new Rectangle(x, 0, widths[i], ClientSize.Height)));
            x += widths[i];
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_status == null) return;
        if (_status.Urgent)
            using (var mark = new SolidBrush(Theme.ExceptionMark))
                e.Graphics.FillRectangle(mark, 0, 0, Scaled(3), Height);
        foreach (var (part, box) in _texts)
        {
            int arrow = ArrowWidth(part);
            if (arrow > 0) TextRenderer.DrawText(e.Graphics, part.Arrow, Font, box, Quiet, Flags);
            var color = part.Kind switch
            {
                OrderPartKind.Column => Theme.Text,
                OrderPartKind.Note => _status.Urgent ? Attention : Theme.MutedText,
                _ => Quiet
            };
            TextRenderer.DrawText(e.Graphics, part.Text, Font, new Rectangle(box.X + arrow, box.Y, Math.Max(0, box.Width - arrow), box.Height),
                color, Flags | TextFormatFlags.EndEllipsis);
        }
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
