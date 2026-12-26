namespace Columnwright
{
    // Databases that Columnwright didn't create. Saving one in place can change what its own program put there, so the
    // user is told when it opens and asked again before it is written over.
    public partial class MainForm
    {
        private const string ForeignHeading = "Columnwright did not create this database";
        private const string ForeignText =
            "Columnwright is not a database editor. Saving over this file can change its data: empty (NULL) values " +
            "become blank text, binary data becomes text, and every table gets an ID column. A table that you rename, " +
            "or whose columns you change, is rebuilt, losing its column types, indexes and constraints. A table that you delete " +
            "is removed.\n\n" +
            "Save a copy to leave the original as it is.";

        /// <summary>Says what the file that has just opened is, and offers to carry on in a copy of it.</summary>
        private void WarnIfForeign()
        {
            if (!_document.IsForeign) return;
            if (!Visible) // opened from the command line: wait for the window to be there
            {
                Shown += OnShown;
                return;
            }

            var copy = new TaskDialogButton("Save a Copy...");
            var open = new TaskDialogButton("Open Without Copying");
            if (Ask(ForeignHeading, ForeignText, copy, open) == copy)
                SaveCopy();

            void OnShown(object? sender, EventArgs e)
            {
                Shown -= OnShown;
                WarnIfForeign();
            }
        }

        /// <summary>Save, for another program's database: into a copy, unless the user chooses the original.</summary>
        private bool SaveForeignFile()
        {
            var copy = new TaskDialogButton("Save a Copy...");
            var overwrite = new TaskDialogButton("Overwrite Original");
            var choice = Ask(ForeignHeading, ForeignText, copy, overwrite, TaskDialogButton.Cancel);

            if (choice == copy) return SaveCopy();
            return choice == overwrite && WriteDocument(_document.FilePath!); // not asked again while this file is open
        }

        private TaskDialogButton Ask(string heading, string text, params TaskDialogButton[] buttons)
        {
            var page = new TaskDialogPage
            {
                Caption = BaseTitle,
                Heading = heading,
                Text = text,
                Icon = TaskDialogIcon.Warning,
                AllowCancel = true,
                DefaultButton = buttons[0]
            };
            foreach (var button in buttons)
                page.Buttons.Add(button);
            return TaskDialog.ShowDialog(this, page);
        }

        /// <summary>Saves under a new name, which becomes the current file. The original is not written.</summary>
        private bool SaveCopy()
        {
            if (!CommitActiveViewToModel()) return false;

            using var dialog = new SaveFileDialog
            {
                Title = "Save a copy",
                Filter = SaveFileFilter,
                FilterIndex = _document.IsArchive ? 2 : 1,
                DefaultExt = _document.IsArchive ? FileTypes.Archive : FileTypes.Database,
                AddExtension = true,
                OverwritePrompt = true,
                InitialDirectory = GetInitialDialogDirectory(),
                FileName = Path.GetFileNameWithoutExtension(_document.Name) + " (copy)" + (_document.IsArchive ? FileTypes.Archive : FileTypes.Database)
            };

            if (dialog.ShowDialog(this) != DialogResult.OK) return false;
            if (_document.IsFile(dialog.FileName))
            {
                MessageBox.Show(this, "That is the original file. Choose another name for the copy.", "Save a copy",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            return WriteDocument(dialog.FileName);
        }
    }
}
