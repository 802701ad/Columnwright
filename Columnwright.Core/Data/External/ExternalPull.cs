using System.Data.SQLite;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace Columnwright;

/// <summary>
/// What pulling one table gave: the table as it would be, or the reason it was refused. Nothing is changed by getting
/// this; the caller decides whether to put <see cref="Model"/> in place of the table.
/// </summary>
internal sealed record PullResult(string Table, GridModel? Model, int Added, int Changed, int Removed, string? Error)
{
    /// <summary>What was asked for and received, if the pull got that far.</summary>
    public Exchange? Exchange { get; init; }

    /// <summary>What the user should agree to before the pulled table takes the place of theirs, or null.</summary>
    public string? Warning { get; init; }

    /// <summary>What the user should know about the data, a sentence each.</summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

    public static PullResult Refused(string table, string error) => new(table, null, 0, 0, 0, error);

    public string Describe() => Error == null
        ? $"{Table}: {Added:N0} added, {Changed:N0} changed, {Removed:N0} removed" +
          string.Concat(Notes.Select(n => "\n" + n)) + (Warning == null ? string.Empty : "\n" + Warning)
        : $"{Table}: not pulled. {Error}";
}

/// <summary>What a table being pulled is doing now.</summary>
internal sealed record PullStatus(string Table, string Text, PullResult? Result = null);

/// <summary>Pulls a table's rows from its <see cref="ExternalSource"/>.</summary>
internal static class ExternalPull
{
    private const int MaxBytes = 50 * 1024 * 1024;

    /// <summary>The file path or URL to read, working out the formula if the source is one.</summary>
    /// <exception cref="FormatException">The formula fails or gives nothing.</exception>
    public static string ResolveSource(GridModel model) =>
        ResolveSource(model.External!.Source, model.SharedFunctionDefinitions);

    /// <inheritdoc cref="ResolveSource(GridModel)"/>
    public static string ResolveSource(string written, IReadOnlyList<KeyValuePair<string, string>> functions)
    {
        string source = written.Trim();
        if (!source.StartsWith('=')) return source;

        // A table of its own, so that only the built-in and Library functions are within reach.
        var bare = new GridModel();
        bare.SetSharedFunctionDefinitions(functions);
        var value = bare.EvaluateOnRows(source)[0];
        if (value.IsError) throw new FormatException($"The source formula gives {value.ToDisplay()}: {value.Detail}");
        string location = value.ToDisplay().Trim();
        return location.Length > 0 ? location : throw new FormatException("The source formula gives nothing.");
    }

    /// <summary>
    /// The text at a URL (a plain GET) or in a file. A relative path starts from <paramref name="databaseFolder"/>.
    /// For CSV, text of no stated character set that isn't UTF-8 is read as Windows-1252, as an imported file is. A sheet
    /// of a workbook is given as CSV.
    /// </summary>
    public static async Task<string> FetchAsync(string location, string? databaseFolder, ExternalSource? settings = null,
        CancellationToken cancel = default, Exchange? record = null)
    {
        string Content(byte[] bytes, string? charset)
        {
            if (settings?.Format != "xlsx") return Decode(bytes, charset, settings?.Format == "csv");
            try
            {
                var workbook = new XlsxReader(bytes);
                if (record != null) record.Sheets = workbook.Sheets;
                return DelimitedText.Write(workbook.Read(settings.Sheet), ',');
            }
            catch (FormatException ex)
            {
                record?.Failed(ex.Message);
                throw;
            }
        }

        if (location.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            location.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            // The query is left out of messages: it is where an API key would be.
            string shown = location.Split('?')[0];
            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = MaxBytes };
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Columnwright/1.0");
                using var request = new HttpRequestMessage(HttpMethod.Get, location);
                foreach (var header in client.DefaultRequestHeaders) request.Headers.TryAddWithoutValidation(header.Key, header.Value);
                record?.Request(request);
                using var response = await client.SendAsync(request, cancel).ConfigureAwait(false);
                record?.Response(response);
                if (!response.IsSuccessStatusCode)
                {
                    // Services usually say what was wrong in the body, such as a missing or bad key.
                    string body = Decode(await response.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false), null, false);
                    record?.Body(body);
                    throw new IOException($"{shown} answered {(int)response.StatusCode} {response.ReasonPhrase}." +
                        Explanation(body, location));
                }
                var bytes = await response.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false);
                string text = Content(bytes, response.Content.Headers.ContentType?.CharSet);
                record?.Body(text);
                return text;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UriFormatException or InvalidOperationException)
            {
                cancel.ThrowIfCancellationRequested(); // stopped by the user, not timed out
                string why = ex is TaskCanceledException
                    ? "no answer within 30 seconds. Some websites don't answer programs, only browsers: use the site's " +
                      "data API if it has one, or download the file and give its path as the source."
                    : ex.InnerException is { } inner && !ex.Message.Contains(inner.Message, StringComparison.Ordinal)
                        ? $"{ex.Message} {inner.Message}"
                        : ex.Message;
                record?.Failed($"No complete response: {why}");
                throw new IOException($"Could not read {shown}: {why}", ex);
            }
        }

        if (!Path.IsPathFullyQualified(location))
        {
            if (databaseFolder == null)
                throw new IOException("Save this file first: a relative path starts from its folder.");
            location = Path.Combine(databaseFolder, location);
        }
        var file = new FileInfo(Path.GetFullPath(location));
        record?.File(file.FullName);
        if (!file.Exists) throw new IOException($"There is no file {file.FullName}.");
        if (file.Length > MaxBytes) throw new IOException($"{file.FullName} is larger than 50 MB.");
        cancel.ThrowIfCancellationRequested();
        string contents = Content(CsvImport.ReadFile(file.FullName), null);
        record?.Body(contents);
        return contents;
    }

    /// <summary>
    /// Pulls the named tables, each on its own: one that fails or is cancelled leaves the others as they are. Sources are
    /// read at once and each is merged as it arrives, except that a table waits for those it links to, so that their new
    /// rows can be linked. Cancelling keeps what was already merged. <paramref name="tables"/> is not changed.
    /// </summary>
    /// <returns>A result for every name, in the order given.</returns>
    public static async Task<List<PullResult>> RunAsync(IReadOnlyList<TableEntry> tables, IReadOnlyList<string> names,
        string? databaseFolder, IProgress<PullStatus>? progress = null, CancellationToken cancel = default)
    {
        var current = tables.ToList();
        var exchanges = names.ToDictionary(name => name, _ => new Exchange());
        var reads = names.ToDictionary(name => name, name => ReadAsync(current.Single(t => t.Name == name)));
        var results = new Dictionary<string, PullResult>();
        var pending = names.ToList();

        bool Waits(string name) => current.Single(t => t.Name == name).Model.Columns.Any(c =>
            c.Format is { IsLink: true } link && pending.Any(other => other != name &&
                string.Equals(other, link.Format, StringComparison.OrdinalIgnoreCase)));

        while (pending.Count > 0)
        {
            string? next = pending.FirstOrDefault(n => reads[n].IsCompleted && (cancel.IsCancellationRequested || !Waits(n)));
            if (next == null)
            {
                var reading = pending.Select(n => reads[n]).Where(r => !r.IsCompleted).ToList();
                if (reading.Count > 0)
                {
                    await Task.WhenAny(reading).ConfigureAwait(false);
                    continue;
                }
                next = pending[0]; // tables that link to each other
            }

            var (text, error) = await reads[next].ConfigureAwait(false);
            PullResult result;
            if (cancel.IsCancellationRequested) result = PullResult.Refused(next, "Cancelled.");
            else if (text == null) result = PullResult.Refused(next, error!);
            else
            {
                progress?.Report(new(next, "Merging and checking..."));
                try { result = Apply(current, next, text); }
                catch (Exception ex) { result = PullResult.Refused(next, "Unexpected error:\n" + ex); }
            }

            result = result with { Exchange = exchanges[next] };
            pending.Remove(next);
            results[next] = result;
            if (result.Model != null)
                current[current.FindIndex(t => t.Name == next)] = new TableEntry(next, result.Model);
            progress?.Report(new(next,
                result.Model != null ? "Pulled" : cancel.IsCancellationRequested ? "Cancelled" : "Failed", result));
        }
        return names.Select(n => results[n]).ToList();

        async Task<(string? Text, string? Error)> ReadAsync(TableEntry table)
        {
            try
            {
                string location = ResolveSource(table.Model);
                var settings = table.Model.External!;
                progress?.Report(new(table.Name, "Reading the source..."));
                // Off this thread and abandoned on cancel: opening a file on a share that is gone can block for long.
                string text = await Task.Run(() => FetchAsync(location, databaseFolder, settings, cancel, exchanges[table.Name]), cancel)
                    .WaitAsync(cancel).ConfigureAwait(false);
                progress?.Report(new(table.Name, $"Read {text.Length:N0} characters"));
                return (text, null);
            }
            catch (OperationCanceledException)
            {
                return (null, "Cancelled.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
                                           or ArgumentException or NotSupportedException)
            {
                return (null, ex.Message);
            }
            catch (Exception ex)
            {
                return (null, "Unexpected error:\n" + ex);
            }
        }
    }
    /// <summary>What a server said along with an error, as a short line of text, without any key it repeats back.</summary>
    private static string Explanation(string body, string location)
    {
        string text = Regex.Replace(body, @"<(script|style)\b.*?</\1\s*>|<[^>]*>", " ",
            RegexOptions.Singleline | RegexOptions.IgnoreCase);
        foreach (Match value in Regex.Matches(location, @"[?&][^=&#]*=([^&#]{6,})"))
            text = text.Replace(value.Groups[1].Value, ExternalSource.Hidden);
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length == 0) return string.Empty;
        return "\nThe server said: " + (text.Length > 400 ? text[..400] + "..." : text);
    }

    /// <summary>By the byte order mark, else the character set the server named, else UTF-8.</summary>
    private static string Decode(byte[] bytes, string? charset, bool ansiFallback)
    {
        Encoding? named = null;
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try { named = Encoding.GetEncoding(charset.Trim('"', ' ')); }
            catch (ArgumentException) { /* an unknown name: as if none were given */ }
        }
        if (named == null && ansiFallback) return IncomingData.Decode(bytes);
        using var reader = new StreamReader(new MemoryStream(bytes), named ?? Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Works out the table that results from merging <paramref name="text"/> into the named one, and checks the
    /// validations against it. <paramref name="tables"/> is not changed.
    /// </summary>
    public static PullResult Apply(IReadOnlyList<TableEntry> tables, string tableName, string text)
    {
        string from = string.Empty; // where the data came from, for messages
        try
        {
            var before = AiEdits.Copy(tables);
            var target = before.Single(t => t.Name == tableName).Model;
            if (target.External is not { } source) return PullResult.Refused(tableName, "It has no external source.");
            if (source.Check() is { } problem) return PullResult.Refused(tableName, problem);
            from = $"\nSource: {source.RedactedSource()} (read as {source.Format})";
            RowIds.Ensure(target); // rows are told apart by ID when the validations are compared

            var incoming = Preview(text, source);
            var merged = Merge(target, source, incoming);

            var after = AiEdits.Copy(before.Select(t => t.Name == tableName ? t with { Model = merged.Model } : t).ToList());
            RowOrders.ArrangeAll(after); // whatever order the source gives, the table's own is kept
            var failures = NewFailures(before, after);
            if (failures.Count > 0)
                return PullResult.Refused(tableName, "Validation failed, so nothing was changed:\n  " + string.Join("\n  ", failures));

            var model = after.Single(t => t.Name == tableName).Model;
            return new PullResult(tableName, model, merged.Added, merged.Changed, merged.Removed, null)
            {
                Warning = OrderWarning(target, model),
                Notes = incoming.Notes
            };
        }
        catch (Exception ex) when (ex is FormatException or SQLiteException or InvalidOperationException)
        {
            return PullResult.Refused(tableName, ex.Message + from);
        }
    }

    /// <summary>
    /// A warning if rows that were there before are now in another order and formulas go by that order, which nobody has
    /// declared: their results change, and nothing in the table would show it. New rows alone are no reason to warn.
    /// </summary>
    private static string? OrderWarning(GridModel before, GridModel after)
    {
        var functions = after.FunctionsInTableOrder();
        if (functions.Count == 0) return null;

        static IEnumerable<string> Ids(GridModel model) =>
            Enumerable.Range(0, model.RowCount).Where(r => !model.IsBlankRow(r)).Select(r => model.GetSource(r, model.IdColumn));
        var old = Ids(before).ToHashSet(StringComparer.Ordinal);
        var kept = Ids(after).Where(old.Contains).ToList();
        var still = kept.ToHashSet(StringComparer.Ordinal);
        if (Ids(before).Where(still.Contains).SequenceEqual(kept)) return null;

        return $"This pull changes the order of the rows, and formulas here use {string.Join(", ", functions)}, " +
            "which go by that order, so their results may change. To settle which order they use, choose the table's order " +
            "in the bar above the grid.";
    }

    private static string Supplied(IReadOnlyList<string> names) => "\nThe columns there are: " + string.Join(", ", names);

    public const string NoRows = "The source gave no rows.";

    /// <summary>The rows a pull would take from <paramref name="text"/>, before they are merged into any table.</summary>
    /// <exception cref="FormatException">The data or the query is wrong, or there are no rows.</exception>
    public static Feed Preview(string text, ExternalSource source, CancellationToken cancel = default)
    {
        var feed = FeedReader.Read(text, source, cancel);
        // Never an empty pull: a server having a bad day mustn't empty a table.
        return feed.Rows.Count > 0 ? feed.Converted(source.Convert) : throw new FormatException(NoRows);
    }

    /// <summary>
    /// True for a column of a new sheet that nobody has named or set up: Column1, Column2... or, in files of earlier
    /// versions, A to J.
    /// </summary>
    internal static bool IsPlaceholder(GridColumn column) =>
        !GridTomlSerializer.HasRules(column) &&
        (column.Header is [>= 'A' and <= 'J'] ||
         column.Header.StartsWith("Column", StringComparison.Ordinal) && column.Header.Length > 6 &&
         column.Header.Skip(6).All(char.IsAsciiDigit));

    private static (GridModel Model, int Added, int Changed, int Removed) Merge(
        GridModel target, ExternalSource source, Feed incoming)
    {
        var supplied = new HashSet<string>(incoming.Columns, StringComparer.OrdinalIgnoreCase);
        if (source.Fields.FirstOrDefault(f => !supplied.Contains(f)) is { } gone)
            throw new FormatException(
                $"The source no longer has the column '{gone}'. If that is intended, remove it from 'fields' in [external]." +
                Supplied(incoming.Columns));

        var oldRows = Enumerable.Range(0, target.RowCount).Where(r => !target.IsBlankRow(r)).ToList();

        var result = target.Clone();
        result.BeginUpdate();
        for (int r = result.RowCount - 1; r >= 0; r--) result.RemoveRow(r);

        // The placeholder columns of a new sheet make way on the first pull.
        if (oldRows.Count == 0 && source.Fields.Count == 0)
            for (int c = result.ColumnCount - 1; c >= 0; c--)
            {
                var column = result.Columns[c];
                if (IsPlaceholder(column) && !supplied.Contains(column.Header))
                    result.RemoveColumn(c);
            }

        foreach (string name in incoming.Columns)
        {
            int existing = result.ResolveColumn(name);
            if (existing < 0)
            {
                int at = result.IdColumn >= 0 && result.IdColumn == result.ColumnCount - 1 ? result.IdColumn : result.ColumnCount;
                result.InsertColumn(at, name);
                if (incoming.Formats.TryGetValue(name, out var format)) result.SetColumnFormat(at, format);
                continue;
            }
            var column = result.Columns[existing];
            if (column.Formula != null)
                throw new FormatException($"Column '{column.Header}' has a column formula, but the source also supplies it.");
            if (column.Format is { IsBacklinks: true } or { IsMultiLink: true })
                throw new FormatException($"Column '{column.Header}' lists linked rows and can't be imported into.");
        }

        var into = incoming.Columns.Select(result.ResolveColumn).ToArray();
        // For each column of the result, the column of the old table it came from, or -1.
        var from = result.Columns.Select(c => target.ResolveColumn(c.Header)).ToArray();

        int[] KeyColumns(IReadOnlyList<string> names, string what) => names.Select(name =>
        {
            int i = Enumerable.Range(0, incoming.Columns.Count)
                .FirstOrDefault(i => string.Equals(incoming.Columns[i], name, StringComparison.OrdinalIgnoreCase), -1);
            return i >= 0 ? i : throw new FormatException(
                $"The {what} column '{name}' is not one the source supplies." + Supplied(incoming.Columns));
        }).ToArray();

        var key = KeyColumns(source.Key, "key");
        string Join(IEnumerable<string> parts) => string.Join('\u001F', parts);

        // Links are stored as IDs, so a name that arrives for a link column is matched as if it had been typed.
        var rows = incoming.Rows.Select(row => row.Select((value, i) =>
        {
            int old = from[into[i]];
            return value.Length > 0 && old >= 0 && target.Columns[old].Format?.IsLink == true
                ? target.ResolveLinkInput(old, value)
                : value;
        }).ToArray()).ToList();

        var incomingKeys = new List<string>();
        if (key.Length > 0)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int r = 0; r < rows.Count; r++)
            {
                if (key.Any(k => rows[r][k].Length == 0))
                    throw new FormatException($"Row {r + 1} of the data has a blank key.");
                string joined = Join(key.Select(k => FormulaSyntax.LiteralDisplay(rows[r][k])));
                if (!seen.Add(joined))
                    throw new FormatException($"Two rows of the data have the key {joined.Replace('\u001F', ',')}.");
                incomingKeys.Add(joined);
            }
        }

        var dates = source.Convert.Select(c => ColumnReading.Parse(c)!.Value).Where(c => ColumnReading.IsDate(c.How))
            .ToDictionary(c => Enumerable.Range(0, incoming.Columns.Count)
                .First(i => incoming.Columns[i].Equals(c.Column, StringComparison.OrdinalIgnoreCase)), c => c.How);
        var existingKeys = new Dictionary<string, int>(StringComparer.Ordinal);
        var repeated = new HashSet<string>(StringComparer.Ordinal);
        if (key.Length > 0 && key.All(k => from[into[k]] >= 0))
            foreach (int r in oldRows)
            {
                // A date that came in before its column was converted is still the same date.
                string joined = Join(key.Select(k => target.GetCell(r, from[into[k]]) is var cell && dates.TryGetValue(k, out var how)
                    ? ColumnReading.Read(cell, how) ?? cell
                    : cell));
                if (!existingKeys.TryAdd(joined, r)) repeated.Add(joined);
            }

        string[] Carried(int oldRow) => from.Select(c => c < 0 ? string.Empty : target.GetSource(oldRow, c)).ToArray();
        string[] Blank() => Enumerable.Repeat(string.Empty, result.ColumnCount).ToArray();

        var cells = new List<string[]>();
        var fresh = new HashSet<string[]>(ReferenceEqualityComparer.Instance);
        var positions = new Dictionary<int, int>(); // old row -> its place in cells
        int added = 0, changed = 0, removed = 0;

        if (source.Mode != "purge")
            foreach (int r in oldRows)
            {
                positions[r] = cells.Count;
                cells.Add(Carried(r));
            }

        for (int i = 0; i < rows.Count; i++)
        {
            int match = -1;
            if (key.Length > 0 && existingKeys.TryGetValue(incomingKeys[i], out int found))
            {
                if (source.Mode != "add" && repeated.Contains(incomingKeys[i]))
                    throw new FormatException(
                        $"More than one row of the table has the key {incomingKeys[i].Replace('\u001F', ',')}.");
                match = found;
            }
            if (match >= 0 && source.Mode == "add") continue;

            string[] row;
            if (match < 0)
            {
                row = Blank();
                fresh.Add(row);
                cells.Add(row);
                added++;
            }
            else
            {
                if (source.Mode == "purge")
                {
                    positions[match] = cells.Count;
                    cells.Add(Carried(match));
                }
                row = cells[positions[match]];
                if (into.Select((c, k) => row[c] != rows[i][k]).Any(differs => differs)) changed++;
            }
            for (int k = 0; k < into.Length; k++) row[into[k]] = rows[i][k];
        }
        if (source.Mode == "purge") removed = oldRows.Count(r => !positions.ContainsKey(r));

        foreach (var row in cells)
        {
            int at = result.AddRow(row);
            if (fresh.Contains(row)) result.ApplyDefaults(at, number: false);
        }

        if (source.Order.Count > 0) Sort(result, source.Order);

        RowIds.Ensure(result);
        if (result.Columns[result.IdColumn].Default != null)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int r = 0; r < result.RowCount; r++)
            {
                string id = result.GetSource(r, result.IdColumn);
                if (id.Length > 0 && !ids.Add(id))
                    throw new FormatException($"The ID formula gives '{id}' for more than one row.");
            }
        }

        result.External = source with { Fields = incoming.Columns };
        result.EndUpdate();
        return (result, added, changed, removed);
    }

    /// <summary>Puts the rows in the order of the named columns: blanks, then numbers by value, then text.</summary>
    private static void Sort(GridModel model, IReadOnlyList<string> names)
    {
        var columns = names.Select(name => model.ResolveColumn(name) is var c && c >= 0
            ? c
            : throw new FormatException($"'order' names '{name}', which is not a column." +
                Supplied(model.Columns.Select(x => x.Header).ToList()))).ToArray();

        var rows = Enumerable.Range(0, model.RowCount)
            .Select(r => (
                Sources: Enumerable.Range(0, model.ColumnCount).Select(c => model.GetSource(r, c)).ToArray(),
                Values: columns.Select(c => model.GetCell(r, c)).ToArray()))
            .ToList();

        var comparer = Comparer<string[]>.Create((a, b) =>
        {
            for (int i = 0; i < a.Length; i++)
            {
                int order = Compare(a[i], b[i]);
                if (order != 0) return order;
            }
            return 0;
        });
        var sorted = rows.OrderBy(r => r.Values, comparer).ToList(); // OrderBy keeps equal rows as they were

        for (int r = model.RowCount - 1; r >= 0; r--) model.RemoveRow(r);
        foreach (var row in sorted) model.AddRow(row.Sources);
    }

    private static int Compare(string a, string b)
    {
        static int Rank(string s, out double number)
        {
            number = 0;
            if (s.Length == 0) return 0;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out number) ? 1 : 2;
        }

        int ra = Rank(a, out double x), rb = Rank(b, out double y);
        if (ra != rb) return ra.CompareTo(rb);
        // Not the user's culture: this order is saved, so it must be the same on every computer.
        return ra == 1 ? x.CompareTo(y) : NaturalText.Compare(a, b, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The validation failures there would be after the pull that there aren't now, in any table. A validation that cannot be
    /// checked at all always counts, since the data would go in unchecked.
    /// </summary>
    private static List<string> NewFailures(IReadOnlyList<TableEntry> before, IReadOnlyList<TableEntry> after)
    {
        SqlExecution.Run(before);
        SqlExecution.Run(after);

        static string RowKey(GridModel model, int row) =>
            model.IdColumn >= 0 ? model.GetSource(row, model.IdColumn) : row.ToString(CultureInfo.InvariantCulture);

        var known = new HashSet<(string, string, string)>();
        foreach (var (name, model) in before)
            foreach (var failure in model.GetValidationReport().Failures)
            {
                if (failure.Rows.Count == 0) known.Add((name, failure.Name, "table"));
                foreach (int row in failure.Rows) known.Add((name, failure.Name, "row " + RowKey(model, row)));
            }

        var found = new List<string>();
        foreach (var (name, model) in after)
            foreach (var failure in model.GetValidationReport().Failures)
            {
                if (failure.Rows.Count == 0)
                {
                    if (failure.CannotCheck || !known.Contains((name, failure.Name, "table")))
                        found.Add($"{name} - {failure.Describe()}");
                    continue;
                }
                var rows = failure.Rows.Where(r => !known.Contains((name, failure.Name, "row " + RowKey(model, r)))).ToList();
                if (rows.Count > 0) found.Add($"{name} - {(failure with { Rows = rows }).Describe()}");
            }
        return found;
    }
}
