using System.Diagnostics;

namespace Exceler;

/// <summary>
/// Shown while a pull runs and afterwards: what each table is doing, then what came of it, with every error as text that
/// can be selected and copied. A second tab
/// has the request and response behind the table picked in the list. The work runs off the UI thread, so the window keeps painting, and being modal it keeps
/// the tables from being changed meanwhile.
/// </summary>
internal static class PullDialog
{
    /// <summary>Runs <paramref name="work"/> and, once the window is closed, gives its results.</summary>
    public static List<PullResult> Run(IWin32Window owner, IReadOnlyList<string> tables,
        Func<IProgress<PullStatus>, CancellationToken, Task<List<PullResult>>> work)
    {
        using var cancellation = new CancellationTokenSource();
        using var form = new Form
        {
            Text = "Pulling",
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = true,
            ShowInTaskbar = false,
            ShowIcon = false,
            KeyPreview = true,
            AutoScaleDimensions = new SizeF(7F, 15F),
            AutoScaleMode = AutoScaleMode.Font,
            ClientSize = new Size(640, 500),
            MinimumSize = new Size(460, 400)
        };
        const AnchorStyles across = AnchorStyles.Left | AnchorStyles.Right;
        var list = new ListView
        {
            View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable,
            Bounds = new Rectangle(10, 10, 620, 130), Anchor = AnchorStyles.Top | across
        };
        list.Columns.Add("Table", 250);
        list.Columns.Add("Status", 340);
        foreach (string table in tables)
            list.Items.Add(new ListViewItem(new[] { table, "Waiting" }) { Name = table });
        var bar = new ProgressBar
        {
            Style = ProgressBarStyle.Marquee, Bounds = new Rectangle(10, 148, 620, 14), Anchor = AnchorStyles.Top | across
        };
        TextBox Reader(ScrollBars bars) => new()
        {
            Multiline = true, ReadOnly = true, ScrollBars = bars, BackColor = SystemColors.Window, Dock = DockStyle.Fill,
            MaxLength = 0
        };
        var details = Reader(ScrollBars.Vertical);
        var raw = Reader(ScrollBars.Both);
        raw.WordWrap = false;
        using var mono = new Font("Consolas", 9F);
        raw.Font = mono;
        var keys = new CheckBox { Text = "Show &keys and cookies", Dock = DockStyle.Bottom, AutoSize = true };

        var tabs = new TabControl
        {
            Bounds = new Rectangle(10, 170, 620, 280), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | across
        };
        var summaryPage = new TabPage("Summary");
        summaryPage.Controls.Add(details);
        var rawPage = new TabPage("Request / Response");
        rawPage.Controls.Add(raw);
        rawPage.Controls.Add(keys);
        tabs.TabPages.AddRange(new[] { summaryPage, rawPage });
        var elapsed = new Label
        {
            Bounds = new Rectangle(10, 466, 260, 20), Text = "0 s", Anchor = AnchorStyles.Bottom | AnchorStyles.Left
        };
        var copy = new Button
        {
            Text = "C&opy", Bounds = new Rectangle(440, 460, 90, 30), Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
            Enabled = false
        };
        var close = new Button
        {
            Text = "Cancel", Bounds = new Rectangle(540, 460, 90, 30), Anchor = AnchorStyles.Bottom | AnchorStyles.Right
        };
        form.Controls.AddRange(new Control[] { list, bar, tabs, elapsed, copy, close });
        form.CancelButton = close;

        var clock = Stopwatch.StartNew();
        using var timer = new System.Windows.Forms.Timer { Interval = 500 };
        timer.Tick += (_, _) => elapsed.Text = $"{(int)clock.Elapsed.TotalSeconds} s";

        var results = new List<PullResult>();
        bool finished = false;

        // What the selected tab shows: that is what Copy takes.
        TextBox Current() => tabs.SelectedTab == rawPage ? raw : details;

        void Show(IEnumerable<string> entries)
        {
            details.Text = string.Join("\n\n", entries).ReplaceLineEndings("\r\n");
            details.Select(0, 0);
            copy.Enabled = Current().TextLength > 0;
        }

        var exchanges = new Dictionary<string, Exchange>(StringComparer.OrdinalIgnoreCase);

        void ShowExchange()
        {
            string? table = list.SelectedItems.Count > 0 ? list.SelectedItems[0].Name : null;
            string text = table == null ? "Pick a table above."
                : exchanges.TryGetValue(table, out var exchange) ? $"Table: {table}\n\n{exchange.Describe(keys.Checked)}"
                : $"{table}: not finished yet.";
            raw.Text = text.ReplaceLineEndings("\r\n");
            raw.Select(0, 0);
            copy.Enabled = Current().TextLength > 0;
        }

        void CopyAll()
        {
            if (Current().TextLength > 0) Clipboard.SetText(Current().Text);
        }

        list.SelectedIndexChanged += (_, _) =>
        {
            if (list.SelectedItems.Count > 0) ShowExchange(); // picking another row passes through "none"
        };
        keys.CheckedChanged += (_, _) => ShowExchange();
        tabs.SelectedIndexChanged += (_, _) => copy.Enabled = Current().TextLength > 0;

        void Stop()
        {
            if (cancellation.IsCancellationRequested) return;
            cancellation.Cancel();
            close.Enabled = false;
            close.Text = "Stopping...";
        }

        copy.Click += (_, _) => CopyAll();
        // As in a message box, Ctrl+C copies everything, unless part of the text has been selected.
        form.KeyDown += (_, e) =>
        {
            if (e.KeyData != (Keys.Control | Keys.C) || Current().SelectionLength > 0) return;
            CopyAll();
            e.SuppressKeyPress = true;
        };
        close.Click += (_, _) =>
        {
            if (finished) form.Close();
            else Stop();
        };
        // Closing the window early means cancel; it stays to show how far the pull got.
        form.FormClosing += (_, e) =>
        {
            if (finished) return;
            e.Cancel = true;
            Stop();
        };
        form.Shown += async (_, _) =>
        {
            var arrived = new List<string>();
            var progress = new Progress<PullStatus>(status =>
            {
                if (finished || form.IsDisposed) return;
                if (list.Items[status.Table] is { } item) item.SubItems[1].Text = status.Text;
                if (status.Result != null)
                {
                    if (status.Result.Exchange != null)
                    {
                        exchanges[status.Table] = status.Result.Exchange;
                        if (list.SelectedItems.Count > 0 && list.SelectedItems[0].Name == status.Table) ShowExchange();
                    }
                    arrived.Add(status.Result.Describe());
                    Show(arrived);
                }
            });
            var token = cancellation.Token;
            timer.Start();
            string summary;
            try
            {
                results = await Task.Run(() => work(progress, token));
                int pulled = results.Count(r => r.Model != null);
                var entries = results.Select(r => r.Describe()).ToList();
                if (pulled > 0) entries.Add("Ctrl+Z undoes the pull, until you change something else.");
                Show(entries);
                // Start the other tab on the table most likely to be wanted: the first that failed.
                if (list.SelectedItems.Count == 0 && results.Count > 0)
                    list.Items[(results.FirstOrDefault(r => r.Model == null) ?? results[0]).Table]!.Selected = true;
                else ShowExchange();
                summary = $"Pulled {pulled} of {results.Count}";
            }
            catch (Exception ex)
            {
                Show(new[] { "The pull stopped with an unexpected error:\n" + ex });
                summary = "Pull failed";
            }
            finished = true;
            timer.Stop();
            bar.Visible = false;
            form.Text = summary;
            elapsed.Text = $"{summary} in {(int)clock.Elapsed.TotalSeconds} s";
            close.Text = "Close";
            close.Enabled = true;
            form.AcceptButton = close;
            close.Focus();
        };

        ShowExchange();
        form.ShowDialog(owner);
        return results;
    }
}
