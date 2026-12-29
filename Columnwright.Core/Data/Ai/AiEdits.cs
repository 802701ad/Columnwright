using System.Buffers;
using System.Data.SQLite;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CsToml;
using CsToml.Error;
using CsToml.Formatter;
using CsToml.Formatter.Resolver;
using CsToml.Values;

namespace Columnwright;

/// <summary>What a reply's edits would do. <see cref="Tables"/> is null when they can't be applied.</summary>
/// <param name="Tables">The edited copy of the workbook.</param>
/// <param name="Changes">One line for each change.</param>
/// <param name="Errors">Why the edits can't be applied.</param>
/// <param name="Problems">Formula errors and failing validations that the workbook would have and doesn't have now.</param>
/// <param name="Warnings">Other things worth knowing before applying.</param>
internal sealed record AiEditResult(
    IReadOnlyList<TableEntry>? Tables,
    IReadOnlyList<string> Changes,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Reads the <c>[[edit]]</c> entries an AI assistant replies with (see <see cref="WorkbookExport"/>) and applies them to a
/// copy of the workbook. The tables passed in are never changed, so the result can be shown first and then either
/// swapped in or thrown away. One bad edit rejects them all.
/// </summary>
internal static class AiEdits
{
    private const string EndMarker = "# end of edits";
    private static readonly Regex Placeholder = new(@"new:[A-Za-z0-9_\-]+", RegexOptions.CultureInvariant);

    static AiEdits()
    {
        if (!TomlValueFormatterResolver.IsRegistered<EditDocument>())
            TomlValueFormatterResolver.Register(new EditDocumentFormatter());
    }

    public static AiEditResult Run(IReadOnlyList<TableEntry> current, string reply)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(reply);

        List<IDictionary<object, object>> edits;
        try
        {
            string text = HeredocToml.ExpandHeredocs(ExtractToml(reply));
            edits = CsTomlSerializer.Deserialize<EditDocument>(Encoding.UTF8.GetBytes(text)).Edits;
        }
        catch (Exception ex) when (ex is CsTomlSerializeException or CsTomlException or FormatException)
        {
            return Rejected("The edits could not be read: " + GridTomlSerializer.FormatErrorMessage(ex));
        }
        if (edits.Count == 0)
            return Rejected("No [[edit]] entries were found.");

        var session = new Session(Copy(current));
        session.Apply(edits);
        if (session.Errors.Count > 0)
            return new AiEditResult(null, Array.Empty<string>(), session.Errors, Array.Empty<string>(), Array.Empty<string>());

        var warnings = new List<string>();
        if (!HeredocToml.SplitLines(reply).Any(l => l.Trim().Equals(EndMarker, StringComparison.OrdinalIgnoreCase)))
            warnings.Add($"The reply has no '{EndMarker}' line. Check that it wasn't cut off.");

        var before = Copy(current);
        var after = Copy(session.Tables);
        var problems = new List<string>();
        try
        {
            var existing = FindProblems(before).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
            problems.AddRange(FindProblems(after).Where(p => !existing.Contains(p.Key)).Select(p => p.Message));
        }
        catch (SQLiteException ex)
        {
            warnings.Add("The queries could not be checked: " + ex.Message);
        }

        return new AiEditResult(session.Tables, session.Changes, Array.Empty<string>(), problems, warnings);
    }

    private static AiEditResult Rejected(string error) =>
        new(null, Array.Empty<string>(), new[] { error }, Array.Empty<string>(), Array.Empty<string>());

    /// <summary>
    /// Picks the edits out of a reply that may have prose and code fences around them. Lines that are left out become
    /// blank lines, so error messages give line numbers that match what was pasted.
    /// </summary>
    internal static string ExtractToml(string reply)
    {
        var lines = HeredocToml.SplitLines(reply);
        var kept = new string[lines.Count];
        Array.Fill(kept, string.Empty);
        bool fenced = false;

        for (int i = 0; i < lines.Count; i++)
        {
            if (!lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal)) continue;
            int end = i + 1;
            while (end < lines.Count && lines[end].Trim() != "```") end++;

            bool isEdits = false;
            for (int k = i + 1; k < end; k++)
                isEdits |= lines[k].Trim() == "[[edit]]";
            if (isEdits)
            {
                fenced = true;
                for (int k = i + 1; k < end; k++) kept[k] = lines[k];
            }
            i = end;
        }

        if (!fenced)
        {
            int first = lines.FindIndex(l => l.Trim() == "[[edit]]");
            for (int k = Math.Max(first, 0); k < lines.Count; k++) kept[k] = lines[k];
        }
        return string.Join("\n", kept);
    }

    /// <summary>Copies of the tables that see each other (and the library), apart from the originals.</summary>
    internal static List<TableEntry> Copy(IReadOnlyList<TableEntry> tables)
    {
        var copies = tables.Select(t => new TableEntry(t.Name, t.Model.Clone())).ToList();
        new TableLinks().SetTables(copies.Select(t => t.Model).ToList());
        FunctionLibrary.Apply(copies);
        return copies;
    }

    /// <summary>Every formula error, value error and failing validation, with the queries answered.</summary>
    private static List<(string Key, string Message)> FindProblems(IReadOnlyList<TableEntry> tables)
    {
        SqlExecution.Run(tables);

        var problems = new List<(string, string)>();
        foreach (var (name, model) in tables)
        {
            int id = model.IdColumn;
            for (int r = 0; r < model.RowCount; r++)
                for (int c = 0; c < model.ColumnCount; c++)
                {
                    if (model.GetCellError(r, c) is not { } error) continue;
                    string column = model.Columns[c].Header;
                    string row = id < 0 ? r.ToString(CultureInfo.InvariantCulture) : model.GetSource(r, id);
                    problems.Add(($"cell|{name}|{row}|{column}|{model.GetCell(r, c)}",
                        $"{name} row {r + 1}, {column}: {model.GetCell(r, c)} {error}"));
                }

            foreach (var value in model.GetValueResults())
                if (value.Error != null)
                    problems.Add(($"value|{name}|{value.Name}|{value.Display}", $"{name}, value {value.Name}: {value.Display} {value.Error}"));

            foreach (var failure in model.GetValidationReport().Failures)
                problems.Add(($"validation|{name}|{failure.Name}|{failure.Rows.Count}|{failure.CannotCheck}",
                    $"{name}, validation {failure.Describe()}"));
        }
        return problems;
    }

    private sealed class EditException(string message) : Exception(message);

    /// <summary>Applies the edits one after another to the working copy.</summary>
    private sealed class Session(List<TableEntry> tables)
    {
        private readonly Dictionary<string, string> _ids = new(StringComparer.Ordinal); // new:name -> the row's real ID
        private readonly HashSet<GridModel> _definitionsChanged = new();
        private IDictionary<object, object> _edit = null!;
        private HashSet<string> _used = null!;

        public List<TableEntry> Tables { get; } = tables;
        public List<string> Changes { get; } = new();
        public List<string> Errors { get; } = new();

        public void Apply(IReadOnlyList<IDictionary<object, object>> edits)
        {
            // Placeholders are given their IDs first, so an edit may refer to a row that a later one adds.
            for (int i = 0; i < edits.Count; i++)
            {
                if (!Is(edits[i], "op", "add") || !edits[i].TryGetValue("id", out var id)) continue;
                string name = Convert.ToString(id, CultureInfo.InvariantCulture) ?? string.Empty;
                if (Placeholder.Match(name).Value != name)
                    Errors.Add($"Edit {i + 1} (add): leave id out, or write it as new:name. " +
                               "IDs are made by Columnwright.");
                else if (!_ids.TryAdd(name, RowIds.NewId()))
                    Errors.Add($"Edit {i + 1} (add): '{name}' is used by more than one new row.");
            }
            if (Errors.Count > 0) return;

            for (int i = 0; i < edits.Count; i++)
            {
                _edit = edits[i];
                _used = new HashSet<string>(StringComparer.Ordinal);
                string op = "?";
                try
                {
                    op = Required("op");
                    int changes = Changes.Count;
                    ApplyOne(op);
                    var unknown = _edit.Keys.Select(k => k.ToString()!).Where(k => !_used.Contains(k)).ToList();
                    if (unknown.Count > 0)
                        throw new EditException($"'{string.Join("', '", unknown)}' is not part of this operation.");
                }
                catch (EditException ex)
                {
                    Errors.Add($"Edit {i + 1} ({op}): {ex.Message}");
                }
            }
            if (Errors.Count > 0) return;

            FunctionLibrary.Apply(Tables);
            RowOrders.ArrangeAll(Tables); // rows added or changed go to their places

            // Checked at the end: a definition may use one that a later edit provides.
            foreach (var (name, model) in Tables)
            {
                if (!_definitionsChanged.Contains(model)) continue;
                var problems = model.SetFunctionDefinitions(model.FunctionDefinitions)
                    .Concat(model.SetValueDefinitions(model.ValueDefinitions))
                    .Concat(model.SetValidationDefinitions(model.ValidationDefinitions));
                Errors.AddRange(problems.Select(p => $"{name}: {p}"));
            }
        }

        private void ApplyOne(string op)
        {
            string tableName = Required("table");
            if (op == "add_table")
            {
                AddTable(tableName);
                return;
            }

            int index = Tables.FindIndex(t => string.Equals(t.Name, tableName, StringComparison.OrdinalIgnoreCase));
            if (index < 0) throw new EditException($"There is no table '{tableName}'.");
            var (name, model) = Tables[index];

            switch (op)
            {
                case "set": Set(name, model); break;
                case "add": Add(name, model); break;
                case "delete":
                {
                    int row = FindRow(name, model);
                    Changes.Add($"{name}: delete row {row + 1} ({Summary(model, row)})");
                    model.RemoveRow(row);
                    break;
                }
                case "add_column": AddColumn(name, model); break;
                case "set_column":
                {
                    int column = FindColumn(name, model, Required("column"));
                    SetColumn(name, model, column);
                    break;
                }
                case "fill_column":
                {
                    int column = FindColumn(name, model, Required("column"));
                    Fill(name, model, column, Text("value"));
                    break;
                }
                case "rename_column":
                {
                    int column = FindColumn(name, model, Required("column"));
                    string to = Required("to");
                    CheckColumnName(model, to, column);
                    Changes.Add($"{name}: rename column {model.Columns[column].Header} to {to}");
                    model.RenameColumn(column, to);
                    break;
                }
                case "drop_column":
                {
                    int column = FindColumn(name, model, Required("column"));
                    if (model.ColumnCount <= 1) throw new EditException("A table must keep at least one column.");
                    Changes.Add($"{name}: delete column {model.Columns[column].Header}");
                    model.RemoveColumn(column);
                    break;
                }
                case "rename_table":
                {
                    string to = Required("to");
                    CheckTableName(to, index);
                    Changes.Add($"Rename table {name} to {to}");
                    Tables[index] = new TableEntry(to, model);
                    foreach (var other in Tables) other.Model.RetargetLinks(name, to);
                    break;
                }
                case "delete_table":
                    Changes.Add($"Delete table {name} ({model.UsedRowCount:N0} filled rows)");
                    Tables.RemoveAt(index);
                    Relink();
                    break;
                case "set_function":
                {
                    string function = Required("name"), definition = Text("definition");
                    model.SetFunctionDefinitions(Replaced(model.FunctionDefinitions, function, definition));
                    Defined(name, model, "function", function, definition);
                    break;
                }
                case "delete_function":
                {
                    string function = Required("name");
                    model.SetFunctionDefinitions(Without(name, model.FunctionDefinitions, "function", function));
                    break;
                }
                case "set_value":
                {
                    string value = Required("name"), formula = Text("formula");
                    string? existing = model.HasValue(value) ? value : null;
                    if (model.CheckValueName(value, existing) is { } why) throw new EditException(why);
                    model.DefineValue(value, formula, existing);
                    Defined(name, model, "value", value, formula);
                    break;
                }
                case "delete_value":
                {
                    string value = Required("name");
                    model.SetValueDefinitions(Without(name, model.ValueDefinitions, "value", value));
                    break;
                }
                case "set_validation":
                {
                    string validation = Required("name"), formula = Text("formula");
                    model.SetValidationDefinitions(Replaced(model.ValidationDefinitions, validation, formula));
                    Defined(name, model, "validation", validation, formula);
                    break;
                }
                case "delete_validation":
                {
                    string validation = Required("name");
                    model.SetValidationDefinitions(Without(name, model.ValidationDefinitions, "validation", validation));
                    break;
                }
                case "set_chart": SetChart(name, model); break;
                case "delete_chart":
                {
                    string chart = Required("name");
                    if (!model.ChartDefinitions.Any(c => string.Equals(c.Key, chart, StringComparison.OrdinalIgnoreCase)))
                        throw new EditException($"Table '{name}' has no chart '{chart}'.");
                    model.RemoveChart(chart);
                    Changes.Add($"{name}: delete chart {chart}");
                    break;
                }
                case "set_order": SetOrder(name, model); break;
                case "set_external": SetExternal(name, model); break;
                case "delete_external":
                    if (model.External == null) throw new EditException($"Table '{name}' has no external source.");
                    model.External = null;
                    Changes.Add($"{name}: remove the external source (the rows stay)");
                    break;
                default:
                    throw new EditException("Unknown operation.");
            }
        }

        // ── charts ──────────────────────────────────────────────────────

        /// <summary>Makes or changes a chart; settings left out stay as they were.</summary>
        private void SetChart(string table, GridModel model)
        {
            string name = Required("name");
            var chart = model.ChartDefinitions.FirstOrDefault(c => string.Equals(c.Key, name, StringComparison.OrdinalIgnoreCase)).Value
                        ?? new ChartDefinition();

            string Or(string key, string otherwise) => _edit.ContainsKey(key) ? Text(key) : otherwise;
            IReadOnlyList<string> values = chart.Y;
            if (_edit.TryGetValue("y", out var y))
            {
                _used.Add("y");
                values = y is object[] list ? list.Select(v => Scalar(v, "y")).ToList() : new[] { Scalar(y, "y") };
                values = values.Where(v => v.Length > 0).ToList();
            }

            chart = chart with
            {
                Type = Or("type", chart.Type),
                X = Or("x", chart.X),
                Y = values,
                Split = Or("split", chart.Split),
                Total = Or("total", chart.Total),
                Stacked = _edit.ContainsKey("stacked") ? Text("stacked").Equals("true", StringComparison.OrdinalIgnoreCase) : chart.Stacked,
                Dates = Or("dates", chart.Dates),
                Where = Or("where", chart.Where),
                Order = Or("order", chart.Order)
            };
            model.DefineChart(name, chart);
            if (model.BuildChart(name, chart) is { Problem: { } problem } && model.UsedRowCount > 0)
                throw new EditException(problem);
            Changes.Add($"{table}: set chart {name} to {chart.ToToml()}");
        }

        // ── rows and columns ────────────────────────────────────────────

        private void Set(string name, GridModel model)
        {
            int row = FindRow(name, model);
            foreach (var (column, value) in Cells(name, model))
            {
                string old = model.GetSource(row, column);
                if (old == value) continue;
                Changes.Add($"{name} row {row + 1}, {model.Columns[column].Header}: {Show(old)} → {Show(value)}");
                // Only what this row records is replaced, which is what the export showed; for a mutual column, what
                // other rows record about this one is left alone.
                model.SetCell(row, column, value);
            }
        }

        private void Add(string name, GridModel model)
        {
            var cells = Cells(name, model);
            string? id = _edit.ContainsKey("id") ? _ids[Required("id")] : null;

            // Unused rows at the bottom of a sheet are filled before any are appended.
            int row = model.UsedRowCount;
            if (row == model.RowCount)
                row = model.AddRow();
            foreach (var (column, value) in cells)
                model.SetCell(row, column, value);
            if (!model.IsBlankRow(row)) model.ApplyDefaults(row);

            int idColumn = model.IdColumn;
            if (idColumn >= 0 && (id != null || string.IsNullOrWhiteSpace(model.GetSource(row, idColumn))))
                model.SetCell(row, idColumn, id ?? RowIds.NewId());
            else if (idColumn < 0 && id != null)
                throw new EditException($"Table '{name}' has no ID column, so its new rows can't be referred to.");

            // A row of blank cells would be taken for unused and filled again by the next add.
            if (model.IsBlankRow(row)) throw new EditException("A new row needs at least one value in cells.");
            Changes.Add($"{name}: add row {row + 1} ({Summary(model, row)})");
        }

        private void AddColumn(string name, GridModel model)
        {
            string column = Required("column");
            CheckColumnName(model, column, -1);
            int at = _edit.ContainsKey("after") ? FindColumn(name, model, Required("after")) + 1
                : model.IdColumn == model.ColumnCount - 1 && model.IdColumn >= 0 ? model.IdColumn // the ID stays last
                : model.ColumnCount;
            model.InsertColumn(at, column);
            Changes.Add($"{name}: add column {column}");
            if (_edit.ContainsKey("fill"))
                Fill(name, model, at, Text("fill"));
        }

        private void SetColumn(string name, GridModel model, int column)
        {
            if (column == model.IdColumn) throw new EditException("The ID column can't be changed.");
            string? formula = _edit.ContainsKey("formula") ? Text("formula") : null;
            string? start = _edit.ContainsKey("default") ? Text("default") : null;
            if (!string.IsNullOrEmpty(formula) && !string.IsNullOrEmpty(start))
                throw new EditException("A column can have a formula or a default value, not both.");
            if (!string.IsNullOrEmpty(formula) && model.CheckColumnFormula(formula) is { } problem)
                throw new EditException(problem);

            model.SetColumnRules(column, formula, start);
            string what = !string.IsNullOrEmpty(formula) ? $"follows the formula {Show(formula)}"
                : !string.IsNullOrEmpty(start) ? $"starts with {Show(start)}"
                : "has no formula or default";
            Changes.Add($"{name}: column {model.Columns[column].Header} {what}");
        }

        private void Fill(string name, GridModel model, int column, string value)
        {
            if (column == model.IdColumn) throw new EditException("The ID column can't be changed.");
            int count = 0;
            for (int r = 0; r < model.RowCount; r++)
            {
                if (model.IsBlankRow(r)) continue;
                model.SetCell(r, column, value);
                count++;
            }
            Changes.Add($"{name}: set {model.Columns[column].Header} to {Show(value)} in {count:N0} rows");
        }

        private List<(int Column, string Value)> Cells(string name, GridModel model)
        {
            _used.Add("cells");
            if (!_edit.TryGetValue("cells", out var cells) || cells is not IDictionary<object, object> map || map.Count == 0)
                throw new EditException("Give the values under [edit.cells].");

            var result = new List<(int, string)>();
            foreach (var (key, value) in map)
            {
                int column = FindColumn(name, model, key.ToString()!);
                if (column == model.IdColumn) throw new EditException("The ID column can't be changed.");
                if (model.IsBacklinks(column))
                    throw new EditException($"'{key}' lists the rows that link here. Set the link on those rows instead.");
                // A link cell holds IDs, but a name that matches exactly one row is accepted too.
                result.Add((column, model.ResolveLinkInput(column, Resolve(Scalar(value, key.ToString()!)))));
            }
            return result;
        }

        private int FindRow(string name, GridModel model)
        {
            string id = Resolve(Required("id")).Trim();
            int column = model.IdColumn;
            if (column >= 0)
                for (int r = 0; r < model.RowCount; r++)
                    if (string.Equals(model.GetSource(r, column).Trim(), id, StringComparison.OrdinalIgnoreCase))
                        return r;
            throw new EditException($"Table '{name}' has no row with the ID '{id}'.");
        }

        private static int FindColumn(string name, GridModel model, string column)
        {
            int index = model.ResolveColumn(column);
            return index >= 0 ? index
                : throw new EditException($"Table '{name}' has no column '{column}'. Add it with add_column first.");
        }

        private static void CheckColumnName(GridModel model, string name, int existing)
        {
            int other = model.ResolveColumn(name);
            if (other >= 0 && other != existing) throw new EditException($"A column named '{name}' already exists.");
            if (model.HasValue(name)) throw new EditException($"A value is already named '{name}'.");
            if (existing >= 0 && existing == model.IdColumn) throw new EditException("The ID column can't be renamed.");
        }

        // ── the order of the rows ───────────────────────────────────────

        /// <summary>Declares the order of the table. What is not given is left out of it: an order is replaced whole.</summary>
        private void SetOrder(string name, GridModel model)
        {
            IReadOnlyList<string> List(string key)
            {
                _used.Add(key);
                if (!_edit.TryGetValue(key, out var value)) return Array.Empty<string>();
                return value is object[] items ? items.Select(item => Scalar(item, key)).ToList() : new[] { Scalar(value, key) };
            }
            bool Flag(string key)
            {
                _used.Add(key);
                if (!_edit.TryGetValue(key, out var value)) return false;
                return value is bool flag ? flag : throw new EditException($"'{key}' must be true or false.");
            }

            bool entered = Flag("then_as_entered");
            var by = List("by");
            if (entered)
                by = by.Append(model.RowOrder is { Numbered: true } old ? old.By[^1] : model.NewRowNumberName())
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var order = new TableOrder
            {
                By = by, Separate = List("separate"), LastFirst = Flag("last_first"), Numbered = entered,
                First = _edit.ContainsKey("first") ? Text("first").Trim() : null
            };
            // The column of row numbers is still to be made, so it can't be checked.
            bool isNew = entered && model.ResolveColumn(by[^1]) < 0;
            var check = isNew ? order with { By = by.Take(by.Count - 1).ToList(), Numbered = false } : order;
            if ((check.By.Count > 0 || !entered) && model.CheckRowOrder(check) is { } problem) throw new EditException(problem);

            model.DeclareRowOrder(order);
            Changes.Add($"{name}: rows go by {model.RowOrder!.Describe()}");
        }

        // ── external sources ────────────────────────────────────────────

        /// <summary>Settings that are not given stay as they are; an empty one is cleared. Nothing is pulled.</summary>
        private void SetExternal(string name, GridModel model)
        {
            ExternalSource? before = model.External;
            var old = before ?? new ExternalSource();

            string Setting(string key, string current)
            {
                _used.Add(key);
                return _edit.TryGetValue(key, out var value) ? Scalar(value, key).Trim() : current;
            }

            IReadOnlyList<string> List(string key, IReadOnlyList<string> current)
            {
                _used.Add(key);
                if (!_edit.TryGetValue(key, out var value)) return current;
                if (value is object[] items) return items.Select(item => Scalar(item, key)).ToList();
                string one = Scalar(value, key);
                return one.Length == 0 ? Array.Empty<string>() : new[] { one };
            }

            string source = Setting("source", old.Source);
            // Sent back as the export showed it: the real one is kept.
            if (before != null && source == before.RedactedSource().Trim())
                source = before.Source;
            else if (_edit.ContainsKey("source") && source.Contains(ExternalSource.Hidden, StringComparison.Ordinal))
                throw new EditException($"The source has {ExternalSource.Hidden} in place of a key. Leave source out to keep " +
                    "the current one, or write YOUR_KEY where the key goes.");

            var chosen = (old with
            {
                Source = source,
                Format = Setting("format", old.Format).ToLowerInvariant(),
                Sheet = Setting("sheet", old.Sheet),
                Transform = Setting("transform", old.Transform),
                Convert = List("convert", old.Convert),
                Key = List("key", old.Key),
                Order = List("order", old.Order),
                Mode = Setting("mode", old.Mode).ToLowerInvariant()
            }).KeepingFields(before);
            if (chosen.Check() is { } error) throw new EditException(error);

            model.External = chosen;
            Describe(name, before, chosen);
        }

        /// <summary>One line for each setting that changes, in full: a source must be seen whole to be approved.</summary>
        private void Describe(string name, ExternalSource? before, ExternalSource after)
        {
            static IEnumerable<(string Key, string Value)> Settings(ExternalSource s) => new[]
            {
                ("source", s.Source), ("format", s.Format), ("sheet", s.Sheet), ("transform", s.Transform),
                ("convert", string.Join(", ", s.Convert)), ("key", string.Join(", ", s.Key)),
                ("order", string.Join(", ", s.Order)), ("mode", s.Mode)
            };

            var old = before == null ? null : Settings(before).ToDictionary(s => s.Key, s => s.Value);
            foreach (var (key, value) in Settings(after))
            {
                if (old == null ? value.Length == 0 : old[key] == value) continue;
                Changes.Add($"{name}: external {key} = '{value.Replace('\n', ' ')}'");
            }
        }

        // ── tables ──────────────────────────────────────────────────────

        private void CheckTableName(string name, int existing)
        {
            if (name.Contains('\n') || name.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase))
                throw new EditException($"'{name}' can't be used as a table name.");
            int other = Tables.FindIndex(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
            if (other >= 0 && other != existing) throw new EditException($"A table named '{name}' already exists.");
        }

        private void AddTable(string name)
        {
            CheckTableName(name, -1);
            _used.Add("columns");
            if (!_edit.TryGetValue("columns", out var value) || value is not object[] columns || columns.Length == 0)
                throw new EditException("Give the column names, such as columns = [\"Name\", \"Total\"].");

            var model = new GridModel();
            foreach (var column in columns)
            {
                string header = Scalar(column, "columns").Trim();
                if (header.Length == 0) throw new EditException("A column name can't be empty.");
                CheckColumnName(model, header, -1);
                model.AddColumn(header);
            }
            RowIds.Ensure(model);
            Tables.Add(new TableEntry(name, model));
            Relink();
            Changes.Add($"Add table {name} ({string.Join(", ", model.Columns.Select(c => c.Header))})");
        }

        private void Relink()
        {
            if (Tables.Count > 0)
                Tables[0].Model.Links.SetTables(Tables.Select(t => t.Model).ToList());
        }

        // ── functions, values and validations ─────────────────────────────────

        private void Defined(string table, GridModel model, string what, string name, string definition)
        {
            _definitionsChanged.Add(model);
            Changes.Add($"{table}: set {what} {name} to {Show(definition)}");
        }

        private static List<KeyValuePair<string, string>> Replaced(
            IReadOnlyList<KeyValuePair<string, string>> entries, string name, string definition) =>
            entries.Where(e => !string.Equals(e.Key, name, StringComparison.OrdinalIgnoreCase))
                .Append(new KeyValuePair<string, string>(name, definition))
                .ToList();

        private List<KeyValuePair<string, string>> Without(
            string table, IReadOnlyList<KeyValuePair<string, string>> entries, string what, string name)
        {
            var rest = entries.Where(e => !string.Equals(e.Key, name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (rest.Count == entries.Count) throw new EditException($"Table '{table}' has no {what} '{name}'.");
            Changes.Add($"{table}: delete {what} {name}");
            return rest;
        }

        // ── reading an edit ─────────────────────────────────────────────

        private static bool Is(IDictionary<object, object> edit, string key, string value) =>
            edit.TryGetValue(key, out var actual) && value.Equals(actual);

        /// <summary>A string that may be empty, with placeholders replaced.</summary>
        private string Text(string key)
        {
            _used.Add(key);
            return _edit.TryGetValue(key, out var value)
                ? Resolve(Scalar(value, key))
                : throw new EditException($"'{key}' is missing.");
        }

        /// <summary>A name or ID, which must be given.</summary>
        private string Required(string key)
        {
            _used.Add(key);
            if (!_edit.TryGetValue(key, out var value)) throw new EditException($"'{key}' is missing.");
            string text = Scalar(value, key);
            return text.Trim().Length > 0 ? text : throw new EditException($"'{key}' is empty.");
        }

        private string Resolve(string text) =>
            _ids.Count == 0 ? text : Placeholder.Replace(text, m => _ids.GetValueOrDefault(m.Value, m.Value));

        private static string Scalar(object? value, string key) => value switch
        {
            string s => s,
            long or double or bool => Convert.ToString(value, CultureInfo.InvariantCulture)!,
            _ => throw new EditException($"'{key}' must be a single value.")
        };

        private static string Show(string value)
        {
            string line = value.Replace('\n', ' ');
            return "'" + (line.Length > 80 ? line[..77] + "..." : line) + "'";
        }

        private static string Summary(GridModel model, int row)
        {
            var parts = Enumerable.Range(0, model.ColumnCount)
                .Where(c => c != model.IdColumn && model.GetSource(row, c).Length > 0)
                .Take(3)
                .Select(c => $"{model.Columns[c].Header} = {Show(model.GetSource(row, c))}");
            return string.Join(", ", parts);
        }
    }

    // ── reading the TOML ────────────────────────────────────────────────

    private sealed class EditDocument
    {
        public List<IDictionary<object, object>> Edits { get; } = new();
    }

    private sealed class EditDocumentFormatter : ITomlValueFormatter<EditDocument>
    {
        public EditDocument Deserialize(ref TomlDocumentNode rootNode, CsTomlSerializerOptions options)
        {
            var document = new EditDocument();
            var node = rootNode["edit"u8];
            if (!node.HasValue) return document;
            if (!node.TryGetArray(out var array))
                throw new FormatException("Write each edit under its own [[edit]] line.");

            foreach (var item in array)
            {
                if (!item.TryGetObject(out var obj) || obj is not IDictionary<object, object> dict)
                    throw new FormatException("Write each edit under its own [[edit]] line.");
                document.Edits.Add(dict);
            }
            return document;
        }

        public void Serialize<TBufferWriter>(ref Utf8TomlDocumentWriter<TBufferWriter> writer, EditDocument target, CsTomlSerializerOptions options)
            where TBufferWriter : IBufferWriter<byte> => throw new NotSupportedException();
    }
}
