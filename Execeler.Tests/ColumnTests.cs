using System.Globalization;

namespace Exceler;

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
        SqliteRoundTrip();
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

        var empty = new GridModel();
        empty.AddColumn("A");
        empty.SetColumnFormat(0, ColumnFormat.Date());
        Check("toml: no rows, no section", GridTomlSerializer.Serialize(empty), "");
    }

    private static void SqliteRoundTrip()
    {
        string path = Path.Combine(Path.GetTempPath(), $"exceler-columns-{Guid.NewGuid():N}.xlrs");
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

    private static bool Throws(Action action)
    {
        try { action(); return false; }
        catch (Exception) { return true; }
    }
}
