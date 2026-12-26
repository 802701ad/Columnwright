using System.Data.SQLite;

namespace Columnwright
{
    // Saved reports, and the export of calculated values for other report writers.
    public partial class MainForm
    {
        private void OpenReports()
        {
            if (!_document.IsOpen || !CommitActiveViewToModel()) return;

            ExecuteSqlQuietly(); // so that columns filled by SQL() have their answers
            var reports = Reports.Read(_document.Tables);
            if (reports.Count == 0)
            {
                MessageBox.Show(this,
                    "There are no saved reports.\n\nWrite a query with Data > Query with SQL and choose Save as Report, " +
                    "or add rows to a table named Reports with the columns Name, Description and SQL.",
                    "Reports", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var dialog = new ReportsDialog(reports, _document.CreateSqlSnapshot, GetInitialDialogDirectory());
            dialog.ShowDialog(this);
        }

        /// <summary>Saves a query as a report, creating the Reports table if there is none. False if nothing was saved.</summary>
        private bool SaveAsReport(IWin32Window owner, string sql)
        {
            var existing = _document.Tables.FirstOrDefault(t => Reports.IsReports(t.Name));
            if (existing != null && !Reports.CanHold(existing.Model))
            {
                MessageBox.Show(owner, $"The table \"{existing.Name}\" needs the columns Name and SQL to hold reports.",
                    "Save as Report", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            var names = Reports.Read(_document.Tables).Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string? name = InputDialog.ShowPrompt(owner, "Save as Report", "Report name:", string.Empty,
                value => value.Length == 0 ? "Enter a name." : null);
            if (name == null) return false;
            if (names.Contains(name) && MessageBox.Show(owner, $"Replace the query of the report \"{name}\"?", "Save as Report",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return false;

            RunReversibly($"save report \"{name}\"", () =>
            {
                var model = existing?.Model;
                if (model == null)
                {
                    model = Reports.CreateTable();
                    AddTable(Reports.TableName, model, select: false);
                }
                Reports.Store(model, name, sql);
            });
            return true;
        }

        private void ExportForReporting()
        {
            if (!_document.IsOpen || !CommitActiveViewToModel()) return;

            using var dialog = new SaveFileDialog
            {
                Title = "Export for Reporting",
                Filter = "SQLite databases (*.sqlite;*.db)|*.sqlite;*.db",
                DefaultExt = "sqlite",
                InitialDirectory = GetInitialDialogDirectory(),
                FileName = Path.GetFileNameWithoutExtension(_document.Name) + "-values.sqlite"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            // The export holds results, not formulas: written over the workbook it would destroy them.
            if (_document.IsFile(dialog.FileName))
            {
                MessageBox.Show(this, "Choose a different file: the export would replace your formulas with their results.",
                    "Export for Reporting", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            ExecuteSqlQuietly();
            try
            {
                int errors = ValueDatabase.Export(dialog.FileName, _document.Tables);
                _hint.Text = errors == 0
                    ? $"Exported {Path.GetFileName(dialog.FileName)}."
                    : $"Exported {Path.GetFileName(dialog.FileName)}; {errors:N0} cell(s) hold errors, which make their columns text.";
            }
            catch (Exception ex) when (ex is SQLiteException or IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, $"Could not export:\n{ex.Message}", "Export for Reporting",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
