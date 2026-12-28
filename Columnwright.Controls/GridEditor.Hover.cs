namespace Columnwright;

// The tip that explains a cell or a column header after a pause over it.
public partial class GridEditor
{
    /// <summary>Follows the pointer: when it rests on something there is a tip for, the tip appears after a short pause.</summary>
    private void UpdateHover(Point p)
    {
        int row = -1, col = -1;
        if (!_editing)
        {
            int headerCol = HitTestColumnHeader(p);
            if (headerCol >= 0)
            {
                if (_source.HasTip(-1, headerCol)) col = headerCol;
            }
            else if (HitTestCell(p, out int r, out int c) && _source.HasTip(r, c))
            {
                row = r;
                col = c;
            }
        }
        if (col < 0) { ResetHover(); return; }

        _hoverPoint = p;
        if (row == _hoverRow && col == _hoverCol) return; // still on the same thing: keep waiting, or keep showing

        ResetHover();
        _hoverRow = row;
        _hoverCol = col;
        _hoverTimer.Start();
    }

    private void ResetHover()
    {
        _hoverTimer.Stop();
        if (_hoverShown)
        {
            _hoverTip.Hide(this);
            _hoverShown = false;
        }
        _hoverRow = _hoverCol = -1;
    }

    private void OnHoverTick(object? sender, EventArgs e)
    {
        _hoverTimer.Stop();
        if (_editing || _hoverCol < 0) return;

        string? text = _source.GetTip(_hoverRow, _hoverCol); // null if it no longer has anything to say
        if (text == null) return;

        _hoverTip.Show(text, this, _hoverPoint.X + 14, _hoverPoint.Y + 22);
        _hoverShown = true;
    }

}
