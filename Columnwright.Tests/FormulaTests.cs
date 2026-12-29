namespace Columnwright;

public static class FormulaTests
{
    static int _pass, _fail;

    static T Do<T>(Func<T> f) => f();

    static void Check(string name, object? actual, object? expected)
    {
        if (Equals(actual, expected)) { _pass++; return; }
        _fail++;
        Console.WriteLine($"FAIL {name}\n   expected: {expected}\n   actual:   {actual}");
    }

    static GridModel Sheet(string[] cols, params string[][] rows)
    {
        var m = new GridModel();
        foreach (var c in cols) m.AddColumn(c);
        foreach (var r in rows) m.AddRow(r);
        return m;
    }

    private static readonly (string Name, Action Run)[] Groups =
    {
        (nameof(Basics), Basics),
        (nameof(Mixed), Mixed),
        (nameof(Escapes), Escapes),
        (nameof(Errors), Errors),
        (nameof(Cycles), Cycles),
        (nameof(Functions), Functions),
        (nameof(Rename), Rename),
        (nameof(Structure), Structure),
        (nameof(Custom), Custom),
        (nameof(Events), Events),
        (nameof(AnalyticBasics), AnalyticBasics),
        (nameof(AnalyticPartitions), AnalyticPartitions),
        (nameof(AnalyticEdgeCases), AnalyticEdgeCases),
        (nameof(AnalyticCycles), AnalyticCycles),
        (nameof(RowOrder), RowOrder),
        (nameof(Recurrences), Recurrences),
        (nameof(AnalyticInvalidation), AnalyticInvalidation),
        (nameof(AnalyticSyntax), AnalyticSyntax),
        (nameof(AnalyticScale), AnalyticScale),
        (nameof(CatalogTests), CatalogTests),
        (nameof(SuggestionTests), SuggestionTests),
        (nameof(HelpTests), HelpTests),
        (nameof(FormulaCountTests), FormulaCountTests),
        (nameof(RowIdTests), RowIdTests),
        (nameof(OperatorTests), OperatorTests),
        (nameof(LookupTests), LookupTests),
        (nameof(ValidationTests), ValidationTests),
        (nameof(SampleTableTests), SampleTableTests),
        (nameof(SqlTests), () => SqlTests.Run(Check)),
        (nameof(PersistenceTests), () => PersistenceTests.Run(Check)),
        (nameof(ValueTests), () => ValueTests.Run(Check)),
        (nameof(DefinitionTests), () => DefinitionTests.Run(Check)),
        (nameof(AiTests), () => AiTests.Run(Check)),
        (nameof(RowTests), () => RowTests.Run(Check)),
        (nameof(BlockTests), () => BlockTests.Run(Check)),
        (nameof(FinderTests), () => FinderTests.Run(Check)),
        (nameof(TextWrapTests), () => TextWrapTests.Run(Check)),
        (nameof(MarkdownTests), () => MarkdownTests.Run(Check)),
        (nameof(FileReplacementTests), () => FileReplacementTests.Run(Check)),
        (nameof(EditBufferTests), () => EditBufferTests.Run(Check)),
        (nameof(GridSourceTests), () => GridSourceTests.Run(Check)),
        (nameof(FormulaPlacesTests), () => FormulaPlacesTests.Run(Check)),
        (nameof(EditHistoryTests), () => EditHistoryTests.Run(Check)),
        (nameof(DocumentTests), () => DocumentTests.Run(Check)),
        (nameof(RowViewTests), () => RowViewTests.Run(Check)),
        (nameof(PickTests), () => PickTests.Run(Check)),
        (nameof(CaseTests), () => CaseTests.Run(Check)),
        (nameof(OrderTests), () => OrderTests.Run(Check)),
        (nameof(ColumnTests), () => ColumnTests.Run(Check)),
        (nameof(WidthTests), () => WidthTests.Run(Check)),
        (nameof(LinkTests), () => LinkTests.Run(Check)),
        (nameof(RelationalTests), () => RelationalTests.Run(Check)),
        (nameof(ImportTests), () => ImportTests.Run(Check)),
        (nameof(ExternalTests), () => ExternalTests.Run(Check)),
        (nameof(ReportTests), () => ReportTests.Run(Check)),
        (nameof(SqlAssistantTests), () => SqlAssistantTests.Run(Check)),
        (nameof(ValidationAssistantTests), () => ValidationAssistantTests.Run(Check)),
        (nameof(ValidationGuessTests), () => ValidationGuessTests.Run(Check)),
        (nameof(RecentFilesTests), () => RecentFilesTests.Run(Check)),
        (nameof(RecoveryTests), () => RecoveryTests.Run(Check)),
        (nameof(ChartTests), () => ChartTests.Run(Check)),
        (nameof(GuideTests), () => GuideTests.Run(Check)),
    };

    /// <summary>Runs the groups whose names contain one of the words given, whatever the case; all of them if there are none.</summary>
    public static int Main(string[] args)
    {
        var chosen = Groups.Where(g => args.Length == 0 || args.Any(a => g.Name.Contains(a, StringComparison.OrdinalIgnoreCase))).ToList();
        if (chosen.Count == 0)
        {
            Console.WriteLine($"No tests are called that. There are: {string.Join(", ", Groups.Select(g => g.Name))}");
            return 1;
        }

        foreach (var (name, run) in chosen)
        {
            try { run(); }
            catch (Exception ex) // the rest of this group is skipped, but not the other groups
            {
                _fail++;
                Console.WriteLine($"FAIL {name} stopped by an exception\n   {ex}");
            }
        }
        Console.WriteLine($"{_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    static void ValidationTests()
    {
        static KeyValuePair<string, string> Validation(string name, string validation) => new(name, validation);
        static string Told(GridModel m) => string.Join(" | ", m.GetValidationReport().Failures.Select(f => f.Describe()));

        var m = Sheet(new[] { "Item", "Qty", "ID" },
            new[] { "a", "5", "1" }, new[] { "b", "-2", "2" }, new[] { "", "", "3" });
        Check("no validations", m.GetValidationReport().Failures.Count, 0);

        Check("validations parse", m.SetValidationDefinitions(new[] { Validation("Qty not negative", "Qty >= 0") }).Count, 0);
        Check("failing row named", Told(m), "Qty not negative: row 2");
        Check("failing row marked", m.GetValidationReport().FailingRows.Single(), 1);
        m.SetCell(1, 1, "2");
        Check("passes after an edit; a row with only an ID is not checked", Told(m), "");

        m.SetValidationDefinitions(new[] { Validation("Total", "=COLUMN_SUM(Qty) = 10") });
        Check("whole-table validation", Told(m), "Total: not met by the table as a whole");
        Check("whole-table validation marks no rows", m.GetValidationReport().FailingRows.Count, 0);
        m.SetCell(0, 1, "8");
        Check("whole-table validation met", Told(m), "");

        m.SetValidationDefinitions(new[] { Validation("Unique", "COLUMN_COUNT(Item BY Item) = 1") });
        m.SetCell(1, 0, "A");
        Check("a grouped total is per row", Told(m), "Unique: rows 1, 2");

        m.SetValidationDefinitions(new[] { Validation("Share", "PctOfTotal(Qty) <= 0.5") });
        m.SetSharedFunctionDefinitions(new[] { Validation("PctOfTotal", "x => x / COLUMN_SUM(x)") });
        Check("library analytic function", Told(m), "Share: row 1");
        m.SetSharedFunctionDefinitions(new[] { Validation("PctOfTotal", "x => x / COLUMN_SUM(x) / 10") });
        Check("changing a function rechecks", Told(m), "");

        m.SetValidationDefinitions(new[] { Validation("Small", "Qty < Limit()") });
        m.SetFunctionDefinitions(new[] { Validation("Limit", "() => 5") });
        Check("own function", Told(m), "Small: row 1");

        m.SetValidationDefinitions(new[] { Validation("Typo", "Qtyy > 0") });
        Check("unknown column", m.GetValidationReport().Failures.Single().CannotCheck, true);
        Check("unknown column is explained", Told(m).StartsWith("Typo: cannot be checked. Unknown column 'Qtyy'"), true);
        Check("syntax error is reported", m.SetValidationDefinitions(new[] { Validation("Bad", "Qty >") }).Count, 1);
        Check("syntax error fails", m.GetValidationReport().Failures.Single().CannotCheck, true);

        m.SetValidationDefinitions(new[] { Validation("Ratio", "1 / Qty > 0") });
        m.SetCell(1, 1, "0");
        Check("an error fails the row", Told(m), "Ratio: row 2 (Division by zero)");

        m.SetValidationDefinitions(new[] { Validation("Positive", "Qty > 0"), Validation("Bare", "=Qty > 0") });
        m.RenameColumn(1, "On hand");
        Check("rename rewrites a validation", m.ValidationDefinitions[1].Value, "[On hand] > 0");
        Check("rename keeps the '='", m.ValidationDefinitions[0].Value, "=[On hand] > 0");
        Check("validations that use a column", m.CountValidationsReferencing(1), 2);

        var many = Sheet(new[] { "n" }, Enumerable.Range(0, 13).Select(_ => new[] { "0" }).ToArray());
        many.SetValidationDefinitions(new[] { Validation("One", "n = 1") });
        Check("long row lists are cut off", Told(many), "One: rows 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 and 3 more");

        var samples = SampleTables.Create();
        Check("sample tables have validations", samples.Count(t => t.Model.ValidationDefinitions.Count > 0), 4);
        Check("sample validations all pass", samples.Sum(t => t.Model.GetValidationReport().Failures.Count), 0);
        SqlExecution.Run(samples);
        Check("and still pass after Execute SQL", samples.Sum(t => t.Model.GetValidationReport().Failures.Count), 0);

        // Saved in table_meta and read back.
        string path = Path.Combine(Path.GetTempPath(), $"validation-{Guid.NewGuid():N}.sqlite");
        try
        {
            SqliteTableStore.Save(path, new[] { new TableEntry("T", many) }, overwriteTarget: true);
            var loaded = SqliteTableStore.Load(path);
            Check("metadata table stays hidden", loaded.Count, 1);
            Check("validations survive a save", Told(loaded[0].Model), Told(many));
            many.SetValidationDefinitions(Array.Empty<KeyValuePair<string, string>>());
            SqliteTableStore.Save(path, new[] { new TableEntry("T", many) }, overwriteTarget: false);
            Check("removed validations stay removed", SqliteTableStore.Load(path)[0].Model.ValidationDefinitions.Count, 0);
        }
        finally
        {
            File.Delete(path);
        }
    }

    static void OperatorTests()
    {
        var m = Sheet(new[] { "A", "B", "and", "out" }, new[] { "1", "0", "7", "" });
        string Run(string formula) { m.SetCell(0, 3, formula); return m.GetCell(0, 3); }
        string Why(string formula) { m.SetCell(0, 3, formula); return m.GetCellError(0, 3) ?? "(no error)"; }

        Check("concat", Run("=\"Hello \" || \"World\""), "Hello World");
        Check("concat binds looser than +", Run("=1 + 1 || \"x\""), "2x");
        Check("concat binds tighter than =", Run("=\"a\" || \"b\" = \"ab\""), "1");
        Check("& is gone, and says what to use", Why("=\"a\" & \"b\"").StartsWith("'&' is not an operator: join text with ||"), true);
        Check("a single | says what to use", Why("=1 | 2").Contains("||"), true);

        Check("AND", Run("=A = 1 AND B = 0"), "1");
        Check("AND false", Run("=A AND B"), "0");
        Check("OR", Run("=A or B"), "1");
        Check("AND binds tighter than OR", Run("=1 OR 0 AND 0"), "1");
        Check("parentheses", Run("=(1 OR 0) AND 0"), "0");
        Check("chain", Run("=1 AND 1 AND 1"), "1");
        Check("function form still works", Run("=AND(1, OR(0, 1))"), "1");
        Check("a column called and", Run("=and"), "7");
        Check("a column called and, as both operands", Run("=and AND and"), "1");

        Check("ternary", Run("=A > 0 ? \"yes\" : \"no\""), "yes");
        Check("ternary false", Run("=B ? \"yes\" : \"no\""), "no");
        Check("ternary nests to the right", Run("=B ? 1 : A ? 2 : 3"), "2");
        Check("ternary is lazy", Run("=A ? 5 : 1 / 0"), "5");
        Check("ternary after OR", Run("=B OR A ? 1 : 2"), "1");
        Check("ternary inside a call", Run("=SUM(A ? 10 : 20, 1)"), "11");
        Check("missing colon", Why("=A ? 1").StartsWith("Expected ':'"), true);

        m.SetCell(0, 3, "=and AND A");
        m.RenameColumn(2, "Both");
        Check("rename leaves the operator alone", m.GetSource(0, 3), "=Both AND A");

        var f = Sheet(new[] { "x", "out" }, new[] { "5", "=Pick(x)" });
        f.SetFunctionDefinitions(new[] { KeyValuePair.Create("Pick", "v => v > 0 AND v < 10 ? \"in\" : \"out\"") });
        Check("operators in a custom function", f.GetCell(0, 1), "in");
    }

    static void LookupTests()
    {
        var people = Sheet(new[] { "ID", "Name", "Unit price", "Double" },
            new[] { "p1", "Ada", "3", "=[Unit price] * 2" },
            new[] { "p2", "Bob", "4", "=[Unit price] * 2" });
        var orders = Sheet(new[] { "ID", "Who", "Out" }, new[] { "o1", "p2", "" }, new[] { "o2", "", "" });
        var links = new TableLinks();
        links.SetTables(new[] { people, orders });

        string Run(string formula) { orders.SetCell(0, 2, formula); return orders.GetCell(0, 2); }
        Check("lookup", Run("=LookupByID(Who).Name"), "Bob");
        Check("name is case-insensitive", Run("=lookupbyid(Who).name"), "Bob");
        Check("bracketed column", Run("=LookupByID(Who).[Unit price] + 1"), "5");
        Check("a looked-up formula", Run("=LookupByID(Who).Double"), "8");
        Check("own table", Run("=LookupByID(ID).Who"), "p2");
        Check("joined", Run("=LookupByID(Who).Name || \"!\""), "Bob!");
        Check("blank ID", Run("=LookupByID(\"\").Name"), "");
        Check("unknown ID", Run("=LookupByID(\"nope\").Name"), "#N/A");
        Check("unknown column", Run("=LookupByID(Who).Nmae"), "#NAME?");
        Check("error in the ID", Run("=LookupByID(1/0).Name"), "#DIV/0!");
        Check("needs a column", Run("=LookupByID(Who)").StartsWith("#"), true);

        Run("=LookupByID(Who).Double");
        people.SetCell(1, 2, "10");
        Check("follows an edit in the other table", orders.GetCell(0, 2), "20");
        orders.SetCell(0, 1, "p1");
        Check("follows the ID", orders.GetCell(0, 2), "6");

        people.SetCell(1, 0, "p1");
        Check("duplicate ID", orders.GetCell(0, 2), "#VALUE!");
        people.SetCell(1, 0, "p2");
        Check("duplicate fixed", orders.GetCell(0, 2), "6");

        // a column of analytic results that depends on another table
        orders.SetCell(0, 2, "=RUNNING_SUM(LookupByID(Who).[Unit price])");
        orders.SetCell(1, 2, "=RUNNING_SUM(LookupByID(Who).[Unit price])");
        Check("analytic over lookups", orders.GetCell(1, 2), "3");
        people.SetCell(0, 2, "30");
        Check("analytic follows the other table", orders.GetCell(1, 2), "30");
        orders.SetCell(1, 2, "");

        // cycles, within and across tables
        orders.SetCell(0, 2, "=LookupByID(ID).Out");
        Check("self cycle", orders.GetCell(0, 2), "#CYCLE!");
        people.SetCell(0, 3, "=LookupByID(\"o1\").Out");
        orders.SetCell(0, 2, "=LookupByID(\"p1\").Double");
        Check("cycle across tables", orders.GetCell(0, 2), "#CYCLE!");
        Check("cycle seen from the other side", people.GetCell(0, 3), "#CYCLE!");
        people.SetCell(0, 3, "=[Unit price] * 2");
        Check("cycle healed", orders.GetCell(0, 2), "60");

        // renames reach across tables, but only lookups that read the renamed table
        orders.SetCell(0, 2, "=LookupByID(Who).Name || LookupByID(ID).Who");
        orders.SetCell(1, 2, "=LookupByID(Who).Name");
        people.RenameColumn(1, "Full name");
        Check("rename rewrites the lookup", orders.GetSource(0, 2), "=LookupByID(Who).[Full name] || LookupByID(ID).Who");
        Check("rename rewrites a blank-ID row", orders.GetSource(1, 2), "=LookupByID(Who).[Full name]");
        Check("still works", orders.GetCell(0, 2), "Adap1");
        orders.RenameColumn(1, "Person");
        Check("rename in own table", orders.GetSource(0, 2), "=LookupByID(Person).[Full name] || LookupByID(ID).Person");

        links.SetTables(new[] { orders });
        Check("a removed table can't be looked up", orders.GetCell(0, 2), "#N/A");

        // custom functions can look up
        var t = Sheet(new[] { "ID", "Name", "out" }, new[] { "a", "Ann", "=NameOf(ID)" });
        t.SetFunctionDefinitions(new[] { KeyValuePair.Create("NameOf", "key => LookupByID(key).Name") });
        Check("lookup in a custom function, single table", t.GetCell(0, 2), "Ann");

        // a grid re-reads every row as soon as it hears of a change, including while tables are joining or leaving
        var shown = Sheet(new[] { "ID", "Name", "out" }, new[] { "s", "Sue", "=LookupByID(ID).Name" });
        var shared = new TableLinks();
        shared.SetTables(new[] { shown });
        shown.StructureChanged += (_, _) => { for (int r = 0; r < shown.RowCount; r++) shown.GetRowLines(r); };
        shown.GetCell(0, 2);
        shared.SetTables(Array.Empty<GridModel>());
        Check("a removed table that is still on screen", shown.GetCell(0, 2), "Sue");

        // a long chain of lookups ends in an error, not a crash
        var chain = Sheet(new[] { "ID", "Prev", "Total" });
        for (int i = 0; i < 5000; i++) chain.AddRow($"c{i}", i == 0 ? "" : $"c{i - 1}", "=1 + LookupByID(Prev).Total");
        Check("short chain", chain.GetCell(20, 2), "21");
        Check("long chain stops safely", chain.GetCell(4999, 2).StartsWith("#"), true);
    }

    static void RowIdTests()
    {
        var m = Sheet(new[] { "A", "B" }, new[] { "2", "=A*2" }, new[] { "", "" });
        Check("adds ID", RowIds.Ensure(m), true);
        Check("ID is last", m.Columns[^1].Header, "ID");
        string first = m.GetSource(0, 2), second = m.GetSource(1, 2);
        Check("ID is a GUID", Guid.TryParseExact(first, "D", out _), true);
        Check("version 4", first[14], '4');
        Check("IDs differ", first == second, false);
        Check("formula intact", m.GetCell(0, 1), "4");
        Check("second call changes nothing", RowIds.Ensure(m), false);
        Check("ID kept", m.GetSource(0, 2), first);

        var own = Sheet(new[] { "Id", "A" }, new[] { "7", "x" }, new[] { "", "y" });
        Check("fills blank", RowIds.Ensure(own), true);
        Check("no second column", own.ColumnCount, 2);
        Check("existing value kept", own.GetSource(0, 0), "7");
        Check("blank filled", Guid.TryParse(own.GetSource(1, 0), out _), true);

        var empty = new GridModel();
        Check("empty table", RowIds.Ensure(empty), true);
        Check("empty table column", empty.ColumnCount, 1);

        var ids = new HashSet<string>();
        for (int i = 0; i < 10000; i++) ids.Add(RowIds.NewId());
        Check("unique", ids.Count, 10000);
    }

    static void Basics()
    {
        var m = Sheet(new[] { "A", "B", "C", "D" },
            new[] { "2", "3", "=A+B", "=C*1.23" },
            new[] { "10", "0.5", "=A+B", "=C*1.23" });
        Check("C=A+B", m.GetCell(0, 2), "5");
        Check("D=C*1.23", m.GetCell(0, 3), "6.15");
        Check("row2 C", m.GetCell(1, 2), "10.5");
        Check("row2 D", m.GetCell(1, 3), "12.915");
        Check("source kept", m.GetSource(0, 2), "=A+B");
        Check("IsFormula", m.IsFormula(0, 2), true);
        Check("IsFormula literal", m.IsFormula(0, 0), false);

        // edit a precedent: dependents recompute through the chain
        m.SetCell(0, 0, "4");
        Check("chain C", m.GetCell(0, 2), "7");
        Check("chain D", m.GetCell(0, 3), "8.61");

        var f = Sheet(new[] { "x" }, new[] { "=0.1+0.2" }, new[] { "=1/3" }, new[] { "=-2^2" }, new[] { "=2^3^2" },
            new[] { "=(1+2)*3-4/2" }, new[] { "=1e3+.5" }, new[] { "=\"a\"||\"b\"||1" }, new[] { "=10%3" });
        Check("0.1+0.2", f.GetCell(0, 0), "0.3");
        Check("1/3", f.GetCell(1, 0), "0.333333333333333");
        Check("-2^2 (unary binds tighter, like Excel)", f.GetCell(2, 0), "4");
        Check("2^3^2 right assoc", f.GetCell(3, 0), "512");
        Check("precedence", f.GetCell(4, 0), "7");
        Check("exp & leading dot", f.GetCell(5, 0), "1000.5");
        Check("concat", f.GetCell(6, 0), "ab1");
        Check("stray % is a parse error", f.GetCell(7, 0), "#PARSE!");
    }

    static void Mixed()
    {
        // one row calculated, one row literal, in the same column
        var m = Sheet(new[] { "Qty", "Unit price", "Net" },
            new[] { "3", "9.99", "=Qty * [Unit price]" },
            new[] { "5", "4.00", "19.50" },
            new[] { "2", "1.50", "=Qty * [Unit price] * 0.9" },
            new[] { "4", "2.00", "==needs review" });
        Check("calc row", m.GetCell(0, 2), "29.97");
        Check("literal row", m.GetCell(1, 2), "19.50");
        Check("calc row 3", m.GetCell(2, 2), "2.7");
        Check("escaped literal display", m.GetCell(3, 2), "=needs review");
        Check("escaped literal source", m.GetSource(3, 2), "==needs review");
        Check("literal is not formula", m.IsFormula(3, 2), false);

        // leading zeros pass through unchanged, but arithmetic still works
        var z = Sheet(new[] { "Id", "Copy", "Plus" }, new[] { "007", "=Id", "=Id+1" }, new[] { "", "=Id", "=Id+1" });
        Check("passthrough keeps 007", z.GetCell(0, 1), "007");
        Check("arith on 007", z.GetCell(0, 2), "8");
        Check("blank passthrough", z.GetCell(1, 1), "");
        Check("blank is 0", z.GetCell(1, 2), "1");

        // text that is not numeric in arithmetic
        var t = Sheet(new[] { "Name", "X" }, new[] { "bob", "=Name+1" });
        Check("text + 1", t.GetCell(0, 1), "#VALUE!");
        Check("text error detail", t.GetCellError(0, 1), "'bob' is not a number");
        Check("NaN text is text, not a number", Sheet(new[] { "a", "b" }, new[] { "NaN", "=a+1" }).GetCell(0, 1), "#VALUE!");
        Check("Infinity text is text", Sheet(new[] { "a", "b" }, new[] { "Infinity", "=a+1" }).GetCell(0, 1), "#VALUE!");
    }

    static void Escapes()
    {
        Check("=", FormulaSyntax.IsFormula("="), true);
        Check("==", FormulaSyntax.IsFormula("=="), false);
        Check("=a", FormulaSyntax.IsFormula("=a"), true);
        Check("a=", FormulaSyntax.IsFormula("a="), false);
        Check(" =a", FormulaSyntax.IsFormula(" =a"), false);
        Check("===x display", FormulaSyntax.LiteralDisplay("===x"), "==x");
        Check("==x display", FormulaSyntax.LiteralDisplay("==x"), "=x");
        Check("plain display", FormulaSyntax.LiteralDisplay("x"), "x");
        var m = Sheet(new[] { "a" }, new[] { "=" });
        Check("lone = is a parse error", m.GetCell(0, 0), "#PARSE!");
        Check("lone = detail", m.GetCellError(0, 0), "The formula is empty");
    }

    static void Errors()
    {
        var m = Sheet(new[] { "A", "B", "R" },
            new[] { "1", "0", "=A/B" },
            new[] { "1", "0", "=IFERROR(A/B, -1)" },
            new[] { "1", "2", "=Nope+1" },
            new[] { "1", "2", "=A+" },
            new[] { "1", "2", "=NOPE(1)" },
            new[] { "1", "2", "=ABS()" },
            new[] { "1", "2", "=ROUND(A,B,3)" },
            new[] { "1", "2", "=(A+B" },
            new[] { "1", "2", "=\"abc" },
            new[] { "1", "2", "=[A" },
            new[] { "1", "2", "=SQRT(0-1)" },
            new[] { "1", "2", "=A/B/0" });
        Check("div0", m.GetCell(0, 2), "#DIV/0!");
        Check("IFERROR", m.GetCell(1, 2), "-1");
        Check("unknown column", m.GetCell(2, 2), "#NAME?");
        Check("unknown column detail", m.GetCellError(2, 2), "Unknown column 'Nope'");
        Check("dangling operator", m.GetCell(3, 2), "#PARSE!");
        Check("dangling operator detail", m.GetCellError(3, 2), "The formula ends unexpectedly (at position 4)");
        Check("unknown function", m.GetCell(4, 2), "#NAME?");
        Check("arity min", m.GetCell(5, 2), "#VALUE!");
        Check("arity max", m.GetCell(6, 2), "#VALUE!");
        Check("missing )", m.GetCell(7, 2), "#PARSE!");
        Check("missing quote", m.GetCell(8, 2), "#PARSE!");
        Check("missing ]", m.GetCell(9, 2), "#PARSE!");
        Check("sqrt neg", m.GetCell(10, 2), "#NUM!");
        Check("div0 on a computed zero divisor", m.GetCell(11, 2), "#DIV/0!");

        // errors propagate through dependents
        var p = Sheet(new[] { "A", "B", "C" }, new[] { "1", "=A/0", "=B+1" });
        Check("propagation B", p.GetCell(0, 1), "#DIV/0!");
        Check("propagation C", p.GetCell(0, 2), "#DIV/0!");
        Check("propagation detail", p.GetCellError(0, 2), "Division by zero");

        // a huge result is #NUM!, not Infinity
        Check("overflow", Sheet(new[] { "a" }, new[] { "=10^400" }).GetCell(0, 0), "#NUM!");
        Check("number literal overflow", Sheet(new[] { "a" }, new[] { "=1e999" }).GetCell(0, 0), "#PARSE!");

        // nesting limits
        string deep = "=" + new string('(', 500) + "1" + new string(')', 500);
        Check("deep parens rejected", Sheet(new[] { "a" }, new[] { deep }).GetCell(0, 0), "#PARSE!");
        string chain = "=" + string.Join("+", Enumerable.Repeat("1", 5000));
        Check("long chain rejected", Sheet(new[] { "a" }, new[] { chain }).GetCell(0, 0), "#PARSE!");
        string minuses = "=" + new string('-', 100000) + "1";
        Check("unary chain rejected", Sheet(new[] { "a" }, new[] { minuses }).GetCell(0, 0), "#PARSE!");
    }

    static void Cycles()
    {
        var m = Sheet(new[] { "A", "B", "C", "D" },
            new[] { "=B+1", "=A+1", "=A", "=IF(1,5,A)" },
            new[] { "=A", "1", "=A+B", "" });
        Check("cycle A", m.GetCell(0, 0), "#CYCLE!");
        Check("cycle B", m.GetCell(0, 1), "#CYCLE!");
        Check("dependent of cycle", m.GetCell(0, 2), "#CYCLE!");
        Check("cycle message", m.GetCellError(0, 0), "Circular reference: A -> B -> A");
        Check("lazy IF never reaches the cycle", m.GetCell(0, 3), "5");
        Check("self reference", m.GetCell(1, 0), "#CYCLE!");
        Check("self reference message", m.GetCellError(1, 0), "Circular reference: A -> A");
        Check("other rows unaffected", m.GetCell(1, 2), "#CYCLE!"); // C = A+B, A is a self-cycle in this row

        // breaking the cycle heals the dependents
        m.SetCell(0, 1, "10");
        Check("healed A", m.GetCell(0, 0), "11");
        Check("healed C", m.GetCell(0, 2), "11");

        // three-way cycle path
        var t = Sheet(new[] { "X", "Y", "Z" }, new[] { "=Y", "=Z", "=X" });
        Check("3-cycle", t.GetCellError(0, 0), "Circular reference: X -> Y -> Z -> X");
    }

    static void Functions()
    {
        var m = Sheet(new[] { "n", "s", "e", "out" },
            new[] { "-3.5", "  hello   world ", "", "" },
            new[] { "1.005", "abc", "x", "" });
        string F(string f) { m.SetCell(0, 3, f); return m.GetCell(0, 3); }
        Check("ABS", F("=ABS(n)"), "3.5");
        Check("ROUND half away", F("=ROUND(n,0)"), "-4");
        Check("ROUND(1.005,2)", Sheet(new[] { "a", "b" }, new[] { "1.005", "=ROUND(a,2)" }).GetCell(0, 1), "1.01");
        Check("ROUND neg digits", F("=ROUND(1234.5,-2)"), "1200");
        Check("FLOOR", F("=FLOOR(n)"), "-4");
        Check("CEILING", F("=CEILING(n)"), "-3");
        Check("SQRT", F("=SQRT(16)"), "4");
        Check("POWER", F("=POWER(2,10)"), "1024");
        Check("MOD sign of divisor", F("=MOD(-1,3)"), "2");
        Check("MOD zero", F("=MOD(1,0)"), "#DIV/0!");
        Check("SUM skips blank", F("=SUM(1, e, 2)"), "3");
        Check("SUM text error", F("=SUM(1, s)"), "#VALUE!");
        Check("AVERAGE", F("=AVERAGE(1,2,3,4)"), "2.5");
        Check("AVERAGE none", F("=AVERAGE(e)"), "#DIV/0!");
        Check("MIN", F("=MIN(3,1,2)"), "1");
        Check("MAX", F("=MAX(3,1,2)"), "3");
        Check("IF true", F("=IF(1<2,\"y\",\"n\")"), "y");
        Check("IF false", F("=IF(2<1,\"y\",\"n\")"), "n");
        Check("IF no else", F("=IF(0,\"y\")"), "");
        Check("IF lazy", F("=IF(1,1,1/0)"), "1");
        Check("AND", F("=AND(1,1,0)"), "0");
        Check("OR", F("=OR(0,0,1)"), "1");
        Check("NOT", F("=NOT(0)"), "1");
        Check("ISBLANK", F("=ISBLANK(e)"), "1");
        Check("ISNUMBER lit", F("=ISNUMBER(n)"), "1");
        Check("ISNUMBER text", F("=ISNUMBER(s)"), "0");
        Check("ISERROR", F("=ISERROR(1/0)"), "1");
        Check("LEN", F("=LEN(\"abc\")"), "3");
        Check("UPPER", F("=UPPER(\"abC\")"), "ABC");
        Check("LOWER", F("=LOWER(\"abC\")"), "abc");
        Check("TRIM", F("=TRIM(s)"), "hello world");
        Check("LEFT", F("=LEFT(\"abcdef\",2)"), "ab");
        Check("LEFT default", F("=LEFT(\"abcdef\")"), "a");
        Check("RIGHT", F("=RIGHT(\"abcdef\",2)"), "ef");
        Check("RIGHT over", F("=RIGHT(\"abc\",10)"), "abc");
        Check("MID", F("=MID(\"abcdef\",2,3)"), "bcd");
        Check("MID past end", F("=MID(\"abc\",5,2)"), "");
        Check("MID start 0", F("=MID(\"abc\",0,2)"), "#VALUE!");
        Check("CONCAT", F("=CONCAT(\"a\",1,e,\"b\")"), "a1b");
        Check("VALUE", F("=VALUE(\" 12.5 \")+1"), "13.5");
        Check("VALUE bad", F("=VALUE(\"x\")"), "#VALUE!");
        Check("case-insensitive function", F("=abs(n)"), "3.5");
        Check("compare numeric", F("=2<10"), "1");
        Check("compare text ci", F("=\"A\"=\"a\""), "1");
        Check("compare text order", F("=\"10\"<\"9\""), "1");
        Check("compare ne", F("=1<>1"), "0");
        Check("compare !=", F("=1!=2"), "1");
        Check("compare blank=0", F("=e=0"), "1");
        Check("string escape quote", F("=\"say \"\"hi\"\"\""), "say \"hi\"");
        Check("whitespace tolerant", F("=  ABS (  n )  "), "3.5");
    }

    static void Rename()
    {
        var m = Sheet(new[] { "Qty", "Unit price", "Net", "Gross" },
            new[] { "3", "2", "=Qty * [Unit price]", "=[Net] + net + NET" },
            new[] { "1", "1", "5", "=ROUND(qty*[unit price],1)" });

        m.RenameColumn(1, "Price");
        Check("rename -> bare", m.GetSource(0, 2), "=Qty * Price");
        Check("rename row2", m.GetSource(1, 3), "=ROUND(qty*Price,1)");
        Check("untouched", m.GetSource(0, 3), "=[Net] + net + NET");
        Check("still computes", m.GetCell(0, 2), "6");

        m.RenameColumn(2, "Net total");
        Check("rename -> bracketed (all case variants)", m.GetSource(0, 3), "=[Net total] + [Net total] + [Net total]");
        Check("still computes 2", m.GetCell(0, 3), "18");

        m.RenameColumn(0, "Qty ]x");
        Check("bracket escape", m.GetSource(0, 2), "=[Qty ]]x] * Price");
        Check("bracket escape computes", m.GetCell(0, 2), "6");

        // function call names are not column references
        var f = Sheet(new[] { "SUM", "x" }, new[] { "1", "=SUM(SUM,1)" });
        Check("SUM column vs function", f.GetCell(0, 1), "2");
        f.RenameColumn(0, "Total");
        Check("rename keeps call", f.GetSource(0, 1), "=SUM(Total,1)");

        // renaming something nobody references changes nothing
        var n = Sheet(new[] { "a", "b" }, new[] { "1", "=a" });
        bool schemaChanged = false;
        n.StructureChanged += (_, e) => schemaChanged |= e.ColumnSchemaChanged;
        n.RenameColumn(1, "c");
        Check("rename unreferenced: not a schema change", schemaChanged, false);
        n.RenameColumn(0, "z");
        Check("rename referenced: schema change (clears undo)", schemaChanged, true);
        Check("rewritten", n.GetSource(0, 1), "=z");

        // an unterminated formula is left alone
        var bad = Sheet(new[] { "a", "b" }, new[] { "1", "=\"oops" });
        bad.RenameColumn(0, "z");
        Check("untokenizable formula left alone", bad.GetSource(0, 1), "=\"oops");

        // a rename can make a dangling name resolve
        var d = Sheet(new[] { "a", "b" }, new[] { "1", "=Qtty+1" });
        Check("dangling", d.GetCell(0, 1), "#NAME?");
        d.RenameColumn(0, "Qtty");
        Check("now resolves", d.GetCell(0, 1), "2");
    }

    static void Structure()
    {
        var m = Sheet(new[] { "A", "B", "C" }, new[] { "1", "2", "=A+B" }, new[] { "3", "4", "=A+B" }, new[] { "5", "6", "7" });
        Check("refs to A", m.CountFormulasReferencing(0), 2);
        Check("refs to C", m.CountFormulasReferencing(2), 0);

        m.InsertColumn(1, "X");
        Check("insert keeps formulas working", m.GetCell(0, 3), "3");
        Check("source unchanged by insert", m.GetSource(0, 3), "=A+B");

        m.RemoveColumn(2); // drop B
        Check("dropped column -> #NAME?", m.GetCell(0, 2), "#NAME?");
        Check("error detail", m.GetCellError(0, 2), "Unknown column 'B'");
        Check("source survives", m.GetSource(0, 2), "=A+B");
        m.InsertColumn(2, "B");
        Check("re-adding the name heals", m.GetCell(0, 3), "1");

        // case-insensitive fallback, exact preferred
        var c = Sheet(new[] { "a", "A", "r" }, new[] { "1", "2", "=A" }, new[] { "1", "2", "=a" }, new[] { "1", "2", "=[a]+A" });
        Check("exact A", c.GetCell(0, 2), "2");
        Check("exact a", c.GetCell(1, 2), "1");
        Check("both", c.GetCell(2, 2), "3");
        var ci = Sheet(new[] { "Qty", "r" }, new[] { "4", "=QTY*2" });
        Check("case-insensitive fallback", ci.GetCell(0, 1), "8");

        // row lines reflect displayed results
        var l = Sheet(new[] { "a", "b" }, new[] { "x", "=\"p\"||A||\"q\"" });
        Check("single line", l.GetRowLines(0), 1);
        l.SetCell(0, 0, "1\n2\n3");
        Check("A has 3 lines", l.GetRowLines(0), 3);
        var multi = Sheet(new[] { "a", "b" }, new[] { "1", "=\"x\"" });
        multi.SetCell(0, 1, "=A||\"\n\"||A");
        Check("result with a newline is 2 lines", multi.GetRowLines(0), 2);
        multi.SetCell(0, 1, "=A\n+1");
        Check("newline in the formula source does not make the row taller", multi.GetRowLines(0), 1);
    }

    static void Custom()
    {
        var m = Sheet(new[] { "price", "cost", "m", "r" },
            new[] { "10", "6", "=Margin(price, cost)", "=Half(Margin(price,cost))" });
        var problems = m.SetFunctionDefinitions(new[]
        {
            KeyValuePair.Create("Margin", "price, cost => (price - cost) / price"),
            KeyValuePair.Create("Half", "(x) => x / 2"),
        });
        Check("no problems", problems.Count, 0);
        Check("custom call", m.GetCell(0, 2), "0.4");
        Check("nested call", m.GetCell(0, 3), "0.2");
        Check("definitions sorted", string.Join(",", m.FunctionDefinitions.Select(d => d.Key)), "Half,Margin");

        // params shadow columns: a function body cannot see columns
        problems = m.SetFunctionDefinitions(new[]
        {
            KeyValuePair.Create("Bad", "x => x + price"),
            KeyValuePair.Create("Syntax", "x => x +"),
            KeyValuePair.Create("NoArrow", "x + 1"),
            KeyValuePair.Create("ABS", "x => x"),
            KeyValuePair.Create("1bad", "x => x"),
            KeyValuePair.Create("Ping", "x => Pong(x)"),
            KeyValuePair.Create("Pong", "x => Ping(x)"),
            KeyValuePair.Create("Self", "x => Self(x)"),
            KeyValuePair.Create("Arity", "x => ABS(x, x)"),
            KeyValuePair.Create("Unknown", "x => Missing(x)"),
            KeyValuePair.Create("Dup", "x, X => x"),
            KeyValuePair.Create("Fine", " => 42"),
        });
        string all = string.Join("\n", problems);
        Check("param-only bodies", all.Contains("Function 'Bad': 'price' is not a parameter"), true);
        Check("syntax problem", all.Contains("Function 'Syntax':"), true);
        Check("no arrow", all.Contains("Function 'NoArrow': Expected 'parameters => expression'"), true);
        Check("builtin collision", all.Contains("Function 'ABS': the name is already a built-in function"), true);
        Check("bad name", all.Contains("Function '1bad':"), true);
        Check("recursion (mutual)", all.Contains("recursive call chain (Ping -> Pong -> Ping)"), true);
        Check("recursion (self)", all.Contains("recursive call chain (Self -> Self)"), true);
        Check("builtin arity in body", all.Contains("Function 'Arity': ABS expects 1 argument(s) but is given 2"), true);
        Check("unknown callee", all.Contains("Function 'Unknown': it calls the unknown function 'Missing'"), true);
        Check("dup params", all.Contains("Function 'Dup': The parameter 'X' is listed twice"), true);
        Check("zero-arg function ok", all.Contains("Function 'Fine'"), false);

        var s = Sheet(new[] { "a", "r" },
            new[] { "1", "=Ping(a)" }, new[] { "1", "=Bad(a)" }, new[] { "1", "=Fine()" }, new[] { "1", "=Fine(1)" }, new[] { "1", "=Self(1)" });
        s.SetFunctionDefinitions(new[]
        {
            KeyValuePair.Create("Bad", "x => x + price"),
            KeyValuePair.Create("Ping", "x => Pong(x)"),
            KeyValuePair.Create("Pong", "x => Ping(x)"),
            KeyValuePair.Create("Self", "x => Self(x)"),
            KeyValuePair.Create("Fine", " => 42"),
        });
        Check("calling recursive", s.GetCell(0, 1), "#NAME?");
        Check("calling invalid", s.GetCell(1, 1), "#NAME?");
        Check("zero-arg call", s.GetCell(2, 1), "42");
        Check("wrong arg count", s.GetCell(3, 1), "#VALUE!");
        Check("self recursion call", s.GetCell(4, 1), "#NAME?");
        Check("all definitions preserved", s.FunctionDefinitions.Count, 5);

        // errors passed as arguments reach the body
        var e = Sheet(new[] { "a", "r" }, new[] { "1", "=Safe(1/0)" });
        e.SetFunctionDefinitions(new[] { KeyValuePair.Create("Safe", "x => IFERROR(x, -1)") });
        Check("IFERROR inside function", e.GetCell(0, 1), "-1");

        // defining a function after the formulas exist repaints them
        var late = Sheet(new[] { "a", "r" }, new[] { "2", "=Dbl(a)" });
        Check("before definition", late.GetCell(0, 1), "#NAME?");
        int events = 0;
        late.StructureChanged += (_, _) => events++;
        late.SetFunctionDefinitions(new[] { KeyValuePair.Create("Dbl", "x => x * 2") });
        Check("after definition", late.GetCell(0, 1), "4");
        Check("structure event raised", events > 0, true);
    }

    static void Events()
    {
        var m = Sheet(new[] { "A", "B" }, new[] { "1", "=A" });
        var seen = new List<(int, int)>();
        m.CellChanged += (_, e) => seen.Add((e.Row, e.Column));
        m.SetCell(0, 0, "2");
        m.SetCell(0, 0, "2");
        Check("one event per real change", seen.Count, 1);
        Check("event cell", seen[0], (0, 0));
        Check("dependent updated", m.GetCell(0, 1), "2");

        // typing a formula into a literal cell and back
        m.SetCell(0, 0, "=B");   // A = B, B = A -> cycle
        Check("new cycle by edit", m.GetCell(0, 0), "#CYCLE!");
        m.SetCell(0, 0, "7");
        Check("cycle gone", m.GetCell(0, 1), "7");

        // newlines in source are normalized and don't break evaluation
        m.SetCell(0, 1, "=A\r\n+1");
        Check("multi-line formula source", m.GetCell(0, 1), "8");
        Check("normalized newline", m.GetSource(0, 1), "=A\n+1");

        // many rows stay fast and independent
        var big = new GridModel();
        big.AddColumn("A"); big.AddColumn("B"); big.AddColumn("C");
        big.BeginUpdate();
        for (int i = 0; i < 50000; i++) big.AddRow(i.ToString(), (i * 2).ToString(), "=A+B");
        big.EndUpdate();
        Check("big first", big.GetCell(0, 2), "0");
        Check("big last", big.GetCell(49999, 2), "149997");
    }

    // ═══════════════════════════ analytic functions ═══════════════════════════

    // Region  Amount
    // East    10
    // West     5
    // East    20
    // West    15
    // East     5
    static GridModel Sales() => Sheet(new[] { "Region", "Amount", "out" },
        new[] { "East", "10", "" }, new[] { "West", "5", "" }, new[] { "East", "20", "" },
        new[] { "West", "15", "" }, new[] { "East", "5", "" });

    /// <summary>Puts the formula in every row of a column and returns the column as displayed, joined with '|'.</summary>
    static string Col(GridModel m, string formula, int col = 2)
    {
        for (int r = 0; r < m.RowCount; r++) m.SetCell(r, col, formula);
        return string.Join("|", Enumerable.Range(0, m.RowCount).Select(r => m.GetCell(r, col)));
    }

    static void AnalyticBasics()
    {
        var m = Sales();
        Check("RUNNING_SUM", Col(m, "=RUNNING_SUM(Amount)"), "10|15|35|50|55");
        Check("RUNNING_AVG", Col(m, "=RUNNING_AVG(Amount)"), "10|7.5|11.6666666666667|12.5|11");
        Check("RUNNING_MIN", Col(m, "=RUNNING_MIN(Amount)"), "10|5|5|5|5");
        Check("RUNNING_MAX", Col(m, "=RUNNING_MAX(Amount)"), "10|10|20|20|20");
        Check("RUNNING_COUNT", Col(m, "=RUNNING_COUNT(Amount)"), "1|2|3|4|5");
        Check("COLUMN_SUM", Col(m, "=COLUMN_SUM(Amount)"), "55|55|55|55|55");
        Check("COLUMN_AVG", Col(m, "=COLUMN_AVG(Amount)"), "11|11|11|11|11");
        Check("COLUMN_MIN", Col(m, "=COLUMN_MIN(Amount)"), "5|5|5|5|5");
        Check("COLUMN_MAX", Col(m, "=COLUMN_MAX(Amount)"), "20|20|20|20|20");
        Check("COLUMN_COUNT", Col(m, "=COLUMN_COUNT(Amount)"), "5|5|5|5|5");
        Check("share of total", Col(m, "=ROUND(Amount / COLUMN_SUM(Amount), 4)"), "0.1818|0.0909|0.3636|0.2727|0.0909");

        Check("LAG", Col(m, "=LAG(Amount)"), "|10|5|20|15");
        Check("LAG default", Col(m, "=LAG(Amount, 1, 0)"), "0|10|5|20|15");
        Check("LAG 2", Col(m, "=LAG(Amount, 2)"), "||10|5|20");
        Check("LAG 0 is this row", Col(m, "=LAG(Amount, 0)"), "10|5|20|15|5");
        Check("LAG default is evaluated per row", Col(m, "=LAG(Amount, 1, Amount)"), "10|10|5|20|15");
        Check("LEAD", Col(m, "=LEAD(Amount)"), "5|20|15|5|");
        Check("LEAD 2", Col(m, "=LEAD(Amount, 2)"), "20|15|5||");
        Check("LEAD default", Col(m, "=LEAD(Amount, 1, -1)"), "5|20|15|5|-1");
        Check("difference from previous", Col(m, "=Amount - LAG(Amount, 1, 0)"), "10|-5|15|-5|-10");
        Check("FIRST", Col(m, "=FIRST(Amount)"), "10|10|10|10|10");
        Check("LAST", Col(m, "=LAST(Amount)"), "5|5|5|5|5");
        Check("ROW_NUMBER", Col(m, "=ROW_NUMBER()"), "1|2|3|4|5");
        Check("ROW_COUNT", Col(m, "=ROW_COUNT()"), "5|5|5|5|5");

        Check("MOVING_AVG 2", Col(m, "=MOVING_AVG(Amount, 2)"), "10|7.5|12.5|17.5|10");
        Check("MOVING_SUM 3", Col(m, "=MOVING_SUM(Amount, 3)"), "10|15|35|40|40");
        Check("MOVING_MAX 2", Col(m, "=MOVING_MAX(Amount, 2)"), "10|10|20|20|15");
        Check("MOVING_MIN 2", Col(m, "=MOVING_MIN(Amount, 2)"), "10|5|5|15|5");
        Check("MOVING_COUNT 2", Col(m, "=MOVING_COUNT(Amount, 2)"), "1|2|2|2|2");
        Check("MOVING 1 is the value itself", Col(m, "=MOVING_SUM(Amount, 1)"), "10|5|20|15|5");
        Check("MOVING wider than the table", Col(m, "=MOVING_SUM(Amount, 100)"), "10|15|35|50|55");

        Check("RANK (largest first)", Col(m, "=RANK(Amount)"), "3|4|1|2|4");
        Check("RANK ascending", Col(m, "=RANK(Amount, 1)"), "3|1|5|4|1");
        Check("RANK order 0 is descending", Col(m, "=RANK(Amount, 0)"), "3|4|1|2|4");

        // the argument is an expression, evaluated on every row
        Check("expression argument", Col(m, "=RUNNING_SUM(Amount * 2)"), "20|30|70|100|110");
        Check("analytic of an analytic", Col(m, "=RUNNING_SUM(LAG(Amount, 1, 0))"), "0|10|15|35|50");
        Check("row-local formula over an analytic", Col(m, "=RUNNING_SUM(Amount) * 2"), "20|30|70|100|110");
        Check("analytic in a branch", Col(m, "=IF(Amount > 8, RUNNING_SUM(Amount), -1)"), "10|-1|35|50|-1");
        Check("analytic as a custom function's argument", Do(() =>
        {
            m.SetFunctionDefinitions(new[] { KeyValuePair.Create("Half", "x => x / 2") });
            var text = Col(m, "=Half(RUNNING_SUM(Amount))");
            m.SetFunctionDefinitions(Array.Empty<KeyValuePair<string, string>>());
            return text;
        }), "5|7.5|17.5|25|27.5");
        Check("case-insensitive names", Col(m, "=running_sum(Amount)"), "10|15|35|50|55");

        // a column of formulas feeding an analytic, and a column feeding off one
        var chain = Sheet(new[] { "Amount", "Twice", "Total", "Share" },
            new[] { "10", "=Amount*2", "=RUNNING_SUM(Twice)", "=ROUND(Twice / Total, 3)" },
            new[] { "30", "=Amount*2", "=RUNNING_SUM(Twice)", "=ROUND(Twice / Total, 3)" },
            new[] { "60", "=Amount*2", "=RUNNING_SUM(Twice)", "=ROUND(Twice / Total, 3)" });
        Check("analytic over a formula column", string.Join("|", Enumerable.Range(0, 3).Select(r => chain.GetCell(r, 2))), "20|80|200");
        Check("formula over an analytic column", string.Join("|", Enumerable.Range(0, 3).Select(r => chain.GetCell(r, 3))), "1|0.75|0.6");

        // an empty table is fine
        var empty = Sheet(new[] { "a", "b" });
        Check("no rows, no problem", empty.RowCount, 0);
    }

    static void AnalyticPartitions()
    {
        var m = Sales();
        Check("RUNNING_SUM BY", Col(m, "=RUNNING_SUM(Amount BY Region)"), "10|5|30|20|35");
        Check("RUNNING_COUNT BY", Col(m, "=RUNNING_COUNT(Amount BY Region)"), "1|1|2|2|3");
        Check("RUNNING_MAX BY", Col(m, "=RUNNING_MAX(Amount BY Region)"), "10|5|20|15|20");
        Check("COLUMN_SUM BY", Col(m, "=COLUMN_SUM(Amount BY Region)"), "35|20|35|20|35");
        Check("COLUMN_AVG BY", Col(m, "=COLUMN_AVG(Amount BY Region)"), "11.6666666666667|10|11.6666666666667|10|11.6666666666667");
        Check("share within region", Col(m, "=ROUND(Amount / COLUMN_SUM(Amount BY Region), 3)"), "0.286|0.25|0.571|0.75|0.143");
        Check("LAG BY", Col(m, "=LAG(Amount BY Region)"), "||10|5|20");
        Check("LAG with default BY", Col(m, "=LAG(Amount, 1, -1 BY Region)"), "-1|-1|10|5|20");
        Check("LEAD BY", Col(m, "=LEAD(Amount BY Region)"), "20|15|5||");
        Check("ROW_NUMBER BY", Col(m, "=ROW_NUMBER(BY Region)"), "1|1|2|2|3");
        Check("ROW_COUNT BY", Col(m, "=ROW_COUNT(BY Region)"), "3|2|3|2|3");
        Check("FIRST BY", Col(m, "=FIRST(Amount BY Region)"), "10|5|10|5|10");
        Check("LAST BY", Col(m, "=LAST(Amount BY Region)"), "5|15|5|15|5");
        Check("RANK BY", Col(m, "=RANK(Amount BY Region)"), "2|2|1|1|3");
        Check("RANK ascending BY", Col(m, "=RANK(Amount, 1 BY Region)"), "2|1|3|2|1");
        Check("MOVING_SUM BY", Col(m, "=MOVING_SUM(Amount, 2 BY Region)"), "10|5|30|20|25");
        // (Amount > 8) is true for rows 0,2,3 and false for rows 1,4
        Check("BY a computed key", Col(m, "=RUNNING_SUM(Amount BY Amount > 8)"), "10|5|30|45|10");
        Check("BY is case-insensitive for keys", Do(() =>
        {
            var t = Sheet(new[] { "k", "v", "out" }, new[] { "a", "1", "" }, new[] { "A", "2", "" }, new[] { "b", "4", "" });
            return Col(t, "=RUNNING_SUM(v BY k)");
        }), "1|3|4");
        Check("lowercase by", Col(m, "=running_sum(Amount by Region)"), "10|5|30|20|35");

        // blank keys group together; numbers group by value
        var keys = Sheet(new[] { "k", "v", "out" },
            new[] { "", "1", "" }, new[] { "x", "2", "" }, new[] { "", "3", "" }, new[] { "1", "4", "" }, new[] { "1.0", "5", "" });
        Check("blank keys, numeric keys", Col(keys, "=RUNNING_SUM(v BY k)"), "1|2|4|4|9");

        // a key that is an error excludes that row from every partition
        var bad = Sheet(new[] { "Region", "Amount", "out" },
            new[] { "East", "10", "" }, new[] { "=1/0", "5", "" }, new[] { "East", "20", "" }, new[] { "West", "15", "" }, new[] { "East", "5", "" });
        Check("error key", Col(bad, "=RUNNING_SUM(Amount BY Region)"), "10|#DIV/0!|30|15|35");
        Check("error key does not poison ROW_NUMBER", Col(bad, "=ROW_NUMBER(BY Region)"), "1|#DIV/0!|2|1|3");
    }

    static void AnalyticEdgeCases()
    {
        // blanks are skipped, text that is not a number is an error from there on
        var m = Sheet(new[] { "Amount", "out" },
            new[] { "1", "" }, new[] { "", "" }, new[] { "2", "" }, new[] { "x", "" }, new[] { "3", "" });
        Check("blank is skipped", Col(m, "=RUNNING_SUM(Amount)", 1), "1|1|3|#VALUE!|#VALUE!");
        Check("error detail", m.GetCellError(3, 1), "'x' is not a number");
        Check("RUNNING_COUNT counts text", Col(m, "=RUNNING_COUNT(Amount)", 1), "1|1|2|3|4");
        Check("COLUMN_COUNT counts text", Col(m, "=COLUMN_COUNT(Amount)", 1), "4|4|4|4|4");
        Check("RUNNING_AVG until the text", Col(m, "=RUNNING_AVG(Amount)", 1), "1|1|1.5|#VALUE!|#VALUE!");
        Check("LAG passes text through", Col(m, "=LAG(Amount)", 1), "|1||2|x");
        Check("MOVING_SUM windows touching the text", Col(m, "=MOVING_SUM(Amount, 2)", 1), "1|1|2|#VALUE!|#VALUE!");

        var lead = Sheet(new[] { "Amount", "out" }, new[] { "" }.Concat(new[] { "" }).Select(x => new[] { x, "" }).Append(new[] { "5", "" }).ToArray());
        Check("RUNNING_AVG with leading blanks", Col(lead, "=RUNNING_AVG(Amount)", 1), "||5");
        Check("RUNNING_MIN with leading blanks", Col(lead, "=RUNNING_MIN(Amount)", 1), "||5");
        Check("RUNNING_SUM with leading blanks", Col(lead, "=RUNNING_SUM(Amount)", 1), "0|0|5");
        Check("RANK skips blanks", Col(lead, "=RANK(Amount)", 1), "||1");

        // an error value in the middle
        var e = Sheet(new[] { "Amount", "out" },
            new[] { "10", "" }, new[] { "5", "" }, new[] { "=1/0", "" }, new[] { "15", "" }, new[] { "5", "" });
        Check("RUNNING_SUM after an error", Col(e, "=RUNNING_SUM(Amount)", 1), "10|15|#DIV/0!|#DIV/0!|#DIV/0!");
        Check("COLUMN_SUM with an error", Col(e, "=COLUMN_SUM(Amount)", 1), "#DIV/0!|#DIV/0!|#DIV/0!|#DIV/0!|#DIV/0!");
        Check("LAG passes the error on", Col(e, "=LAG(Amount)", 1), "|10|5|#DIV/0!|15");
        Check("MOVING window moves past the error", Col(e, "=MOVING_SUM(Amount, 2)", 1), "10|15|#DIV/0!|#DIV/0!|20");
        Check("RANK of an error row", Col(e, "=RANK(Amount)", 1), "2|3|#DIV/0!|1|3");
        Check("IFERROR around an analytic", Col(e, "=IFERROR(RUNNING_SUM(Amount), -1)", 1), "10|15|-1|-1|-1");

        // negative zero and sums that must not drift
        var d = Sheet(new[] { "v", "out" }, Enumerable.Range(0, 10).Select(_ => new[] { "0.1", "" }).ToArray());
        Check("ten tenths", Col(d, "=RUNNING_SUM(v)", 1).Split('|')[9], "1");
        var big = Sheet(new[] { "v", "out" },
            new[] { "1e16", "" }, new[] { "1", "" }, new[] { "-1e16", "" }, new[] { "2", "" }, new[] { "3", "" });
        Check("window forgets the big value", Col(big, "=MOVING_SUM(v, 2)", 1).Split('|')[4], "5");

        // a table that mixes analytic and literal cells in the same column
        var mixed = Sheet(new[] { "Amount", "Total" },
            new[] { "10", "=RUNNING_SUM(Amount)" }, new[] { "5", "99" }, new[] { "20", "=RUNNING_SUM(Amount)" });
        Check("literal among analytic cells", string.Join("|", Enumerable.Range(0, 3).Select(r => mixed.GetCell(r, 1))), "10|99|35");

        // wrong arguments are errors with an explanation, not crashes
        var w = Sales();
        Check("no argument", Col(w, "=RUNNING_SUM()"), "#VALUE!|#VALUE!|#VALUE!|#VALUE!|#VALUE!");
        Check("no argument, detail", w.GetCellError(0, 2), "RUNNING_SUM expects 1 argument(s) but got 0. Usage: RUNNING_SUM(expr [BY key] [ORDER BY key])");
        Check("too many", Col(w, "=ROW_NUMBER(1)").StartsWith("#VALUE!"), true);
        Check("too many, detail", w.GetCellError(0, 2), "ROW_NUMBER expects 0 argument(s) but got 1. Usage: ROW_NUMBER([BY key] [ORDER BY key])");
        Col(w, "=LAG(Amount, Amount)");
        Check("offset must be literal", w.GetCellError(0, 2)!.StartsWith("The offset of LAG must be a whole number"), true);
        Col(w, "=LAG(Amount, -1)");
        Check("offset can't be negative", w.GetCell(0, 2), "#VALUE!");
        Col(w, "=LAG(Amount, 1.5)");
        Check("offset must be whole", w.GetCell(0, 2), "#VALUE!");
        Col(w, "=MOVING_SUM(Amount, 0)");
        Check("window at least 1", w.GetCellError(0, 2)!.StartsWith("The window size of MOVING_SUM"), true);
        Col(w, "=MOVING_SUM(Amount)");
        Check("window is required", w.GetCell(0, 2), "#VALUE!");
        Col(w, "=RANK(Amount, Amount)");
        Check("rank order must be literal", w.GetCell(0, 2), "#VALUE!");
        Col(w, "=ABS(Amount BY Region)");
        Check("BY on a non-analytic", w.GetCellError(0, 2), "BY can only be used with analytic functions such as RUNNING_SUM, not with ABS");
        Check("+1 offset literal is fine", Col(w, "=LAG(Amount, +1)"), "|10|5|20|15");
    }

    static void AnalyticCycles()
    {
        // an analytic can't depend on the very column it computes
        var m = Sales();
        Check("RUNNING_SUM of itself", Col(m, "=RUNNING_SUM(out)"), "#CYCLE!|#CYCLE!|#CYCLE!|#CYCLE!|#CYCLE!");
        Check("cycle explains itself", m.GetCellError(0, 2), "Circular reference through RUNNING_SUM() in column 'out': its argument depends on its own result");

        // indirectly: Q feeds the total, and Q reads the total
        var q = Sheet(new[] { "Q", "Total" },
            new[] { "=Total*0+1", "=RUNNING_SUM(Q)" }, new[] { "=Total*0+1", "=RUNNING_SUM(Q)" });
        Check("indirect cycle (analytic column)", q.GetCell(0, 1), "#CYCLE!");
        Check("indirect cycle (feeding column)", q.GetCell(0, 0), "#CYCLE!");

        // the same analytic over an unrelated column is fine, even when another column is in a cycle
        var ok = Sheet(new[] { "A", "B", "C", "Total" },
            new[] { "1", "=C", "=B", "=RUNNING_SUM(A)" }, new[] { "2", "=C", "=B", "=RUNNING_SUM(A)" });
        Check("healthy analytic next to a row-local cycle", ok.GetCell(1, 3), "3");
        Check("row-local cycle still reported", ok.GetCell(0, 1), "#CYCLE!");

        // the cycle goes away when the loop is broken
        Col(m, "=RUNNING_SUM(Amount)");
        Check("healed", m.GetCell(4, 2), "55");

        // a custom function may use analytic functions, but BY and built-in names are still restricted
        var f = Sales();
        var problems = f.SetFunctionDefinitions(new[]
        {
            KeyValuePair.Create("Bad", "x => x + RUNNING_SUM(x)"),
            KeyValuePair.Create("AlsoBad", "x => ABS(x BY x)"),
            KeyValuePair.Create("LAG", "x => x"),
        });
        string all = string.Join("\n", problems);
        Check("custom function can use analytics", all.Contains("Function 'Bad'"), false);
        Check("custom function can't use BY", all.Contains("Function 'AlsoBad': BY can only be used with analytic functions, not with ABS"), true);
        Check("custom function can't take an analytic's name", all.Contains("Function 'LAG': the name is already a built-in function"), true);
    }

    static string Shown(GridModel g, int col) => string.Join("|", Enumerable.Range(0, g.RowCount).Select(r => g.GetCell(r, col)));

    /// <summary>ORDER BY: the order of the rows is said in the formula, not taken from the table.</summary>
    static void RowOrder()
    {
        // Stored in no useful order; by day the amounts are 5, 10, 20, 40.
        GridModel Days() => Sheet(new[] { "Day", "Amount", "out", "Region" },
            new[] { "Day 10", "20", "", "E" }, new[] { "Day 2", "10", "", "W" }, new[] { "Day 11", "40", "", "W" }, new[] { "Day 1", "5", "", "E" });
        var m = Days();
        Check("order: LAG", Col(m, "=LAG(Amount ORDER BY Day)"), "10|5|20|");
        Check("order: LEAD", Col(m, "=LEAD(Amount ORDER BY Day)"), "40|20||10");
        Check("order: descending", Col(m, "=LAG(Amount ORDER BY Day DESC)"), "40|20||10");
        Check("order: ascending said", Col(m, "=lag(Amount order by Day asc)"), "10|5|20|");
        Check("order: with a default", Col(m, "=LAG(Amount, 2, -1 ORDER BY Day)"), "5|-1|10|-1");
        Check("order: within groups", Col(m, "=LAG(Amount, 1, 0 BY Region ORDER BY Day)"), "5|0|10|0");
        Check("order: RUNNING_SUM", Col(m, "=RUNNING_SUM(Amount ORDER BY Day)"), "35|15|75|5");
        Check("order: MOVING_SUM", Col(m, "=MOVING_SUM(Amount, 2 ORDER BY Day)"), "30|15|60|5");
        Check("order: FIRST", Col(m, "=FIRST(Amount ORDER BY Day)"), "5|5|5|5");
        Check("order: LAST", Col(m, "=LAST(Amount BY Region ORDER BY Day)"), "20|40|40|20");
        Check("order: ROW_NUMBER", Col(m, "=ROW_NUMBER(ORDER BY Day)"), "3|2|4|1");
        Check("order: ROW_NUMBER within groups", Col(m, "=ROW_NUMBER(BY Region ORDER BY Day)"), "2|1|2|1");
        Check("order: an expression", Col(m, "=ROW_NUMBER(ORDER BY -Amount)"), "2|3|1|4");
        Check("order: several keys", Col(m, "=ROW_NUMBER(ORDER BY Region DESC, Day)"), "4|1|2|3");

        // What goes before what.
        string Rank(string direction, params string[] keys)
        {
            var g = new GridModel();
            g.AddColumn("K"); g.AddColumn("N");
            foreach (string key in keys) g.AddRow(key, $"=ROW_NUMBER(ORDER BY K{direction})");
            return Shown(g, 1);
        }
        Check("order: numbers, text, then blanks", Rank("", "", "b", "10", "a", "9"), "5|4|2|3|1");
        Check("order: blanks stay last descending", Rank(" DESC", "", "b", "10", "a", "9"), "5|1|3|2|4");
        Check("order: dates of any century", Rank("", "2025-01-03", "1899-05-01", "=DATE(2024, 1, 1)"), "3|1|2");
        Check("order: equal rows keep the table's order", Rank("", "a", "A", "a"), "1|2|3");
        Check("order: equal rows, descending too", Rank(" DESC", "a", "A", "a"), "1|2|3");
        var bad = Sheet(new[] { "K", "V", "out" }, new[] { "2", "b", "" }, new[] { "=1/0", "x", "" }, new[] { "1", "a", "" });
        Check("order: a row whose key is an error is left out", Col(bad, "=LAG(V ORDER BY K)"), "a|#DIV/0!|");
        Check("order: and from totals", Col(bad, "=RUNNING_COUNT(V ORDER BY K)"), "2|#DIV/0!|1");

        // Where it makes no difference it is refused, not ignored.
        Col(m, "=RANK(Amount ORDER BY Day)");
        Check("order: not for RANK", m.GetCellError(0, 2)!.StartsWith("RANK gives the same answer whatever order the rows are in, so it can't take ORDER BY."), true);
        Col(m, "=COLUMN_SUM(Amount ORDER BY Day)");
        Check("order: not for totals", m.GetCell(0, 2), "#VALUE!");
        Col(m, "=ABS(Amount ORDER BY Day)");
        Check("order: not for ordinary functions", m.GetCellError(0, 2), "ORDER BY can only be used with analytic functions such as LAG, not with ABS");
        Col(m, "=LAG(Amount ORDER BY Day BY Region)");
        Check("order: BY comes first", m.GetCellError(0, 2)!.StartsWith("BY goes before ORDER BY"), true);
        Col(m, "=LAG(Amount ORDER BY)");
        Check("order: needs a key", m.GetCell(0, 2), "#PARSE!");

        // ORDER, ASC and DESC are still fine names for columns.
        var names = Sheet(new[] { "Order", "Desc", "out" }, new[] { "3", "2", "" }, new[] { "1", "1", "" }, new[] { "2", "1", "" });
        Check("column Order, grouped", Col(names, "=RUNNING_SUM(Order BY Desc)"), "3|1|3");
        Check("column Order, ordered by itself", Col(names, "=LAG(Order ORDER BY Order)"), "2||1");
        Check("column Desc, descending", Col(names, "=ROW_NUMBER(ORDER BY Desc DESC, Order DESC)"), "1|3|2");
        Check("column Order as a key", Col(names, "=RUNNING_COUNT(1 BY Order)"), "1|1|1");
        Check("columns in ordinary formulas", Col(names, "=Order + Desc"), "5|2|3");
        names.SetCell(0, 2, "=LAG(Order BY Desc ORDER BY Order DESC, Desc)");
        names.RenameColumn(0, "Seq no");
        Check("rename: columns, not keywords", names.GetSource(0, 2), "=LAG([Seq no] BY Desc ORDER BY [Seq no] DESC, Desc)");
        names.RenameColumn(1, "Dir");
        Check("rename: the direction is a keyword", names.GetSource(0, 2), "=LAG([Seq no] BY Dir ORDER BY [Seq no] DESC, Dir)");

        // Through custom functions, which can take the order as an argument.
        var f = Days();
        f.SetFunctionDefinitions(new[] { KeyValuePair.Create("Since", "x, order => x - LAG(x, 1, x ORDER BY order)") });
        Check("order: as an argument", Col(f, "=Since(Amount, Day)"), "10|5|20|0");
        Check("order: refused in a definition", string.Join("", f.SetFunctionDefinitions(new[] { KeyValuePair.Create("F", "x => COLUMN_SUM(x ORDER BY x)") }))
            .Contains("can't take ORDER BY"), true);

        // Which formulas depend on how the rows are stored.
        string Stored(string formula, string? definition = null)
        {
            var g = Days();
            if (definition != null) g.SetFunctionDefinitions(new[] { KeyValuePair.Create("Fn", definition) });
            g.SetCell(1, 2, formula);
            return string.Join(",", g.FunctionsInTableOrder());
        }
        Check("table order: said in the formula", Stored("=LAG(Amount ORDER BY Day) + COLUMN_SUM(Amount) + RANK(Amount)"), "");
        Check("table order: not said", Stored("=RUNNING_SUM(Amount) - LAG(Amount BY Region)"), "LAG,RUNNING_SUM");
        Check("table order: inside a custom function", Stored("=Fn(Amount)", "x => x - LAG(x)"), "LAG");
    }

    /// <summary>LAG and LEAD on a column that builds on its own results in other rows.</summary>
    static void Recurrences()
    {
        const string Step = "=LAG(Value ORDER BY Period) - LAG(Depreciation ORDER BY Period)";
        GridModel Table(IEnumerable<int> years, string step = Step) =>
            Sheet(new[] { "Period", "Value", "Depreciation", "Gift to" }, years.Select(y =>
                new[] { "Year " + y, y == 1 ? "1000" : step, "=Value * 0.2", "" }).ToArray());

        // Declining balance: each value is the last one less its depreciation.
        var d = Table(Enumerable.Range(1, 11));
        Check("recurrence: last row, asked for first", d.GetCell(10, 1), "107.3741824");
        Check("recurrence: values", Shown(d, 1).StartsWith("1000|800|640|512|409.6|"), true);
        Check("recurrence: the column it goes through", Shown(d, 2).StartsWith("200|160|128|102.4|"), true);

        // The rows can be anywhere: sorted by whom a gift goes to, say.
        var gifts = Table(new[] { 3, 5, 1, 6, 2, 4 });
        Check("recurrence: stored in another order", Shown(gifts, 1), "640|409.6|1000|327.68|800|512");
        gifts.View.Sort(0, true);
        Check("recurrence: sorting the grid changes nothing", Shown(gifts, 1), "640|409.6|1000|327.68|800|512");

        d.SetCell(0, 1, "2000");
        Check("recurrence: an edit runs down the column", d.GetCell(2, 1), "1280");
        d.SetCell(2, 1, "100");
        Check("recurrence: a typed value takes over from there", string.Join("|", Enumerable.Range(1, 3).Select(r => d.GetCell(r, 1))), "1600|100|80");
        d.SetCell(2, 1, "x");
        Check("recurrence: an error runs down, not up", string.Join("|", Enumerable.Range(1, 3).Select(r => d.GetCell(r, 1))), "1600|x|#VALUE!");
        d.RenameColumn(0, "Year no");
        Check("recurrence: still works after a rename", d.GetCell(1, 1), "1600");

        // The same through a column formula, which the first row overrides with its own value.
        var rule = Sheet(new[] { "Period", "Value" }, new[] { "1", "1000" }, new[] { "2", "" }, new[] { "3", "" });
        rule.SetColumnRules(1, "=LAG(Value ORDER BY Period) / 2", null);
        Check("recurrence: column formula", Shown(rule, 1), "1000|500|250");

        var m = Sheet(new[] { "Region", "Amount", "out", "Seq" },
            new[] { "East", "10", "", "1" }, new[] { "West", "5", "", "2" }, new[] { "East", "20", "", "3" },
            new[] { "West", "15", "", "4" }, new[] { "East", "5", "", "5" });
        Check("recurrence: running balance", Col(m, "=LAG(out, 1, 0 ORDER BY Seq) + Amount"), "10|15|35|50|55");
        Check("recurrence: per group", Col(m, "=LAG(out, 1, 0 BY Region ORDER BY Seq) + Amount"), "10|5|30|20|35");
        Check("recurrence: further back (Fibonacci)", Col(m, "=LAG(out, 1, 1 ORDER BY Seq) + LAG(out, 2, 0 ORDER BY [seq])"), "1|1|2|3|5");
        Check("recurrence: inside an expression", Col(m, "=LAG(out * 2, 1, 1 ORDER BY Seq)"), "1|2|4|8|16");
        Check("recurrence: backwards with LEAD", Col(m, "=LEAD(out, 1, 0 ORDER BY Seq) + Amount"), "55|45|40|20|5");
        Check("recurrence: backwards with DESC", Col(m, "=LAG(out, 1, 0 ORDER BY Seq DESC) + Amount"), "55|45|40|20|5");
        m.SetFunctionDefinitions(new[] { KeyValuePair.Create("Grow", "x, rate, order => LAG(x, 1, 100 ORDER BY order) * (1 + rate)") });
        Check("recurrence: through a custom function", Col(m, "=Grow(out, 1, Seq)"), "200|400|800|1600|3200");
        m.InsertColumn(4, "Total");
        Check("recurrence: total of the result", Do(() => { m.SetCell(0, 4, "=COLUMN_SUM(out)"); return m.GetCell(0, 4); }), "6200");

        // Without ORDER BY it isn't said which row is the previous one, and a wrong guess would run down the column.
        const string Cycles = "#CYCLE!|#CYCLE!|#CYCLE!|#CYCLE!|#CYCLE!";
        Check("no order: refused", Col(m, "=LAG(out, 1, 0) + Amount"), Cycles);
        Check("no order: says what to do", m.GetCellError(0, 2),
            "LAG() in column 'out' builds on its own results in other rows, so the table needs an order: choose the columns its rows go by in the bar above the grid (or Table > Row Order)");
        var half = Table(Enumerable.Range(1, 4), "=LAG(Value ORDER BY Period) - LAG(Depreciation)");
        Check("no order: on one of two", Shown(half, 1), "1000|#CYCLE!|#CYCLE!|#CYCLE!");
        Check("no order: on one of two, says so", half.GetCellError(1, 1)!.Contains("the table needs an order"), true);

        // Real loops are still loops.
        Check("loop: 0 rows back is the row itself", Col(m, "=LAG(out, 0 ORDER BY Seq) + 1"), Cycles);
        Check("loop: the group depends on the result", Col(m, "=LAG(Amount BY out ORDER BY Seq)"), Cycles);
        Check("loop: the order depends on the result", Col(m, "=LAG(Amount ORDER BY out)"), Cycles);
        Check("loop: up and down", Col(m, "=LAG(out ORDER BY Seq) + LEAD(out ORDER BY Seq)"), Cycles);
        Check("loop: up and down, explained", m.GetCellError(0, 2)!.Contains("with the same ORDER BY"), true);
        Check("loop: two orders", Col(m, "=LAG(out ORDER BY Seq) + LAG(out ORDER BY Amount)"), Cycles);
        foreach (int first in new[] { 1, 3 })
        {
            var loop = Sheet(new[] { "Seq", "Bal", "Fee" }, Enumerable.Range(0, 4).Select(r =>
                new[] { r.ToString(), r == 0 ? "100" : "=LAG(Bal ORDER BY Seq) - RUNNING_SUM(Fee ORDER BY Seq)", "=Bal * 0.1" }).ToArray());
            loop.GetCell(first, first == 1 ? 1 : 2);
            Check($"loop: through a running total, row {first} first", Shown(loop, 1), "100|#CYCLE!|#CYCLE!|#CYCLE!");
            Check($"loop: what reads it, row {first} first", Shown(loop, 2), "10|#CYCLE!|#CYCLE!|#CYCLE!");
        }

        // Long tables neither run out of stack nor slow down, even stored backwards.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var big = Table(Enumerable.Range(1, 50_000).Reverse());
        big.SetCell(49_999, 1, "0");
        Check("recurrence: 50,000 rows, last first", big.GetCell(0, 1), "0");
        for (int r = 0; r < big.RowCount; r++) big.GetCell(r, 2);
        long backwards = clock.ElapsedMilliseconds;
        big = Table(Enumerable.Range(1, 50_000));
        for (int r = 0; r < big.RowCount; r++) big.GetCell(r, 2);
        clock.Restart();
        big.SetCell(0, 1, "500");
        big.GetCell(49_999, 1);
        Console.WriteLine($"   50,000 rows of a two-column recurrence: stored backwards {backwards} ms, edit {clock.ElapsedMilliseconds} ms");
        Check("recurrence: 50,000 rows in reasonable time", backwards < 10_000, true);

        // Every row with a formula text of its own: no call is shared, and none may nest inside the one before.
        var distinct = Sheet(new[] { "N", "V" }, Enumerable.Range(0, 1000).Select(r =>
            new[] { r.ToString(), r == 0 ? "0" : $"=LAG(V ORDER BY N) + 1 + 0 * {r}" }).ToArray());
        Check("recurrence: all formulas different", distinct.GetCell(999, 1), "999");
    }
    static void AnalyticInvalidation()
    {
        var m = Sales();
        Col(m, "=RUNNING_SUM(Amount)");
        Check("before", m.GetCell(4, 2), "55");

        m.SetCell(0, 1, "100"); // an edit in the first row changes every running total
        Check("edit changes later rows", string.Join("|", Enumerable.Range(0, 5).Select(r => m.GetCell(r, 2))), "100|105|125|140|145");

        var share = Sales();
        Col(share, "=COLUMN_SUM(Amount)");
        Check("column total", share.GetCell(2, 2), "55");
        share.SetCell(4, 1, "50");   // edit in another row changes this row's total
        Check("edit elsewhere changes the total", share.GetCell(2, 2), "100");
        share.AddRow("East", "100", "=COLUMN_SUM(Amount)");
        Check("a new row changes the total", share.GetCell(2, 2), "200");
        Check("and gets one itself", share.GetCell(5, 2), "200");

        // ranks and neighbours follow edits and new rows
        var r = Sales();
        Col(r, "=RANK(Amount)");
        r.SetCell(1, 1, "50");
        Check("rank after edit", string.Join("|", Enumerable.Range(0, 5).Select(i => r.GetCell(i, 2))), "4|1|2|3|5");
        var l = Sales();
        Col(l, "=LAG(Amount)");
        l.AddRow("East", "7", "=LAG(Amount)");
        Check("new row sees the previous one", l.GetCell(5, 2), "5");

        // structure changes
        var s = Sales();
        Col(s, "=RUNNING_SUM(Amount BY Region)");
        s.InsertColumn(0, "Id");
        Check("insert column keeps results", s.GetCell(4, 3), "35");
        s.RenameColumn(1, "Sales region");
        Check("rename rewrites BY", s.GetSource(0, 3), "=RUNNING_SUM(Amount BY [Sales region])");
        Check("rename keeps results", s.GetCell(4, 3), "35");
        s.RenameColumn(2, "Amt 2");
        Check("rename rewrites the argument", s.GetSource(0, 3), "=RUNNING_SUM([Amt 2] BY [Sales region])");
        Check("still computes", s.GetCell(3, 3), "20");
        s.RemoveColumn(1);
        Check("dropping the partition column", s.GetCell(0, 2), "#NAME?");
        Check("explains", s.GetCellError(0, 2), "Unknown column 'Sales region'");

        // row heights follow analytic results (the layout asks the model for them)
        var h = Sheet(new[] { "Notes", "Prev" }, new[] { "a\nb\nc", "" }, new[] { "x", "=LAG(Notes)" });
        Check("height of a row showing a 3-line LAG", h.GetRowLines(1), 3);
        h.SetCell(0, 0, "one line");
        Check("height follows the edit made in another row", h.GetRowLines(1), 1);

        // rows that look at nothing else keep working while others change
        var mix = Sheet(new[] { "A", "B", "Total" }, new[] { "1", "=A+1", "=RUNNING_SUM(A)" }, new[] { "2", "=A+1", "=RUNNING_SUM(A)" });
        mix.SetCell(0, 0, "10");
        Check("row-local result of the edited row", mix.GetCell(0, 1), "11");
        Check("row-local result of the other row", mix.GetCell(1, 1), "3");
        Check("analytic of the other row", mix.GetCell(1, 2), "12");

        // function changes recompute analytics too
        var fn = Sheet(new[] { "A", "Total" }, new[] { "1", "=RUNNING_SUM(Twice(A))" }, new[] { "2", "=RUNNING_SUM(Twice(A))" });
        Check("unknown function inside an analytic", fn.GetCell(1, 1), "#NAME?");
        fn.SetFunctionDefinitions(new[] { KeyValuePair.Create("Twice", "x => x * 2") });
        Check("after defining it", fn.GetCell(1, 1), "6");
    }

    static void AnalyticSyntax()
    {
        // BY is a keyword only where a partition can go; elsewhere it is an ordinary column name
        var m = Sheet(new[] { "BY", "v", "out" }, new[] { "3", "4", "" }, new[] { "5", "6", "" });
        Check("column named BY", Col(m, "=BY + v"), "7|11");
        Check("column named BY as a lone argument", Col(m, "=SUM(BY)"), "3|5");
        Check("column named BY after a comma", Col(m, "=SUM(v, BY)"), "7|11");
        Check("[BY] first in the list", Col(m, "=SUM([BY], v)"), "7|11");
        Check("partition by a column named BY", Col(m, "=RUNNING_SUM(v BY BY)"), "4|6");
        Check("the column BY renamed", Do(() => { m.RenameColumn(0, "Key"); return m.GetSource(0, 2); }), "=RUNNING_SUM(v BY Key)");

        var r = Sheet(new[] { "BY", "x" }, new[] { "1", "=SUM(BY) + RUNNING_SUM(x BY BY)" });
        r.RenameColumn(0, "Q");
        Check("only the column is renamed, never the keyword", r.GetSource(0, 1), "=SUM(Q) + RUNNING_SUM(x BY Q)");

        string Parse(string formula)
        {
            var g = Sheet(new[] { "a", "b" }, new[] { "1", formula });
            return g.GetCell(0, 1) + "|" + g.GetCellError(0, 1);
        }
        Check("BY then another argument", Parse("=RUNNING_SUM(a BY b, 1)"), "#PARSE!|Expected ')' but found ',' (at position 20)");
        Check("BY with no key", Parse("=RUNNING_SUM(a BY)").StartsWith("#PARSE!"), true);
        Check("unclosed", Parse("=RUNNING_SUM(a BY b").StartsWith("#PARSE!"), true);
        Check("BY twice", Parse("=RUNNING_SUM(a BY b BY b)").StartsWith("#PARSE!"), true);
        Check("BY as a plain word elsewhere", Parse("=BY + 1").StartsWith("#NAME?"), true); // no column called BY here
        Check("nested analytic with BY", Sales() is var s && Col(s, "=RUNNING_SUM(RUNNING_SUM(Amount BY Region) BY Region)") == "10|5|40|25|75", true);

        // a lot of analytic calls in one formula parse fine
        string many = "=" + string.Join("+", Enumerable.Repeat("RUNNING_SUM(Amount)", 40));
        Check("forty calls", Col(Sales(), many).Split('|')[4], "2200");
    }

    static void AnalyticScale()
    {
        const int N = 50_000;
        var m = new GridModel();
        foreach (var c in new[] { "Id", "Region", "Amount", "Running", "RunningByRegion", "Rank", "Avg30", "Share", "Prev" }) m.AddColumn(c);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        m.BeginUpdate();
        for (int i = 0; i < N; i++)
            m.AddRow(i.ToString(), "R" + (i % 20), ((i * 37) % 97).ToString(),
                "=RUNNING_SUM(Amount)", "=RUNNING_SUM(Amount BY Region)", "=RANK(Amount BY Region)",
                "=MOVING_AVG(Amount, 30)", "=Amount / COLUMN_SUM(Amount)", "=LAG(Amount, 1, 0)");
        m.EndUpdate();
        long load = sw.ElapsedMilliseconds;

        sw.Restart();
        int lines = 0;
        for (int r = 0; r < N; r++) lines += m.GetRowLines(r);   // what a layout pass does
        long layout = sw.ElapsedMilliseconds;
        Check("layout visited every row", lines, N);

        // verify against straightforward LINQ
        var amounts = Enumerable.Range(0, N).Select(i => (i * 37) % 97).ToArray();
        long total = amounts.Select(a => (long)a).Sum();
        Check("running total (last row)", m.GetCell(N - 1, 3), total.ToString());
        Check("running total (middle)", m.GetCell(N / 2, 3), amounts.Take(N / 2 + 1).Select(a => (long)a).Sum().ToString());
        var lastOfRegion = Enumerable.Range(0, N).Where(i => i % 20 == 7).Select(i => (long)amounts[i]).Sum();
        Check("running total by region (last of R7)", m.GetCell(N - 20 + 7, 4), lastOfRegion.ToString());
        int probe = 12345;
        int expectedRank = 1 + Enumerable.Range(0, N).Count(i => i % 20 == probe % 20 && amounts[i] > amounts[probe]);
        Check("rank by region", m.GetCell(probe, 5), expectedRank.ToString());
        double avg = Enumerable.Range(probe - 29, 30).Average(i => (double)amounts[i]);
        Check("moving average", m.GetCell(probe, 6), avg.ToString("G15", System.Globalization.CultureInfo.InvariantCulture));
        Check("lag", m.GetCell(probe, 8), amounts[probe - 1].ToString());

        // a user edit: the edited row re-measures, then the screen's rows repaint
        sw.Restart();
        m.SetCell(10, 2, "1000");
        m.GetRowLines(10);
        for (int r = 0; r < 60; r++) for (int c = 3; c < 9; c++) m.GetCell(r, c);
        long edit = sw.ElapsedMilliseconds;
        Check("edit is seen by the last row's running total", m.GetCell(N - 1, 3), (total - amounts[10] + 1000).ToString());

        // a full relayout after an edit
        sw.Restart();
        for (int r = 0; r < N; r++) m.GetRowLines(r);
        long relayout = sw.ElapsedMilliseconds;

        Console.WriteLine($"   50,000 rows x 6 analytic columns: load {load} ms, layout {layout} ms, edit+repaint {edit} ms, relayout {relayout} ms");
        Check("load is fast", load < 3000, true);
        Check("first layout is fast", layout < 5000, true);
        Check("an edit is fast", edit < 1500, true);
    }

    // ═══════════════════════════ function catalog ═══════════════════════════

    static void CatalogTests()
    {
        // the catalog and the code describe exactly the same functions
        var coded = BuiltIns.All.Select(f => f.Name).Concat(AnalyticFunctions.All.Select(f => f.Name)).OrderBy(n => n).ToList();
        var documented = FunctionCatalog.All.Select(f => f.Name).OrderBy(n => n).ToList();
        Check("every function is documented", string.Join(",", coded.Except(documented)), "");
        Check("every documented function exists", string.Join(",", documented.Except(coded)), "");
        Check("function count", documented.Count, 86);

        // parameters agree with the argument counts the code enforces
        var wrong = new List<string>();
        foreach (var info in FunctionCatalog.All)
        {
            int min = info.Parameters.Count(p => !p.Optional);
            int max = info.Parameters.Any(p => p.Repeats) ? -1 : info.Parameters.Count;
            if (BuiltIns.TryGet(info.Name, out var b))
            {
                if (b.MinArgs != min || b.MaxArgs != max) wrong.Add($"{info.Name}: catalog {min}..{max}, code {b.MinArgs}..{b.MaxArgs}");
                if (info.AcceptsBy) wrong.Add($"{info.Name}: built-ins don't take BY");
            }
            else if (AnalyticFunctions.TryGet(info.Name, out var a))
            {
                if (a.MinArgs != min || a.MaxArgs != max) wrong.Add($"{info.Name}: catalog {min}..{max}, code {a.MinArgs}..{a.MaxArgs}");
                if (!info.AcceptsBy) wrong.Add($"{info.Name}: analytic functions take BY");
            }
            if (string.IsNullOrWhiteSpace(info.Summary) || !info.Example.StartsWith("=")) wrong.Add($"{info.Name}: summary/example missing");
            if (!new[] { "Logic", "Math", "Text", "Date", "Database", "Analytic" }.Contains(info.Category)) wrong.Add($"{info.Name}: category {info.Category}");
            if ((info.Category == "Analytic") != AnalyticFunctions.TryGet(info.Name, out _)) wrong.Add($"{info.Name}: category/kind mismatch");
        }
        Check("catalog agrees with the code", string.Join("; ", wrong), "");

        // usage lines
        string Sig(string name) => FunctionCatalog.TryGet(name, out var i) ? i.Signature : "(none)";
        Check("IF", Sig("IF"), "IF(condition, then [, else])");
        Check("ROUND", Sig("ROUND"), "ROUND(number [, digits])");
        Check("SUM repeats", Sig("SUM"), "SUM(number, ...)");
        Check("MID", Sig("MID"), "MID(text, start, count)");
        Check("LAG", Sig("LAG"), "LAG(expr [, n] [, default] [BY key] [ORDER BY key])");
        Check("ROW_NUMBER", Sig("ROW_NUMBER"), "ROW_NUMBER([BY key] [ORDER BY key])");
        Check("RUNNING_SUM", Sig("RUNNING_SUM"), "RUNNING_SUM(expr [BY key] [ORDER BY key])");
        Check("MOVING_AVG", Sig("MOVING_AVG"), "MOVING_AVG(expr, window [BY key] [ORDER BY key])");
        Check("RANK", Sig("RANK"), "RANK(expr [, order] [BY key])");
        Check("SQL", Sig("SQL"), "SQL(query [, value, ...] [STEP n])");

        // every example works: stand-alone ones give the documented answer, the others at least calculate
        var expected = new Dictionary<string, string>
        {
            ["IF"] = "yes", ["IFERROR"] = "n/a", ["AND"] = "1", ["OR"] = "1", ["NOT"] = "1", ["ISNUMBER"] = "1", ["ISERROR"] = "1",
            ["ABS"] = "3.5", ["ROUND"] = "2.6", ["FLOOR"] = "-4", ["CEILING"] = "-3", ["SQRT"] = "4", ["POWER"] = "1024", ["MOD"] = "2",
            ["SUM"] = "6", ["AVERAGE"] = "5", ["MIN"] = "1", ["MAX"] = "3",
            ["LEN"] = "5", ["UPPER"] = "ABC", ["LOWER"] = "abc", ["TRIM"] = "a b", ["LEFT"] = "ab", ["RIGHT"] = "ef", ["MID"] = "bcd",
            ["CONCAT"] = "a1b", ["VALUE"] = "13.5",
            ["IFS"] = "b", ["SWITCH"] = "two", ["CHOOSE"] = "green", ["ISTEXT"] = "1",
            ["ROUNDUP"] = "2.4", ["ROUNDDOWN"] = "2.3", ["EXP"] = "2.7183", ["LN"] = "2.3026", ["SIN"] = "0", ["COS"] = "1",
            ["ATAN2"] = "0.7854", ["COUNT"] = "2", ["COUNTA"] = "3", ["PRODUCT"] = "24", ["MEDIAN"] = "3", ["STDEV"] = "2", ["VAR"] = "4",
            ["FIND"] = "4", ["SUBSTITUTE"] = "a+b+c", ["REPT"] = "ababab", ["PROPER"] = "Ada Lovelace", ["EXACT"] = "0",
            ["CHAR"] = "A", ["CODE"] = "65", ["TEXT"] = "1,234.50", ["TEXTJOIN"] = "a, b",
            ["DATE"] = "2025-01-03", ["DATEVALUE"] = "2", ["YEAR"] = "2025", ["MONTH"] = "5", ["DAY"] = "17", ["WEEKDAY"] = "6",
        };
        var docs = Sheet(new[] { "Region", "Amount", "Notes", "out", "Date" },
            new[] { "East", "10", "", "" }, new[] { "West", "5", "", "" }, new[] { "East", "20", "", "" },
            new[] { "West", "15", "", "" }, new[] { "East", "5", "", "" });
        var broken = new List<string>();
        foreach (var info in FunctionCatalog.All)
        {
            string shown = Col(docs, info.Example, 3).Split('|')[2];
            if (shown.StartsWith("#") && shown != FormulaErrors.SqlWaiting) broken.Add($"{info.Name}: {info.Example} -> {shown}");
            if (expected.TryGetValue(info.Name, out var want) && shown != want) broken.Add($"{info.Name}: {info.Example} -> {shown}, documented {want}");
        }
        Check("every example works, with the documented result", string.Join("; ", broken), "");
        Check("ISBLANK example on a blank cell", Col(docs, "=ISBLANK(Notes)", 3).Split('|')[0], "1");
        Check("an analytic example gives the sort of answer its summary promises",
            Col(docs, FunctionCatalog.All.First(f => f.Name == "RUNNING_SUM").Example, 3), "10|5|30|20|35");
    }

    static void SuggestionTests()
    {
        var names = FunctionCatalog.All.Select(f => f.Name).ToList();
        Check("typo in a function", string.Join(",", FunctionCatalog.Suggest("Roun", names)), "ROUND,ROUNDUP,ROUNDDOWN");
        Check("one letter too many", string.Join(",", FunctionCatalog.Suggest("SUMM", names)), "SUM");
        Check("missing letter", string.Join(",", FunctionCatalog.Suggest("RUNNING_SM", names).Take(1)), "RUNNING_SUM");
        Check("a prefix", string.Join(",", FunctionCatalog.Suggest("RUNN", names)).StartsWith("RUNNING_"), true);
        Check("short names get no suggestion", FunctionCatalog.Suggest("AB", names).Count, 0);
        Check("nothing close", FunctionCatalog.Suggest("Zebra", names).Count, 0);
        Check("an exact match is not a suggestion", FunctionCatalog.Suggest("round", names).Contains("ROUND"), false);
        Check("sentence", FunctionCatalog.DidYouMean("Roun", names), " Did you mean ROUND, ROUNDUP, ROUNDDOWN?");
        Check("no sentence without a suggestion", FunctionCatalog.DidYouMean("Zebra", names), "");

        // in the cells themselves
        var m = Sheet(new[] { "Qty", "Unit price", "out" }, new[] { "2", "3", "" });
        m.SetFunctionDefinitions(new[] { KeyValuePair.Create("Margin", "price, cost => (price - cost) / price") });
        string Err(string f) { m.SetCell(0, 2, f); return m.GetCellError(0, 2) ?? "(no error)"; }
        Check("unknown function, with a hint", Err("=Roun(2.5)"), "Unknown function 'Roun'. Did you mean ROUND, ROUNDUP, ROUNDDOWN?");
        Check("unknown function, nothing to suggest", Err("=Nope(1)"), "Unknown function 'Nope'");
        Check("custom function typo", Err("=Margn(1, 2)"), "Unknown function 'Margn'. Did you mean Margin?");
        Check("unknown column, with a hint", Err("=Qtty * 2"), "Unknown column 'Qtty'. Did you mean Qty?");
        Check("unknown column, nothing to suggest", Err("=Zebra * 2"), "Unknown column 'Zebra'");
        Check("a function written without parentheses", Err("=SUM"), "Unknown column 'SUM'. SUM is a function; write it as SUM(number, ...)");
        Check("an analytic written without parentheses", Err("=RUNNING_SUM"), "Unknown column 'RUNNING_SUM'. RUNNING_SUM is a function; write it as RUNNING_SUM(expr [BY key] [ORDER BY key])");
        Check("a custom function written without parentheses", Err("=Margin"), "Unknown column 'Margin'. Margin is a custom function; write it as Margin(price, cost)");

        // habits from spreadsheets: addresses, ranges, and SUM for a column
        Check("an address, by the column in that place", Err("=A1 + 1"), "Unknown column 'A1'. Cells go by their column's name: Qty, or COLUMN_SUM(Qty) for the total");
        Check("an address, name with a space", Err("=b12").Contains("name: [Unit price], or"), true);
        Check("an address past the last column", Err("=ZZ9").Contains("name: Amount, or"), true);
        Check("letters alone are no address", Err("=ZZ"), "Unknown column 'ZZ'");
        Check("nor is a longer name with a number", Err("=Total2"), "Unknown column 'Total2'");
        Check("a range", Err("=SUM(A1:A3)"), "There are no ranges such as A1:A3 here: use the column's name, as in COLUMN_SUM(Amount) (at position 6)");
        Check("a range by itself", Err("=A1:A3").StartsWith("There are no ranges such as A1:A3 here"), true);
        Check("a range in parentheses", Err("=(A:A)").StartsWith("There are no ranges such as A:A here"), true);
        Check("a stray colon is not a range", Err("=1:2"), "Unexpected ':' (at position 3)");
        Check("a conditional still works", Err("=Qty > 1 ? Qty : [Unit price]"), "(no error)");
        Check("$", Err("=$A$1").StartsWith("Unexpected character '$'. Cells have no addresses here"), true);

        string Lone(string f) => FormulaHelp.DescribeLoneColumn(f, name => m.ResolveColumn(name) >= 0) ?? "-";
        Check("SUM of one column", Lone("=sum(Qty)"), "SUM(Qty) looks at this row only. For the whole column, use COLUMN_SUM(Qty).");
        Check("found inside a formula", Lone("=Qty / AVERAGE([Unit price])"), "AVERAGE([Unit price]) looks at this row only. For the whole column, use COLUMN_AVG([Unit price]).");
        Check("SUM of several is meant for a row", Lone("=SUM(Qty, [Unit price])"), "-");
        Check("so is one of a calculation", Lone("=SUM(Qty * 2)"), "-");
        Check("the whole column already", Lone("=COLUMN_SUM(Qty)"), "-");
        Check("not a column", Lone("=SUM(Subtotal)"), "-");
        Check("not a formula", Lone("SUM(Qty)") + Lone("=SUM("), "--");

        // what the grid puts on the right
        var n = Sheet(new[] { "V", "When", "F" }, new[] { "1.50", "2026-03-04", "=V * 2" }, new[] { "1,5", "soon", "=\"5\" || \" kg\"" },
            new[] { "", "", "=1 / 0" }, new[] { "-2e3", "12", "=V" });
        n.SetColumnFormat(1, new ColumnFormat("date", "short"));
        string Right(int c) => string.Concat(Enumerable.Range(0, n.RowCount).Select(r => n.ShowsNumber(r, c) ? "R" : "l"));
        Check("numbers: as formulas read them", Right(0), "RllR");
        Check("numbers: dates in a date column", Right(1), "RllR");
        Check("numbers: results, not text or errors", Right(2), "RllR");
        n.SetColumnFormat(1, null);
        Check("numbers: a date that is only text", Right(1), "lllR");

        // argument counts show how to call the function
        Check("built-in arity", Err("=ROUND(1, 2, 3)"), "ROUND expects 1 to 2 argument(s) but got 3. Usage: ROUND(number [, digits])");
        Check("built-in arity (open ended)", Err("=SUM()"), "SUM expects at least 1 argument(s) but got 0. Usage: SUM(number, ...)");
        Check("custom arity", Err("=Margin(1)"), "Margin expects 2 argument(s) but got 1. Usage: Margin(price, cost)");
        Check("analytic offset", Err("=LAG(Qty, Qty)").StartsWith("The offset of LAG must be a whole number such as 1, written in the formula. Usage: LAG(expr [, n] [, default] [BY key] [ORDER BY key])"), true);

        // and in the definitions of custom functions
        var problems = m.SetFunctionDefinitions(new[]
        {
            KeyValuePair.Create("A", "x => Roun(x)"),
            KeyValuePair.Create("B", "x => ROUND(x, 1, 2)"),
            KeyValuePair.Create("C", "x => Margin2(x)"),
            KeyValuePair.Create("Margin2", "a, b => a - b"),
        });
        string all = string.Join("\n", problems);
        Check("definition: unknown function hint", all.Contains("Function 'A': it calls the unknown function 'Roun'. Did you mean ROUND, ROUNDUP, ROUNDDOWN?"), true);
        Check("definition: built-in arity", all.Contains("Function 'B': ROUND expects 1 to 2 argument(s) but is given 3. Usage: ROUND(number [, digits])"), true);
        Check("definition: custom arity", all.Contains("Function 'C': Margin2 expects 2 argument(s) but is given 1. Usage: Margin2(a, b)"), true);
    }

    static void HelpTests()
    {
        // which call is the caret in, and which argument
        string Where(string text, int? caret = null)
        {
            var c = FormulaHelp.FindCall(text, caret ?? text.Length);
            return c is { } call ? $"{call.Function}#{call.ArgumentIndex}{(call.InBy ? " BY" : "")}" : "-";
        }
        Check("just opened", Where("=ROUND("), "ROUND#0");
        Check("first argument", Where("=ROUND(1"), "ROUND#0");
        Check("second argument", Where("=ROUND(1, "), "ROUND#1");
        Check("after the call", Where("=ROUND(1, 2)"), "-");
        Check("not a call", Where("=1 + 2"), "-");
        Check("not a formula", Where("ROUND("), "-");
        Check("an escaped literal", Where("==ROUND("), "-");
        Check("just an equals sign", Where("="), "-");
        Check("nested, finished", Where("=ROUND(IF(a, b), "), "ROUND#1");
        Check("nested, inside", Where("=ROUND(IF(a, "), "IF#1");
        Check("grouping parentheses", Where("=IF(a > (1 + 2), "), "IF#1");
        Check("grouping at the top", Where("=(1 + "), "-");
        Check("a space before the parenthesis", Where("=ROUND (1, "), "ROUND#1");
        Check("commas inside text", Where("=CONCAT(\"a,b(\", "), "CONCAT#1");
        Check("commas inside an unfinished text", Where("=CONCAT(\"abc, "), "CONCAT#0");
        Check("escaped quote inside text", Where("=CONCAT(\"a\"\", \", "), "CONCAT#1");
        Check("commas inside a column name", Where("=SUM([x, y], "), "SUM#1");
        Check("closing bracket escape", Where("=SUM([a]]b, "), "SUM#0");
        Check("caret in the middle", Where("=ROUND(1, 2)", 8), "ROUND#0");
        Check("caret after the comma", Where("=ROUND(1, 2)", 10), "ROUND#1");
        Check("caret past the end is clamped", Where("=ROUND(1, ", 99), "ROUND#1");
        Check("three levels", Where("=IF(a, ROUND(SQRT(2), "), "ROUND#1");

        Check("BY clause", Where("=RUNNING_SUM(Amount BY "), "RUNNING_SUM#0 BY");
        Check("BY with a key", Where("=RUNNING_SUM(Amount BY Reg"), "RUNNING_SUM#0 BY");
        Check("BY after other arguments", Where("=LAG(Amount, 1, 0 BY "), "LAG#2 BY");
        Check("BY first", Where("=ROW_NUMBER(BY "), "ROW_NUMBER#0 BY");
        Check("BY is case-insensitive", Where("=RUNNING_SUM(Amount by "), "RUNNING_SUM#0 BY");
        Check("a column called BY", Where("=SUM(BY"), "SUM#0");
        Check("a column called BY after a comma", Where("=SUM(1, BY"), "SUM#1");
        Check("BY ends at the closing parenthesis", Where("=RUNNING_SUM(Amount BY Region) + SUM("), "SUM#0");

        // what is shown
        var none = Array.Empty<KeyValuePair<string, string>>();
        string Help(string text, IReadOnlyList<KeyValuePair<string, string>>? custom = null)
        {
            var h = FormulaHelp.Describe(text, text.Length, custom ?? none);
            return h == null ? "-" : $"{h.Before}[{h.Active}]{h.After}";
        }
        Check("first argument is emphasised", Help("=ROUND("), "ROUND([number] [, digits])");
        Check("optional argument is emphasised", Help("=ROUND(1, "), "ROUND(number[ [, digits]])");
        Check("repeating argument stays emphasised", Help("=SUM(1, 2, 3, "), "SUM([number, ...])");
        Check("extra argument: nothing to emphasise", Help("=ABS(1, "), "ABS(number)[]");
        Check("BY clause is emphasised", Help("=RUNNING_SUM(Amount BY "), "RUNNING_SUM(expr[ [BY key]] [ORDER BY key])");
        Check("ORDER BY is emphasised", Help("=RUNNING_SUM(Amount BY Region ORDER BY Date, "), "RUNNING_SUM(expr [BY key][ [ORDER BY key]])");
        Check("ORDER BY is emphasised before its BY", Help("=LAG(Amount, 1 ORDER "), "LAG(expr [, n] [, default] [BY key][ [ORDER BY key]])");
        Check("ORDER BY first", Help("=ROW_NUMBER(ORDER BY "), "ROW_NUMBER([BY key][ [ORDER BY key]])");
        Check("a column called Order", Help("=RUNNING_SUM(Order BY "), "RUNNING_SUM(expr[ [BY key]] [ORDER BY key])");
        Check("zero-argument analytic", Help("=ROW_NUMBER("), "ROW_NUMBER([BY key] [ORDER BY key])[]");
        Check("no help outside a call", Help("=1 + 2"), "-");
        Check("summary", FormulaHelp.Describe("=ROUND(", 7, none)!.Summary, FunctionCatalog.All.First(f => f.Name == "ROUND").Summary);

        // the table's own functions
        var custom = new[]
        {
            KeyValuePair.Create("Margin", "price, cost => (price - cost) / price"),
            KeyValuePair.Create("Pi2", " => 6.28"),
        };
        Check("custom function", Help("=Margin(1, ", custom), "Margin(price[, cost])");
        Check("custom function summary", FormulaHelp.Describe("=Margin(", 8, custom)!.Summary, "Custom function of this table: (price - cost) / price");
        Check("custom function without parameters", FormulaHelp.Describe("=Pi2(", 5, custom)!.ToString(), "Pi2()");
        Check("custom function is found regardless of case", FormulaHelp.Describe("=margin(", 8, custom) != null, true);

        // a name that is not a function is called out while it is being typed
        var typo = FormulaHelp.Describe("=Roun(", 6, custom)!;
        Check("unknown function", typo.Summary, "Roun is not a function. Did you mean ROUND, ROUNDUP, ROUNDDOWN?");
        var nothing = FormulaHelp.Describe("=Zebra(", 7, custom)!;
        Check("unknown function, no suggestion", nothing.Summary, "Zebra is not a function.");
    }

    static void FormulaCountTests()
    {
        var m = Sheet(new[] { "A", "B", "C" }, new[] { "1", "=A", "" }, new[] { "2", "=A", "=B" }, new[] { "3", "x", "" });
        string Counts() => string.Join(",", Enumerable.Range(0, m.ColumnCount).Select(m.GetFormulaCount));
        Check("counted when rows are added", Counts(), "0,2,1");
        m.SetCell(2, 1, "=A+1");
        Check("literal became a formula", Counts(), "0,3,1");
        m.SetCell(0, 1, "plain");
        Check("formula became a literal", Counts(), "0,2,1");
        m.SetCell(0, 1, "==still literal");
        Check("an escaped literal is not a formula", Counts(), "0,2,1");
        m.SetCell(1, 1, "=A*2");
        Check("formula replaced by another", Counts(), "0,2,1");
        m.InsertColumn(1, "New");
        Check("insert column", Counts(), "0,0,2,1");
        m.RemoveColumn(2);
        Check("remove column", Counts(), "0,0,1");
        m.AddRow("1", "2", "=A");
        Check("add row", Counts(), "0,0,2");
        m.RenameColumn(0, "Z");
        Check("rename keeps counts", Counts(), "0,0,2");
    }

    static void SampleTableTests()
    {
        var tables = SampleTables.Create();
        Check("example tables", string.Join(",", tables.Select(t => t.Name)), "Formulas,Analytics,Custom functions,Library,Using the library,Invoice,Rates,Customers,Orders,Stock,Sales,Reorders,Queries,Reports,Function reference");

        foreach (var (name, model) in tables)
        {
            var errors = new List<string>();
            for (int r = 0; r < model.RowCount; r++)
                for (int c = 0; c < model.ColumnCount; c++)
                    if (model.GetCellError(r, c) is { } why && model.GetCell(r, c) != FormulaErrors.SqlWaiting) // not run yet
                        errors.Add($"{name} row {r + 1}, {model.Columns[c].Header}: {model.GetCell(r, c)} ({why})");
            Check($"{name}: only the intended errors", errors.Count, SampleTables.IntendedErrorCells(name));
            if (errors.Count != SampleTables.IntendedErrorCells(name)) foreach (var e in errors) Console.WriteLine("      " + e);
            if (name != Reports.TableName) // saved queries, not formulas
                Check($"{name}: has formulas",Enumerable.Range(0, model.ColumnCount).Sum(model.GetFormulaCount) > 0, true);
        }

        // spot checks, by what the sheet is meant to teach
        var f = tables[0].Model;
        int col(GridModel m, string header) => m.Columns.ToList().FindIndex(c => c.Header == header);
        Check("Formulas: Net", f.GetCell(0, col(f, "Net")), "29.97");
        Check("Formulas: VAT", f.GetCell(0, col(f, "VAT")), "6.89");
        Check("Formulas: Gross", f.GetCell(0, col(f, "Gross")), "36.86");
        Check("Formulas: Size", f.GetCell(1, col(f, "Size")), "large");
        Check("Formulas: Code", f.GetCell(0, col(f, "Code")), "WID-3");
        Check("Formulas: a blank counts as 0", f.GetCell(5, col(f, "Net")), "0");
        Check("Formulas: a typed-over value", f.GetCell(8, col(f, "Net")), "500.00");
        Check("Formulas: the typed-over row still calculates", f.GetCell(8, col(f, "VAT")), "115");
        Check("Formulas: text gives #VALUE!", f.GetCell(9, col(f, "Net")), "#VALUE!");
        Check("Formulas: IFERROR recovers", f.GetCell(9, col(f, "Net or 0")), "0");
        Check("Formulas: == shows a literal =", f.GetCell(10, col(f, "Notes")).StartsWith("=1 + 1 is shown as text"), true);

        var a = tables[1].Model;
        string Column(string header) => string.Join("|", Enumerable.Range(0, 6).Select(r => a.GetCell(r, col(a, header))));
        Check("Analytics: running total", Column("Running total"), "120|205|245|395|455|550");
        Check("Analytics: running by region", Column("Running by region"), "120|85|40|270|145|365");
        Check("Analytics: previous", Column("Previous"), "|120|85|40|150|60");
        Check("Analytics: change", Column("Change"), "0|-35|-45|110|-90|35");
        Check("Analytics: rank in region", Column("Rank in region"), "3|4|5|2|5|5");
        Check("Analytics: nth in region", Column("Nth in region"), "1|1|1|2|2|3");
        double total = Enumerable.Range(0, a.RowCount).Sum(r => double.Parse(a.GetSource(r, 2)));
        Check("Analytics: shares add up to about 100", Math.Abs(Enumerable.Range(0, a.RowCount).Sum(r => double.Parse(a.GetCell(r, col(a, "Share %")), System.Globalization.CultureInfo.InvariantCulture)) - 100) < 1.0, true);
        Check("Analytics: last running total is the total", a.GetCell(a.RowCount - 1, col(a, "Running total")), total.ToString(System.Globalization.CultureInfo.InvariantCulture));

        var cf = tables[2].Model;
        Check("Custom: three functions", string.Join(",", cf.FunctionDefinitions.Select(d => d.Key)), "Margin,Tier,WithVat");
        Check("Custom: Margin %", cf.GetCell(0, col(cf, "Margin %")), "58");
        Check("Custom: Tier", string.Join("|", Enumerable.Range(0, 7).Select(r => cf.GetCell(r, col(cf, "Tier")))), "high|medium|high|medium|medium|medium|high");
        Check("Custom: WithVat", cf.GetCell(0, col(cf, "Price with VAT")), "12.29");

        var lib = tables[3].Model;
        var wrongExamples = SampleTables.LibraryFunctions
            .Select((entry, row) => (entry, shown: lib.GetCell(row, col(lib, "Result"))))
            .Where(t => t.entry.Expected != null && t.shown != t.entry.Expected)
            .Select(t => $"{t.entry.Name}: {t.shown}, expected {t.entry.Expected}");
        Check("Library: every checkable example gives its expected result", string.Join("; ", wrongExamples), "");

        var rf = tables.First(x => x.Name == "Function reference").Model;
        Check("Reference: one row per function, and one for CASE", rf.RowCount, FunctionCatalog.All.Count + 1);
        int ex = col(rf, "Example"), res = col(rf, "Result");
        int round = Enumerable.Range(0, rf.RowCount).First(r => rf.GetCell(r, col(rf, "Function")) == "ROUND");
        Check("Reference: example shown as text", rf.GetCell(round, ex), "=ROUND(2.567, 1)");
        Check("Reference: and as a live result", rf.GetCell(round, res), "2.6");
        int running = Enumerable.Range(0, rf.RowCount).First(r => rf.GetCell(r, col(rf, "Function")) == "RUNNING_SUM");
        Check("Reference: analytic examples have no result here", rf.GetCell(running, res), "");
    }
}
