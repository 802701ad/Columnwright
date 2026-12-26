using System.ComponentModel;

namespace Columnwright;

// Renaming a column in its header: a double-click opens a box over the name, as on a table's tab.
public sealed partial class GridEditor
{
    private const int MinRenameWidth = 90;

    private TextBox? _renameBox;
    private int _renaming = -1;      // the column whose name is in the box
    private bool _committingRename;

    /// <summary>Gives a column another name. False if it can't have that one, which the user has been told.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<int, string, bool>? RenameColumn { get; set; }

    [Browsable(false)] internal bool IsRenaming => _renaming >= 0;

    /// <summary>Opens the box over a column's header, with its name ready to be typed over.</summary>
    public void BeginRename(int column)
    {
        if (RenameColumn == null || column < 0 || column >= _model.ColumnCount) return;
        SelectColumn(column, toRow: false); // which finishes whatever was being typed
        if (column >= _model.ColumnCount) return;

        ResetHover();
        if (_renameBox == null)
        {
            _renameBox = new TextBox { Visible = false, BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Column name", TabStop = false };
            _renameBox.PreviewKeyDown += (_, e) => e.IsInputKey |= e.KeyCode == Keys.Tab;
            _renameBox.KeyDown += OnRenameKey;
            _renameBox.LostFocus += (_, _) => CommitRename();
            Controls.Add(_renameBox);
        }
        _renameBox.Font = _headerFont ?? Font;
        _renameBox.Text = _model.Columns[column].Header;
        PlaceRenameBox(column);
        _renameBox.Visible = true;
        _renameBox.BringToFront();
        _renameBox.Focus(); // the grid finishes an edit on losing the keyboard, and this one hasn't begun until the next line
        _renameBox.SelectAll();
        _renaming = column;
    }

    private void PlaceRenameBox(int column)
    {
        if (_renameBox == null || column < 0 || column + 1 >= _colLeft.Length) return;
        int right = _rowHeaderW + _viewW;
        int left = _rowHeaderW + _colLeft[column] - ScrollX;
        int width = Math.Max(_colLeft[column + 1] - _colLeft[column] - 1, MinRenameWidth);
        left = Math.Max(_rowHeaderW, Math.Min(left, right - width));
        _renameBox.SetBounds(left, Math.Max(0, (_headerH - _renameBox.PreferredHeight) / 2), Math.Min(width, Math.Max(20, right - left)), _renameBox.PreferredHeight);
    }

    private void OnRenameKey(object? sender, KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Enter:
                if (CommitRename(again: true)) Focus();
                break;
            case Keys.Tab when !e.Control: // on to the next one, for naming the columns of a new table
                int next = _renaming + (e.Shift ? -1 : 1);
                if (!CommitRename(again: true)) break;
                if (next >= 0 && next < _model.ColumnCount) BeginRename(next);
                else Focus();
                break;
            case Keys.Escape:
                CancelRename();
                Focus();
                break;
            default:
                return;
        }
        e.Handled = e.SuppressKeyPress = true;
    }

    /// <summary>
    /// Gives the column the name in the box. If it can't have it, the box closes and the old name stays, or with
    /// <paramref name="again"/> it stays open for another try.
    /// </summary>
    /// <returns>False if the box is still open.</returns>
    private bool CommitRename(bool again = false)
    {
        if (_renaming < 0 || _renameBox == null) return true;
        if (_committingRename) return false;
        _committingRename = true;
        try
        {
            int column = _renaming;
            string name = _renameBox.Text.Trim();
            if (name != _model.Columns[column].Header && RenameColumn?.Invoke(column, name) == false && again)
            {
                _renameBox.Focus();
                _renameBox.SelectAll();
                return false;
            }
            CancelRename();
            return true;
        }
        finally
        {
            _committingRename = false;
        }
    }

    private void CancelRename()
    {
        if (_renaming < 0) return;
        _renaming = -1;
        _renameBox!.Visible = false;
    }
}