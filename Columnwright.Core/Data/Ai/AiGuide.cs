using System.Text;

namespace Columnwright;

/// <summary>Parts of <see cref="AiGuide"/> that a request may have no use for.</summary>
[Flags]
internal enum AiTopics
{
    None = 0,
    Links = 1,
    Sql = 2,
    Analytic = 4,
    External = 8,
    All = Links | Sql | Analytic | External
}

/// <summary>
/// What an AI assistant needs to read a workbook and reply with edits, sent ahead of the data. Every word costs the user
/// tokens, so it holds the language and the formats and nothing about the program's screens. The function list is made from
/// <see cref="FunctionCatalog"/>; the operations must match <see cref="AiEdits"/>.
/// </summary>
internal static class AiGuide
{
    public const string Title = "COLUMNWRIGHT WORKBOOK: reference, then the data, then my request.";

    private const string Language = """
        FORMULAS
        - A cell is text; it is a formula if it starts with one = ("==x" is the literal "=x").
        - Columns of the same row are named: Qty, [Unit price] (brackets for spaces, symbols or a leading digit). No A1 references or ranges. A table's values are also used by name; a column of that name wins.
        - Literals: 12.5, "text" ("" for a quote). Operators: + - * / ^, || joins text (no &), = <> < <= > >=, AND, OR, c ? a : b. CASE WHEN c THEN a WHEN d THEN b ELSE e END, or CASE x WHEN 1 THEN a ... END, as in SQL (blank if nothing matches and no ELSE): use it rather than nested IFs, a WHEN per line if long. Comparisons give 1 or 0 (no booleans). Blank counts as 0.
        - LookupByID(id).Column reads the row with that ID in any table. For a list of linked rows, CountByID(list) counts them and SumByID(list).Column totals a column of theirs.
        {sql}
        - Errors: #PARSE! #NAME? #VALUE! #DIV/0! #NUM! #N/A #CYCLE! #SQL? (not run) #SQL! (failed).
        - Dates are Excel serial numbers; date functions, arithmetic and comparisons also take "yyyy-mm-dd[ hh:mm]" text.
        - TEXT formats: 0 # , . % "literal", sections positive;negative;zero (one block of digits, no scientific); dates yyyy yy mmmm mmm mm m dddd ddd dd d hh h ss AM/PM.
        """;

    private const string Sql = """
        - SQL("SELECT ... WHERE x = ?", value STEP n): SQLite SELECT giving one column and at most one row. Each ? takes the next value. STEP orders queries (default 1; higher reads lower ones' results). A column is numeric only if all its values are plain numbers, else CAST it. Inside the query string write " as "".
        """;

    private const string Custom = """
        CUSTOM FUNCTIONS
        "x, y => expression" or "() => 42". The body sees its parameters and functions, not columns; no recursion. A body may use analytic functions; its arguments are then expressions evaluated per row. Rows of the table Library (columns Function, Definition) are shared by all tables; a table's own [functions] override them.
        """;

    private const string Reports = """
        REPORTS
        Rows of the table Reports (columns Name, Description, SQL) are saved reports. SQL holds SQLite statements run in order, separated by ";"; a "-- title" line before a statement names its result, and a "-- chart: column" line (or bar, line, scatter; then optionally stacked, x=Col, y=Col,Col2, split=Col, names with spaces quoted) draws it: by default the first column goes along the bottom and the numeric ones are series. Every table can be read, with formulas calculated; link columns hold IDs, so join on ID to show names.
        """;

    private const string Data = """
        DATA
        Each table starts "#=== table: Name ===", then optional [columns] (per column: display format (type date; currency with format "symbol:decimals"; function with format = a one-argument custom function{linktype}), and formula or default, and declined = validations the user refused; currency cells stay plain numbers; date cells stay yyyy-mm-dd. A blank cell "" in a formula column shows that formula: leave it blank. A default is copied into new rows), [order] (what the rows go by: by = columns; separate = columns whose every value starts over; shown = "last first"; first = month a year starts with; numbered = true: the last by column numbers rows as entered), [functions], [values] (table-wide results), [charts] (name = the settings of set_chart) and [validations] (what must be true; met when nonzero) as name = "formula", then one [[rows]] per row with Column = "cell". <<EOT, lines, EOT is a multi-line string. # lines are notes: columns, errors, query results, current values.
        """;

    private const string Links = """
        LINKS
        "Name" is the reserved column that names a row. Link column types in [columns]:
        { type = "link", table = "T" } one row of T; "links" several; "mutual" several rows of its own table, the same from both ends (friends); { type = "backlinks", table = "T", column = "C" } the rows of T whose column C links here.
        - Link cells hold row IDs, comma-separated if several (new:name works). # notes give their names.
        - A mutual pair is recorded on one of its rows. A cell shows what its own row records, the note shows everyone, and set replaces only that record: to end a pair, edit the row that records it.
        - backlinks cells are empty and can't be set: set the link on the other row.
        - Formulas and SQL see IDs, not names: use LookupByID(Customer).City (one ID only); Customer = "Acme" is false; X = "" tests for no links.
        - Edits can't create link columns; if one is needed, ask me to add it (Column Settings).
        """;

    private const string External = """
        EXTERNAL TABLES
        A table's [external] says where its rows are pulled from. Edits only set it up; I pull (Data → Pull). Before writing one, ask me for a sample of the data unless you have seen it: don't guess field names. Never ask for my key.
        - source: a URL (plain GET; no headers or POST) or a file path, relative to the workbook's folder; or "=formula" using built-in and Library functions (URLENCODE for URL values).
        - format: json (default), xml, toml ([[rows]]), csv (first line names the columns) or xlsx (an Excel workbook; sheet = "name", or its first sheet).
        - transform: one SQLite SELECT that makes the rows; its column names become the table's columns. Required for json and xml; without it csv, xlsx and toml are imported as they are. JSON is @body (json_each, json_extract); XML is @body turned into JSON (attributes "@name", text "#text", any element with attributes or children is an array); CSV, XLSX and TOML are a table called data. Make dates yyyy-mm-dd text and blanks or missing-value markers NULL; don't return a column called ID.
        - convert: for dates and amounts not written as yyyy-mm-dd or 1234.50, one entry per column: ["Date: day first", "Amount: 1.234,50"]. Readings: "month first", "day first", "year first", "1,234.50", "1.234,50". If 3/4/2026 could be either, ask me.
        - mode: upsert (default, needs key), add (new keys only) or purge (replace all). key, order: lists of imported column names.
        - HIDDEN in a source stands for what may be a key: leave source out of the edit to keep it. In a new source write YOUR_KEY and tell me to replace it.
        """;

    private const string Reply = """
        REPLY
        To change the workbook, reply with one toml code block of [[edit]] entries holding only the changes, ending "# end of edits". They apply in order, all or none. Rows are identified by ID; never set an ID.
        Never escape. Write any value holding a quote, backslash or line break (formulas and SQL often do) as a heredoc: key = <<EOT, the text exactly as it is, then EOT alone on a line (use another tag if the text has an EOT line).
        ```toml
        [[edit]]
        op = "set"          # cells of one row
        table = "Invoice"
        id = "row's ID"
        [edit.cells]
        Qty = "5"
        Note = <<EOT
        Say "hi" to C:\temp
        EOT

        [[edit]]
        op = "add"          # new row; id = "new:name" only if other edits refer to it
        table = "Customers"
        id = "new:acme"
        [edit.cells]
        Name = "Acme"
        # end of edits
        ```
        Other ops (all take table):
        delete: id
        add_column: column, [after], [fill = value or formula for every row]
        fill_column: column, value
        set_column: column, [formula] or [default] (neither removes them)
        rename_column: column, to (formulas follow; text inside SQL("...") does not, so edit it)
        drop_column: column
        add_table: columns = ["A","B"]
        set_order: by = ["Year","Month"], [separate], [last_first = true], [first = "April"], [then_as_entered = true] (adds a column of row numbers; by may then be left out). Rows are put in this order. Give every table you add one, and any table without one before formulas use LAG, FIRST, RUNNING_* and the like
        rename_table: to (also fix SQL text naming it)
        delete_table
        set_function: name, definition | delete_function: name
        set_value: name, formula | delete_value: name
        set_validation: name, formula | delete_validation: name
        set_chart: name, type (column, bar, line or scatter), x = column, y = ["columns"] (none: rows are counted), [split = column], [total = sum, average or count], [stacked = true], [dates = day, month, quarter or year], [order = largest, smallest, name or table, for names along the bottom], [where = condition on the rows, written as a validation]; an existing chart's ticked filter is kept; settings left out stay | delete_chart: name
        """;

    private const string ExternalOps = """
        set_external: any of source, format, sheet, transform, convert, key, order, mode; those left out stay, "" or [] clears | delete_external
        """;

    private static readonly Lazy<string> Whole = new(() => Build(AiTopics.All));

    public static string Text => Whole.Value;

    /// <summary>
    /// The guide with only the optional parts in <paramref name="topics"/>. What is left out is named, so the assistant
    /// can ask for it instead of working as if it did not exist.
    /// </summary>
    public static string Build(AiTopics topics)
    {
        bool links = topics.HasFlag(AiTopics.Links), sql = topics.HasFlag(AiTopics.Sql);
        bool analytics = topics.HasFlag(AiTopics.Analytic), external = topics.HasFlag(AiTopics.External);

        var sb = new StringBuilder();
        sb.AppendLine(Title).AppendLine()
            .AppendLine(Language.ReplaceLineEndings("\n").Replace("{sql}\n", sql ? Sql + "\n" : string.Empty)).AppendLine();

        AppendFunctions(sb, analytics);

        sb.AppendLine().AppendLine(Custom).AppendLine();
        if (sql) sb.AppendLine(Reports).AppendLine();
        sb.AppendLine(Data.Replace("{linktype}", links ? "; or a link type, see LINKS" : string.Empty)).AppendLine();
        if (links) sb.AppendLine(Links).AppendLine();
        if (external) sb.AppendLine(External).AppendLine();
        sb.Append(Reply);
        if (external) sb.AppendLine().Append(ExternalOps);

        var omitted = new List<string>();
        if (!links) omitted.Add("links between tables");
        if (!sql) omitted.Add("SQL() and saved reports");
        if (!analytics) omitted.Add("functions across rows (totals, ranks, running sums)");
        if (!external) omitted.Add("external tables (pulling from a file or URL)");
        if (omitted.Count > 0)
            sb.AppendLine().AppendLine().Append("Left out of this reference to save space: ").AppendJoin("; ", omitted)
                .Append(". Columnwright has them: if my request needs one, ask me to include it.");

        return sb.ToString().Replace("Database: " + Environment.NewLine, string.Empty).ReplaceLineEndings("\r\n");
    }

    /// <summary>How formulas are written and the functions they can call, without SQL() or anything about edits.</summary>
    public static string FormulaReference()
    {
        var sb = new StringBuilder();
        sb.AppendLine(Language.ReplaceLineEndings("\n").Replace("{sql}\n", string.Empty)).AppendLine();
        AppendFunctions(sb, analytics: true);
        return sb.ToString();
    }

    private static void AppendFunctions(StringBuilder sb, bool analytics)
    {
        sb.AppendLine("FUNCTIONS ([] optional)");
        foreach (var category in FunctionCatalog.All.GroupBy(f => f.Category))
        {
            bool analytic = category.Any(f => f.AcceptsBy);
            if (analytic && !analytics) continue;
            if (analytic)
                sb.AppendLine($"{category.Key}: these look at other rows. All accept [BY key] to work per group. " +
                    "LAG, LEAD, FIRST, LAST, ROW_NUMBER, RUNNING_* and MOVING_* go by the order declared for the table (set_order), " +
                    "so formulas needn't repeat it; [ORDER BY key [DESC], ...] after BY is only for a different one, " +
                    "e.g. LAG(Amount,1,0 BY Region ORDER BY Price). " +
                    "A column can build on its own earlier rows only through LAG (or LEAD), in one order throughout: " +
                    "in Balance, =LAG(Balance,1,0) + Amount. n, window and order must be literal numbers. " +
                    "A [values] formula has no current row: it reaches columns only through COLUMN_* and ROW_COUNT, without BY. RANK: 1 = largest, order 1 = smallest.");
            else
                sb.Append(category.Key).Append(": ");

            // SQL is described above; BY is said once for the whole group.
            sb.AppendJoin("; ", category.Where(f => f.Name != SqlStatement.FunctionName)
                .Select(f => Compact(FunctionCatalog.FormatSignature(f.Name, f.Parameters, acceptsBy: false, activeSlot: -1).ToString())));
            sb.AppendLine();
        }
    }

    private static string Compact(string signature) => signature.Replace(", ", ",").Replace(" [", "[");
}
