using System.Globalization;

namespace Columnwright;

/// <summary>Tests for column formats: what is shown, what typed dates become, and that both file kinds keep them.</summary>
internal static class ColumnTests
{
    private static Action<string, object?, object?> Check = null!;

    private static readonly CultureInfo Us = new("en-US", useUserOverride: false);
    private static readonly CultureInfo Gb = new("en-GB", useUserOverride: false);

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Display();
        Entry();
        ModelBehaviour();
        DateMath();
        TomlRoundTrip();
        TomlWithoutRows();
        SqliteRoundTrip();
        ColumnFormulas();
        Defaults();
        ColumnRuleFiles();
        MoneyAndFunctions();
    }

    private static void Display()
    {
        var shortDate = ColumnFormat.Date();
        Check("format: short, US", shortDate.Show("2026-03-04", Us), "3/4/2026");
        Check("format: short, GB", shortDate.Show("2026-03-04", Gb), "04/03/2026");
        Check("format: long", ColumnFormat.Date(ColumnFormat.LongDate).Show("2026-03-04", Us),
            new DateTime(2026, 3, 4).ToString("D", Us));
        Check("format: iso", ColumnFormat.Date(ColumnFormat.IsoDate).Show("2026-3-4", Us), "2026-03-04");
        Check("format: custom", ColumnFormat.Date("dd mmm yyyy").Show("2026-03-04", Us), "04 Mar 2026");
        Check("format: before 1900", shortDate.Show("1890-05-06", Us), "5/6/1890");
        Check("format: not a date is unchanged", shortDate.Show("next week", Us), "next week");
        Check("format: local text is unchanged", shortDate.Show("3/4/2026", Gb), "3/4/2026");
        Check("format: unknown type changes nothing", new ColumnFormat("money", "x").Show("2026-03-04", Us), "2026-03-04");
    }

    private static void Entry()
    {
        var date = ColumnFormat.Date();
        Check("entry: US", date.ToStored("3/4/2026", Us), "2026-03-04");
        Check("entry: GB", date.ToStored("3/4/2026", Gb), "2026-04-03");
        Check("entry: two-digit year", date.ToStored("3/4/26", Us), "2026-03-04");
        Check("entry: month name", date.ToStored("4 Mar 2026", Us), "2026-03-04");
        Check("entry: long form", date.ToStored(new DateTime(2026, 3, 4).ToString("D", Us), Us), "2026-03-04");
        Check("entry: loose ISO", date.ToStored("2026-3-4", Us), "2026-03-04");
        Check("entry: with a time", date.ToStored("3/4/2026 2:30 PM", Us), "2026-03-04 14:30");
        Check("entry: no year is kept", date.ToStored("3/4", Us), "3/4");
        Check("entry: a number is kept", date.ToStored("1.5", Us), "1.5");
        Check("entry: other text is kept", date.ToStored("soon", Us), "soon");
        Check("entry: formula is kept", date.ToStored("=TODAY()", Us), "=TODAY()");
        Check("entry: unknown type converts nothing", new ColumnFormat("money", "").ToStored("3/4/2026", Us), "3/4/2026");
    }

    private static GridModel Sample()
    {
        var model = new GridModel();
        model.AddColumn("Due date");
        model.AddColumn("Later");
        model.AddRow("2026-03-04", "=DATE(2026, 3, 4) + 30");
        model.SetColumnFormat(0, ColumnFormat.Date());
        model.SetColumnFormat(1, ColumnFormat.Date("dd \"of\" mmmm"));
        return model;
    }

    private static void ModelBehaviour()
    {
        var model = Sample();
        Check("model: display", model.GetDisplay(0, 0, Us), "3/4/2026");
        Check("model: value stays ISO", model.GetCell(0, 0), "2026-03-04");
        Check("model: formula number shown as date", model.GetDisplay(0, 1, Us), "03 of April");
        Check("model: formula value stays a number", model.GetCell(0, 1), "46115");

        model.RenameColumn(0, "Due");
        Check("model: rename keeps the format", model.Columns[0].Format, ColumnFormat.Date());
        Check("model: clone keeps the format", model.Clone().Columns[1].Format, model.Columns[1].Format);
    }

    private static void DateMath()
    {
        var model = new GridModel();
        foreach (string column in new[] { "Start", "End", "R" }) model.AddColumn(column);
        model.AddRow("2026-03-04", "2026-04-03", "");

        void Is(string formula, string expected)
        {
            model.SetCell(0, 2, formula);
            Check("date math: " + formula, model.GetCell(0, 2), expected);
        }

        Is("=Start + 30", "46115");
        Is("=End - Start", "30");
        Is("=-Start", "-46085");
        Is("=Start < End", "1");
        Is("=Start + 30 = End", "1");
        Is("=Start < 46086", "1");
        Is("=46086 < Start", "0");
        Is("=Start = \"2026-3-4\"", "1");
        Is("=Start = \"soon\"", "0");
        Is("=Start = \"\"", "0");
        Is("=Start || \"!\"", "2026-03-04!");

        model.SetCell(0, 2, "=Start + \"soon\"");
        Check("date math: other text is still an error", model.GetCellError(0, 2) != null, true);
    }

    private static void TomlRoundTrip()
    {
        var model = Sample();
        string text = GridTomlSerializer.Serialize(model);
        Check("toml: has section", text.StartsWith("[columns]", StringComparison.Ordinal), true);

        var loaded = GridTomlSerializer.Deserialize(text);
        Check("toml: first format", loaded.Columns[0].Format, model.Columns[0].Format);
        Check("toml: quoted format", loaded.Columns[1].Format, model.Columns[1].Format);
        Check("toml: cell unchanged", loaded.GetSource(0, 0), "2026-03-04");

        var sub = GridTomlSerializer.Deserialize("[columns.A]\ntype = \"date\"\nformat = \"long\"\n[[rows]]\nA = \"\"");
        Check("toml: sub-table form", sub.Columns[0].Format, ColumnFormat.Date(ColumnFormat.LongDate));

        Check("toml: unknown column is reported",
            Throws(() => GridTomlSerializer.Deserialize("[columns]\nB = { type = \"date\" }\n[[rows]]\nA = \"\"")), true);
        Check("toml: missing type is reported",
            Throws(() => GridTomlSerializer.Deserialize("[columns]\nA = { format = \"long\" }\n[[rows]]\nA = \"\"")), true);
        Check("toml: row text can't set formats",
            Throws(() => GridTomlSerializer.DeserializeRow("A = \"1\"\n[columns]\nA = { type = \"date\" }", loaded)), true);

        Check("toml: no columns, no text", GridTomlSerializer.Serialize(new GridModel()), "");
    }

    // The rows name the columns, so a table without rows has to list them.
    private static void TomlWithoutRows()
    {
        static string Names(GridModel m) => string.Join("|", m.Columns.Select(c => c.Header));
        static string Read(string text, GridModel? before = null)
        {
            try { return Names(GridTomlSerializer.Deserialize(text, before)); }
            catch (FormatException ex) { return ex.Message; }
        }

        var empty = new GridModel();
        foreach (string name in new[] { "Item", "Unit price", "Due", "Net" }) empty.AddColumn(name);
        empty.SetColumnFormat(2, ColumnFormat.Date());
        empty.SetColumnRules(3, "=[Unit price] * 2", null);
        empty.SetRowOrder(new TableOrder { By = new[] { "Due" } });
        string text = GridTomlSerializer.Serialize(empty);
        Check("toml, no rows: every column is listed", text.StartsWith("[columns]\r\nItem = {}\r\n'Unit price' = {}\r\nDue = { type = "), true);

        var loaded = GridTomlSerializer.Deserialize(text);
        Check("toml, no rows: the columns, in their order", $"{Names(loaded)} {loaded.RowCount}", "Item|Unit price|Due|Net 0");
        Check("toml, no rows: their settings", $"{loaded.Columns[2].Format == empty.Columns[2].Format} {loaded.Columns[3].Formula}", "True =[Unit price] * 2");
        Check("toml, no rows: and the order", loaded.RowOrder, empty.RowOrder);
        Check("toml, no rows: the same again", GridTomlSerializer.Serialize(loaded), text);

        // The first row typed below the list needn't have every column.
        Check("toml, {}: the list decides, others follow", Read(text + "\r\n[[rows]]\r\nExtra = \"x\"\r\nNet = \"1\""), "Item|Unit price|Due|Net|Extra");
        Check("toml, {}: inline", Read("columns = { B = {}, A = {} }"), "B|A");
        Check("toml, {}: sub-table", Read("[columns.B]\n[columns.A]"), "B|A");

        // The text of a table with rows names only the columns with settings.
        var filled = GridTomlSerializer.Deserialize("[columns]\nDue = { type = \"date\" }\n[[rows]]\nItem = \"a\"\nDue = \"\"");
        string settings = GridTomlSerializer.Serialize(filled).Split("[[rows]]")[0];
        Check("toml, rows deleted: columns are not lost silently", Read(settings, filled),
            "A table without rows needs all its columns in [columns], such as: Item = {}\nNot there: Item");
        Check("toml, rows deleted: a list of columns is an answer", Read("[columns]\nOnly = {}", filled), "Only");

        var opened = TomlArchiveStore.Load(TomlArchiveStore.SaveToBytes(new[] { new TableEntry("T", empty) }))[0].Model;
        Check("archive, no rows: the columns are kept", $"{Names(opened)} {opened.RowCount}", "Item|Unit price|Due|Net 0");
    }

    private static void SqliteRoundTrip()
    {
        string path = Path.Combine(Path.GetTempPath(), $"columnwright-columns-{Guid.NewGuid():N}.clrs");
        try
        {
            var model = Sample();
            SqliteTableStore.Save(path, new[] { new TableEntry("T", model) }, overwriteTarget: true);
            var loaded = SqliteTableStore.Load(path);
            Check("sqlite: meta table is hidden", loaded.Count, 1);
            Check("sqlite: first format", loaded[0].Model.Columns[0].Format, model.Columns[0].Format);
            Check("sqlite: quoted format", loaded[0].Model.Columns[1].Format, model.Columns[1].Format);
            Check("sqlite: cell unchanged", loaded[0].Model.GetSource(0, 0), "2026-03-04");

            model.SetColumnFormat(0, null);
            model.SetColumnFormat(1, null);
            SqliteTableStore.Save(path, new[] { new TableEntry("T", model) }, overwriteTarget: false);
            Check("sqlite: removed formats stay removed",
                SqliteTableStore.Load(path)[0].Model.Columns.All(c => c.Format == null), true);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static GridModel Orders()
    {
        var model = new GridModel();
        foreach (string column in new[] { "Item", "Qty", "Price", "Net", "Status", "ID" }) model.AddColumn(column);
        model.AddRow("Widget", "2", "5", "=Qty * Price", "", "a1");
        model.AddRow("Gadget", "3", "4", "99", "", "a2");
        model.AddRow("", "", "", "", "", "a3");
        model.SetColumnRules(3, "Qty * Price", null);
        model.SetColumnRules(4, null, "open");
        return model;
    }

    private static void ColumnFormulas()
    {
        var model = Orders();
        Check("formula: a matching cell is blanked", model.GetSource(0, 3), "");
        Check("formula: and follows", model.GetCell(0, 3), "10");
        Check("formula: another value is kept", model.GetCell(1, 3), "99");
        Check("formula: as an exception", model.IsException(1, 3), true);
        Check("formula: unused row stays empty", model.GetCell(2, 3), "");
        Check("formula: count", model.GetFormulaCount(3), 1);
        Check("formula: existing rows get no default", model.GetCell(0, 4), "");

        model.SetCell(0, 3, "=Qty * Price");
        Check("formula: typing the formula itself is not an exception", model.GetSource(0, 3), "");

        model.SetCell(1, 3, "");
        Check("formula: clearing an exception follows again", model.GetCell(1, 3), "12");

        model.SetCell(2, 1, "7");
        model.SetCell(2, 2, "2");
        Check("formula: a row starts following when it gets data", model.GetCell(2, 3), "14");
        model.SetCell(2, 1, "");
        model.SetCell(2, 2, "");
        Check("formula: and stops when emptied", model.GetCell(2, 3), "");
        Check("formula: count after emptying", model.GetFormulaCount(3), 2);

        model.SetColumnRules(3, "Qty + Price", null);
        Check("formula: changing it changes followers", model.GetCell(0, 3), "7");

        model.RenameColumn(1, "Count");
        Check("formula: follows a rename", model.Columns[3].Formula, "=Count + Price");
        Check("formula: still calculates", model.GetCell(0, 3), "7");
        Check("formula: counted as a reference", model.CountFormulasReferencing(1), 2);

        var copy = model.Clone();
        Check("formula: clone", copy.GetCell(0, 3), "7");

        model.RemoveRow(0);
        Check("formula: count after removing a row", model.GetFormulaCount(3), 1);

        model.SetColumnRules(3, null, null);
        Check("formula: removing writes it into followers", model.GetSource(0, 3), "=Count + Price");

        var kept = Orders();
        kept.SetColumnRules(3, "Qty * Price", null, keepExceptions: false);
        Check("formula: exceptions can be dropped", kept.GetCell(1, 3), "12");
        kept.SetColumnRules(3, null, null, writeIntoFollowers: false);
        Check("formula: or followers left blank", kept.GetSource(0, 3), "");
        Check("formula: no formulas left", kept.GetFormulaCount(3), 0);

        var total = Orders();
        total.AddColumn("Running");
        total.SetColumnRules(6, "RUNNING_SUM(Net)", null);
        Check("formula: analytic over a formula column", total.GetCell(1, 6), "109");

        var lookup = Orders();
        lookup.AddColumn("Same");
        lookup.SetColumnRules(6, "LookupByID(ID).Qty", null);
        lookup.RenameColumn(1, "Count");
        Check("formula: lookup column is renamed", lookup.Columns[6].Formula, "=LookupByID(ID).Count");
    }

    private static void Defaults()
    {
        var model = Orders();
        model.SetCell(2, 0, "Gizmo");
        var applied = model.ApplyDefaults(2);
        Check("default: applied", model.GetSource(2, 4), "open");
        Check("default: reported for undo", applied.Count, 1);

        model.SetColumnRules(4, null, "=Item || \"!\"");
        Check("default: changing it leaves rows alone", model.GetSource(2, 4), "open");
        model.SetCell(2, 4, "");
        model.ApplyDefaults(2);
        Check("default: formula worked out once", model.GetSource(2, 4), "Gizmo!");

        model.SetColumnFormat(4, ColumnFormat.Date());
        Check("default: date formula stored as ISO", model.EvaluateDefault(2, 4, "=DATE(2026, 3, 4)"), "2026-03-04");
    }

    private static void ColumnRuleFiles()
    {
        var model = Orders();
        string text = GridTomlSerializer.Serialize(model);
        var loaded = GridTomlSerializer.Deserialize(text);
        Check("rules toml: formula", loaded.Columns[3].Formula, "=Qty * Price");
        Check("rules toml: default", loaded.Columns[4].Default, "open");
        Check("rules toml: follower stays blank", loaded.GetSource(0, 3), "");
        Check("rules toml: exception", loaded.GetSource(1, 3), "99");
        Check("rules toml: bad formula is reported",
            Throws(() => GridTomlSerializer.Deserialize("[columns]\nA = { formula = \"1 +\" }\n[[rows]]\nA = \"\"")), true);

        model.SetColumnRules(3, "IF(Item = \"Widget\", 'x', 1)", null);
        var quoted = GridTomlSerializer.ParseColumnSettings(GridTomlSerializer.SerializeColumnSettings(model.Columns[3]));
        Check("rules toml: both kinds of quote", quoted?.Formula, model.Columns[3].Formula);

        string path = Path.Combine(Path.GetTempPath(), $"columnwright-rules-{Guid.NewGuid():N}.clrs");
        try
        {
            SqliteTableStore.Save(path, new[] { new TableEntry("T", Orders()) }, overwriteTarget: true);
            var saved = SqliteTableStore.Load(path)[0].Model;
            Check("rules sqlite: formula", saved.GetCell(0, 3), "10");
            Check("rules sqlite: default", saved.Columns[4].Default, "open");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void MoneyAndFunctions()
    {
        var money = ColumnFormat.Currency("$");
        Check("money: shown", money.Show("1234.5", Us), "$1,234.50");
        Check("money: no decimals", ColumnFormat.Currency("$", 0).Show("1234.4", Us), "$1,234");
        Check("money: text is unchanged", money.Show("n/a", Us), "n/a");
        Check("money: typed with symbol", money.ToStored("$1,234.50", Us), "1234.50");
        Check("money: negative", money.ToStored("-$5", Us), "-5");
        Check("money: parentheses", money.ToStored("($5.25)", Us), "-5.25");
        Check("money: bad grouping is kept", money.ToStored("1,5", Us), "1,5");
        Check("money: plain number is kept", money.ToStored("12.50", Us), "12.50");
        var german = new CultureInfo("de-DE", useUserOverride: false);
        Check("money: German entry", ColumnFormat.Currency("\u20ac").ToStored("1.234,50 \u20ac", german), "1234.50");
        Check("money: a stored number is kept in German", ColumnFormat.Currency("\u20ac").ToStored("1.50", german), "1.50");

        var model = new GridModel();
        model.AddColumn("A");
        model.AddColumn("B");
        model.AddRow("21.55", "=A * 2");
        model.SetColumnFormat(1, money);
        Check("money: formula result", model.GetDisplay(0, 1, Us), "$43.10");
        Check("money: value unchanged", model.GetCell(0, 1), "43.1");

        model.SetFunctionDefinitions(new[] { new KeyValuePair<string, string>("Deg", "x => x || \" deg\"") });
        model.SetColumnFormat(0, ColumnFormat.Function("Deg"));
        Check("function format: shown", model.GetDisplay(0, 0, Us), "21.55 deg");
        Check("function format: value unchanged", model.GetCell(0, 0), "21.55");

        var loaded = GridTomlSerializer.Deserialize(GridTomlSerializer.Serialize(model));
        Check("function format: round trip", loaded.GetDisplay(0, 0, Us), "21.55 deg");
        Check("money: round trip", loaded.Columns[1].Format, money);

        model.SetFunctionDefinitions(new[] { new KeyValuePair<string, string>("Deg", "x => x || \" C\"") });
        Check("function format: follows the function", model.GetDisplay(0, 0, Us), "21.55 C");
        model.SetFunctionDefinitions(Array.Empty<KeyValuePair<string, string>>());
        Check("function format: removed function shows the value", model.GetDisplay(0, 0, Us), "21.55");
    }

    private static bool Throws(Action action)
    {
        try { action(); return false; }
        catch (Exception) { return true; }
    }
}
