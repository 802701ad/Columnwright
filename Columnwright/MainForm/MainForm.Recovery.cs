using System.Diagnostics;
using CsToml.Error;

namespace Columnwright
{
    // A copy of the unsaved work, made every now and then in case the program or the computer stops. It is deleted as soon
    // as the work is saved or given up, so one that is there at the start is offered.
    public partial class MainForm
    {
        /// <summary>The argument that has a new window open the recovery copy named after it.</summary>
        internal const string RecoverArgument = "--recover";

        private const int CheckEvery = 2_000;      // milliseconds
        private const int LeastBetweenCopies = 10_000;
        private const int TimesItsCost = 50;       // a copy that takes long to make is made less often

        private readonly System.Windows.Forms.Timer _recoveryTimer = new() { Interval = CheckEvery };
        private RecoveryCopy _recovery = new(AppFolder.Recovery);
        private Task _recoveryWrite = Task.CompletedTask;
        private (int Changes, (int, int, string)? Typing)? _inRecovery; // what the copy was made of; null if there is none
        private long _nextRecovery;
        private bool _recoveryFailed;
        private string? _recoverAtStart;

        private void InitializeRecovery(string? recover)
        {
            _recoverAtStart = recover;
            _recoveryTimer.Tick += (_, _) => KeepRecoveryCopy();
            _recoveryTimer.Start();
            Disposed += (_, _) => _recoveryTimer.Dispose();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_recoverAtStart is not { } id) OfferRecovery();
            else if (RecoveryCopy.Claim(AppFolder.Recovery, id) is { } copy) Recover(copy);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _recoveryTimer.Stop();
            DiscardRecovery();
            _recovery.Dispose();
            base.OnFormClosed(e);
        }

        /// <summary>Copies the unsaved work, if there is any that the last copy doesn't have.</summary>
        private void KeepRecoveryCopy()
        {
            if (!_recoveryWrite.IsCompleted || _document.IsChanging) return;
            if (_recoveryWrite.IsFaulted) TellRecoveryFailed(_recoveryWrite.Exception!.InnerException!);

            var typing = CellBeingTyped();
            if (!_document.IsOpen || (!_document.IsDirty && typing == null))
            {
                DiscardRecovery();
                return;
            }
            var now = (_document.Changes, typing);
            if (now == _inRecovery || Environment.TickCount64 < _nextRecovery) return;

            var watch = Stopwatch.StartNew();
            var tables = _document.Tables.Select(t => t with { Model = t.Model.Clone() }).ToList();
            // What is being typed counts as entered. An unfinished formula shows an error, and is there to be finished.
            if (typing is var (row, column, text) && tables.ElementAtOrDefault(_tableTabs.SelectedIndex) is { } shown)
                shown.Model.SetCell(row, column, text);
            try
            {
                _recoveryWrite = _recovery.Write(
                    _document.StateToRecover(_tableTabs.SelectedTab?.Name, IsTextViewActive && _textDirty ? _textEditor.Text : null), tables);
                _inRecovery = now;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                TellRecoveryFailed(ex);
            }
            _nextRecovery = Environment.TickCount64 + Math.Max(LeastBetweenCopies, TimesItsCost * watch.ElapsedMilliseconds);
        }

        /// <summary>Deletes the copy, because the work was saved or given up.</summary>
        private void DiscardRecovery()
        {
            _recovery.Discard();
            _inRecovery = null;
        }

        /// <summary>The cell being edited and what is typed in it, if that differs from what it holds.</summary>
        private (int Row, int Column, string Text)? CellBeingTyped()
        {
            var (row, column) = (_grid.CurrentRow, _grid.CurrentColumn);
            return _grid.IsEditing && row < _grid.Model.RowCount && column < _grid.Model.ColumnCount &&
                   _grid.EditText != _grid.Model.GetEffectiveSource(row, column)
                ? (row, column, _grid.EditText)
                : null;
        }

        private void TellRecoveryFailed(Exception ex)
        {
            _inRecovery = null; // try again
            if (_recoveryFailed) return;
            _recoveryFailed = true; // said once
            _hint.Text = $"No recovery copy of your unsaved changes could be kept: {ex.Message.ReplaceLineEndings(" ")}";
        }

        /// <summary>Asks about each copy left by a window that never got to close.</summary>
        private void OfferRecovery()
        {
            foreach (var copy in RecoveryCopy.Find(AppFolder.Recovery))
            {
                var state = copy.State!;
                string time = state.Time.Date == DateTime.Today ? $"today at {state.Time:t}" : $"{state.Time:d} at {state.Time:t}";
                string names = string.Join(", ", state.Tables.Take(5)) + (state.Tables.Count > 5 ? "..." : string.Empty);
                var recover = new TaskDialogButton("Recover");
                var later = new TaskDialogButton("Not Now");
                var discard = new TaskDialogButton("Discard");
                var choice = Ask(
                    state.FilePath == null ? "Recover your unsaved work?" : $"Recover unsaved changes to {Path.GetFileName(state.FilePath)}?",
                    state.FilePath == null
                        ? $"Columnwright stopped before it was saved to a file. This copy is from {time}.\n\nTables: {names}"
                        : $"Columnwright stopped before they were saved. This copy is from {time}.\n\nThe file stays as it is until you save.",
                    recover, later, discard);

                if (choice == recover)
                {
                    // Here if that takes the place of nothing else, or of the same file without the changes.
                    if (!_document.IsDirty && (_document.FilePath == null || (state.FilePath != null && _document.IsFile(state.FilePath))))
                    {
                        Recover(copy);
                        continue;
                    }
                    copy.Dispose();
                    using var window = Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { ArgumentList = { RecoverArgument, copy.Id } });
                    continue;
                }
                if (choice == discard) copy.Discard();
                copy.Dispose();
            }
        }

        /// <summary>Opens a recovery copy, which goes on being the copy of this window until its work is saved.</summary>
        private void Recover(RecoveryCopy copy)
        {
            var state = copy.State!;
            IReadOnlyList<TableEntry> tables;
            try
            {
                tables = copy.LoadTables();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or FormatException or CsTomlSerializeException)
            {
                copy.Dispose();
                MessageBox.Show(this, $"The recovery copy can't be read:\n{ex.Message}", "Recover", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            ShowDocument(Document.Recover(state, tables));
            _recovery.Dispose();
            _recovery = copy;
            _inRecovery = (_document.Changes, null);

            int selected = _tableTabs.Tabs.ToList().FindIndex(tab => tab.Name == state.Selected);
            if (selected >= 0) _tableTabs.SelectedIndex = selected;
            if (state.Text != null)
            {
                PerspectiveTabs.SelectedTab = tabPageText;
                _textEditor.Text = state.Text;
            }
            FocusActiveView();
            _hint.Text = "Recovered. Save to keep the changes.";
        }
    }
}
