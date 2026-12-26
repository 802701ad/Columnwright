namespace Columnwright
{
    // File > Open Recent.
    public partial class MainForm
    {
        private readonly RecentFiles _recentFiles = new(RecentFiles.DefaultListPath);
        private readonly ToolStripMenuItem _recentMenu = new("Open R&ecent");

        /// <summary>
        /// Lists the files as they are now. Only called as the File menu opens, so no item is disposed while its own
        /// click is running.
        /// </summary>
        private void RefreshRecentMenu()
        {
            var paths = _recentFiles.Load();
            var old = _recentMenu.DropDownItems.Cast<ToolStripItem>().ToList();
            _recentMenu.DropDownItems.Clear();
            foreach (var item in old)
                item.Dispose();

            for (int i = 0; i < paths.Count; i++)
            {
                string path = paths[i];
                var item = Item($"&{i + 1}  {MenuText(path)}", () => OpenRecent(path));
                item.ToolTipText = path;
                _recentMenu.DropDownItems.Add(item);
            }

            if (paths.Count > 0)
            {
                _recentMenu.DropDownItems.Add(new ToolStripSeparator());
                _recentMenu.DropDownItems.Add(Item("&Clear List", _recentFiles.Clear));
            }
        }

        /// <summary>A long path keeps its last folder and file name; an &amp; is not a mnemonic.</summary>
        private static string MenuText(string path)
        {
            const int longest = 60;
            if (path.Length > longest)
            {
                string folder = Path.GetFileName(Path.GetDirectoryName(path)) ?? string.Empty;
                path = Path.Combine("...", folder, Path.GetFileName(path));
            }
            return path.Replace("&", "&&");
        }

        private void OpenRecent(string path)
        {
            if (string.Equals(path, _document.FilePath, StringComparison.OrdinalIgnoreCase)) return;

            if (!File.Exists(path))
            {
                if (MessageBox.Show(this, $"\"{path}\" could not be found.\n\nRemove it from the list?", "Open Recent",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                {
                    _recentFiles.Remove(path);
                }
                return;
            }

            if (!ConfirmDiscardOrSave()) return;
            if (TryOpenFile(path))
                FocusActiveView();
        }

        private void RememberFile(string path) => _recentFiles.Add(Path.GetFullPath(path));
    }
}
