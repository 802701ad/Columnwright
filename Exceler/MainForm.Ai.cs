using System.Data.SQLite;
using System.Runtime.InteropServices;
using System.Text;

namespace Exceler
{
    // Handing the workbook to an AI assistant, and applying the edits it replies with.
    public partial class MainForm
    {
        private void AskAi()
        {
            if (!_hasOpenDocument || !CommitActiveViewToModel()) return;

            using var dialog = new AskAiDialog();
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            if (BuildAiExport(dialog.Request, dialog.Topics) is not { } text) return;
            try
            {
                Clipboard.SetText(text);
            }
            catch (ExternalException ex)
            {
                MessageBox.Show(this, $"Could not use the clipboard:\n{ex.Message}", "Copy Prompt for AI",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            _hint.Text = $"Prompt copied ({text.Length:N0} characters): paste it into your assistant, copy its reply, then choose Data > Apply AI Edits. Save before closing, to keep the row IDs.";
        }

        private void ExportForAi()
        {
            if (BuildAiExport() is not { } text) return;

            using var dialog = new SaveFileDialog
            {
                Title = "Export for AI",
                Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
                DefaultExt = "txt",
                InitialDirectory = GetInitialDialogDirectory(),
                FileName = (_currentFilePath != null ? Path.GetFileNameWithoutExtension(_currentFilePath) : "workbook") + "-for-ai.txt"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                File.WriteAllText(dialog.FileName, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                _hint.Text = "Exported. Save the workbook too, so the row IDs stay the same.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, $"Could not write the file:\n{ex.Message}", "Export for AI",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>The workbook as text, or null if there is nothing to export or the user cancels.</summary>
        private string? BuildAiExport(string request = "", AiTopics topics = AiTopics.All)
        {
            if (!_hasOpenDocument || !CommitActiveViewToModel()) return null;

            var tables = CollectTables();
            EnsureRowIds(tables); // edits name rows by ID
            ExecuteSqlQuietly(tables);

            string text = WorkbookExport.Build(tables, request: request, topics: topics);
            if (text.Length <= WorkbookExport.LargeExport) return text;

            var answer = MessageBox.Show(this,
                $"The whole workbook is {text.Length:N0} characters (roughly {text.Length / 4:N0} tokens), which may be too big for a chat.\n\n" +
                $"Yes: include only the first {WorkbookExport.SampleRows} rows of each table (the Library stays whole).\n" +
                "No: include everything.",
                "Large workbook", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            return answer switch
            {
                DialogResult.Yes => WorkbookExport.Build(tables, WorkbookExport.SampleRows, request, topics),
                DialogResult.No => text,
                _ => null
            };
        }

        private void ApplyAiEdits()
        {
            if (!_hasOpenDocument || !CommitActiveViewToModel()) return;

            var tables = CollectTables();
            EnsureRowIds(tables);
            using var dialog = new AiEditsDialog(reply => AiEdits.Run(tables, reply), ReplyOnClipboard());
            if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Result is not { Tables: { } edited } result) return;

            string? selected = _tableTabs.SelectedTab?.Name;
            SetTables(edited, _currentFilePath);
            for (int i = 0; i < _tableTabs.TabCount; i++)
                if (string.Equals(_tableTabs.Tabs[i].Name, selected, StringComparison.OrdinalIgnoreCase))
                    _tableTabs.SelectedIndex = i;
            ExecuteSqlQuietly(CollectTables());
            MarkDirty();
            UpdateStatus();

            // Saving over a SQLite file leaves removed tables in it, with rows whose IDs the new ones may share.
            if (result.RemovedTables && _currentFilePath != null && !IsTomlArchivePath(_currentFilePath))
                MessageBox.Show(this,
                    "A table was deleted or renamed. Use Save As with a new file name: saving over this file would keep the old table in it.",
                    "Apply AI Edits", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>The clipboard's text if it looks like a reply with edits, so it needn't be pasted by hand.</summary>
        private static string? ReplyOnClipboard()
        {
            try
            {
                string text = Clipboard.GetText();
                // What was copied for the assistant has example edits in it, and is not a reply.
                return text.Contains("[[edit]]", StringComparison.Ordinal) && !text.Contains(AiGuide.Title, StringComparison.Ordinal)
                    ? text : null;
            }
            catch (ExternalException)
            {
                return null;
            }
        }

        /// <summary>Fills in the SQL() answers, if it can; a query that fails says so in its cell.</summary>
        private void ExecuteSqlQuietly(IReadOnlyList<TableEntry> tables)
        {
            try
            {
                SqlExecution.Run(tables);
            }
            catch (SQLiteException ex)
            {
                MessageBox.Show(this, $"Could not run the queries:\n{ex.Message}", "Run SQL",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            if (IsTextViewActive)
                RefreshTextViewFromModel();
            UpdateStatus();
        }
    }
}
