namespace Exceler
{
    // Tables pulled from a file or a URL. Nothing is read until the user asks, and a pull is applied only after the
    // validation rules have passed on the result (see Data/ExternalPull.cs).
    public partial class MainForm
    {
        private bool _pulling;

        private void PromptExternalSource()
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;

            var choice = ExternalSourceDialog.Prompt(this, model,
                _currentFilePath == null ? null : Path.GetDirectoryName(Path.GetFullPath(_currentFilePath)));
            if (choice == null) return;

            RunReversibly("external source", () => model.External = choice.Source);
            FocusActiveView();
            _hint.Text = choice.Source == null
                ? "The external source was removed. The rows stay."
                : "Source set. Data → Pull Current Table reads it.";
        }

        private void DeleteExternalSource()
        {
            if (!TryCommitAndGetActiveModel(out var model) || model.External == null) return;
            if (MessageBox.Show(this, "Remove the external source? The rows stay.", "Remove source",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            RunReversibly("remove external source", () => model.External = null);
        }

        private void PullCurrentTable()
        {
            if (!TryCommitAndGetActiveModel(out var model)) return;
            if (model.External == null)
            {
                MessageBox.Show(this, "This table has no external source. Set one with Table → External Source...",
                    "Pull", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Pull(new[] { _tableTabs.SelectedTab!.Name });
        }

        private void PullAll()
        {
            if (!_hasOpenDocument || !CommitActiveViewToModel()) return;
            var names = CollectTables().Where(t => t.Model.External != null).Select(t => t.Name).ToList();
            if (names.Count == 0)
            {
                MessageBox.Show(this, "No table has an external source. Set one with Table → External Source...",
                    "Pull All", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Pull(names);
        }

        /// <summary>Pulls behind a status window, then puts what succeeded in place as one step that can be undone.</summary>
        private void Pull(IReadOnlyList<string> names)
        {
            if (_pulling) return;

            // The pull works on a copy: the window goes on painting the real tables while it runs on another thread.
            var tables = AiEdits.Copy(CollectTables().ToList());
            string? folder = _currentFilePath == null ? null : Path.GetDirectoryName(Path.GetFullPath(_currentFilePath));

            // The window reports on each table and stays open until it is closed.
            List<PullResult> results;
            _pulling = true;
            try
            {
                results = PullDialog.Run(this, names,
                    (progress, cancel) => ExternalPull.RunAsync(tables, names, folder, progress, cancel));
            }
            finally
            {
                _pulling = false;
            }
            var pulled = results.Where(r => r.Model != null && (r.Warning == null ||
                MessageBox.Show(this, $"{r.Table}\n\n{r.Warning}\n\nPut the pulled rows in place anyway?", "Row order",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)).ToList();
            if (pulled.Count > 0)
                RunReversibly("Pull", () =>
                {
                    foreach (var result in pulled)
                        ReplaceModel(result.Table, result.Model!);
                });
            FocusActiveView();
        }

        private void ReplaceModel(string name, GridModel model)
        {
            var tab = _tableTabs.Tabs.First(t => t.Name == name);
            if (tab.Tag is GridModel old) DetachModel(old);
            AttachModel(model);
            tab.Tag = model;
            if (ReferenceEquals(tab, _tableTabs.SelectedTab)) _grid.Model = model;
        }
    }
}
