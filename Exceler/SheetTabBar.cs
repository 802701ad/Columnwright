using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace Exceler;

public sealed class SheetTabItem
{
    public SheetTabItem(string name, object? tag)
    {
        Name = name;
        Tag = tag;
    }

    public string Name { get; set; }
    public object? Tag { get; set; }
}

public sealed class TabSelectingEventArgs : EventArgs
{
    public TabSelectingEventArgs(int currentIndex, int newIndex)
    {
        CurrentIndex = currentIndex;
        NewIndex = newIndex;
    }

    public int CurrentIndex { get; }
    public int NewIndex { get; }
    public bool Cancel { get; set; }
}

public sealed class TabIndexEventArgs : EventArgs
{
    public TabIndexEventArgs(int index) => Index = index;
    public int Index { get; }
}

public sealed class TabRenameEventArgs : EventArgs
{
    public TabRenameEventArgs(int index, string oldName, string newName)
    {
        Index = index;
        OldName = oldName;
        NewName = newName;
    }

    public int Index { get; }
    public string OldName { get; }
    public string NewName { get; }
    public bool Cancel { get; set; }
}

/// <summary>
/// Excel-style bottom sheet tab bar with inline rename, add (+), delete, drag to reorder, scrolling, a list of all
/// tables when they don't all fit, and a context menu.
/// </summary>
public sealed class SheetTabBar : Control
{
    private const int LeftMargin = 6;
    private const int RightMargin = 6;
    private const int ScrollBtnWidth = 20;
    private const int AddBtnWidth = 26;
    private const int TabPadLeft = 12;
    private const int TabPadRight = 6;
    private const int CloseBtnSize = 16;
    private const int CloseBtnZone = CloseBtnSize + 8; // the gap keeps the ✕ clear of the name
    private const int MarkerZone = 18;
    private const int MinTabWidth = 56;
    private const int MaxTabTextWidth = 200;
    private const int ScrollStep = 80;
    private const int RepeatDelay = 350;
    private const int RepeatInterval = 60;

    /// <summary>A table with a special job, which its tab marks with an icon.</summary>
    private enum Marker { None, Library, Reports }

    private static readonly Color BarBackColor = Theme.ChromeBack;
    private static readonly Color TabHoverColor = Color.FromArgb(230, 232, 236);
    private static readonly Color BorderColor = Theme.Border;
    private static readonly Color TextColor = Theme.MutedText;
    private static readonly Color ActiveTextColor = Theme.Text;
    private static readonly Color AccentColor = Theme.Accent;
    private static readonly Color CloseHoverColor = Color.FromArgb(220, 222, 226);
    private static readonly Color DisabledColor = Color.FromArgb(175, 180, 186);

    private readonly List<SheetTabItem> _tabs = new();
    private readonly List<Rectangle> _tabRects = new();
    private readonly ToolTip _toolTip = new();
    private readonly ContextMenuStrip _contextMenu = new();
    private readonly ContextMenuStrip _listMenu = new();
    private readonly ToolStripMenuItem _menuNewTable;
    private readonly ToolStripMenuItem _menuRenameTable;
    private readonly ToolStripSeparator _menuSeparator = new();
    private readonly ToolStripMenuItem _menuDeleteTable;
    private readonly TextBox _renameBox;
    private readonly System.Windows.Forms.Timer _scrollTimer = new();

    private Font _boldFont;
    private int _selectedIndex = -1;
    private int _scrollOffset;
    private int _totalTabsWidth;
    private int _tabViewportLeft;
    private int _tabViewportRight;
    private bool _showScrollButtons;
    private Rectangle _scrollLeftRect;
    private Rectangle _scrollRightRect;
    private Rectangle _listBtnRect;
    private Rectangle _addBtnRect;

    private bool _allowCreate = true;
    private int _hoverTabIndex = -1;
    private bool _hoverClose;
    private bool _hoverAdd;
    private bool _hoverScrollLeft;
    private bool _hoverScrollRight;
    private bool _hoverList;
    private int _contextTabIndex = -1;
    private int _renamingIndex = -1;
    private bool _committingRename;
    private string _lastToolTipText = string.Empty;

    private int _pressedTab = -1; // the tab under a held left button, which may become a drag
    private Point _pressedAt;
    private bool _dragging;
    private int _dropIndex = -1; // the gap the dragged tab would go into: 0 (before the first) to TabCount
    private int _scrollDirection; // -1 or 1 while the timer scrolls

    public event EventHandler<TabSelectingEventArgs>? TabSelecting;
    public event EventHandler? SelectedIndexChanged;
    public event EventHandler? NewTabRequested;
    public event EventHandler<TabIndexEventArgs>? DeleteTabRequested;
    public event EventHandler<TabRenameEventArgs>? TabRenameRequested;

    /// <summary>Raised before a tab that the user dragged goes to another place.</summary>
    public event EventHandler? TabsReordering;

    /// <summary>Raised after the user dragged a tab to another place.</summary>
    public event EventHandler? TabsReordered;

    public SheetTabBar()
    {
        SetStyle(ControlStyles.UserPaint
               | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.ResizeRedraw, true);

        Height = 30;
        Font = new Font("Segoe UI", 9f);
        _boldFont = new Font(Font, FontStyle.Bold);
        BackColor = BarBackColor;

        _menuNewTable = new ToolStripMenuItem("New Table", null, (_, _) => NewTabRequested?.Invoke(this, EventArgs.Empty));
        _menuRenameTable = new ToolStripMenuItem("Rename...", null, (_, _) =>
        {
            if (_contextTabIndex >= 0 && _contextTabIndex < _tabs.Count)
                BeginRename(_contextTabIndex);
        });
        _menuDeleteTable = new ToolStripMenuItem("Delete", null, (_, _) =>
        {
            if (_contextTabIndex >= 0 && _contextTabIndex < _tabs.Count)
                DeleteTabRequested?.Invoke(this, new TabIndexEventArgs(_contextTabIndex));
        });
        _contextMenu.Items.AddRange(new ToolStripItem[]
        {
            _menuNewTable,
            _menuRenameTable,
            _menuSeparator,
            _menuDeleteTable
        });

        _renameBox = new TextBox
        {
            Visible = false,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Font
        };
        _renameBox.KeyDown += RenameBox_KeyDown;
        _renameBox.LostFocus += RenameBox_LostFocus;
        Controls.Add(_renameBox);

        _scrollTimer.Tick += (_, _) =>
        {
            _scrollTimer.Interval = RepeatInterval;
            ScrollTabsBy(_scrollDirection * (_dragging ? ScrollStep / 4 : ScrollStep / 2));
            if (_dragging) UpdateDropIndex(PointToClient(MousePosition));
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _scrollTimer.Dispose();
            _boldFont.Dispose();
            _toolTip.Dispose();
            _contextMenu.Dispose();
            _listMenu.Dispose();
            _renameBox.Dispose();
        }
        base.Dispose(disposing);
    }

    [Browsable(false)]
    public IReadOnlyList<SheetTabItem> Tabs => _tabs;

    [Browsable(false)]
    public int TabCount => _tabs.Count;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _selectedIndex;
        set => SelectTab(value, raiseSelecting: false);
    }

    [Browsable(false)]
    public SheetTabItem? SelectedTab =>
        _selectedIndex >= 0 && _selectedIndex < _tabs.Count ? _tabs[_selectedIndex] : null;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool AllowCreate
    {
        get => _allowCreate;
        set
        {
            if (_allowCreate == value) return;
            _allowCreate = value;
            Invalidate();
        }
    }

    public void SetTabs(IEnumerable<(string Name, object? Tag)> tabs, int selectedIndex = 0)
    {
        CancelRename();
        EndDrag();
        _tabs.Clear();
        foreach (var (name, tag) in tabs)
            _tabs.Add(new SheetTabItem(name, tag));

        _scrollOffset = 0;
        _selectedIndex = _tabs.Count > 0 ? Math.Clamp(selectedIndex, 0, _tabs.Count - 1) : -1;
        RecalcLayout();
        EnsureTabVisible(_selectedIndex);
        Invalidate();
    }

    public void ClearTabs()
    {
        CancelRename();
        EndDrag();
        _tabs.Clear();
        _selectedIndex = -1;
        _scrollOffset = 0;
        RecalcLayout();
        Invalidate();
    }

    public int AddTab(string name, object? tag, bool select = true)
    {
        CancelRename();
        EndDrag();
        _tabs.Add(new SheetTabItem(name, tag));
        int newIndex = _tabs.Count - 1;
        if (select)
            _selectedIndex = newIndex;

        RecalcLayout();
        EnsureTabVisible(_selectedIndex);
        Invalidate();
        if (select)
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        return newIndex;
    }

    public void RemoveTabAt(int index)
    {
        if (index < 0 || index >= _tabs.Count) return;
        CancelRename();
        EndDrag();
        _tabs.RemoveAt(index);

        if (_tabs.Count == 0)
        {
            _selectedIndex = -1;
        }
        else if (_selectedIndex == index)
        {
            _selectedIndex = Math.Min(index, _tabs.Count - 1);
        }
        else if (_selectedIndex > index)
        {
            _selectedIndex--;
        }

        RecalcLayout();
        EnsureTabVisible(_selectedIndex);
        Invalidate();
        SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Selects a tab as a click on it would, so <see cref="TabSelecting"/> can refuse.</summary>
    public bool TrySelect(int index) => index >= 0 && SelectTab(index, raiseSelecting: true);

    public void BeginRename(int index)
    {
        if (index < 0 || index >= _tabs.Count) return;
        if (_selectedIndex != index && !SelectTab(index, raiseSelecting: true))
            return;

        RecalcLayout();
        EnsureTabVisible(index);
        if (index >= _tabRects.Count) return;

        _renamingIndex = index;
        var rect = _tabRects[index];
        int boxW = Math.Max(rect.Width - 6, 90);
        int maxRight = Math.Max(rect.X + 40, _tabViewportRight - 2);
        int boxX = Math.Min(rect.X + 3, Math.Max(_tabViewportLeft, maxRight - boxW));
        boxW = Math.Min(boxW, Math.Max(40, ClientSize.Width - boxX - 4));
        int boxH = Math.Min(_renameBox.PreferredHeight, Math.Max(18, Height - 6));
        int boxY = (Height - boxH) / 2;

        _renameBox.SetBounds(boxX, boxY, boxW, boxH);
        _renameBox.Text = _tabs[index].Name;
        _renameBox.Visible = true;
        _renameBox.BringToFront();
        _renameBox.Focus();
        _renameBox.SelectAll();
    }

    public void CancelRename()
    {
        if (_renamingIndex < 0) return;
        _renamingIndex = -1;
        _renameBox.Visible = false;
    }

    private bool SelectTab(int index, bool raiseSelecting)
    {
        if (index < -1 || index >= _tabs.Count) return false;
        if (index == _selectedIndex)
        {
            EnsureTabVisible(index);
            Invalidate();
            return true;
        }

        if (raiseSelecting)
        {
            var args = new TabSelectingEventArgs(_selectedIndex, index);
            TabSelecting?.Invoke(this, args);
            if (args.Cancel) return false;
        }

        CancelRename();
        _selectedIndex = index;
        RecalcLayout();
        EnsureTabVisible(_selectedIndex);
        Invalidate();
        SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        _boldFont.Dispose();
        _boldFont = new Font(Font, FontStyle.Bold);
        _renameBox.Font = Font;
        RecalcLayout();
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        RecalcLayout();
        EnsureTabVisible(_selectedIndex);
        Invalidate();
    }

    private static Marker MarkerOf(string name) =>
        FunctionLibrary.IsLibrary(name) ? Marker.Library :
        Reports.IsReports(name) ? Marker.Reports : Marker.None;

    private int TextWidth(string name) =>
        TextRenderer.MeasureText(name, _boldFont, new Size(int.MaxValue, int.MaxValue),
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;

    // A tab's width depends only on its name, so selecting or pointing at a tab never moves the others.
    private void RecalcLayout()
    {
        _tabRects.Clear();

        var widths = new int[_tabs.Count];
        int totalW = 0;
        for (int i = 0; i < _tabs.Count; i++)
        {
            int textW = Math.Min(TextWidth(_tabs[i].Name), MaxTabTextWidth);
            int marker = MarkerOf(_tabs[i].Name) == Marker.None ? 0 : MarkerZone;
            int w = Math.Max(MinTabWidth, TabPadLeft + marker + textW + CloseBtnZone + TabPadRight);
            widths[i] = w;
            totalW += w;
        }
        _totalTabsWidth = totalW;

        int noScrollAvail = Math.Max(0, ClientSize.Width - LeftMargin - AddBtnWidth - RightMargin - 4);
        _showScrollButtons = _totalTabsWidth > noScrollAvail;

        if (_showScrollButtons)
        {
            int btnY = 3;
            int btnH = Math.Max(16, Height - 6);
            _scrollLeftRect = new Rectangle(LeftMargin, btnY, ScrollBtnWidth, btnH);
            _scrollRightRect = new Rectangle(LeftMargin + ScrollBtnWidth, btnY, ScrollBtnWidth, btnH);
            _listBtnRect = new Rectangle(LeftMargin + ScrollBtnWidth * 2, btnY, ScrollBtnWidth, btnH);
            _tabViewportLeft = LeftMargin + ScrollBtnWidth * 3 + 4;
            _tabViewportRight = Math.Max(_tabViewportLeft, ClientSize.Width - RightMargin - AddBtnWidth - 4);

            int maxScroll = Math.Max(0, _totalTabsWidth - (_tabViewportRight - _tabViewportLeft));
            _scrollOffset = Math.Clamp(_scrollOffset, 0, maxScroll);
            _addBtnRect = new Rectangle(_tabViewportRight + 4, (Height - AddBtnWidth) / 2, AddBtnWidth, AddBtnWidth);
        }
        else
        {
            _scrollLeftRect = Rectangle.Empty;
            _scrollRightRect = Rectangle.Empty;
            _listBtnRect = Rectangle.Empty;
            _scrollOffset = 0;
            _tabViewportLeft = LeftMargin;
            _tabViewportRight = Math.Min(ClientSize.Width - RightMargin - AddBtnWidth - 4, _tabViewportLeft + _totalTabsWidth);
            _addBtnRect = new Rectangle(_tabViewportLeft + _totalTabsWidth + 4, (Height - AddBtnWidth) / 2, AddBtnWidth, AddBtnWidth);
        }

        int x = _tabViewportLeft - _scrollOffset;
        for (int i = 0; i < _tabs.Count; i++)
        {
            _tabRects.Add(new Rectangle(x, 0, widths[i], Height));
            x += widths[i];
        }
    }

    private Rectangle CloseRect(int index)
    {
        var rect = _tabRects[index];
        return new Rectangle(rect.Right - TabPadRight - CloseBtnSize, (Height - CloseBtnSize) / 2, CloseBtnSize, CloseBtnSize);
    }

    private void EnsureTabVisible(int index)
    {
        if (index < 0 || index >= _tabRects.Count || !_showScrollButtons) return;
        int viewportW = _tabViewportRight - _tabViewportLeft;
        if (viewportW <= 0) return;

        var rect = _tabRects[index];
        int relLeft = rect.Left - _tabViewportLeft + _scrollOffset;
        int relRight = relLeft + rect.Width;

        int nextScroll = _scrollOffset;
        if (relRight > nextScroll + viewportW) nextScroll = relRight - viewportW;
        if (relLeft < nextScroll) nextScroll = relLeft;

        int maxScroll = Math.Max(0, _totalTabsWidth - viewportW);
        nextScroll = Math.Clamp(nextScroll, 0, maxScroll);
        if (nextScroll != _scrollOffset)
        {
            _scrollOffset = nextScroll;
            RecalcLayout();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BarBackColor);

        using var borderPen = new Pen(BorderColor);
        g.DrawLine(borderPen, 0, 0, ClientSize.Width, 0);

        // Clip tab strip to its viewport so scrolled tabs never bleed into scroll or + buttons.
        var prevClip = g.Clip;
        g.SetClip(new Rectangle(_tabViewportLeft, 0, Math.Max(0, _tabViewportRight - _tabViewportLeft), Height));

        const TextFormatFlags textFlags =
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis |
            TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping; // drawn as it is measured

        for (int i = 0; i < _tabs.Count; i++)
        {
            var rect = _tabRects[i];
            if (rect.Right <= _tabViewportLeft || rect.Left >= _tabViewportRight)
                continue;

            bool active = i == _selectedIndex;
            bool hovered = i == _hoverTabIndex && !_dragging;
            if (active)
            {
                using var activeBg = new SolidBrush(Color.White);
                g.FillRectangle(activeBg, rect.X, 0, rect.Width, Height);
                g.DrawLine(borderPen, rect.Left, 0, rect.Left, Height - 1);
                g.DrawLine(borderPen, rect.Right - 1, 0, rect.Right - 1, Height - 1);

                using var accentBrush = new SolidBrush(AccentColor);
                g.FillRectangle(accentBrush, rect.X, Height - 3, rect.Width, 3);
            }
            else
            {
                if (hovered)
                {
                    using var hoverBg = new SolidBrush(TabHoverColor);
                    g.FillRectangle(hoverBg, rect.X, 1, rect.Width, Height - 1);
                }
                g.DrawLine(borderPen, rect.Right - 1, 6, rect.Right - 1, Height - 6);
            }

            int textLeft = rect.X + TabPadLeft;
            var marker = MarkerOf(_tabs[i].Name);
            if (marker != Marker.None)
            {
                DrawMarker(g, new Rectangle(textLeft, (Height - 12) / 2, 12, 12), marker);
                textLeft += MarkerZone;
            }

            var textRect = new Rectangle(textLeft, 1, Math.Max(0, rect.Right - TabPadRight - CloseBtnZone - textLeft), Height - 4);
            TextRenderer.DrawText(g, _tabs[i].Name, active ? _boldFont : Font, textRect,
                active ? ActiveTextColor : TextColor, textFlags);

            if (active || hovered)
                DrawCloseGlyph(g, CloseRect(i), hovered && _hoverClose);
        }

        if (_dragging && _dropIndex >= 0 && _tabRects.Count > 0)
        {
            int x = _dropIndex < _tabRects.Count ? _tabRects[_dropIndex].Left : _tabRects[^1].Right;
            x = Math.Clamp(x - 1, _tabViewportLeft, Math.Max(_tabViewportLeft, _tabViewportRight - 3));
            using var marker = new SolidBrush(AccentColor);
            g.FillRectangle(marker, x, 2, 3, Height - 4);
        }

        g.Clip = prevClip;

        if (_showScrollButtons)
        {
            int maxScroll = Math.Max(0, _totalTabsWidth - (_tabViewportRight - _tabViewportLeft));
            DrawScrollButton(g, _scrollLeftRect, isLeft: true, enabled: _scrollOffset > 0, hovered: _hoverScrollLeft);
            DrawScrollButton(g, _scrollRightRect, isLeft: false, enabled: _scrollOffset < maxScroll, hovered: _hoverScrollRight);
            DrawListButton(g, _listBtnRect, _hoverList);
        }

        DrawAddButton(g, _addBtnRect, _allowCreate, _hoverAdd);

        base.OnPaint(e);
    }

    /// <summary>"fx" for the shared functions; small bars for the saved reports.</summary>
    private void DrawMarker(Graphics g, Rectangle rect, Marker marker)
    {
        if (marker == Marker.Library)
        {
            using var font = new Font(Font.FontFamily, 8f, FontStyle.Italic | FontStyle.Bold);
            TextRenderer.DrawText(g, "fx", font, Rectangle.Inflate(rect, 3, 3), AccentColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.PreserveGraphicsClipping);
            return;
        }

        using var brush = new SolidBrush(AccentColor);
        g.FillRectangle(brush, rect.X + 1, rect.Y + 6, 2, 5);
        g.FillRectangle(brush, rect.X + 5, rect.Y + 1, 2, 10);
        g.FillRectangle(brush, rect.X + 9, rect.Y + 4, 2, 7);
    }

    private static void DrawCloseGlyph(Graphics g, Rectangle rect, bool hovered)
    {
        var prev = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (hovered)
        {
            using var hoverBg = new SolidBrush(CloseHoverColor);
            g.FillEllipse(hoverBg, rect);
        }

        Color glyphColor = hovered ? Color.FromArgb(180, 45, 45) : Color.FromArgb(120, 125, 132);
        using var pen = new Pen(glyphColor, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        int pad = 5;
        g.DrawLine(pen, rect.Left + pad, rect.Top + pad, rect.Right - pad, rect.Bottom - pad);
        g.DrawLine(pen, rect.Right - pad, rect.Top + pad, rect.Left + pad, rect.Bottom - pad);

        g.SmoothingMode = prev;
    }

    private static void DrawScrollButton(Graphics g, Rectangle rect, bool isLeft, bool enabled, bool hovered)
    {
        if (hovered && enabled)
        {
            using var hoverBg = new SolidBrush(TabHoverColor);
            g.FillRectangle(hoverBg, rect);
        }

        var prev = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Color color = enabled ? TextColor : DisabledColor;
        using var pen = new Pen(color, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        int cx = rect.X + rect.Width / 2;
        int cy = rect.Y + rect.Height / 2;
        if (isLeft)
            g.DrawLines(pen, new Point[] { new(cx + 2, cy - 4), new(cx - 2, cy), new(cx + 2, cy + 4) });
        else
            g.DrawLines(pen, new Point[] { new(cx - 2, cy - 4), new(cx + 2, cy), new(cx - 2, cy + 4) });

        g.SmoothingMode = prev;
    }

    private static void DrawListButton(Graphics g, Rectangle rect, bool hovered)
    {
        if (hovered)
        {
            using var hoverBg = new SolidBrush(TabHoverColor);
            g.FillRectangle(hoverBg, rect);
        }

        using var pen = new Pen(TextColor, 1f);
        int cx = rect.X + rect.Width / 2;
        int cy = rect.Y + rect.Height / 2;
        for (int y = cy - 4; y <= cy + 4; y += 4)
            g.DrawLine(pen, cx - 5, y, cx + 5, y);
    }

    private static void DrawAddButton(Graphics g, Rectangle rect, bool enabled, bool hovered)
    {
        var prev = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (hovered && enabled)
        {
            using var hoverBg = new SolidBrush(TabHoverColor);
            g.FillEllipse(hoverBg, rect.X + 2, rect.Y + 2, rect.Width - 4, rect.Height - 4);
        }

        Color color = enabled ? TextColor : DisabledColor;
        using var pen = new Pen(color, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        int cx = rect.X + rect.Width / 2;
        int cy = rect.Y + rect.Height / 2;
        g.DrawLine(pen, cx - 5, cy, cx + 5, cy);
        g.DrawLine(pen, cx, cy - 5, cx, cy + 5);

        g.SmoothingMode = prev;
    }

    private int HitTestTab(Point p)
    {
        if (p.X < _tabViewportLeft || p.X >= _tabViewportRight)
            return -1;

        for (int i = 0; i < _tabRects.Count; i++)
        {
            if (_tabRects[i].Contains(p))
                return i;
        }
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_pressedTab >= 0 && e.Button == MouseButtons.Left)
        {
            var slack = SystemInformation.DragSize;
            if (!_dragging && _tabs.Count > 1 &&
                (Math.Abs(e.X - _pressedAt.X) > slack.Width || Math.Abs(e.Y - _pressedAt.Y) > slack.Height))
            {
                _dragging = true;
                Cursor = Cursors.SizeWE;
                SetToolTip(string.Empty);
            }
            if (_dragging)
            {
                UpdateDropIndex(e.Location);
                return;
            }
        }

        UpdateHover(e.Location);
    }

    private void UpdateHover(Point location)
    {
        int hoverTab = HitTestTab(location);
        bool hoverClose = hoverTab >= 0 && CloseRect(hoverTab).Contains(location);
        bool hoverAdd = _allowCreate && _addBtnRect.Contains(location);
        bool hoverLeft = _showScrollButtons && _scrollLeftRect.Contains(location);
        bool hoverRight = _showScrollButtons && _scrollRightRect.Contains(location);
        bool hoverList = _showScrollButtons && _listBtnRect.Contains(location);

        if (hoverTab != _hoverTabIndex || hoverClose != _hoverClose || hoverAdd != _hoverAdd ||
            hoverLeft != _hoverScrollLeft || hoverRight != _hoverScrollRight || hoverList != _hoverList)
        {
            _hoverTabIndex = hoverTab;
            _hoverClose = hoverClose;
            _hoverAdd = hoverAdd;
            _hoverScrollLeft = hoverLeft;
            _hoverScrollRight = hoverRight;
            _hoverList = hoverList;
            Invalidate();
        }

        string tip = string.Empty;
        if (hoverClose) tip = "Delete table";
        else if (hoverAdd) tip = "New table";
        else if (hoverLeft) tip = "Scroll tabs left";
        else if (hoverRight) tip = "Scroll tabs right";
        else if (hoverList) tip = "All tables";
        else if (hoverTab >= 0) tip = TabToolTip(_tabs[hoverTab].Name);

        SetToolTip(tip);
    }

    /// <summary>Only what the tab doesn't already say: a name cut short, or what a marked table is for.</summary>
    private string TabToolTip(string name) => MarkerOf(name) switch
    {
        Marker.Library => $"{name}: functions shared by every table",
        Marker.Reports => $"{name}: saved queries",
        _ => TextWidth(name) > MaxTabTextWidth ? name : string.Empty
    };

    private void SetToolTip(string tip)
    {
        if (string.Equals(tip, _lastToolTipText, StringComparison.Ordinal)) return;
        _lastToolTipText = tip;
        _toolTip.SetToolTip(this, tip);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverTabIndex != -1 || _hoverClose || _hoverAdd || _hoverScrollLeft || _hoverScrollRight || _hoverList)
        {
            _hoverTabIndex = -1;
            _hoverClose = false;
            _hoverAdd = false;
            _hoverScrollLeft = false;
            _hoverScrollRight = false;
            _hoverList = false;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button == MouseButtons.Left)
        {
            if (_showScrollButtons && _scrollLeftRect.Contains(e.Location))
            {
                ScrollTabsBy(-ScrollStep);
                StartScrolling(-1, RepeatDelay);
                return;
            }
            if (_showScrollButtons && _scrollRightRect.Contains(e.Location))
            {
                ScrollTabsBy(ScrollStep);
                StartScrolling(1, RepeatDelay);
                return;
            }
            if (_showScrollButtons && _listBtnRect.Contains(e.Location))
            {
                ShowTableList();
                return;
            }
            if (_allowCreate && _addBtnRect.Contains(e.Location))
            {
                NewTabRequested?.Invoke(this, EventArgs.Empty);
                return;
            }

            int tab = HitTestTab(e.Location);
            if (tab < 0) return;

            if (CloseRect(tab).Contains(e.Location))
            {
                DeleteTabRequested?.Invoke(this, new TabIndexEventArgs(tab));
                return;
            }

            if (e.Clicks >= 2)
            {
                BeginRename(tab);
                return;
            }

            if (SelectTab(tab, raiseSelecting: true))
            {
                _pressedTab = tab;
                _pressedAt = e.Location;
            }
        }
        else if (e.Button == MouseButtons.Middle)
        {
            int tab = HitTestTab(e.Location);
            if (tab >= 0)
                DeleteTabRequested?.Invoke(this, new TabIndexEventArgs(tab));
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);

        if (e.Button == MouseButtons.Left)
        {
            int from = _pressedTab;
            int gap = _dragging ? _dropIndex : -1;
            EndDrag();
            if (from >= 0 && gap >= 0)
                MoveTab(from, gap > from ? gap - 1 : gap);
            return;
        }

        if (e.Button != MouseButtons.Right || !_allowCreate)
            return;

        _contextTabIndex = HitTestTab(e.Location);
        bool onTab = _contextTabIndex >= 0;
        _menuRenameTable.Visible = onTab;
        _menuSeparator.Visible = onTab;
        _menuDeleteTable.Visible = onTab;
        _contextMenu.Show(this, e.Location);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        // Releasing the button also ends the capture, before OnMouseUp; only a capture taken away cancels.
        if (!Capture && (MouseButtons & MouseButtons.Left) != 0)
            EndDrag();
    }

    private void EndDrag()
    {
        _scrollTimer.Stop();
        _pressedTab = -1;
        _dropIndex = -1;
        if (!_dragging) return;
        _dragging = false;
        Cursor = Cursors.Default;
        Invalidate();
    }

    // Dropping well above or below the bar changes nothing; dragging to either end scrolls toward the hidden tabs.
    private void UpdateDropIndex(Point location)
    {
        bool near = location.Y >= -Height && location.Y < Height * 2;
        int gap = -1;
        if (near)
        {
            gap = 0;
            while (gap < _tabRects.Count && location.X > _tabRects[gap].Left + _tabRects[gap].Width / 2)
                gap++;
        }

        int direction = !near || !_showScrollButtons ? 0 :
            location.X < _tabViewportLeft + 20 ? -1 :
            location.X > _tabViewportRight - 20 ? 1 : 0;
        if (direction == 0) _scrollTimer.Stop();
        else if (!_scrollTimer.Enabled || direction != _scrollDirection) StartScrolling(direction, RepeatInterval);

        if (gap == _dropIndex) { Invalidate(); return; }
        _dropIndex = gap;
        Invalidate();
    }

    private void MoveTab(int from, int to)
    {
        if (from < 0 || from >= _tabs.Count || to < 0 || to >= _tabs.Count || from == to) return;

        TabsReordering?.Invoke(this, EventArgs.Empty);
        var selected = SelectedTab;
        var tab = _tabs[from];
        _tabs.RemoveAt(from);
        _tabs.Insert(to, tab);
        if (selected != null) _selectedIndex = _tabs.IndexOf(selected);

        RecalcLayout();
        EnsureTabVisible(to);
        Invalidate();
        TabsReordered?.Invoke(this, EventArgs.Empty);
    }

    private void ShowTableList()
    {
        while (_listMenu.Items.Count > 0)
            _listMenu.Items[0].Dispose();

        for (int i = 0; i < _tabs.Count; i++)
        {
            int index = i;
            _listMenu.Items.Add(new ToolStripMenuItem(_tabs[i].Name.Replace("&", "&&"), null, (_, _) => TrySelect(index))
            {
                Checked = i == _selectedIndex
            });
        }
        _listMenu.Show(this, new Point(_listBtnRect.Left, 0), ToolStripDropDownDirection.AboveRight);
    }

    private void StartScrolling(int direction, int delay)
    {
        _scrollDirection = direction;
        _scrollTimer.Stop();
        _scrollTimer.Interval = delay;
        _scrollTimer.Start();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_showScrollButtons)
            ScrollTabsBy(-e.Delta / 2);
    }

    private void ScrollTabsBy(int delta)
    {
        if (!_showScrollButtons) return;
        int maxScroll = Math.Max(0, _totalTabsWidth - (_tabViewportRight - _tabViewportLeft));
        int next = Math.Clamp(_scrollOffset + delta, 0, maxScroll);
        if (next == _scrollOffset) return;
        _scrollOffset = next;
        RecalcLayout();
        Invalidate();
    }

    private void RenameBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            CommitRename(keepFocusOnCancel: true);
        }
        else if (e.KeyCode == Keys.Escape)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            CancelRename();
        }
    }

    private void RenameBox_LostFocus(object? sender, EventArgs e)
    {
        if (_renamingIndex >= 0 && !_committingRename)
            CommitRename(keepFocusOnCancel: false);
    }

    private void CommitRename(bool keepFocusOnCancel)
    {
        if (_committingRename || _renamingIndex < 0 || _renamingIndex >= _tabs.Count)
            return;

        _committingRename = true;
        try
        {
            int index = _renamingIndex;
            string oldName = _tabs[index].Name;
            string newName = _renameBox.Text.Trim();

            if (string.Equals(oldName, newName, StringComparison.Ordinal))
            {
                CancelRename();
                return;
            }

            var args = new TabRenameEventArgs(index, oldName, newName);
            TabRenameRequested?.Invoke(this, args);
            if (args.Cancel)
            {
                if (keepFocusOnCancel && _renameBox.Visible)
                {
                    _renameBox.Focus();
                    _renameBox.SelectAll();
                }
                else
                {
                    CancelRename();
                }
                return;
            }

            _tabs[index].Name = newName;
            CancelRename();
            RecalcLayout();
            EnsureTabVisible(_selectedIndex);
            Invalidate();
        }
        finally
        {
            _committingRename = false;
        }
    }
}
