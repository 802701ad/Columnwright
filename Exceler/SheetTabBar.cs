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
/// Excel-style bottom sheet tab bar with inline rename, add (+), delete, scrolling, and context menu.
/// </summary>
public sealed class SheetTabBar : Control
{
    private const int LeftMargin = 6;
    private const int RightMargin = 6;
    private const int ScrollBtnWidth = 20;
    private const int AddBtnWidth = 26;
    private const int TabPadLeft = 12;
    private const int TabPadRight = 10;
    private const int CloseBtnZone = 18;
    private const int MinTabWidth = 56;
    private const int MaxTabTextWidth = 200;

    private static readonly Color BarBackColor = Theme.ChromeBack;
    private static readonly Color TabHoverColor = Color.FromArgb(230, 232, 236);
    private static readonly Color BorderColor = Theme.Border;
    private static readonly Color TextColor = Theme.MutedText;
    private static readonly Color ActiveTextColor = Theme.Text;
    private static readonly Color AccentColor = Theme.Accent;
    private static readonly Color CloseHoverColor = Color.FromArgb(220, 222, 226);

    private readonly List<SheetTabItem> _tabs = new();
    private readonly List<Rectangle> _tabRects = new();
    private readonly ToolTip _toolTip = new();
    private readonly ContextMenuStrip _contextMenu = new();
    private readonly ToolStripMenuItem _menuNewTable;
    private readonly ToolStripMenuItem _menuRenameTable;
    private readonly ToolStripSeparator _menuSeparator = new();
    private readonly ToolStripMenuItem _menuDeleteTable;
    private readonly TextBox _renameBox;

    private Font _boldFont;
    private int _selectedIndex = -1;
    private int _scrollOffset;
    private int _totalTabsWidth;
    private int _tabViewportLeft;
    private int _tabViewportRight;
    private bool _showScrollButtons;
    private Rectangle _scrollLeftRect;
    private Rectangle _scrollRightRect;
    private Rectangle _addBtnRect;
    private Rectangle _activeCloseRect;

    private bool _allowCreate = true;
    private int _hoverTabIndex = -1;
    private bool _hoverClose;
    private bool _hoverAdd;
    private bool _hoverScrollLeft;
    private bool _hoverScrollRight;
    private int _contextTabIndex = -1;
    private int _renamingIndex = -1;
    private bool _committingRename;
    private string _lastToolTipText = string.Empty;

    public event EventHandler<TabSelectingEventArgs>? TabSelecting;
    public event EventHandler? SelectedIndexChanged;
    public event EventHandler? NewTabRequested;
    public event EventHandler<TabIndexEventArgs>? DeleteTabRequested;
    public event EventHandler<TabRenameEventArgs>? TabRenameRequested;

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
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _boldFont.Dispose();
            _toolTip.Dispose();
            _contextMenu.Dispose();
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
        _tabs.Clear();
        _selectedIndex = -1;
        _scrollOffset = 0;
        RecalcLayout();
        Invalidate();
    }

    public int AddTab(string name, object? tag, bool select = true)
    {
        CancelRename();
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

    public void RenameTab(int index, string newName)
    {
        if (index < 0 || index >= _tabs.Count) return;
        _tabs[index].Name = newName;
        RecalcLayout();
        EnsureTabVisible(_selectedIndex);
        Invalidate();
    }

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
        if (index == _selectedIndex) return true;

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

    private void RecalcLayout()
    {
        _tabRects.Clear();
        const TextFormatFlags measureFlags =
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        var widths = new int[_tabs.Count];
        int totalW = 0;
        for (int i = 0; i < _tabs.Count; i++)
        {
            int textW = TextRenderer.MeasureText(_tabs[i].Name, _boldFont,
                new Size(int.MaxValue, int.MaxValue), measureFlags).Width;
            textW = Math.Min(textW, MaxTabTextWidth);
            int extra = i == _selectedIndex ? CloseBtnZone : 0;
            int w = Math.Max(MinTabWidth, TabPadLeft + textW + TabPadRight + extra);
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
            _tabViewportLeft = LeftMargin + ScrollBtnWidth * 2 + 4;
            _tabViewportRight = Math.Max(_tabViewportLeft, ClientSize.Width - RightMargin - AddBtnWidth - 4);

            int maxScroll = Math.Max(0, _totalTabsWidth - (_tabViewportRight - _tabViewportLeft));
            _scrollOffset = Math.Clamp(_scrollOffset, 0, maxScroll);
            _addBtnRect = new Rectangle(_tabViewportRight + 4, (Height - AddBtnWidth) / 2, AddBtnWidth, AddBtnWidth);
        }
        else
        {
            _scrollLeftRect = Rectangle.Empty;
            _scrollRightRect = Rectangle.Empty;
            _scrollOffset = 0;
            _tabViewportLeft = LeftMargin;
            _tabViewportRight = Math.Min(ClientSize.Width - RightMargin - AddBtnWidth - 4, _tabViewportLeft + _totalTabsWidth);
            _addBtnRect = new Rectangle(_tabViewportLeft + _totalTabsWidth + 4, (Height - AddBtnWidth) / 2, AddBtnWidth, AddBtnWidth);
        }

        int x = _tabViewportLeft - _scrollOffset;
        _activeCloseRect = Rectangle.Empty;
        for (int i = 0; i < _tabs.Count; i++)
        {
            var rect = new Rectangle(x, 0, widths[i], Height);
            _tabRects.Add(rect);
            if (i == _selectedIndex)
            {
                _activeCloseRect = new Rectangle(rect.Right - CloseBtnZone - 3, (Height - 16) / 2, 16, 16);
            }
            x += widths[i];
        }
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
            TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;

        for (int i = 0; i < _tabs.Count; i++)
        {
            var rect = _tabRects[i];
            if (rect.Right <= _tabViewportLeft || rect.Left >= _tabViewportRight)
                continue;

            bool active = i == _selectedIndex;
            if (active)
            {
                using var activeBg = new SolidBrush(Color.White);
                g.FillRectangle(activeBg, rect.X, 0, rect.Width, Height);
                g.DrawLine(borderPen, rect.Left, 0, rect.Left, Height - 1);
                g.DrawLine(borderPen, rect.Right - 1, 0, rect.Right - 1, Height - 1);

                using var accentBrush = new SolidBrush(AccentColor);
                g.FillRectangle(accentBrush, rect.X, Height - 3, rect.Width, 3);

                int textRight = _activeCloseRect.Left - 2;
                var textRect = new Rectangle(rect.X + TabPadLeft, 1, Math.Max(0, textRight - (rect.X + TabPadLeft)), Height - 4);
                TextRenderer.DrawText(g, _tabs[i].Name, _boldFont, textRect, ActiveTextColor, textFlags);

                DrawCloseGlyph(g, _activeCloseRect, _hoverClose);
            }
            else
            {
                if (i == _hoverTabIndex)
                {
                    using var hoverBg = new SolidBrush(TabHoverColor);
                    g.FillRectangle(hoverBg, rect.X, 1, rect.Width, Height - 1);
                }
                g.DrawLine(borderPen, rect.Right - 1, 6, rect.Right - 1, Height - 6);

                var textRect = new Rectangle(rect.X + TabPadLeft, 1, Math.Max(0, rect.Width - TabPadLeft - TabPadRight), Height - 2);
                TextRenderer.DrawText(g, _tabs[i].Name, Font, textRect, TextColor, textFlags);
            }
        }

        g.Clip = prevClip;

        if (_showScrollButtons)
        {
            int maxScroll = Math.Max(0, _totalTabsWidth - (_tabViewportRight - _tabViewportLeft));
            DrawScrollButton(g, _scrollLeftRect, isLeft: true, enabled: _scrollOffset > 0, hovered: _hoverScrollLeft);
            DrawScrollButton(g, _scrollRightRect, isLeft: false, enabled: _scrollOffset < maxScroll, hovered: _hoverScrollRight);
        }

        DrawAddButton(g, _addBtnRect, _allowCreate, _hoverAdd);

        base.OnPaint(e);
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

        Color color = enabled ? TextColor : Color.FromArgb(175, 180, 186);
        using var pen = new Pen(color, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        int cx = rect.X + rect.Width / 2;
        int cy = rect.Y + rect.Height / 2;
        if (isLeft)
            g.DrawLines(pen, new Point[] { new(cx + 2, cy - 4), new(cx - 2, cy), new(cx + 2, cy + 4) });
        else
            g.DrawLines(pen, new Point[] { new(cx - 2, cy - 4), new(cx + 2, cy), new(cx - 2, cy + 4) });

        g.SmoothingMode = prev;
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

        Color color = enabled ? TextColor : Color.FromArgb(175, 180, 186);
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

        int hoverTab = HitTestTab(e.Location);
        bool hoverClose = hoverTab == _selectedIndex && _selectedIndex >= 0 && _activeCloseRect.Contains(e.Location);
        bool hoverAdd = _allowCreate && _addBtnRect.Contains(e.Location);
        bool hoverLeft = _showScrollButtons && _scrollLeftRect.Contains(e.Location);
        bool hoverRight = _showScrollButtons && _scrollRightRect.Contains(e.Location);

        if (hoverTab != _hoverTabIndex || hoverClose != _hoverClose || hoverAdd != _hoverAdd ||
            hoverLeft != _hoverScrollLeft || hoverRight != _hoverScrollRight)
        {
            _hoverTabIndex = hoverTab;
            _hoverClose = hoverClose;
            _hoverAdd = hoverAdd;
            _hoverScrollLeft = hoverLeft;
            _hoverScrollRight = hoverRight;
            Invalidate();
        }

        string tip = string.Empty;
        if (hoverClose) tip = "Delete table";
        else if (hoverAdd) tip = "New table";
        else if (hoverLeft) tip = "Scroll tabs left";
        else if (hoverRight) tip = "Scroll tabs right";
        else if (hoverTab >= 0) tip = _tabs[hoverTab].Name;

        if (!string.Equals(tip, _lastToolTipText, StringComparison.Ordinal))
        {
            _lastToolTipText = tip;
            _toolTip.SetToolTip(this, tip);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverTabIndex != -1 || _hoverClose || _hoverAdd || _hoverScrollLeft || _hoverScrollRight)
        {
            _hoverTabIndex = -1;
            _hoverClose = false;
            _hoverAdd = false;
            _hoverScrollLeft = false;
            _hoverScrollRight = false;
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
                ScrollTabsBy(-80);
                return;
            }
            if (_showScrollButtons && _scrollRightRect.Contains(e.Location))
            {
                ScrollTabsBy(80);
                return;
            }
            if (_allowCreate && _addBtnRect.Contains(e.Location))
            {
                NewTabRequested?.Invoke(this, EventArgs.Empty);
                return;
            }

            int tab = HitTestTab(e.Location);
            if (tab < 0) return;

            if (tab == _selectedIndex && _activeCloseRect.Contains(e.Location))
            {
                DeleteTabRequested?.Invoke(this, new TabIndexEventArgs(tab));
                return;
            }

            if (e.Clicks >= 2)
            {
                BeginRename(tab);
                return;
            }

            SelectTab(tab, raiseSelecting: true);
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

        if (e.Button != MouseButtons.Right || !_allowCreate)
            return;

        _contextTabIndex = HitTestTab(e.Location);
        bool onTab = _contextTabIndex >= 0;
        _menuRenameTable.Visible = onTab;
        _menuSeparator.Visible = onTab;
        _menuDeleteTable.Visible = onTab;
        _contextMenu.Show(this, e.Location);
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
