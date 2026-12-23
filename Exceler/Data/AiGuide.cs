using System.Text;

namespace Exceler;

/// <summary>
/// What an AI assistant needs to read a workbook and reply with edits, sent ahead of the data. Every word costs the user
/// tokens, so it holds the language and the formats and nothing about the program's screens. The function list is made from
/// <see cref="FunctionCatalog"/>; the operations must match <see cref="AiEdits"/>.
/// </summary>
internal static class AiGuide
{
    public const string Title = "EXCELER WORKBOOK: reference, then the data, then my request.";

    private const string Language = """
        FORMULAS
        - A cell is text; it is a formula if it starts with one = ("==x" is the literal "=x").
        - Columns of the same row are named: Qty, [Unit price] (brackets for spaces, symbols or a leading digit). No A1 references or ranges. A table's values are also used by name; a column of that name wins.
        - Literals: 12.5, "text" ("" for a quote). Operators: + - * / ^, || joins text (no &), = <> < <= > >=, AND, OR, c ? a : b. Comparisons give 1 or 0 (no booleans). Blank counts as 0.
        - LookupByID(id).Column reads the row with that ID in any table. For a list of linked rows, CountByID(list) counts them and SumByID(list).Column totals a column of theirs.
        - SQL("SELECT ... WHERE x = ?", value STEP n): SQLite SELECT giving one column and at most one row. Each ? takes the next value. STEP orders queries (default 1; higher reads lower ones' results). A column is numeric only if all its values are plain numbers, else CAST it. Inside the query string write " as "".
        - Errors: #PARSE! #NAME? #VALUE! #DIV/0! #NUM! #N/A #CYCLE! #SQL? (not run) #SQL! (failed).
        - Dates are Excel serial numbers; date functions, arithmetic and comparisons also take "yyyy-mm-dd[ hh:mm]" text.
        - TEXT formats: 0 # , . % "literal", sections positive;negative;zero (one block of digits, no scientific); dates yyyy yy mmmm mmm mm m dddd ddd dd d hh h ss AM/PM.
        """;

    private const string Formats = """
        CUSTOM FUNCTIONS
        "x, y => expression" or "() => 42". The body sees its parameters and functions, not columns; no recursion. A body may use analytic functions; its arguments are then expressions evaluated per row. Rows of the table Library (columns Function, Definition) are shared by all tables; a table's own [functions] override them.

        REPORTS
        Rows of the table Reports (columns Name, Description, SQL) are saved reports. SQL holds SQLite statements run in order, separated by ";"; a "-- title" line before a statement names its result. Every table can be read, with formulas calculated; link columns hold IDs, so join on ID to show names.

        DATA
        Each table starts "#=== table: Name ===", then optional [columns] (per column: display format (type date; currency with format "symbol:decimals"; function with format = a one-argument custom function; or a link type, see LINKS), and formula or default; currency cells stay plain numbers; date cells stay yyyy-mm-dd. A blank cell "" in a formula column shows that formula: leave it blank. A default is copied into new rows), [functions], [values] (table-wide results) and [validations] (rules, met when nonzero) as name = "formula", then one [[rows]] per row with Column = "cell". <<EOT, lines, EOT is a multi-line string. # lines are notes: columns, errors, query results, current values.

        LINKS
        "Name" is the reserved column that names a row. Link column types in [columns]:
        { type = "link", table = "T" } one row of T; "links" several; "mutual" several rows of its own table, the same from both ends (friends); { type = "backlinks", table = "T", column = "C" } the rows of T whose column C links here.
        - Link cells hold row IDs, comma-separated if several (new:name works). # notes give their names.
        - A mutual pair is recorded on one of its rows. A cell shows what its own row records, the note shows everyone, and set replaces only that record: to end a pair, edit the row that records it.
        - backlinks cells are empty and can't be set: set the link on the other row.
        - Formulas and SQL see IDs, not names: use LookupByID(Customer).City (one ID only); Customer = "Acme" is false; X = "" tests for no links.
        - Edits can't create link columns; if one is needed, ask me to add it (Column Settings).

        REPLY
        To change the workbook, reply with one toml code block of [[edit]] entries holding only the changes, ending "# end of edits". They apply in order, all or none. Rows are identified by ID; never set an ID.
        ```toml
        [[edit]]
        op = "set"          # cells of one row
        table = "Invoice"
        id = "row's ID"
        [edit.cells]
        Qty = "5"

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
        rename_table: to (also fix SQL text naming it)
        delete_table
        set_function: name, definition | delete_function: name
        set_value: name, formula | delete_value: name
        set_validation: name, formula | delete_validation: name
        """;

    private static readonly Lazy<string> Guide = new(Build);

    public static string Text => Guide.Value;

    private static string Build()
    {
        var sb = new StringBuilder();
        sb.AppendLine(Title).AppendLine().AppendLine(Language).AppendLine();

        sb.AppendLine("FUNCTIONS ([] optional)");
        foreach (var category in FunctionCatalog.All.GroupBy(f => f.Category))
        {
            bool analytic = category.Any(f => f.AcceptsBy);
            if (analytic)
                sb.AppendLine($"{category.Key}: these look at other rows, in table order. All accept [BY key] to work per group. " +
                    "n, window and order must be literal numbers. A column can't depend on itself (no running recurrences). " +
                    "A [values] formula has no current row: it reaches columns only through COLUMN_* and ROW_COUNT, without BY. RANK: 1 = largest, order 1 = smallest.");
            else
                sb.Append(category.Key).Append(": ");

            // SQL is described above; BY is said once for the whole group.
            sb.AppendJoin("; ", category.Where(f => f.Name != SqlStatement.FunctionName)
                .Select(f => Compact(FunctionCatalog.FormatSignature(f.Name, f.Parameters, acceptsBy: false, activeSlot: -1).ToString())));
            sb.AppendLine();
        }

        sb.AppendLine().Append(Formats);
        return sb.ToString().Replace("Database: " + Environment.NewLine, string.Empty).ReplaceLineEndings("\r\n");
    }

    private static string Compact(string signature) => signature.Replace(", ", ",").Replace(" [", "[");
}
