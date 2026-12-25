namespace Exceler
{
    // Databases that Exceler didn't create. Saving one in place can change what its own program put there, so the
    // user is told when it opens and asked again before it is written over.
    public partial class MainForm
    {
        private const string ForeignHeading = "Exceler did not create this database";
        private const string ForeignText =
            "Exceler is not a database editor. Saving over this file can change its data: empty (NULL) values become " +
            "blank text, binary data becomes text, and every table gets an ID column. A table that you rename, or whose " +
            "columns you change, is rebuilt, losing its column types, indexes and constraints. A table that you delete " +
            "is removed.\n\n" +
            "Save a copy to leave the original as it is.";

        private bool _foreignFile; // the current file was made by another program

        /// <summary>Says what the file that has just opened is, and offers to carry on in a copy of it.</summary>
        private void WarnIfForeign()
        {
            if (!_foreignFile) return;
            if (!Visible) // opened from the command line: wait for the window to be there
            {
                Shown += OnShown;
                return;
            }

            var copy = new TaskDialogButton("Save a Copy...");
            var open = new TaskDialogButton("Open Without Copying");
            if (AskAboutForeignFile(copy, open) == copy)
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
            var choice = AskAboutForeignFile(copy, overwrite, TaskDialogButton.Cancel);

            if (choice == copy) return SaveCopy();
            if (choice != overwrite || !WriteCurrentDocument(_currentFilePath!, overwriteTarget: false)) return false;

            _foreignFile = false; // asked and answered, for as long as this file is open
            return true;
        }

        private TaskDialogButton AskAboutForeignFile(params TaskDialogButton[] buttons)
        {
            var page = new TaskDialogPage
            {
                Caption = BaseTitle,
                Heading = ForeignHeading,
                Text = ForeignText,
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

            string original = _currentFilePath!;
            using var dialog = new SaveFileDialog
            {
                Title = "Save a copy",
                Filter = SaveFileFilter,
                DefaultExt = "xlrs",
                AddExtension = true,
                OverwritePrompt = true,
                InitialDirectory = GetInitialDialogDirectory(),
                FileName = Path.GetFileNameWithoutExtension(original) + " (copy).xlrs"
            };

            if (dialog.ShowDialog(this) != DialogResult.OK) return false;
            if (IsSameFile(dialog.FileName, original))
            {
                MessageBox.Show(this, "That is the original file. Choose another name for the copy.", "Save a copy",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            return WriteCurrentDocument(dialog.FileName, overwriteTarget: true);
        }

        private static bool IsSameFile(string first, string? second) =>
            second != null &&
            string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
    }
}
