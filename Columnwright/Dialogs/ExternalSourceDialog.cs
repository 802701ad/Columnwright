namespace Columnwright;

/// <summary>What was chosen: the source, or null to remove it.</summary>
internal sealed record ExternalChoice(ExternalSource? Source);

/// <summary>
/// Sets up where a table is pulled from, in the order one finds it out: get the data, look at it, make rows of it, then
/// say how those go into the table. Each step is a tab, and can be gone back to at any time.
/// </summary>
internal static class ExternalSourceDialog
{
    private enum Step { Source, Data, Query, Table }

    /// <summary>Rows shown in a preview; all of them are worked out.</summary>
    private const int PreviewRows = 200;

    /// <summary>The most of the source data that is shown.</summary>
    private const int MaxShown = 200_000;

    public static ExternalChoice? Prompt(IWin32Window owner, GridModel model, string? databaseFolder)
    {
        const string title = "External Source";
        var current = model.External ?? new ExternalSource { Mode = "purge" };

        using var form = new Form
        {
            Text = title,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            ShowInTaskbar = false,
            ShowIcon = false,
            KeyPreview = true,
            AutoScaleDimensions = new SizeF(7F, 15F),
            AutoScaleMode = AutoScaleMode.Font,
            ClientSize = new Size(860, 660),
            MinimumSize = new Size(720, 600)
        };

        // ── Pieces ──────────────────────────────────────────────────────

        // A column of controls as wide as the page; those with a 'fill' share the height that is left.
        static TableLayoutPanel Stack(params (Control Control, float Fill)[] rows)
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows.Length, Padding = new Padding(8)
            };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var (control, fill) in rows)
            {
                panel.RowStyles.Add(fill > 0 ? new RowStyle(SizeType.Percent, fill) : new RowStyle(SizeType.AutoSize));
                if (fill > 0) control.Dock = DockStyle.Fill;
                else control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
                panel.Controls.Add(control, 0, panel.Controls.Count); // its own row, even when others are hidden
            }
            return panel;
        }
        static FlowLayoutPanel Line(params Control[] controls)
        {
            var line = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            line.Controls.AddRange(controls);
            return line;
        }
        static Label Say(string text, bool muted = false)
        {
            var label = new Label { Text = text, AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 6, 3, 3) };
            if (muted) label.ForeColor = Theme.MutedText;
            return label;
        }
        static TextBox Reader(bool wrap) => new()
        {
            Multiline = true, ReadOnly = true, ScrollBars = wrap ? ScrollBars.Vertical : ScrollBars.Both, WordWrap = wrap,
            BackColor = SystemColors.Window, Font = Theme.CreateMonoFont(), Dock = DockStyle.Fill, MaxLength = 0
        };
        // Labels beside their controls.
        static TableLayoutPanel Fields(params (string Label, Control Control)[] fields)
        {
            var table = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0) };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var (label, control) in fields)
            {
                table.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 7, 12, 3) });
                control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
                table.Controls.Add(control);
            }
            return table;
        }
        static ComboBox Choice(string[] items, string selected)
        {
            var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            combo.Items.AddRange(items);
            combo.SelectedItem = items.Contains(selected) ? selected : items[0];
            return combo;
        }

        var steps = new TabControl { Name = "steps", Dock = DockStyle.Fill };
        var pages = new[] { "1. Source", "2. Data", "3. Query", "4. Table" }.Select(name => new TabPage(name)).ToArray();
        steps.TabPages.AddRange(pages);

        // ── 1. Source ───────────────────────────────────────────────────

        var source = new TextBox { Text = current.Source };
        var format = Choice(ExternalSource.Formats, current.Format);
        // Filled in with the names once a workbook has been read. It can be typed in too: another file may have other sheets.
        var sheet = new ComboBox { Name = "sheet", Text = current.Sheet };
        var where = Fields(("&Source:", source), ("&Format:", format), ("S&heet:", sheet));
        var sheetLabel = where.Controls[where.Controls.IndexOf(sheet) - 1];
        var get = new Button { Name = "get", Text = "&Get Data", AutoSize = true };
        var problem = Reader(wrap: true);
        problem.Visible = false; // until something goes wrong
        pages[(int)Step.Source].Controls.Add(Stack(
            (Say("Where does the data come from?"), 0),
            (where, 0),
            (Say("A URL, or a file path (relative to this file's folder). Start with = for a formula, such as " +
                 "=\"feeds/\" || Symbol() || \".json\", using Library functions.", muted: true), 0),
            (Line(get), 0),
            (problem, 1)));

        // ── 2. Data ─────────────────────────────────────────────────────

        var received = Say("Nothing has been read yet.");
        var data = Reader(wrap: false);
        var reload = new Button { Text = "Get It A&gain", AutoSize = true };
        pages[(int)Step.Data].Controls.Add(Stack((received, 0), (data, 1), (Line(reload), 0)));

        // ── 3. Query ────────────────────────────────────────────────────

        var (assistant, assistantError) = AiSettings.Load(AiSettings.FilePath);
        var ai = new AiRequestBar("Optional: what you want, such as monthly CPI by date, without annual rows",
            AiRequestBar.Notice(assistant, assistantError,
                "your request, column names and types, the data's shape, the query so far and what is wrong with it",
                "paste its reply into the query box"));
        var (request, write, copy, samples) = (ai.Request, ai.Ask, ai.Copy, ai.Samples);
        var transform = new TextBox
        {
            Name = "transform", Multiline = true, AcceptsReturn = true, AcceptsTab = true, ScrollBars = ScrollBars.Both,
            WordWrap = false, Font = Theme.CreateMonoFont(), MaxLength = 0, Height = 120,
            Text = current.Transform.ReplaceLineEndings("\r\n")
        };
        var queryHint = Say(string.Empty, muted: true);
        var preview = new Button { Name = "preview", Text = "&Preview (F5)", AutoSize = true };
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            RowHeadersVisible = false, BackgroundColor = SystemColors.Window,
            ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText
        };
        var message = Reader(wrap: true);
        var promptText = Reader(wrap: true);
        // One set of results, shown under whichever of the last two steps is open.
        var results = new TabControl { Dock = DockStyle.Fill };
        TabPage Result(string name, Control content)
        {
            var page = new TabPage(name);
            page.Controls.Add(content);
            results.TabPages.Add(page);
            return page;
        }
        var rowsPage = Result("Preview", grid);
        var messagePage = Result("Message", message);
        var promptPage = Result("Prompt", promptText);

        var queryResults = new Panel { Margin = new Padding(0) };
        pages[(int)Step.Query].Controls.Add(Stack(
            (Say("Which rows and columns do you want?"), 0),
            (ai, 0),
            (transform, 0),
            (queryHint, 0),
            (Line(preview), 0),
            (queryResults, 1)));
        // ── 4. Table ────────────────────────────────────────────────────

        var key = new TextBox { Text = string.Join(", ", current.Key) };
        var order = new TextBox { Text = string.Join(", ", current.Order) };
        var mode = Choice(ExternalSource.Modes, current.Mode);
        var available = Say(string.Empty, muted: true);
        var readings = new ReadingsList(current.Convert);
        var tableResults = new Panel { Margin = new Padding(0) };
        pages[(int)Step.Table].Controls.Add(Stack(
            (Say("How do the rows go into the table?"), 0),
            (available, 0),
            (Fields(("&Key columns:", key), ("&Mode:", mode), ("&Order by:", order)), 0),
            (Say("Key columns identify a row. upsert: update and add. add: only new keys. purge: replace the rows.",
                muted: true), 0),
            (readings, 0),
            (tableResults, 1)));

        // ── Along the bottom ────────────────────────────────────────────

        var bar = new ProgressBar
        {
            Style = ProgressBarStyle.Marquee, Width = 100, Height = 14, Visible = false, Margin = new Padding(3, 10, 3, 3)
        };
        var status = Say(string.Empty);
        status.Margin = new Padding(6, 9, 3, 3);
        var remove = new Button { Text = "Remove Source", AutoSize = true, Visible = model.External != null };
        var back = new Button { Text = "< &Back", AutoSize = true };
        var next = new Button { Name = "next", Text = "&Next >", AutoSize = true };
        var ok = new Button { Text = "OK", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2, Padding = new Padding(6) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(Line(bar, status), 0, 0);
        var moves = Line(remove, back, next, ok, cancel);
        moves.WrapContents = false;
        bottom.Controls.Add(moves, 1, 0);

        // ── Settings ────────────────────────────────────────────────────

        static List<string> Names(string text) =>
            text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

        ExternalSource Entered() => new()
        {
            Source = source.Text.Trim(),
            Format = (string)format.SelectedItem!,
            Sheet = (string)format.SelectedItem! == "xlsx" ? sheet.Text.Trim() : string.Empty,
            Transform = transform.Text.Trim().ReplaceLineEndings("\n"),
            Convert = readings.Convert,
            Key = Names(key.Text),
            Order = Names(order.Text),
            Mode = (string)mode.SelectedItem!
        };

        // JSON and XML become rows only through a query; the others are rows already.
        bool NeedsQuery() => (string)format.SelectedItem! is "json" or "xml" && transform.Text.Trim().Length == 0;
        // A query pasted from an assistant may come wrapped in Markdown.
        void Unwrap()
        {
            if (transform.Text.Contains("```")) transform.Text = TransformAssistant.Extract(transform.Text);
        }

        // ── Work ────────────────────────────────────────────────────────

        using var closing = new CancellationTokenSource();
        var functions = model.SharedFunctionDefinitions.ToList();
        // The source is read once and kept, so that trying things out doesn't ask the server again.
        (string Source, string Format, string Sheet, string Text)? fetched = null;
        // The rows last worked out, with dates and amounts as they came.
        Feed? raw = null;
        CancellationTokenSource? asking = null;
        string? prompt = null;
        bool busy = false;

        var clock = new System.Diagnostics.Stopwatch();
        string doing = string.Empty;
        using var timer = new System.Windows.Forms.Timer { Interval = 500 };
        timer.Tick += (_, _) => status.Text = $"{doing} {(int)clock.Elapsed.TotalSeconds} s";

        void Stage(string text)
        {
            if (form.IsDisposed) return;
            doing = status.Text = text;
            bar.Visible = true;
            clock.Restart();
            timer.Start();
        }

        void Done(string text)
        {
            timer.Stop();
            bar.Visible = false;
            status.Text = text;
        }

        Step Current() => (Step)steps.SelectedIndex;

        void Buttons()
        {
            back.Enabled = !busy && Current() != Step.Source;
            next.Enabled = !busy && Current() != Step.Table;
            ok.Enabled = get.Enabled = reload.Enabled = preview.Enabled = !busy;
            write.Enabled = assistant != null && (!busy || asking != null); // while asking, it is the Cancel button
            copy.Enabled = !busy || (asking != null && prompt != null);    // the way out if the model is slow
            form.AcceptButton = Current() switch { Step.Source => get, Step.Table => ok, _ => null };
        }

        void Choose()
        {
            queryHint.Text = (string)format.SelectedItem! switch
            {
                "json" => "One SQLite SELECT over the JSON, which is @body.",
                "xml" => "One SQLite SELECT over the XML turned into JSON, which is @body.",
                _ => "Optional: one SQLite SELECT over the table called data. Blank takes the data as it is."
            };
            sheet.Visible = sheetLabel.Visible = (string)format.SelectedItem! == "xlsx";
        }
        // A file name says what is in it.
        void FollowName()
        {
            string named = source.Text.Trim().Split('?')[0];
            int dot = named.LastIndexOf('.');
            string ending = dot < 0 ? string.Empty : named[(dot + 1)..].TrimEnd('"').ToLowerInvariant();
            if (ending is "xlsm") ending = "xlsx";
            if (ending is "tsv") ending = "csv";
            if (ExternalSource.Formats.Contains(ending)) format.SelectedItem = ending;
        }
        void Explain(string? wrong)
        {
            message.Text = (wrong ?? string.Empty).ReplaceLineEndings("\r\n");
            message.Select(0, 0);
            if (wrong != null) results.SelectedTab = messagePage;
            else if (results.SelectedTab == messagePage) results.SelectedTab = rowsPage;
        }

        void Clear()
        {
            grid.Columns.Clear();
            available.Text = string.Empty;
        }

        // Only the last step says how dates and amounts are read, so only there are they shown so.
        void ShowFeed()
        {
            if (raw == null) return;
            try
            {
                var feed = Current() == Step.Table ? raw.Converted(readings.Convert) : raw;
                Fill(feed);
                Explain(null);
                Done(string.Join(" ", feed.Notes.Prepend((feed.Rows.Count > PreviewRows
                    ? $"{feed.Rows.Count:N0} rows, the first {PreviewRows} shown."
                    : $"{feed.Rows.Count:N0} rows.") + Unmatched(feed))));
            }
            catch (FormatException ex) { Failed(ex.Message); }
        }

        void Failed(string wrong)
        {
            Clear();
            Explain(wrong);
        }

        // The columns a query should match, and which of its results would be new ones.
        var (wanted, calculated) = TransformAssistant.Columns(model);
        string Unmatched(Feed feed)
        {
            if (wanted.Count == 0) return string.Empty;
            var known = wanted.Select(c => c.Name).Concat(calculated).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var added = feed.Columns.Where(c => !known.Contains(c)).ToList();
            return added.Count == 0 ? string.Empty : $" New to the table: {string.Join(", ", added)}.";
        }

        void Fill(Feed feed)
        {
            Clear();
            foreach (string column in feed.Columns)
                grid.Columns.Add(new DataGridViewTextBoxColumn
                {
                    HeaderText = column, Width = 120, SortMode = DataGridViewColumnSortMode.NotSortable,
                    FillWeight = 1 // there may be hundreds of columns
                });
            foreach (var row in feed.Rows.Take(PreviewRows))
                grid.Rows.Add(row.Cast<object>().ToArray());
            available.Text = "Columns: " + string.Join(", ", feed.Columns);
        }

        // One thing at a time, with the window saying what it is. False if it didn't work.
        async Task<bool> WorkAsync(Func<CancellationToken, Task> work, CancellationToken token, Action<string> failed)
        {
            if (busy) return false;
            busy = true;
            Buttons();
            try
            {
                await work(token);
                return true;
            }
            catch (OperationCanceledException)
            {
                if (!form.IsDisposed) Done(asking != null ? "Stopped." : "Cancelled.");
            }
            catch (Exception ex)
            {
                if (form.IsDisposed) return false;
                Done("That didn't work.");
                failed(ex is FormatException or IOException or UnauthorizedAccessException ? ex.Message : ex.ToString());
            }
            finally
            {
                busy = false;
                if (!form.IsDisposed) Buttons();
            }
            return false;
        }

        void ListSheets(Exchange exchange)
        {
            if (exchange.Sheets.Count == 0) return;
            string typed = sheet.Text;
            sheet.Items.Clear();
            sheet.Items.AddRange(exchange.Sheets.ToArray<object>());
            sheet.Text = typed;
        }

        // Reads the source, unless it has been, and shows what came.
        async Task<bool> ReadAsync(bool again)
        {
            var settings = Entered();
            if (!again && fetched is { } kept && kept.Source == settings.Source && kept.Format == settings.Format && kept.Sheet == settings.Sheet)
                return true;
            if (busy) return false;
            if (settings.Source.Length == 0)
            {
                steps.SelectedIndex = (int)Step.Source;
                Done("Give a source first.");
                return false;
            }

            fetched = null;
            raw = null;
            data.Clear();
            problem.Clear();
            problem.Visible = false;
            received.Text = "Nothing has been read yet.";
            Clear();
            var exchange = new Exchange();
            return await WorkAsync(async token =>
            {
                Stage("Reading the source...");
                string location = ExternalPull.ResolveSource(settings.Source, functions);
                string read = await Task.Run(
                    () => ExternalPull.FetchAsync(location, databaseFolder, settings, token, exchange), token);
                ListSheets(exchange);
                fetched = (settings.Source, settings.Format, settings.Sheet, read);

                Stage("Laying out the data...");
                string shown = read, note = string.Empty;
                try { shown = await Task.Run(() => FeedTransform.Readable(read, settings.Format), token); }
                catch (FormatException ex) { note = $"\nThis doesn't look right. {ex.Message}"; }
                data.Text = (shown.Length > MaxShown ? shown[..MaxShown] + "\n... (more not shown)" : shown)
                    .ReplaceLineEndings("\r\n");
                data.Select(0, 0);
                received.Text = $"Read {read.Length:N0} characters. Is this what you expected?" + note;
                Done($"Read {read.Length:N0} characters.");
            }, closing.Token, wrong =>
            {
                ListSheets(exchange);
                problem.Text = $"{wrong}\n\n{exchange.Describe(false)}".ReplaceLineEndings("\r\n");
                problem.Select(0, 0);
                problem.Visible = true;
                steps.SelectedIndex = (int)Step.Source;
            });
        }

        async Task ShowRowsAsync(ExternalSource settings, CancellationToken token)
        {
            Stage("Working out the rows...");
            string text = fetched!.Value.Text;
            var feed = await Task.Run(() => ExternalPull.Preview(text, settings with { Convert = Array.Empty<string>() }, token), token);
            if (form.IsDisposed) return;
            raw = feed;
            // A source that has been pulled stays as it was until the user says otherwise.
            bool pulled = model.External is { Fields.Count: > 0 } before && settings.KeepingFields(before).Fields.Count > 0;
            readings.ShowFor(feed, suggest: !pulled);
            ShowFeed();
        }

        // The preview for the step that is open.
        async Task PreviewAsync()
        {
            if (busy || Current() is not (Step.Query or Step.Table) || !await ReadAsync(again: false)) return;

            Unwrap();
            if (NeedsQuery())
            {
                Clear();
                Explain(null);
                Done("Ask AI for a query, or paste or write one, then Preview.");
                return;
            }
            var settings = Entered();
            await WorkAsync(token => ShowRowsAsync(settings, token), closing.Token, Failed);
        }
        // ── The assistant ───────────────────────────────────────────────

        // Kept and shown, so that it can be taken to another assistant whatever happens to the request.
        async Task<(string Sample, bool Values)> ComposeAsync(ExternalSource settings, string? wrong, CancellationToken token)
        {
            bool values = samples.Checked;
            string text = fetched!.Value.Text;
            Stage("Preparing the prompt...");
            string sample = await Task.Run(() => TransformAssistant.Sample(text, settings, values), token);
            prompt = TransformAssistant.Prompt(settings.Format, request.Text, sample, values, settings.Transform, wrong, model)
                .ReplaceLineEndings("\r\n");
            promptText.Text = prompt;
            promptText.Select(0, 0);
            return (sample, values);
        }

        // What the last preview said was wrong with the query.
        string? Wrong(ExternalSource settings) =>
            message.TextLength > 0 && settings.Transform.Length > 0 ? message.Text : null;

        bool PutOnClipboard()
        {
            try
            {
                Clipboard.SetText(prompt!);
                return true;
            }
            catch (System.Runtime.InteropServices.ExternalException ex)
            {
                results.SelectedTab = promptPage;
                Done($"Could not use the clipboard ({ex.Message}). Select the text on the Prompt tab instead.");
                return false;
            }
        }

        async Task WriteAsync()
        {
            if (asking != null)
            {
                asking.Cancel();
                return;
            }
            if (busy || assistant == null || !await ReadAsync(again: false)) return;

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            asking = stop;
            prompt = null;
            ai.Asking = true;
            try
            {
                await WorkAsync(async token =>
                {
                    Unwrap();
                    var settings = Entered() with { Convert = Array.Empty<string>() };
                    string text = fetched!.Value.Text;
                    string? wrong = Wrong(settings);
                    var (sample, values) = await ComposeAsync(settings, wrong, token);
                    copy.Enabled = true;
                    var answer = await TransformAssistant.AskAsync(assistant, settings.Format, request.Text, sample, values,
                        settings.Transform, wrong,
                        query =>
                        {
                            try
                            {
                                var made = ExternalPull.Preview(text, settings with { Transform = query }, token);
                                var taken = made.Columns.Where(c => calculated.Contains(c, StringComparer.OrdinalIgnoreCase)).ToList();
                                return taken.Count == 0 ? null
                                    : $"The query returns {string.Join(", ", taken)}, which the table works out itself. Leave that out.";
                            }
                            catch (FormatException ex) { return ex.Message; }
                        }, token, stage: Stage, table: model);
                    token.ThrowIfCancellationRequested();
                    if (answer.Query == null) throw new IOException(answer.Error);

                    // Put in by pasting over everything, so that Ctrl+Z brings the old query back.
                    transform.SelectAll();
                    transform.Paste(answer.Query);
                    transform.Select(0, 0);
                    await ShowRowsAsync(settings with { Transform = answer.Query.ReplaceLineEndings("\n") }, token);
                }, stop.Token, why => Failed($"{why}\n\n{AiClient.CopyInstead}"));
            }
            finally
            {
                asking = null;
                if (!form.IsDisposed)
                {
                    ai.Asking = false;
                    Buttons();
                }
            }
        }

        async Task CopyPromptAsync()
        {
            const string copied = "Prompt copied. Paste the reply into the query box, then Preview.";
            if (busy)
            {
                // A request is under way: copy what it was sent, and leave it running.
                if (prompt != null && PutOnClipboard()) ai.Say(copied);
                return;
            }
            if (!await ReadAsync(again: false)) return;
            await WorkAsync(async token =>
            {
                var settings = Entered();
                await ComposeAsync(settings, Wrong(settings), token);
                if (PutOnClipboard()) Done(copied);
            }, closing.Token, Failed);
        }

        // ── Moving between the steps ────────────────────────────────────

        async Task EnterStepAsync()
        {
            var step = Current();
            var holder = step == Step.Query ? queryResults : step == Step.Table ? tableResults : null;
            if (holder != null)
            {
                holder.Controls.Add(results);
                results.SelectedTab = rowsPage;
                Clear();
                Explain(null);
            }
            Buttons();
            if (step == Step.Data) await ReadAsync(again: false);
            else await PreviewAsync();
        }

        // A step can't be left while work for it is under way.
        steps.Selecting += (_, e) => e.Cancel = busy;
        steps.SelectedIndexChanged += async (_, _) => await EnterStepAsync();
        back.Click += (_, _) => steps.SelectedIndex--;
        next.Click += (_, _) => steps.SelectedIndex++;
        get.Click += async (_, _) =>
        {
            if (await ReadAsync(again: true)) steps.SelectedIndex = (int)Step.Data;
        };
        reload.Click += async (_, _) => await ReadAsync(again: true);
        preview.Click += async (_, _) => await PreviewAsync();
        write.Click += async (_, _) => await WriteAsync();
        copy.Click += async (_, _) => await CopyPromptAsync();
        format.SelectedIndexChanged += (_, _) => Choose();
        source.TextChanged += (_, _) => FollowName();
        readings.Changed += (_, _) => ShowFeed();
        form.KeyDown += async (_, e) =>
        {
            if (e.KeyData != Keys.F5 && !(e.KeyData == (Keys.Control | Keys.Enter) && transform.Focused)) return;
            e.SuppressKeyPress = true;
            await PreviewAsync();
        };

        ExternalChoice? result = null;
        ok.Click += (_, _) =>
        {
            Unwrap();
            var chosen = Entered().KeepingFields(model.External);
            string? error = chosen.Source.Length > 0 && NeedsQuery() ? "Ask AI for the query, or write it, first (step 3)." : null;
            var at = error != null ? Step.Query : chosen.Source.Length == 0 ? Step.Source : Step.Table;

            error ??= chosen.Check();
            error ??= readings.Undecided is { } column ? $"Say how {column} is written: it could be either." : null;
            if (error != null)
            {
                steps.SelectedIndex = (int)at;
                MessageBox.Show(form, error, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            result = new ExternalChoice(chosen);
            form.DialogResult = DialogResult.OK;
        };
        remove.Click += (_, _) =>
        {
            result = new ExternalChoice(null);
            form.DialogResult = DialogResult.OK;
        };

        // Docked controls are placed from the last added to the first.
        form.Controls.Add(steps);
        form.Controls.Add(bottom);
        form.CancelButton = cancel;
        Choose();
        Buttons();
        // Scaling can make the window bigger than the screen, which would hide its lower buttons.
        form.Load += (_, _) =>
        {
            var area = Screen.FromControl(form).WorkingArea;
            if (form.Width <= area.Width && form.Height <= area.Height) return;
            form.MinimumSize = Size.Empty;
            form.Size = new Size(Math.Min(form.Width, area.Width), Math.Min(form.Height, area.Height));
            form.Location = area.Location;
        };
        form.Shown += (_, _) => source.Select();
        form.FormClosed += (_, _) => closing.Cancel();
        return form.ShowDialog(owner) == DialogResult.OK ? result : null;
    }
}
