namespace Columnwright;

/// <summary>Adding, changing and removing one function or validation at a time, as the panel does.</summary>
internal static class DefinitionTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Checking();
        OwnFunctions();
        SharedFunctions();
        Validations();
    }

    private static GridModel Sheet(string formula)
    {
        var model = new GridModel();
        model.AddColumn("A");
        model.AddColumn("B");
        model.AddRow("4", formula);
        return model;
    }

    private static string? Problem(string name, string definition, string? existing = null,
        params (string Name, string Definition)[] others) =>
        GridModel.CheckFunction(name, definition,
            others.Select(o => new KeyValuePair<string, string>(o.Name, o.Definition)), existing);

    private static void Checking()
    {
        Check("function: accepted", Problem("Twice", "x => x * 2"), null);
        Check("function: needs a name", Problem("", "x => x") != null, true);
        Check("function: name with a space", Problem("Two words", "x => x") != null, true);
        Check("function: built-in name", Problem("sum", "x => x") != null, true);
        Check("function: needs a definition", Problem("F", " ") != null, true);
        Check("function: not a formula cell", Problem("F", "=> 1") != null, true);
        Check("function: column in the body", Problem("F", "x => x + A") != null, true);
        Check("function: calls one it may", Problem("Four", "x => Twice(Twice(x))", null, ("Twice", "x => x * 2")), null);
        Check("function: calls an unknown one", Problem("Four", "x => Twice(x)") != null, true);
        Check("function: recursion", Problem("F", "x => F(x)") != null, true);
        Check("function: taken", Problem("twice", "x => x", null, ("Twice", "x => x * 2")) != null, true);
        Check("function: keeping its own name", Problem("Twice", "x => x", "Twice", ("Twice", "x => x * 2")), null);
    }

    private static void OwnFunctions()
    {
        var m = Sheet("=Twice(A)");
        m.DefineFunction("Twice", "x => x * 2");
        Check("own: added", m.GetCell(0, 1), "8");
        Check("own: calls counted", m.CountCallsTo("twice"), 1);

        m.DefineFunction("Twice", "x => x * 3", "Twice");
        Check("own: changed", m.GetCell(0, 1), "12");
        Check("own: no second copy", m.FunctionDefinitions.Count, 1);

        m.DefineFunction("Thrice", "x => x * 3", "Twice");
        Check("own: renamed", m.FunctionDefinitions.Single().Key, "Thrice");
        Check("own: the old name is gone", m.GetCell(0, 1), "#NAME?");

        m.RemoveFunction("Thrice");
        Check("own: removed", m.FunctionDefinitions.Count, 0);
    }

    private static void SharedFunctions()
    {
        var table = Sheet("=Twice(A)");
        var library = FunctionLibrary.CreateTable();
        Check("library: a new one can hold functions", FunctionLibrary.CanHold(library), true);
        library.AddRow();
        var tables = new[] { new TableEntry("Data", table), new TableEntry(FunctionLibrary.TableName, library) };

        FunctionLibrary.Define(library, "Twice", "x => x * 2");
        FunctionLibrary.Apply(tables);
        Check("library: added into the blank row", library.RowCount, 1);
        Check("library: works in another table", table.GetCell(0, 1), "8");

        FunctionLibrary.Define(library, "Half", "x => x / 2");
        Check("library: added as a new row", library.RowCount, 2);

        FunctionLibrary.Define(library, "Twice", "x => x * 20", "Twice");
        FunctionLibrary.Apply(tables);
        Check("library: changed in place", library.RowCount, 2);
        Check("library: the change is seen", table.GetCell(0, 1), "80");

        table.DefineFunction("Twice", "x => x + 1");
        var known = FunctionLibrary.Describe(table, library);
        Check("describe: own first, then shared", string.Join(",", known.Select(f => $"{f.Name}:{(f.Shared ? "all" : "one")}")),
            "Twice:one,Half:all,Twice:all");
        Check("describe: the replaced one says so", string.Join(",", known.Select(f => f.Replaced)), "False,False,True");

        FunctionLibrary.Remove(library, "twice");
        FunctionLibrary.Apply(tables);
        Check("library: removed", string.Join(",", FunctionLibrary.Read(library).Select(f => f.Key)), "Half");
        Check("library: the table's own still works", table.GetCell(0, 1), "5");

        FunctionLibrary.Define(library, "Broken", "x => x +");
        FunctionLibrary.Apply(tables);
        Check("describe: a broken definition has an error",
            FunctionLibrary.Describe(table, library).Single(f => f.Name == "Broken").Error != null, true);
        Check("describe: no library", FunctionLibrary.Describe(table, null).Count, 1);
    }

    private static void Validations()
    {
        var m = Sheet("1");
        Check("validation: accepted", m.CheckValidation("Positive", "A > 0", null), null);
        Check("validation: needs a message", m.CheckValidation(" ", "A > 0", null) != null, true);
        Check("validation: needs a formula", m.CheckValidation("Positive", "", null) != null, true);
        Check("validation: not a formula", m.CheckValidation("Positive", "A >", null) != null, true);

        m.DefineValidation("Positive", "A > 0");
        m.DefineValidation("Small", "A < 3");
        Check("validation: taken", m.CheckValidation("small", "A < 3", "Positive") != null, true);
        Check("validation: one fails", m.GetValidationReport().Failures.Single().Name, "Small");

        m.DefineValidation("Under ten", "A < 10", "Small");
        Check("validation: replaced", string.Join(",", m.ValidationDefinitions.Select(v => v.Key)), "Positive,Under ten");
        Check("validation: now met", m.GetValidationReport().Failures.Count, 0);

        m.RemoveValidation("Positive");
        Check("validation: removed", m.ValidationDefinitions.Single().Key, "Under ten");
    }
}
