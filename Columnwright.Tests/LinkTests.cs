namespace Columnwright;

/// <summary>Tests for the Name column and links between tables.</summary>
internal static class LinkTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Behaviour();
        Files();
        AiRename();
        OtherEnd();
        Several();
        AiLinks();
    }

    private static void AiLinks()
    {
        var people = new GridModel();
        foreach (string c in new[] { "Name", "Friends", "ID" }) people.AddColumn(c);
        people.AddRow("Ann", "b", "a");
        people.AddRow("Bob", "", "b");
        people.AddRow("Cat", "", "c");
        var tables = new List<TableEntry> { new("People", people) };
        new TableLinks().SetTables(tables.Select(t => t.Model).ToList());
        FunctionLibrary.Apply(tables);
        people.SetColumnFormat(1, ColumnFormat.Link("People", mutual: true));

        // Bob's own cell is empty in the export: Ann records the friendship. Adding Cat must not end it.
        var result = AiEdits.Run(tables,
            "[[edit]]\nop = \"set\"\ntable = \"People\"\nid = \"b\"\n[edit.cells]\nFriends = \"Cat\"\n# end of edits\n");
        Check("link ai: mutual accepted", string.Join(" ", result.Errors), "");
        var after = result.Tables![0].Model;
        Check("link ai: keeps what other rows record", after.GetDisplay(1, 1), "Cat, Ann");
        Check("link ai: a name becomes its ID", after.GetSource(1, 1), "c");
    }

    private static void Write(GridModel model, int row, int column, params string[] ids)
    {
        foreach (var write in model.PlanLinks(row, column, ids))
            write.Table.SetCell(write.Row, write.Column, write.Value);
    }

    private static void Several()
    {
        var people = new GridModel();
        foreach (string c in new[] { "Name", "Friends", "Children", "Parents", "ID" }) people.AddColumn(c);
        people.AddRow("Ann", "", "", "", "a");
        people.AddRow("Bob", "", "", "", "b");
        people.AddRow("Cat, the", "", "", "", "c");
        var tables = new List<TableEntry> { new("People", people) };
        new TableLinks().SetTables(tables.Select(t => t.Model).ToList());
        FunctionLibrary.Apply(tables);
        people.SetColumnFormat(1, ColumnFormat.Link("People", mutual: true));
        people.SetColumnFormat(2, ColumnFormat.Link("People", several: true));
        people.SetColumnFormat(3, ColumnFormat.Backlinks("People", "Children"));

        people.SetCell(0, 1, "bob, Cat, the");
        Check("many: names with commas are not split apart", people.ParseLinks(1, "Cat, the").Count, 1);
        people.SetCell(0, 1, "b");
        Check("mutual: here", people.GetDisplay(0, 1), "Bob");
        Check("mutual: and there", people.GetDisplay(1, 1), "Ann");
        Check("mutual: recorded once", people.GetSource(1, 1), "");

        Write(people, 1, 1, "a", "c");
        Check("mutual: adding from the second", people.GetCell(1, 1), "c, a");
        Check("mutual: seen by the third", people.GetDisplay(2, 1), "Bob");
        Check("mutual: first unchanged", people.GetSource(0, 1), "b");

        Write(people, 1, 1, "c");
        Check("mutual: removing from the far side", people.GetDisplay(0, 1), "");

        Write(people, 0, 1, "a", "b");
        Check("mutual: never itself", people.GetCell(0, 1), "b");

        people.SetCell(0, 2, people.ResolveLinkInput(2, "Bob, c"));
        Check("many: names become IDs", people.GetSource(0, 2), "b, c");
        Check("many: shows names", people.GetDisplay(0, 2), "Bob, Cat, the");
        Check("many: other end", people.GetDisplay(1, 3), "Ann");
        Check("many: items", people.LinkItems(0, 2).Count, 2);
        Check("many: not offered itself", people.LinkChoices(2, 0).Count, 2);
        Check("many: counted", people.CountLinksTo(2), 2);

        Write(people, 1, 3, "a", "c");
        Check("other end: adding adds to the other row", people.GetCell(2, 2), "b");
        Write(people, 1, 3);
        Check("other end: removing keeps the rest", people.GetCell(0, 2), "c");

        people.SetCell(0, 2, "c, zz");
        Check("many: one broken", people.DescribeLink(0, 2).State, LinkState.Broken);
        Check("many: the other still shows", people.LinkItems(0, 2)[0].Text, "Cat, the");

        string text = GridTomlSerializer.Serialize(people);
        var loaded = GridTomlSerializer.Deserialize(text);
        Check("many: round trip", loaded.Columns[2].Format, ColumnFormat.Link("People", several: true));
        Check("mutual: round trip", loaded.Columns[1].Format, ColumnFormat.Link("People", mutual: true));

        // one link per row: adding from the other end moves it
        var workbook = Workbook();
        var customers = workbook[0].Model;
        var orders = workbook[1].Model;
        customers.AddColumn("Orders");
        customers.SetColumnFormat(3, ColumnFormat.Backlinks("Orders", "Customer"));
        orders.AddColumn("ID");
        orders.SetCell(0, 2, "o1");
        Check("move: says where it is", customers.LinkChoices(3, 1)[0].Detail, "currently Acme");
        Write(customers, 1, 3, "o1");
        Check("move: the order points at the new customer", orders.GetCell(0, 0), "c2");
        Check("move: gone from the old one", customers.GetCell(0, 3), "");
    }

    private static void OtherEnd()
    {
        var tables = Workbook();
        var customers = tables[0].Model;
        var orders = tables[1].Model;
        customers.AddColumn("Orders");
        customers.SetColumnFormat(3, ColumnFormat.Backlinks("Orders", "Customer"));
        orders.AddColumn("ID");
        orders.SetCell(0, 2, "o1");

        Check("back: shows the linking rows", customers.GetDisplay(0, 3), "Oslo");
        Check("back: value is their IDs", customers.GetCell(0, 3), "o1");
        Check("back: none", customers.GetDisplay(1, 3), "");

        customers.AddColumn("Has");
        customers.SetColumnRules(4, "IF(Orders = \"\", \"no\", \"yes\")", null);
        Check("back: formulas can read it", customers.GetCell(1, 4), "no");

        orders.AddRow("c2", "", "o2");
        Check("back: a new link appears", customers.GetCell(1, 3), "o2");
        Check("back: and formulas notice", customers.GetCell(1, 4), "yes");

        customers.SetCell(0, 3, "typed");
        Check("back: read-only", customers.GetSource(0, 3), "");

        orders.RenameColumn(0, "Buyer");
        Check("back: follows a column rename", customers.GetCell(1, 3), "o2");

        var loaded = GridTomlSerializer.Deserialize(GridTomlSerializer.Serialize(customers));
        Check("back: round trip", loaded.Columns[3].Format, ColumnFormat.Backlinks("Orders", "Buyer"));
        var settings = GridTomlSerializer.ParseColumnSettings(GridTomlSerializer.SerializeColumnSettings(customers.Columns[3]));
        Check("back: stored settings", settings?.Format, customers.Columns[3].Format);

        orders.RemoveColumn(0);
        Check("back: says when the link is gone", customers.GetDisplay(1, 3), "(no such link)");
    }

    private static List<TableEntry> Workbook()
    {
        var customers = new GridModel();
        foreach (string c in new[] { "Name", "City", "ID" }) customers.AddColumn(c);
        customers.AddRow("Acme", "Oslo", "c1");
        customers.AddRow("Smith", "Rome", "c2");
        customers.AddRow("Smith", "Bern", "c3");
        customers.AddRow("", "", "");

        var orders = new GridModel();
        foreach (string c in new[] { "Customer", "City" }) orders.AddColumn(c);
        orders.AddRow("c1", "=LookupByID(Customer).City");
        orders.SetColumnFormat(0, ColumnFormat.Link("Customers"));

        var tables = new List<TableEntry> { new("Customers", customers), new("Orders", orders) };
        new TableLinks().SetTables(tables.Select(t => t.Model).ToList());
        FunctionLibrary.Apply(tables);
        return tables;
    }

    private static void Behaviour()
    {
        var tables = Workbook();
        var customers = tables[0].Model;
        var orders = tables[1].Model;

        Check("link: shows the name", orders.GetDisplay(0, 0), "Acme");
        Check("link: stores the ID", orders.GetCell(0, 0), "c1");
        Check("link: lookups work on it", orders.GetCell(0, 1), "Oslo");

        customers.SetCell(0, 0, "Acme Ltd");
        Check("link: follows a rename of the row", orders.GetDisplay(0, 0), "Acme Ltd");

        Check("link: a typed name becomes the ID", orders.ResolveLinkInput(0, "acme ltd"), "c1");
        Check("link: an ambiguous name is kept", orders.ResolveLinkInput(0, "Smith"), "Smith");
        Check("link: an unknown name is kept", orders.ResolveLinkInput(0, "Nobody"), "Nobody");
        Check("link: choices", orders.LinkChoices(0).Count, 3);
        Check("link: choice detail", orders.LinkChoices(0)[1].Detail, "Rome");

        orders.SetCell(0, 0, "nope");
        Check("link: broken", orders.DescribeLink(0, 0).State, LinkState.Broken);
        Check("link: broken shows what it holds", orders.GetDisplay(0, 0), "nope");
        orders.SetCell(0, 0, "c2");

        Check("link: counted", customers.CountLinksTo(1), 1);
        Check("link: columns counted", customers.CountLinkColumnsHere(), 1);

        string? added = orders.AddLinkedRow(0, "Zed");
        orders.SetCell(0, 0, added!);
        Check("link: added row is linked", orders.GetDisplay(0, 0), "Zed");
        Check("link: added into the unused row", customers.GetCell(3, 0), "Zed");

        customers.RemoveRow(3);
        Check("link: broken by deleting the row", orders.DescribeLink(0, 0).State, LinkState.Broken);
    }

    private static void Files()
    {
        var tables = Workbook();
        var orders = tables[1].Model;
        string text = GridTomlSerializer.Serialize(orders);
        Check("link toml: names the table", text.Contains("table = \"Customers\""), true);
        Check("link toml: round trip", GridTomlSerializer.Deserialize(text).Columns[0].Format, ColumnFormat.Link("Customers"));

        string path = Path.Combine(Path.GetTempPath(), $"columnwright-links-{Guid.NewGuid():N}.xlrs");
        try
        {
            SqliteTableStore.Save(path, tables, overwriteTarget: true);
            var loaded = SqliteTableStore.Load(path);
            new TableLinks().SetTables(loaded.Select(t => t.Model).ToList());
            FunctionLibrary.Apply(loaded);
            Check("link sqlite: still shows the name",
                loaded.First(t => t.Name == "Orders").Model.GetDisplay(0, 0), "Acme");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void AiRename()
    {
        var result = AiEdits.Run(Workbook(), "[[edit]]\nop = \"rename_table\"\ntable = \"Customers\"\nto = \"Clients\"\n# end of edits\n");
        Check("link ai: rename accepted", string.Join(" ", result.Errors), "");
        var orders = result.Tables!.First(t => t.Name == "Orders").Model;
        Check("link ai: follows the table rename", orders.GetDisplay(0, 0), "Acme");
    }
}
