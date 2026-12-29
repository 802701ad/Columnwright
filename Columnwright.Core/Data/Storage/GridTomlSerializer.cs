using System.Buffers;
using System.Globalization;
using System.Text;
using CsToml;
using CsToml.Error;
using CsToml.Formatter;
using CsToml.Formatter.Resolver;
using CsToml.Values;

namespace Columnwright;

/// <summary>
/// Converts between <see cref="GridModel"/> and its TOML text representation using CsToml.
/// </summary>
/// <remarks>
/// <para>
/// Cells are written as their source text, so a formula appears exactly as typed (<c>Net = '=Qty * [Unit price]'</c>)
/// and a literal that starts with '=' appears with the doubled escape (<c>Note = "==needs review"</c>). Reading is the
/// same in reverse: values are taken verbatim and interpreted by <see cref="GridModel"/>.
/// </para>
/// <para>
/// A table's custom functions, named values and validations live in optional <c>[functions]</c>, <c>[values]</c>
/// and <c>[validations]</c>
/// sections ahead of the rows:
/// <code>
/// [functions]
/// Margin = "price, cost =&gt; (price - cost) / price"
///
/// [validations]
/// "Stock cannot be negative" = "OnHand &gt;= 0"
/// </code>
/// The order declared for the rows is an optional <c>[order]</c> section: <c>by = ["Year", "Month"]</c>.
/// </para>
/// <para>
/// The columns are those that the rows name. A table without rows has them all in <c>[columns]</c>, the ones without
/// settings as <c>Item = {}</c>.
/// </para>
/// </remarks>
public static class GridTomlSerializer
{
    [ThreadStatic] private static IReadOnlyList<KeyValuePair<string, string>>? _borrowedFunctions;
    [ThreadStatic] private static bool _lenientDefinitions;
    [ThreadStatic] private static bool _rowsOnly;
    [ThreadStatic] private static IReadOnlyList<string>? _columnsBefore; // of the table whose text was edited, if it had rows

    static GridTomlSerializer()
    {
        if (!TomlValueFormatterResolver.IsRegistered<GridModel>())
            TomlValueFormatterResolver.Register(new GridModelTomlFormatter());
    }

    public static string Serialize(GridModel model) => Serialize(model, int.MaxValue, note: null, external: true);

    /// <summary>
    /// As <see cref="Serialize(GridModel)"/>, writing at most <paramref name="rowLimit"/> rows. Where
    /// <paramref name="note"/> gives text for a cell, it is written as a comment line above that cell.
    /// </summary>
    /// <remarks>
    /// The <c>[external]</c> section is written only with <paramref name="external"/>: a source URL may carry an API key,
    /// which must not leave with an export for an AI assistant. (<see cref="WorkbookExport"/> writes its own, with keys
    /// hidden.)
    /// </remarks>
    internal static string Serialize(GridModel model, int rowLimit, Func<int, int, string?>? note, bool external = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        int rowCount = Math.Min(model.RowCount, rowLimit);

        // Written by hand rather than through CsTomlSerializer: its writer only emits valid TOML strings,
        // which means escape sequences. HeredocToml picks escape-free forms instead (see its remarks).
        // Windows CRLF throughout, for WinForms TextBox editing.
        const string NewLine = "\r\n";
        var sb = new StringBuilder();

        // The rows name the columns. Where there are none, this section lists every column; where some are left out, it
        // would name columns that the text doesn't have.
        bool listed = model.RowCount == 0, named = listed || rowCount > 0;
        // Widths mean nothing to an AI, which is who the notes are for.
        var columns = note == null ? model.Columns : model.Columns.Select(c => c with { Width = null }).ToList();
        if (named && columns.Any(c => listed || HasSettings(c)))
        {
            sb.Append("[columns]").Append(NewLine);
            foreach (var column in columns)
            {
                if (!listed && !HasSettings(column)) continue;
                HeredocToml.AppendKey(sb, column.Header);
                sb.Append(" = ").Append(HasSettings(column) ? SerializeColumnSettings(column) : "{}").Append(NewLine);
            }
            sb.Append(NewLine);
        }

        // Ahead of the rows, which are in this order.
        if (named && model.RowOrder is { } order) sb.Append(order.ToToml(NewLine)).Append(NewLine);

        AppendSection("functions", model.FunctionDefinitions);
        AppendSection("values", model.ValueDefinitions);
        AppendSection("validations", model.ValidationDefinitions);
        if (model.ChartDefinitions.Count > 0)
        {
            sb.Append("[charts]").Append(NewLine);
            foreach (var (name, chart) in model.ChartDefinitions)
            {
                HeredocToml.AppendKey(sb, name);
                sb.Append(" = ").Append(chart.ToToml()).Append(NewLine);
            }
            sb.Append(NewLine);
        }
        if (external && model.External is { } source) sb.Append(source.ToToml(NewLine)).Append(NewLine);
        if (rowCount == 0 && sb.Length > 0) sb.Length -= NewLine.Length; // no rows: no blank line at the end

        void AppendSection(string section, IReadOnlyList<KeyValuePair<string, string>> entries)
        {
            if (entries.Count == 0) return;
            sb.Append('[').Append(section).Append(']').Append(NewLine);
            foreach (var (name, definition) in entries)
            {
                HeredocToml.AppendKeyValue(sb, name, definition, NewLine);
                sb.Append(NewLine);
            }
            sb.Append(NewLine);
        }

        for (int r = 0; r < rowCount; r++)
        {
            if (r > 0) sb.Append(NewLine);
            sb.Append("[[rows]]").Append(NewLine);

            for (int c = 0; c < model.ColumnCount; c++)
            {
                if (note?.Invoke(r, c) is { } comment)
                    sb.Append("# ").Append(comment).Append(NewLine);
                HeredocToml.AppendKeyValue(sb, model.Columns[c].Header, model.GetSource(r, c), NewLine);
                sb.Append(NewLine);
            }
        }

        if (sb.Length >= NewLine.Length)
            sb.Length -= NewLine.Length;
        return sb.ToString();
    }

    /// <summary>True if the column has anything for [columns].</summary>
    internal static bool HasSettings(GridColumn column) => HasRules(column) || column.Width != null;

    /// <summary>True if the column has settings that matter beyond how wide it is shown: a format, a formula, a default value or a refusal.</summary>
    internal static bool HasRules(GridColumn column) =>
        column.Format != null || column.Formula != null || column.Default != null || column.Declined != null;

    /// <summary>A column's settings as the inline table used in [columns] and in the database.</summary>
    internal static string SerializeColumnSettings(GridColumn column)
    {
        var sb = new StringBuilder("{ ");
        StringBuilder Key(string key) => sb.Append(sb.Length > 2 ? ", " : string.Empty).Append(key).Append(" = ");
        void Add(string key, string value) => HeredocToml.AppendQuoted(Key(key), value);

        if (column.Format is { } format)
        {
            Add("type", format.Type);
            if (format.IsBacklinks)
            {
                Add("table", format.BacklinkParts.Table);
                Add("column", format.BacklinkParts.Column);
            }
            else
                Add(format.IsLink ? "table" : "format", format.Format);
        }
        // The leading '=' of a column formula goes without saying, as in [values].
        if (column.Formula is { } formula) Add("formula", formula[1..]);
        if (column.Default is { } value) Add("default", value);
        if (column.Declined is { } declined) Add("declined", declined);
        if (column.Width is { } width) Key("width").Append(width.ToString(CultureInfo.InvariantCulture));
        return sb.Append(" }").ToString();
    }

    /// <summary>Reads the text of <see cref="SerializeColumnSettings"/>; null if it can't be read.</summary>
    internal static GridColumn? ParseColumnSettings(string text)
    {
        try
        {
            // Lenient: a formula that no longer parses must not be lost just because a file is being opened.
            var model = Deserialize("[columns]\nc = " + text + "\n[[rows]]\nc = \"\"", null, null, strictDefinitions: false);
            return model.ColumnCount == 1 ? model.Columns[0] : null;
        }
        catch (Exception ex) when (ex is CsTomlSerializeException or CsTomlException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The <c>[[rows]]</c> of a data file, ignoring any other section it has.</summary>
    internal static GridModel ReadRowsOnly(string tomlText)
    {
        _rowsOnly = true;
        try
        {
            return Deserialize(tomlText, null, null, strictDefinitions: false);
        }
        finally
        {
            _rowsOnly = false;
        }
    }

    /// <summary>Reads the text of <see cref="ExternalSource.ToToml"/>; null if it can't be read.</summary>
    internal static ExternalSource? ParseExternal(string text)
    {
        try
        {
            return Deserialize(text, null, null, strictDefinitions: false).External;
        }
        catch (Exception ex) when (ex is CsTomlSerializeException or CsTomlException or FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads the text of <see cref="TableOrder.ToToml"/> for a table; null if it can't be read, or names columns that the
    /// table doesn't have.
    /// </summary>
    internal static TableOrder? ParseOrder(string text, GridModel model)
    {
        try
        {
            var row = new StringBuilder("\n[[rows]]\n");
            foreach (var column in model.Columns)
            {
                HeredocToml.AppendKeyValue(row, column.Header, string.Empty, "\n");
                row.Append('\n');
            }
            return Deserialize(text + row, null, null, strictDefinitions: false).RowOrder is { } order &&
                   model.CheckRowOrder(order) == null ? order : null;
        }
        catch (Exception ex) when (ex is CsTomlSerializeException or CsTomlException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Reads the text of <see cref="ChartDefinition.ToToml"/>; null if it can't be read.</summary>
    internal static ChartDefinition? ParseChart(string text)
    {
        try
        {
            var model = Deserialize("[charts]\nc = " + text, null, null, strictDefinitions: false);
            return model.ChartDefinitions.Count == 1 ? model.ChartDefinitions[0].Value : null;
        }
        catch (Exception ex) when (ex is CsTomlSerializeException or CsTomlException or FormatException)
        {
            return null;
        }
    }

    /// <summary>One row as <c>column = value</c> lines, as inside a <c>[[rows]]</c> block of the Text view.</summary>
    internal static string SerializeRow(IReadOnlyList<string> headers, IReadOnlyList<string> values)
    {
        var sb = new StringBuilder();
        for (int c = 0; c < headers.Count; c++)
        {
            if (c > 0) sb.Append("\r\n");
            HeredocToml.AppendKeyValue(sb, headers[c], values[c], "\r\n");
        }
        return sb.ToString();
    }

    /// <summary>
    /// Reads the text of <see cref="SerializeRow"/> back. The result has one entry per column of
    /// <paramref name="model"/>, null where the text does not mention the column.
    /// </summary>
    /// <exception cref="FormatException">The text is not valid, or names a column the table does not have.</exception>
    internal static string?[] DeserializeRow(string text, GridModel model)
    {
        GridModel parsed;
        try
        {
            parsed = Deserialize("[[rows]]\n" + text);
        }
        catch (Exception ex) when (ex is CsTomlSerializeException or CsTomlException or FormatException)
        {
            throw new FormatException(ShiftLineNumbers(FormatErrorMessage(ex), -1), ex);
        }

        if (parsed.RowCount != 1 || parsed.External != null || parsed.RowOrder != null || parsed.FunctionDefinitions.Count > 0 ||
            parsed.ValueDefinitions.Count > 0 || parsed.ValidationDefinitions.Count > 0 || parsed.ChartDefinitions.Count > 0 ||
            parsed.Columns.Any(HasSettings))
            throw new FormatException("Enter the cells of one row only, as lines of the form: column = \"value\"");

        var values = new string?[model.ColumnCount];
        for (int c = 0; c < parsed.ColumnCount; c++)
        {
            string name = parsed.Columns[c].Header;
            int column = model.ResolveColumn(name);
            if (column < 0) throw new FormatException($"This table has no column named '{name}'.");
            if (values[column] != null) throw new FormatException($"The column '{model.Columns[column].Header}' appears twice.");
            values[column] = parsed.GetSource(0, c);
        }
        return values;
    }

    private static string ShiftLineNumbers(string message, int offset) =>
        System.Text.RegularExpressions.Regex.Replace(message, @"(?m)^Line (\d+):",
            m => $"Line {Math.Max(1, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + offset)}:");

    public static GridModel Deserialize(string tomlText, GridModel? previousModel = null) =>
        Deserialize(tomlText, previousModel, sharedFunctions: null, strictDefinitions: true);

    internal static GridModel Deserialize(
        string tomlText,
        GridModel? previousModel,
        IReadOnlyList<KeyValuePair<string, string>>? sharedFunctions,
        bool strictDefinitions)
    {
        ArgumentNullException.ThrowIfNull(tomlText);
        // Heredoc values (key = <<TAG ... TAG) aren't TOML; rewrite them into plain TOML strings first.
        // Line numbers are preserved, so CsToml's error messages still match the editor.
        byte[] utf8 = Encoding.UTF8.GetBytes(HeredocToml.ExpandHeredocs(tomlText));
        // The new model borrows the same library functions before its own are checked, so a table's function may call
        // a library one. The formatter is created by CsToml, so they are handed to it through a field.
        GridModel model;
        _borrowedFunctions = sharedFunctions ?? previousModel?.SharedFunctionDefinitions;
        _lenientDefinitions = !strictDefinitions;
        _columnsBefore = previousModel is { RowCount: > 0 } ? previousModel.Columns.Select(c => c.Header).ToList() : null;
        try
        {
            model = CsTomlSerializer.Deserialize<GridModel>(utf8);
        }
        finally
        {
            _borrowedFunctions = null;
            _lenientDefinitions = false;
            _columnsBefore = null;
        }

        if (previousModel != null) model.KeepFittedWidths(previousModel);
        return model;
    }

    public static string FormatErrorMessage(Exception ex)
    {
        if (ex is CsTomlSerializeException { ParseExceptions.Count: > 0 } parseEx)
        {
            var lines = parseEx.ParseExceptions
                .Take(5)
                .Select(e => $"Line {e.LineNumber}: {e.InnerException?.Message ?? e.Message}");
            string extra = parseEx.ParseExceptions.Count > 5
                ? $"\n...and {parseEx.ParseExceptions.Count - 5} more error(s)."
                : string.Empty;
            return string.Join("\n", lines) + extra;
        }
        return ex.Message;
    }

    private sealed class GridModelTomlFormatter : ITomlValueFormatter<GridModel>
    {
        public GridModel Deserialize(ref TomlDocumentNode rootNode, CsTomlSerializerOptions options)
        {
            var colList = new List<string>();
            var colSet = new HashSet<string>(StringComparer.Ordinal);
            var rowMaps = new List<Dictionary<string, string>>();
            bool rowsOnly = _rowsOnly;
            var functionDefinitions = rowsOnly ? new() : ReadSection(rootNode, "functions", "function", "x => x * 2");
            var validations = rowsOnly ? new() : ReadSection(rootNode, "validations", "validation", "Qty >= 0");
            var namedValues = rowsOnly ? new() : ReadSection(rootNode, "values", "value", "COLUMN_SUM(Amount)");

            // First pass over records: collect all implicit columns and cell values.
            var rowsNode = rootNode["rows"u8];
            if (rowsNode.HasValue)
            {
                if (!rowsNode.TryGetArray(out var rowArray))
                    throw new FormatException("'rows' must be a TOML array of tables ([[rows]]).");

                ReadRows(rowArray, colList, colSet, rowMaps);
            }
            else if (rootNode.TryGetObject(out var rootObj) && rootObj is IDictionary<object, object> rootDict)
            {
                // Fallback: if the user wrote a single [[TableName]] array of tables instead of [[rows]].
                object[]? candidateRows = null;
                int arrayCount = 0;
                foreach (var kv in rootDict)
                {
                    if (kv.Value is object[] arr && arr.All(item => item is IDictionary<object, object>))
                    {
                        candidateRows = arr;
                        arrayCount++;
                    }
                }

                if (arrayCount == 1 && candidateRows != null)
                    ReadObjectRows(candidateRows, colList, colSet, rowMaps);
            }

            // Where there are no rows, or a column is given as {}, [columns] is the list of the columns, in their order.
            var columnSettings = rowsOnly ? new() : ReadColumnSettings(rootNode);
            bool anyBare = columnSettings.Any(c => !HasSettings(c));
            if (columnSettings.Count > 0 && (anyBare || rowMaps.Count == 0))
            {
                // The text of a table with rows names only the columns with settings here. Without its rows, the others
                // would be lost.
                if (!anyBare && !_lenientDefinitions && _columnsBefore?.Except(columnSettings.Select(c => c.Header)).ToList() is { Count: > 0 } lost)
                {
                    var example = new StringBuilder();
                    HeredocToml.AppendKey(example, lost[0]);
                    throw new FormatException($"A table without rows needs all its columns in [columns], such as: {example} = {{}}\n" +
                                              $"Not there: {string.Join(", ", lost)}");
                }
                colList = columnSettings.Select(c => c.Header).Union(colList).ToList();
            }

            // Second pass: build columns and populate rows aligned to all discovered columns.
            var model = new GridModel();
            model.BeginUpdate();
            foreach (var col in colList)
                model.AddColumn(col);

            if (!rowsOnly) model.External = ReadExternal(rootNode);
            var order = rowsOnly ? null : ReadOrder(rootNode);

            foreach (var (name, format, formula, start, declined, width) in columnSettings)
            {
                int column = colList.IndexOf(name);
                if (column >= 0)
                {
                    model.SetColumnFormat(column, format);
                    model.SetColumnWidth(column, width);
                    bool isId = RowIds.IsIdColumn(name) &&
                                (formula != null || (start != null && !FormulaSyntax.IsFormula(start)));
                    if (isId && !_lenientDefinitions)
                        throw new FormatException("The ID column can start with a formula, but can't follow one or start with fixed text.");
                    if (!isId) model.SetColumnRules(column, formula, start);
                    if (declined != null) model.SetDeclinedValidations(column, declined);
                    if (formula != null && !_lenientDefinitions && model.CheckColumnFormula(formula) is { } problem)
                        throw new FormatException($"The formula of column '{name}': {problem}");
                }
                else if (!_lenientDefinitions)
                    throw new FormatException($"[columns] names '{name}', but no row has a column called that.");
            }

            // Functions go in before the rows so the first evaluation of each row already knows them. Here the
            // user is editing the text, so a bad definition is reported (like any other TOML error) rather than kept.
            if (_borrowedFunctions != null)
                model.SetSharedFunctionDefinitions(_borrowedFunctions);
            var problems = model.SetFunctionDefinitions(functionDefinitions);
            problems = problems.Concat(model.SetValueDefinitions(namedValues)).Concat(model.SetValidationDefinitions(validations)).ToList();
            if (!rowsOnly)
                problems = problems.Concat(model.SetChartDefinitions(ReadCharts(rootNode))).ToList();
            if (!_lenientDefinitions && problems.Count > 0)
                throw new FormatException(string.Join("\n", problems));

            foreach (var rowMap in rowMaps)
            {
                var values = new string[colList.Count];
                for (int c = 0; c < colList.Count; c++)
                    values[c] = rowMap.TryGetValue(colList[c], out var value) ? value : string.Empty;
                model.AddRow(values);
            }

            // The rows are left as written; whoever takes the model puts them in order (GridModel.ArrangeRows).
            if (order != null && (model.ColumnCount > 0 || !_lenientDefinitions))
            {
                if (model.CheckRowOrder(order) is not { } wrong) model.SetRowOrder(order);
                else if (!_lenientDefinitions) throw new FormatException("[order]: " + wrong);
            }
            model.EndUpdate();
            return model;
        }

        // Plain-TOML path (escaped strings). GridTomlSerializer.Serialize does not use this; it writes
        // heredocs via HeredocToml. Kept so CsTomlSerializer.Serialize(GridModel) still works if called directly;
        // it writes the rows only, so custom functions are not part of it.
        public void Serialize<TBufferWriter>(ref Utf8TomlDocumentWriter<TBufferWriter> writer, GridModel target, CsTomlSerializerOptions options)
            where TBufferWriter : IBufferWriter<byte>
        {
            writer.BeginScope();

            for (int r = 0; r < target.RowCount; r++)
            {
                if (r > 0) writer.WriteNewLine();
                writer.BeginArrayOfTablesHeader();
                writer.WriteBareKey("rows"u8, skipValidation: true);
                writer.EndArrayOfTablesHeader();
                writer.WriteNewLine();

                for (int c = 0; c < target.ColumnCount; c++)
                {
                    writer.WriteKey(Encoding.UTF8.GetBytes(target.Columns[c].Header));
                    writer.WriteEqual();
                    writer.WriteString(target.GetSource(r, c));
                    writer.EndKeyValue(c == target.ColumnCount - 1 && r == target.RowCount - 1);
                }
            }

            writer.EndScope();
        }

        /// <summary>Reads an optional table such as [functions]: each key is a name, each value its formula text.</summary>
        private static List<KeyValuePair<string, string>> ReadSection(
            TomlDocumentNode rootNode, string section, string what, string example)
        {
            var entries = new List<KeyValuePair<string, string>>();

            var sectionNode = rootNode[Encoding.UTF8.GetBytes(section)];
            if (!sectionNode.HasValue) return entries;

            FormatException NotAString(string name) =>
                new($"The {what} '{name}' must be a string such as: {name} = \"{example}\"");

            if (sectionNode.HasNodeOnly)
            {
                // A [section] header: its entries are child nodes.
                foreach (var entry in sectionNode)
                {
                    string name = entry.Key.TryGetString(out string key) ? key : string.Empty;
                    if (!entry.Value.TryGetString(out string definition))
                        throw NotAString(name);
                    entries.Add(new KeyValuePair<string, string>(name, definition));
                }
            }
            else if (sectionNode.TryGetObject(out var obj) && obj is IDictionary<object, object> dict)
            {
                // An inline table:  functions = { Twice = "x => x * 2" }
                foreach (var kv in dict)
                {
                    string name = Convert.ToString(kv.Key, CultureInfo.InvariantCulture) ?? string.Empty;
                    if (kv.Value is not string definition)
                        throw NotAString(name);
                    entries.Add(new KeyValuePair<string, string>(name, definition));
                }
            }
            else
            {
                throw new FormatException($"'{section}' must be a TOML table ([{section}]).");
            }

            return entries;
        }

        /// <summary>Reads the optional [charts] section: each key is a chart, each value an inline table.</summary>
        private static List<KeyValuePair<string, ChartDefinition>> ReadCharts(TomlDocumentNode rootNode)
        {
            var charts = new List<KeyValuePair<string, ChartDefinition>>();
            var sectionNode = rootNode["charts"u8];
            if (!sectionNode.HasValue) return charts;
            if (!sectionNode.HasNodeOnly)
                throw new FormatException("'charts' must be a TOML table ([charts]).");

            string[] known = { "type", "x", "y", "split", "total", "stacked", "dates", "where", "only", "order" };
            foreach (var entry in sectionNode)
            {
                string name = entry.Key.TryGetString(out string k) ? k : string.Empty;
                var settings = entry.Value;

                var keys = new List<string>();
                if (settings.HasNodeOnly)
                    foreach (var setting in settings)
                        keys.Add(setting.Key.TryGetString(out string key) ? key : string.Empty);
                else if (settings.TryGetObject(out var obj) && obj is IDictionary<object, object> dict)
                    keys.AddRange(dict.Keys.Select(key => Convert.ToString(key, CultureInfo.InvariantCulture) ?? string.Empty));
                if (!_lenientDefinitions && keys.Except(known).FirstOrDefault() is { } unknown)
                    throw new FormatException($"Chart '{name}' has no setting called '{unknown}'. It takes {string.Join(", ", known)}.");

                string Text(string key, string otherwise) =>
                    settings[Encoding.UTF8.GetBytes(key)] is var n && n.HasValue
                        ? n.TryGetString(out string value) ? value : throw new FormatException($"Chart '{name}': {key} must be a string.")
                        : otherwise;

                IReadOnlyList<string> values = Array.Empty<string>();
                if (settings["y"u8] is var y && y.HasValue)
                    values = y.TryGetArray(out var array)
                        ? array.Select(v => v.TryGetString(out string s)
                            ? s
                            : throw new FormatException($"Chart '{name}': y must be a list of column names.")).ToList()
                        : new[] { Text("y", string.Empty) };

                var stackedNode = settings["stacked"u8];
                bool stacked = false;
                if (stackedNode.HasValue && !stackedNode.TryGetBool(out stacked) && !_lenientDefinitions)
                    throw new FormatException($"Chart '{name}': stacked must be true or false.");

                var only = new List<ChartFilter>();
                if (settings["only"u8] is var kept && kept.HasValue)
                {
                    FormatException Wrong() => new($"Chart '{name}': only must be lists of a column and the values kept, such as [[\"Region\", \"East\"]].");
                    if (!kept.TryGetArray(out var filters)) throw Wrong();
                    foreach (var filter in filters)
                    {
                        if (!filter.TryGetArray(out var items) || items.Count == 0) throw Wrong();
                        var texts = items.Select(v => v.TryGetString(out string s) ? s : throw Wrong()).ToList();
                        only.Add(new ChartFilter(texts[0], texts.Skip(1).ToList()));
                    }
                }

                charts.Add(new(name, new ChartDefinition
                {
                    Only = only,
                    Order = Text("order", string.Empty).ToLowerInvariant(),
                    Type = Text("type", "column").ToLowerInvariant(),
                    X = Text("x", string.Empty),
                    Y = values,
                    Split = Text("split", string.Empty),
                    Total = Text("total", "sum").ToLowerInvariant(),
                    Stacked = stacked,
                    Dates = Text("dates", string.Empty).ToLowerInvariant(),
                    Where = Text("where", string.Empty)
                }));
            }
            return charts;
        }

        /// <summary>Reads the optional [order] section.</summary>
        private static TableOrder? ReadOrder(TomlDocumentNode rootNode)
        {
            var node = rootNode["order"u8];
            if (!node.HasValue) return null;
            if (!node.HasNodeOnly)
                throw new FormatException("'order' must be a TOML table ([order]) such as: by = [\"Year\", \"Month\"]");

            string[] known = { "by", "separate", "shown", "first", "numbered" };
            foreach (var entry in node)
            {
                string name = entry.Key.TryGetString(out string k) ? k : string.Empty;
                if (!known.Contains(name) && !_lenientDefinitions)
                    throw new FormatException($"[order] has no setting called '{name}'. It takes {string.Join(", ", known)}.");
            }

            string? Text(string key) =>
                node[Encoding.UTF8.GetBytes(key)] is var n && n.HasValue
                    ? n.TryGetString(out string value) ? value : throw new FormatException($"[order] {key} must be a string.")
                    : null;

            // A list, or one column on its own.
            IReadOnlyList<string> List(string key)
            {
                var n = node[Encoding.UTF8.GetBytes(key)];
                if (!n.HasValue) return Array.Empty<string>();
                if (n.TryGetArray(out var array))
                    return array.Select(v => v.TryGetString(out string s)
                        ? s
                        : throw new FormatException($"[order] {key} must be a list of column names.")).ToList();
                return new[] { Text(key)! };
            }

            string? shown = Text("shown")?.Trim().ToLowerInvariant();
            if (shown is not (null or "first first" or "last first") && !_lenientDefinitions)
                throw new FormatException("[order] shown must be \"last first\" (the newest at the top) or be left out.");

            var numbered = node["numbered"u8];
            bool isNumbered = false;
            if (numbered.HasValue && !numbered.TryGetBool(out isNumbered) && !_lenientDefinitions)
                throw new FormatException("[order] numbered must be true or false.");

            return new TableOrder
            {
                By = List("by"),
                Separate = List("separate"),
                LastFirst = shown == "last first",
                First = Text("first"),
                Numbered = isNumbered
            };
        }

        /// <summary>Reads the optional [external] section.</summary>
        private static ExternalSource? ReadExternal(TomlDocumentNode rootNode)
        {
            var node = rootNode["external"u8];
            if (!node.HasValue) return null;
            if (!node.HasNodeOnly) throw new FormatException("'external' must be a TOML table ([external]).");

            string[] known = { "source", "format", "sheet", "transform", "convert", "key", "order", "mode", "fields" };
            foreach (var entry in node)
            {
                string name = entry.Key.TryGetString(out string k) ? k : string.Empty;
                if (!known.Contains(name) && !_lenientDefinitions)
                    throw new FormatException($"[external] has no setting called '{name}'.");
            }

            string Text(string key, string otherwise) =>
                node[Encoding.UTF8.GetBytes(key)] is var n && n.HasValue
                    ? n.TryGetString(out string value) ? value : throw new FormatException($"[external] {key} must be a string.")
                    : otherwise;

            // A list, or one string on its own.
            IReadOnlyList<string> List(string key)
            {
                var n = node[Encoding.UTF8.GetBytes(key)];
                if (!n.HasValue) return Array.Empty<string>();
                if (n.TryGetArray(out var array))
                    return array.Select(v => v.TryGetString(out string s)
                        ? s
                        : throw new FormatException($"[external] {key} must be a list of strings.")).ToList();
                return new[] { Text(key, string.Empty) };
            }

            var source = new ExternalSource
            {
                Source = Text("source", string.Empty),
                Format = Text("format", "json").ToLowerInvariant(),
                Sheet = Text("sheet", string.Empty),
                Transform = Text("transform", string.Empty),
                Convert = List("convert"),
                Key = List("key"),
                Order = List("order"),
                Mode = Text("mode", "upsert").ToLowerInvariant(),
                Fields = List("fields")
            };
            if (!_lenientDefinitions && source.Check() is { } problem)
                throw new FormatException("[external]: " + problem);
            return source;
        }

        /// <summary>Reads the optional [columns] section: each key is a column, each value
        /// { type = ..., format = ..., formula = ..., default = ..., declined = ..., width = ... }, or {} for a column with none of them.</summary>
        private static List<GridColumn> ReadColumnSettings(TomlDocumentNode rootNode)
        {
            var columns = new List<GridColumn>();
            var sectionNode = rootNode["columns"u8];
            if (!sectionNode.HasValue) return columns;
            if (!sectionNode.TryGetObject(out var obj) && !sectionNode.HasNodeOnly)
                throw new FormatException("'columns' must be a TOML table ([columns]).");

            void Add(string name, string? type, string? format, string? formula, string? start, string? declined, bool hasWidth, long width)
            {
                if (hasWidth && width is < 1 or > GridColumn.MaxWidth && !_lenientDefinitions)
                    throw new FormatException($"The width of column '{name}' must be a whole number of characters from 1 to {GridColumn.MaxWidth}, such as: {name} = {{ width = 24 }}");
                if (type == null && formula == null && start == null && declined == null && !hasWidth)
                    throw new FormatException(
                        $"The column '{name}' in [columns] needs a type, formula, default or width, such as: {name} = {{ formula = \"Qty * 2\" }}");
                if (formula != null && start != null)
                    throw new FormatException($"The column '{name}' can have a formula or a default value, not both.");
                columns.Add(new GridColumn(name, type == null ? null : new ColumnFormat(type, format ?? string.Empty), formula, start, declined,
                    hasWidth && width is >= 1 and <= GridColumn.MaxWidth ? (int)width : null));
            }

            if (sectionNode.HasNodeOnly)
            {
                foreach (var entry in sectionNode)
                {
                    string name = entry.Key.TryGetString(out string key) ? key : string.Empty;
                    var settings = entry.Value;
                    if (!settings.HasValue) // {}
                    {
                        columns.Add(new GridColumn(name));
                        continue;
                    }
                    string? of = settings["column"u8].TryGetString(out string column) ? column : null;
                    Add(name,
                        settings["type"u8].TryGetString(out string type) ? type : null,
                        settings["format"u8].TryGetString(out string format) ? format
                            : settings["table"u8].TryGetString(out string table) ? (of == null ? table : table + "\n" + of) : null,
                        settings["formula"u8].TryGetString(out string formula) ? formula : null,
                        settings["default"u8].TryGetString(out string start) ? start : null,
                        settings["declined"u8].TryGetString(out string declined) ? declined : null,
                        settings["width"u8].HasValue, settings["width"u8].TryGetDouble(out double width) && width == Math.Floor(width) ? (long)width : 0); // TryGetInt64 takes 2.5
                }
            }
            else if (obj is IDictionary<object, object> dict)
            {
                // An inline table:  columns = { Due = { type = "date" } }
                foreach (var kv in dict)
                {
                    var settings = kv.Value as IDictionary<object, object>;
                    if (settings is { Count: 0 })
                    {
                        columns.Add(new GridColumn(Convert.ToString(kv.Key, CultureInfo.InvariantCulture) ?? string.Empty));
                        continue;
                    }
                    string? Setting(string key) =>
                        settings != null && settings.TryGetValue(key, out var value) ? value as string : null;
                    Add(Convert.ToString(kv.Key, CultureInfo.InvariantCulture) ?? string.Empty,
                        Setting("type"),
                        Setting("format") ?? (Setting("column") is { } of ? Setting("table") + "\n" + of : Setting("table")),
                        Setting("formula"), Setting("default"), Setting("declined"),
                        settings?.ContainsKey("width") == true, settings?.TryGetValue("width", out var width) == true && width is long chars ? chars : 0);
                }
            }
            return columns;
        }

        private static void ReadRows(
            IReadOnlyList<TomlValue> rowArray,
            List<string> colList,
            HashSet<string> colSet,
            List<Dictionary<string, string>> rowMaps)
        {
            foreach (var rowVal in rowArray)
            {
                if (!rowVal.TryGetObject(out var obj) || obj is not IDictionary<object, object> dict)
                    throw new FormatException("Each entry in [[rows]] must be a TOML table.");

                rowMaps.Add(ReadRowDictionary(dict, colList, colSet));
            }
        }

        private static void ReadObjectRows(
            object[] rows,
            List<string> colList,
            HashSet<string> colSet,
            List<Dictionary<string, string>> rowMaps)
        {
            foreach (var item in rows)
            {
                if (item is not IDictionary<object, object> dict)
                    throw new FormatException("Each row entry must be a TOML table.");

                rowMaps.Add(ReadRowDictionary(dict, colList, colSet));
            }
        }

        private static Dictionary<string, string> ReadRowDictionary(
            IDictionary<object, object> dict,
            List<string> colList,
            HashSet<string> colSet)
        {
            var rowMap = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in dict)
            {
                string key = Convert.ToString(kv.Key, CultureInfo.InvariantCulture) ?? string.Empty;
                if (colSet.Add(key))
                    colList.Add(key);
                rowMap[key] = FormatTomlValue(kv.Value);
            }
            return rowMap;
        }

        private static string FormatTomlValue(object? value) => value switch
        {
            null => string.Empty,
            string s => s,
            object[] arr => string.Join(", ", arr.Select(FormatTomlValue)),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
        };
    }
}