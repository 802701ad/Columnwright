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

            var choice = ExternalSourceDialog.Prompt(this, model);
            if (choice == null) return;

            model.External = choice.Source;
            AfterSchemaEdit();
            FocusActiveView();
            _hint.Text = choice.Source == null
                ? "The external source was removed. The rows stay."
                : "Source set. Data → Pull Current Table reads it.";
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

        /// <summary>Reads every source first, then merges the tables one by one; each succeeds or fails on its own.</summary>
        private async void Pull(IReadOnlyList<string> names)
        {
            if (_pulling) return;

            var tables = CollectTables().ToList();
            string? folder = _currentFilePath == null ? null : Path.GetDirectoryName(Path.GetFullPath(_currentFilePath));
            var results = new List<PullResult>();

            // The window is disabled while waiting, so that nothing changes under the merge.
            _pulling = true;
            Enabled = false;
            UseWaitCursor = true;
            _hint.Text = "Pulling...";
            try
            {
                var reads = names.Select(async name =>
                {
                    try
                    {
                        var model = tables.Single(t => t.Name == name).Model;
                        string location = ExternalPull.ResolveSource(model);
                        return (Name: name, Text: (string?)await ExternalPull.FetchAsync(location, folder), Error: (string?)null);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
                                                   or ArgumentException or NotSupportedException)
                    {
                        return (Name: name, Text: (string?)null, Error: (string?)ex.Message);
                    }
                }).ToList();

                foreach (var (name, text, error) in await Task.WhenAll(reads))
                {
                    var result = text == null ? PullResult.Refused(name, error!) : ExternalPull.Apply(tables, name, text);
                    results.Add(result);
                    if (result.Model != null) // later tables are checked against this one as pulled
                        tables[tables.FindIndex(t => t.Name == name)] = new TableEntry(name, result.Model);
                }
            }
            finally
            {
                _pulling = false;
                Enabled = true;
                UseWaitCursor = false;
                _hint.Text = DefaultHint;
            }
            if (IsDisposed) return;

            var pulled = results.Where(r => r.Model != null).ToList();
            if (pulled.Count > 0)
                RunReversibly("Pull", () =>
                {
                    foreach (var result in pulled)
                        ReplaceModel(result.Table, result.Model!);
                });
            FocusActiveView();

            bool failed = pulled.Count < results.Count;
            string summary = string.Join("\n\n", results.Select(r => r.Describe()));
            if (pulled.Count > 0) summary += "\n\nCtrl+Z undoes the pull, until you change something else.";
            MessageBox.Show(this, summary, "Pull", MessageBoxButtons.OK,
                failed ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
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
