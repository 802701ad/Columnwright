namespace Columnwright;

/// <summary>CASE WHEN ... THEN ... ELSE ... END, and columns that are called like its words.</summary>
internal static class CaseTests
{
    private static Action<string, object?, object?> Check = null!;

    public static void Run(Action<string, object?, object?> check)
    {
        Check = check;
        Values();
        Mistakes();
        ColumnsCalledLikeTheWords();
        Renaming();
        OtherRows();
        Elsewhere();
        Typing();
        SameAsNestedIfs();
    }

    private static GridModel Sheet(string columns, params string[] rows)
    {
        var model = new GridModel();
        foreach (string column in columns.Split(',')) model.AddColumn(column);
        foreach (string row in rows) model.AddRow(row.Split(','));
        return model;
    }

    /// <summary>What a formula in the last column of the first row gives, or why it can't.</summary>
    private static string Give(GridModel model, string formula)
    {
        int last = model.ColumnCount - 1;
        model.SetCell(0, last, formula);
        return model.GetCellError(0, last) is { } why && model.GetCell(0, last) == FormulaErrors.Parse ? why : model.GetCell(0, last);
    }

    private static void Values()
    {
        var m = Sheet("Qty,Status,Note,out", "7,open,,");
        foreach (var (formula, expected) in new[]
        {
            ("=CASE WHEN Qty > 10 THEN \"bulk\" WHEN Qty > 5 THEN \"some\" ELSE \"few\" END", "some"),
            ("=CASE WHEN Qty > 10 THEN \"bulk\" ELSE \"few\" END", "few"),
            ("=CASE WHEN Qty > 1 THEN \"first\" WHEN Qty > 2 THEN \"second\" END", "first"),
            ("=CASE WHEN Qty > 10 THEN \"bulk\" END", ""),
            ("=1 + CASE WHEN Qty > 10 THEN 5 END", "1"),
            ("=ISBLANK(CASE WHEN 0 THEN 5 END)", "1"),
            ("=case when Qty > 5 then 1 else 2 end", "1"),
            ("=CASE\n  WHEN Qty > 10 THEN \"bulk\"\n  WHEN Qty > 5\n    THEN \"some\"\n  ELSE \"few\"\nEND", "some"),
            ("=CASE Status WHEN \"done\" THEN 2 WHEN \"OPEN\" THEN 1 ELSE 0 END", "1"),
            ("=CASE Status WHEN \"done\" THEN 2 END", ""),
            ("=CASE Note WHEN \"\" THEN \"none\" ELSE \"some\" END", "none"),
            ("=CASE 7 WHEN Qty THEN \"same\" END", "same"),
            ("=CASE \"open\" WHEN Status THEN \"same\" END", "same"),
            ("=CASE [Status] WHEN \"open\" THEN \"same\" END", "same"),
            ("=CASE (Qty + 1) * 2 WHEN 16 THEN \"yes\" END", "yes"),
            ("=CASE Qty * 2 WHEN 7 + 7 THEN \"yes\" END", "yes"),
            ("=CASE MAX(Qty, 9) WHEN 9 THEN \"yes\" END", "yes"),
            ("=CASE WHEN(Qty > 5)THEN(1)ELSE(2)END", "1"),
            ("=CASE WHEN Qty > 5 AND Status = \"open\" OR 0 THEN 1 ELSE 2 END", "1"),
            ("=CASE WHEN Qty > 9 ? 0 : 1 THEN Qty > 9 ? \"a\" : \"b\" END", "b"),
            ("=CASE WHEN 1 THEN CASE WHEN 0 THEN \"a\" ELSE \"b\" END ELSE \"c\" END", "b"),
            ("=CASE WHEN 0 THEN 1 ELSE CASE Status WHEN \"open\" THEN \"deep\" END END", "deep"),
            ("=CASE CASE WHEN 1 THEN 2 END WHEN 2 THEN \"yes\" END", "yes"),
            ("=CASE WHEN CASE WHEN 1 THEN 1 END THEN \"yes\" END", "yes"),
            ("=2 * CASE WHEN 1 THEN 3 END + 4", "10"),
            ("=-CASE WHEN 1 THEN 3 END", "-3"),
            ("=CASE WHEN 1 THEN 1 END AND CASE WHEN 1 THEN 0 END", "0"),
            ("=CASE WHEN 1 THEN \"a\" END || CASE WHEN 1 THEN \"b\" END", "ab"),
            ("=IF(CASE WHEN 1 THEN 1 END, CASE WHEN 0 THEN 1 ELSE 5 END, 6)", "5"),
            ("=(CASE WHEN 1 THEN (2) END)", "2"),
            ("=CASE WHEN 1 THEN 5 ELSE 1 / 0 END", "5"),
            ("=CASE WHEN 1 THEN 5 WHEN 1 / 0 THEN 6 END", "5"),
            ("=CASE WHEN 1 / 0 THEN 5 END", FormulaErrors.DivZero),
            ("=CASE WHEN Status THEN 5 END", FormulaErrors.Value),
            ("=CASE 1 / 0 WHEN 1 THEN 5 END", FormulaErrors.DivZero),
        })
            Check($"case: {formula.Replace("\n", "|")}", Give(m, formula), expected);

        // As many as are wanted: these don't nest, as IFs would.
        string many = "=CASE" + string.Concat(Enumerable.Range(1, 500).Select(i => $" WHEN Qty = {i + 1000} THEN {i}")) + " WHEN Qty = 7 THEN \"last\" END";
        Check("case: 501 conditions", Give(m, many), "last");
        string deep = "=" + string.Concat(Enumerable.Repeat("CASE WHEN 1 THEN ", 200)) + "1" + string.Concat(Enumerable.Repeat(" END", 200));
        Check("case: too deep is refused", Give(m, deep).Contains("nested too deeply"), true);
    }

    private static void Mistakes()
    {
        var m = Sheet("Qty,out", "7,");
        foreach (var (formula, expected) in new[]
        {
            ("=CASE WHEN Qty > 5 THEN 1", "Expected WHEN, ELSE or END but found the end of the formula"),
            ("=CASE WHEN Qty > 5 THEN 1 ELSE 2", "Expected END but found the end of the formula"),
            ("=CASE WHEN Qty > 5 ELSE 2 END", "Expected THEN but found 'ELSE'"),
            ("=CASE WHEN Qty > 5", "Expected THEN but found the end of the formula"),
            ("=CASE Qty THEN 2 END", "Expected WHEN but found 'THEN'"),
            ("=CASE Qty", "Expected WHEN but found the end of the formula"),
            ("=CASE WHEN 1 THEN 2 ELSE 3 WHEN 4 THEN 5 END", "Expected END but found 'WHEN'"),
            ("=CASE WHEN 1 THEN 2, 3 END", "Expected WHEN, ELSE or END but found ','"),
            ("=SUM(CASE WHEN 1 THEN 2)", "Expected WHEN, ELSE or END but found ')'"),
            ("=CASE WHEN 1 THEN 'a' END", "Text goes in double quotes, as in \"yes\""),
        })
            Check($"case: {formula}", Give(m, formula).Split(" (at position")[0], expected);
    }

    private static void ColumnsCalledLikeTheWords()
    {
        var m = Sheet("Case,When,Then,Else,End,By,out", "1,2,3,4,5,6,");
        foreach (var (formula, expected) in new[]
        {
            // Formulas that had a meaning before there was a CASE keep it.
            ("=Case", "1"), ("=Case + 1", "2"), ("=Case - 1", "0"), ("=-Case", "-1"), ("=(Case)", "1"), ("=SUM(Case, End)", "6"),
            ("=Case AND When", "1"), ("=Case OR 0", "1"), ("=Case = 1", "1"), ("=Case ? When : End", "2"), ("=When + Then + Else + End", "14"),
            ("=End", "5"), ("=RUNNING_SUM(Case BY End)", "1"), ("=RUNNING_SUM(Case ORDER BY End)", "1"), ("=RUNNING_SUM(End ORDER BY Case DESC)", "5"),
            ("=SUM(Case) + When", "3"),
            // Inside a CASE, a column stands where a value goes and a word where none can.
            ("=CASE WHEN End > 3 THEN Then ELSE Else END", "3"), ("=CASE WHEN When = 2 THEN End END", "5"), ("=CASE WHEN 0 THEN 1 ELSE End END", "5"),
            ("=CASE End WHEN 5 THEN \"five\" END", "five"), ("=CASE WHEN 1 THEN Case END", "1"), ("=CASE WHEN 1 THEN Case ELSE 0 END", "1"),
            ("=CASE WHEN Case THEN 8 END", "8"), ("=CASE WHEN Case = 1 THEN 8 END", "8"), ("=CASE WHEN 0 THEN 8 ELSE Case END", "1"),
            ("=CASE [Case] WHEN 1 THEN 8 END", "8"), ("=CASE WHEN 1 THEN Case - 1 END", "0"), ("=CASE WHEN By > 5 THEN By END", "6"),
            ("=CASE WHEN (End) THEN (End) END", "5"), ("=CASE WHEN 1 THEN SUM(End, Then) END", "8"),
        })
            Check($"case: columns {formula}", Give(m, formula), expected);

        m.SetFunctionDefinitions(new[] { KeyValuePair.Create("Case", "x => x * 10") });
        Check("case: a function called Case", Give(m, "=Case(End) + When"), "52");
        Check("case: and a CASE beside it", Give(m, "=Case(CASE WHEN 1 THEN 2 END)"), "20");
        Check("case: a pick of that column is safe anywhere", FormulaSyntax.QuoteColumnName("Case"), "[Case]");
        Check("case: the other names stay bare", FormulaSyntax.QuoteColumnName("End"), "End");
    }

    private static void Renaming()
    {
        foreach (var (columns, column, name, formula, expected) in new[]
        {
            ("End,out", 0, "Stop", "=CASE WHEN End > 1 THEN End ELSE 0 END", "=CASE WHEN Stop > 1 THEN Stop ELSE 0 END"),
            ("When,out", 0, "Day", "=CASE WHEN When THEN When END", "=CASE WHEN Day THEN Day END"),
            ("Case,out", 0, "File", "=CASE WHEN Case THEN 1 END + Case", "=CASE WHEN File THEN 1 END + File"),
            ("Then,out", 0, "Next", "=CASE  WHEN 1  THEN Then END", "=CASE  WHEN 1  THEN Next END"),
            ("Kind,out", 0, "Case", "=CASE Kind WHEN 1 THEN 2 END", "=CASE [Case] WHEN 1 THEN 2 END"),
            ("Kind,out", 0, "End", "=CASE Kind WHEN 1 THEN Kind END", "=CASE End WHEN 1 THEN End END"),
        })
        {
            var m = Sheet(columns, "1,");
            m.SetCell(0, 1, formula);
            string before = m.GetCell(0, 1);
            m.RenameColumn(column, name);
            Check($"case: rename in {formula}", m.GetSource(0, 1), expected);
            Check($"case: rename keeps the result of {formula}", m.GetCell(0, 1), before);
        }
    }

    private static void OtherRows()
    {
        var m = Sheet("Region,Amount,out", "E,1,", "W,2,", "E,4,", "W,8,", "N,16,");
        string All(string formula)
        {
            for (int r = 0; r < m.RowCount; r++) m.SetCell(r, 2, formula);
            return string.Join(" ", Enumerable.Range(0, m.RowCount).Select(r => m.GetCell(r, 2)));
        }
        Check("case: totals of what fits", All("=COLUMN_SUM(CASE WHEN Region = \"E\" THEN Amount END)"), "5 5 5 5 5");
        Check("case: groups", All("=COLUMN_SUM(Amount BY CASE Region WHEN \"N\" THEN \"other\" WHEN \"W\" THEN \"other\" ELSE Region END)"), "5 26 5 26 26");
        Check("case: groups, nothing before", All("=ROW_COUNT(BY CASE WHEN Amount > 3 THEN 1 END)"), "2 2 3 3 3");
        Check("case: order", All("=RUNNING_SUM(Amount ORDER BY CASE Region WHEN \"N\" THEN 1 WHEN \"W\" THEN 2 ELSE 3 END DESC)"), "1 7 5 15 31");
        Check("case: other rows in a branch", All("=CASE WHEN Amount > 3 THEN LAG(Amount) ELSE 0 END"), "0 0 2 4 8");
        m.SetFunctionDefinitions(new[] { KeyValuePair.Create("Kind", "x, limit => CASE WHEN x >= limit THEN \"high\" ELSE \"low\" END"), KeyValuePair.Create("Share", "x => CASE WHEN x > 2 THEN x / COLUMN_MAX(x) END") });
        Check("case: in a function", All("=Kind(Amount, 4)"), "low low high high high");
        Check("case: in a function that looks at other rows", All("=Share(Amount)"), "  0.25 0.5 1");
        m.SetValidationDefinitions(new[] { KeyValuePair.Create("Known", "CASE WHEN Region = \"N\" THEN 0 ELSE 1 END") });
        Check("case: in a validation", string.Join(" ", m.GetValidationReport().FailingRows), "4");
    }

    private static void Elsewhere()
    {
        Check("case: a column after a dot is a column", FormulaParser.ParseCell("=CASE LookupByID(Link).End WHEN 1 THEN LookupByID(Link).Case END").Error, null);
        Check("case: that column's name", string.Join(" ", FormulaParser.ParseCell("=CASE LookupByID(Link).End WHEN 1 THEN LookupByID(Link).Case END").Lookups.Select(l => l.Column)), "End Case");
        Check("case: in SQL's values", FormulaParser.ParseCell("=SQL(\"SELECT ?\", CASE WHEN 1 THEN 2 END STEP 2)").Error, null);
        Check("case: the AI is told", AiGuide.Text.Contains("CASE WHEN"), true);

        var reference = SampleTables.Create().First(t => t.Name == "Function reference").Model;
        int name = reference.ResolveColumn("Function"), result = reference.ResolveColumn("Result");
        int row = Enumerable.Range(0, reference.RowCount).First(r => reference.GetCell(r, name) == "CASE");
        Check("case: in the function reference", reference.GetCell(row, result), "medium");
    }

    /// <summary>What is shown while one is being typed, and where a cell can be picked.</summary>
    private static void Typing()
    {
        var none = Array.Empty<KeyValuePair<string, string>>();
        string Help(string text)
        {
            int caret = text.IndexOf('^');
            var h = FormulaHelp.Describe(caret < 0 ? text : text.Remove(caret, 1), caret < 0 ? text.Length : caret, none);
            return h == null ? "-" : $"{h.Before}<{h.Active}>{h.After}";
        }
        const string start = "CASE <[value]> WHEN condition THEN result ... [ELSE result] END",
            when = "CASE WHEN <condition> THEN result ... [ELSE result] END", then = "CASE WHEN condition THEN <result> ... [ELSE result] END",
            other = "CASE WHEN condition THEN result ... <[ELSE result]> END", match = "CASE value WHEN <match> THEN result ... [ELSE result] END";
        foreach (var (text, expected) in new[]
        {
            ("=CASE ", start), ("=CASE(", start), ("=CASE", "-"), ("=CASE Qty", start), ("=CASE WHEN ", when), ("=CASE WHEN Qty > 1 ", when), ("=CASE WHEN Qty THEN ", then),
            ("=CASE WHEN a THEN b WHEN ", when), ("=CASE WHEN a THEN b ELSE ", other), ("=CASE WHEN a THEN b ELSE c END", "-"), ("=CASE Qty WHEN ", match),
            ("=CASE WHEN a THEN End ", then), ("=CASE WHEN ^a THEN b END", when), ("=1 + CASE WHEN ABS(", "ABS(<number>)"), ("=1 + CASE WHEN ABS(a) ", when),
            ("=ABS(CASE WHEN ", when), ("=ABS(CASE WHEN a THEN b END ", "ABS(<number>)"), ("=CASE WHEN (a ", when), ("=CASE WHEN a THEN CASE b WHEN ", match),
            ("=CASE WHEN a THEN CASE b WHEN c THEN d END ", then), ("=Case ^+ 1", "-"), ("=Case ^AND b", "-"),
        })
            Check($"case: help {text}", Help(text), expected);

        foreach (var (text, expected) in new[]
        {
            ("=CASE |", "cell"), ("=CASE|", "-"), ("=CASE WHEN |", "cell"), ("=CASE WHEN a |", "-"), ("=CASE WHEN a > |", "cell"), ("=CASE WHEN a THEN |", "cell"),
            ("=CASE WHEN a THEN b ELSE |", "cell"), ("=CASE WHEN a THEN b END |", "-"), ("=CASE WHEN | THEN", "cell"), ("=CASE WHEN |THEN", "-"), ("=CASE WHEN a THEN | END", "cell"),
            ("=CASE | WHEN 1", "cell"), ("=CASE WHEN a THEN b END + |", "cell"), ("=COLUMN_SUM(CASE WHEN |", "name"), ("=1 + | THEN", "-"), ("=Case |", "cell"), ("=Case + |", "cell"),
        })
        {
            int caret = text.IndexOf('|');
            Check($"case: pick {text}", FormulaHelp.FindPick(text.Remove(caret, 1), caret, caret) switch { null => "-", true => "name", false => "cell" }, expected);
        }
    }

    /// <summary>Random ones, each beside the nested IFs that mean the same.</summary>
    private static void SameAsNestedIfs()
    {
        var random = new Random(5);
        var m = Sheet("a,b,End,out,other", "3,,5,,");
        string[] atoms = { "a", "b", "End", "0", "1", "3", "\"x\"", "(a - 3)", "a = 3", "End > 3 AND a", "b OR 0", "1 / 0" };
        string Atom() => atoms[random.Next(atoms.Length)];
        (string Case, string If) Make(int depth)
        {
            if (depth == 0 || random.Next(3) == 0) { string atom = Atom(); return (atom, atom); }
            int whens = random.Next(1, 4);
            var tests = Enumerable.Range(0, whens).Select(_ => Make(depth - 1)).ToList();
            var results = Enumerable.Range(0, whens).Select(_ => Make(depth - 1)).ToList();
            var last = random.Next(3) == 0 ? ((string Case, string If)?)null : Make(depth - 1);
            string written = "CASE" + string.Concat(tests.Zip(results, (t, r) => $" WHEN {t.Case} THEN {r.Case}")) + (last == null ? "" : $" ELSE {last.Value.Case}") + " END";
            string nested = last?.If ?? "IF(0, 0)";
            for (int i = whens - 1; i >= 0; i--) nested = $"IF({tests[i].If}, {results[i].If}, {nested})";
            return (written, nested);
        }
        int wrong = 0;
        for (int i = 0; i < 2000; i++)
        {
            var (written, nested) = Make(3);
            m.SetCell(0, 3, "=" + written);
            m.SetCell(0, 4, "=" + nested);
            if (m.GetCell(0, 3) == m.GetCell(0, 4) && m.GetCellError(0, 3) == m.GetCellError(0, 4)) continue;
            if (wrong++ < 3) Check($"case: random {written}", $"{m.GetCell(0, 3)} {m.GetCellError(0, 3)}", $"{m.GetCell(0, 4)} {m.GetCellError(0, 4)}");
        }
        Check("case: 2,000 random ones agree with nested IFs", wrong, 0);
    }
}