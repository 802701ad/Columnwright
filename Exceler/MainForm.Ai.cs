using System.Data.SQLite;
using System.Runtime.InteropServices;
using System.Text;

namespace Exceler
{
    // Handing the workbook to an AI assistant, and applying the edits it replies with.
    public partial class MainForm
    {
        /// <summary>The wizard that takes a request to AI and brings back changes to look over and apply.</summary>
        private void AskAi()
        {
            if (!_hasOpenDocument || !CommitActiveViewToModel()) return;

            var tables = CollectTables();
            EnsureRowIds(tables); // edits name rows by ID
            ExecuteSqlQuietly(tables);

            var (settings, error) = SqlAssistantSettings.Load(SqlAssistantSettings.FilePath);
            using var dialog = new AiWizardDialog(
                (request, maxRows, topics) => WorkbookExport.Build(tables, maxRows, request, topics),
                reply => AiEdits.Run(tables, reply), settings, error, ReplyOnClipboard());
            if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Result is { Tables: { } edited })
                ApplyAiEdits(edited);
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
        private string? BuildAiExport()
        {
            if (!_hasOpenDocument || !CommitActiveViewToModel()) return null;

            var tables = CollectTables();
            EnsureRowIds(tables); // edits name rows by ID
            ExecuteSqlQuietly(tables);

            string text = WorkbookExport.Build(tables);
            if (text.Length <= WorkbookExport.LargeExport) return text;

            var answer = MessageBox.Show(this,
                $"The whole workbook is {text.Length:N0} characters (roughly {text.Length / 4:N0} tokens), which may be too big for a chat.\n\n" +
                $"Yes: include only the first {WorkbookExport.SampleRows} rows of each table (the Library stays whole).\n" +
                "No: include everything.",
                "Large workbook", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            return answer switch
            {
                DialogResult.Yes => WorkbookExport.Build(tables, WorkbookExport.SampleRows),
                DialogResult.No => text,
                _ => null
            };
        }

        private void ApplyAiEdits(IReadOnlyList<TableEntry> edited)
        {
            string? selected = _tableTabs.SelectedTab?.Name;
            RunReversibly("AI changes", () =>
            {
                _links.Sql.Clear();
                ShowTables(edited, edited.ToList().FindIndex(t => string.Equals(t.Name, selected, StringComparison.OrdinalIgnoreCase)));
            });
            ExecuteSqlQuietly(CollectTables());
            _hint.Text = IsTextViewActive ? "Applied the changes." : "Applied the changes. Ctrl+Z undoes them.";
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
