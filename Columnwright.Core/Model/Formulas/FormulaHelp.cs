namespace Columnwright;

/// <summary>The function call the caret is inside of, and which argument it is in.</summary>
internal readonly record struct CallContext(string Function, int ArgumentIndex, bool InBy, bool InOrder = false);

/// <summary>
/// What to show while a formula is being typed: the usage line split around the argument at the caret (so it can be
/// emphasised), and a sentence about the function.
/// </summary>
internal sealed record SignatureHelp(string Before, string Active, string After, string Summary)
{
    public override string ToString() => Before + Active + After;
}

internal static class FormulaHelp
{
    private enum Prev { Start, Operand, Operator, OpenParen, Comma, Case }

    private enum CasePart { Value, When, Then, Else }

    /// <summary>A CASE that has not got its END yet.</summary>
    private sealed class OpenCase
    {
        public CasePart Part;
        public bool HasValue; // CASE value WHEN match, not CASE WHEN condition
    }

    private sealed class Frame
    {
        public string? Function;   // null for a parenthesis that only groups
        public int Argument;
        public bool InBy;
        public bool InOrder;
        public readonly Stack<OpenCase> Cases = new();
    }

    /// <summary>
    /// Finds the innermost function call that contains the caret. The text may be half-typed (unclosed text, brackets or
    /// parentheses), so this is a forgiving scan rather than a parse. Returns null when the text is not a formula or
    /// the caret is not inside a call.
    /// </summary>
    public static CallContext? FindCall(string text, int caret)
    {
        if (!FormulaSyntax.IsFormula(text)) return null;
        var (stack, _) = Scan(text, Math.Clamp(caret, 0, text.Length));
        for (int k = stack.Count - 1; k >= 0; k--)
            if (stack[k].Function != null)
                return new CallContext(stack[k].Function!, stack[k].Argument, stack[k].InBy, stack[k].InOrder);
        return null;
    }

    /// <summary>
    /// Whether the name of a cell can go where the text from <paramref name="start"/> to <paramref name="end"/> is: after
    /// "=", an operator, "(" or a comma, with nothing right behind it that it would run into. Null if not; otherwise true
    /// when only a column's name makes sense there, because the call around it goes through the rows by itself.
    /// </summary>
    public static bool? FindPick(string text, int start, int end)
    {
        if (!FormulaSyntax.IsFormula(text) || start < 1) return null;
        var (stack, prev) = Scan(text, start);
        if (prev == Prev.Operand) return null;

        int gap = end;
        while (end < text.Length && char.IsWhiteSpace(text[end])) end++;
        if (end < text.Length && !"),+-*/^|?:=<>!".Contains(text[end]) && !(end > gap && IsCaseWordAt(text, end, stack[^1]))) return null;

        // The default of a LAG or LEAD is worked out in its own row, like anything outside.
        return stack.Any(f => f.Function != null && AnalyticFunctions.TryGet(f.Function, out var function)
                              && !(function.Kind is AnalyticKind.Lag or AnalyticKind.Lead && f.Argument == 2 && !f.InBy && !f.InOrder));
    }

    /// <summary>Is one of the words that go on with a CASE here?</summary>
    private static bool IsCaseWordAt(string text, int at, Frame frame) =>
        frame.Cases.Count > 0 && WordAt(text, at).ToUpperInvariant() is "WHEN" or "THEN" or "ELSE" or "END";

    private static string WordAt(string text, int at)
    {
        int end = at;
        while (end < text.Length && FormulaSyntax.IsIdentifierPart(text[end])) end++;
        return text.Substring(at, end - at);
    }

    /// <summary>
    /// The calls and parentheses open at the caret, and what comes right before it. The first is the formula itself, which
    /// is not in any.
    /// </summary>
    private static (List<Frame> Open, Prev Before) Scan(string text, int caret)
    {
        var stack = new List<Frame> { new() };
        string? pendingName = null; // an identifier that a '(' would turn into a call
        var prev = Prev.Start;
        int i = 1;

        while (i < caret)
        {
            char c = text[i];

            if (char.IsWhiteSpace(c)) { i++; continue; } // spaces don't break "name (" or "a BY b"

            if (c == '"' || c == '[')
            {
                // skip text / a bracketed name; a doubled closing character is an escaped one
                char close = c == '"' ? '"' : ']';
                i++;
                while (i < caret)
                {
                    if (text[i] == close)
                    {
                        if (i + 1 < caret && text[i + 1] == close) { i += 2; continue; }
                        i++;
                        break;
                    }
                    i++;
                }
                pendingName = null;
                prev = Prev.Operand;
                continue;
            }

            if (FormulaSyntax.IsIdentifierStart(c))
            {
                int start = i;
                while (i < caret && FormulaSyntax.IsIdentifierPart(text[i])) i++;
                string word = text.Substring(start, i - start);

                if (ReadCaseWord(text, i, word, stack[^1], ref prev))
                {
                    pendingName = null;
                }
                else if (stack[^1].Function is { } function && IsOrderHere(text, i, word, prev, function))
                {
                    stack[^1].InBy = false;
                    stack[^1].InOrder = true;
                    pendingName = null;
                    prev = Prev.Operator;
                    while (i < caret && char.IsWhiteSpace(text[i])) i++;
                    if (i + 1 < caret && text[i] is 'B' or 'b' && text[i + 1] is 'Y' or 'y') i += 2; // its BY, once typed
                }
                else if (stack[^1].Function != null && IsByHere(text, i, word, prev))
                {
                    stack[^1].InBy = true; // the trailing clause: BY, or STEP below
                    pendingName = null;
                    prev = Prev.Operator; // what follows BY is a key, which starts a fresh operand
                }
                else if (prev == Prev.Operand
                    && SqlStatement.FunctionName.Equals(stack[^1].Function, StringComparison.OrdinalIgnoreCase)
                    && word.Equals(SqlStatement.StepKeyword, StringComparison.OrdinalIgnoreCase))
                {
                    stack[^1].InBy = true;
                    pendingName = null;
                    prev = Prev.Operator;
                }
                else if (prev == Prev.Operand && (word.Equals("AND", StringComparison.OrdinalIgnoreCase) || word.Equals("OR", StringComparison.OrdinalIgnoreCase)))
                {
                    pendingName = null; // between two operands
                    prev = Prev.Operator;
                }
                else
                {
                    pendingName = word;
                    prev = Prev.Operand;
                }
                continue;
            }

            if (char.IsAsciiDigit(c) || c == '.')
            {
                while (i < caret && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '.')) i++;
                pendingName = null;
                prev = Prev.Operand;
                continue;
            }

            switch (c)
            {
                case '(':
                    stack.Add(new Frame { Function = pendingName });
                    pendingName = null;
                    prev = Prev.OpenParen;
                    break;

                case ')':
                    if (stack.Count > 1) stack.RemoveAt(stack.Count - 1);
                    pendingName = null;
                    prev = Prev.Operand;
                    break;

                case ',':
                    if (stack[^1].Function != null && !stack[^1].InOrder) // ORDER BY takes a list
                    {
                        stack[^1].Argument++;
                        stack[^1].InBy = false;
                    }
                    pendingName = null;
                    prev = Prev.Comma;
                    break;

                default:
                    pendingName = null;
                    prev = Prev.Operator;
                    break;
            }
            i++;
        }
        return (stack, prev);
    }

    /// <summary>
    /// Takes in a word of a CASE, if this is one. Mirrors <see cref="CaseWords"/>, but the WHEN of a CASE may still be to
    /// come, and one with nothing after it yet is taken for a CASE rather than for a column called that.
    /// </summary>
    private static bool ReadCaseWord(string text, int wordEnd, string word, Frame frame, ref Prev prev)
    {
        string upper = word.ToUpperInvariant();
        if (frame.Cases.TryPeek(out var open) && (prev == Prev.Operand || (prev == Prev.Case && upper == "WHEN")))
        {
            if (upper == "END")
            {
                frame.Cases.Pop();
                prev = Prev.Operand;
                return true;
            }
            if (upper is not ("WHEN" or "THEN" or "ELSE")) return false;
            if (open.Part == CasePart.Value) open.HasValue = prev == Prev.Operand;
            open.Part = upper == "WHEN" ? CasePart.When : upper == "THEN" ? CasePart.Then : CasePart.Else;
            prev = Prev.Operator;
            return true;
        }

        if (prev == Prev.Operand || upper != CaseWords.Start || wordEnd >= text.Length || !char.IsWhiteSpace(text[wordEnd])) return false;
        int next = wordEnd;
        while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
        if (next < text.Length)
        {
            if ("),+-*/^|?:=<>!.".Contains(text[next])) return false; // a column called Case
            if (WordAt(text, next).ToUpperInvariant() is "AND" or "OR" or "BY" or "ORDER" or "ASC" or "DESC" or "STEP") return false;
            if (IsCaseWordAt(text, next, frame) && !WordAt(text, next).Equals("WHEN", StringComparison.OrdinalIgnoreCase)) return false;
        }
        frame.Cases.Push(new OpenCase());
        prev = Prev.Case;
        return true;
    }

    private static SignatureHelp DescribeCase(OpenCase open)
    {
        string first = open.HasValue ? "CASE value WHEN " : "CASE WHEN ", test = open.HasValue ? "match" : "condition";
        const string otherwise = "[ELSE result]", end = " END";
        string summary = open.HasValue
            ? "The result of the first match that equals the value. Blank if there is none and no ELSE."
            : CaseWords.Summary;
        return open.Part switch
        {
            CasePart.Value => new SignatureHelp("CASE ", "[value]", $" WHEN condition THEN result ... {otherwise}{end}", summary),
            CasePart.When => new SignatureHelp(first, test, $" THEN result ... {otherwise}{end}", summary),
            CasePart.Then => new SignatureHelp($"{first}{test} THEN ", "result", $" ... {otherwise}{end}", summary),
            _ => new SignatureHelp($"{first}{test} THEN result ... ", otherwise, end, summary)
        };
    }

    /// <summary>
    /// Is this word the ORDER of an ORDER BY? Mirrors <see cref="FormulaSyntax.IsOrderKeyword"/>, but the BY may still be
    /// to come: after an argument nothing else can be meant.
    /// </summary>
    private static bool IsOrderHere(string text, int wordEnd, string word, Prev prev, string function)
    {
        if (!word.Equals("ORDER", StringComparison.OrdinalIgnoreCase)) return false;
        if (prev == Prev.Operand) return true;
        return prev == Prev.OpenParen && AnalyticFunctions.TryGet(function, out var analytic) && analytic.MaxArgs == 0
            && wordEnd < text.Length && char.IsWhiteSpace(text[wordEnd]);
    }

    /// <summary>
    /// Is this word, found inside a call, the BY of a partition clause? Mirrors <see cref="FormulaSyntax.IsByKeyword"/>:
    /// right after an argument, or first in the list when something follows it. Elsewhere BY is a column name.
    /// </summary>
    private static bool IsByHere(string text, int wordEnd, string word, Prev prev)
    {
        if (!word.Equals("BY", StringComparison.OrdinalIgnoreCase)) return false;
        if (prev == Prev.Operand) return true;
        return prev == Prev.OpenParen && wordEnd < text.Length && char.IsWhiteSpace(text[wordEnd]);
    }

    /// <summary>
    /// The help to show for the caret position in a formula being edited, or null when the caret is not inside a call or CASE.
    /// <paramref name="customFunctions"/> are the table's own functions (name, definition).
    /// </summary>
    public static SignatureHelp? Describe(string text, int caret, IReadOnlyList<KeyValuePair<string, string>> customFunctions)
    {
        if (!FormulaSyntax.IsFormula(text)) return null;
        var inner = Scan(text, Math.Clamp(caret, 0, text.Length)).Open.FindLast(f => f.Function != null || f.Cases.Count > 0);
        if (inner != null && inner.Cases.TryPeek(out var open)) return DescribeCase(open);
        if (FindCall(text, caret) is not { } call) return null;

        if (call.Function.Equals(LookupNode.Keyword, StringComparison.OrdinalIgnoreCase))
            return new SignatureHelp($"{LookupNode.Keyword}(", "id", ").Column",
                "The value of a column in the row, in any table, that has this ID.");

        if (call.Function.Equals(LookupNode.SumKeyword, StringComparison.OrdinalIgnoreCase))
            return new SignatureHelp($"{LookupNode.SumKeyword}(", "ids", ").Column",
                "The total of a column over every row in a list of linked rows.");

        if (FunctionCatalog.TryGet(call.Function, out var info))
        {
            int slot = call.InOrder ? info.Parameters.Count + 1
                : call.InBy && (info.AcceptsBy || info.Name == SqlStatement.FunctionName) ? info.Parameters.Count
                : ArgumentSlot(info.Parameters, call.ArgumentIndex);
            var signature = FunctionCatalog.FormatSignature(info.Name, info.Parameters, info.AcceptsBy, slot);
            return new SignatureHelp(signature.Before, signature.Active, signature.After, info.Summary);
        }

        foreach (var (name, definition) in customFunctions)
        {
            if (!name.Equals(call.Function, StringComparison.OrdinalIgnoreCase)) continue;

            var parsed = FormulaParser.ParseDefinition(definition);
            var parameters = parsed.Parameters.Select(p => new ParameterInfo(p)).ToList();
            int slot = ArgumentSlot(parameters, call.ArgumentIndex);
            var signature = FunctionCatalog.FormatSignature(name, parameters, acceptsBy: false, slot);

            int arrow = definition.IndexOf("=>", StringComparison.Ordinal);
            string body = arrow >= 0 ? FunctionCatalog.OneLine(definition[(arrow + 2)..]) : string.Empty;
            string summary = body.Length == 0 ? "A custom function of this table." : $"Custom function of this table: {body}";
            return new SignatureHelp(signature.Before, signature.Active, signature.After, summary);
        }

        if (call.Function.Equals(CaseWords.Start, StringComparison.OrdinalIgnoreCase)) return DescribeCase(new OpenCase());

        // Not a function at all: say so while it is being typed, with a suggestion if there is one.
        string suggestion = FunctionCatalog.DidYouMean(call.Function, FunctionCatalog.All.Select(f => f.Name).Concat(customFunctions.Select(f => f.Key)));
        return new SignatureHelp($"{call.Function}(", string.Empty, "...)", $"{call.Function} is not a function.{suggestion}");
    }

    /// <summary>What goes through a whole column where these look at one row. In a spreadsheet the same names do both.</summary>
    private static readonly Dictionary<string, string> WholeColumn = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SUM"] = "COLUMN_SUM", ["AVERAGE"] = "COLUMN_AVG", ["MIN"] = "COLUMN_MIN", ["MAX"] = "COLUMN_MAX", ["COUNT"] = "COLUMN_COUNT"
    };

    /// <summary>
    /// For a formula with a call such as SUM(Amount), which gives just this row's amount: says so, and what gives the total.
    /// Null if there is none.
    /// </summary>
    public static string? DescribeLoneColumn(string source, Func<string, bool> isColumn)
    {
        if (!FormulaSyntax.IsFormula(source)) return null;
        foreach (var call in FormulaParser.ParseCell(source).Calls)
        {
            if (call.Args.Count != 1 || call.Args[0] is not ReferenceNode column || !isColumn(column.Name) ||
                !WholeColumn.TryGetValue(call.Name, out string? whole)) continue;
            string name = FormulaSyntax.QuoteColumnName(column.Name);
            return $"{call.Name.ToUpperInvariant()}({name}) looks at this row only. For the whole column, use {whole}({name}).";
        }
        return null;
    }

    /// <summary>The parameter an argument position belongs to; a repeating last parameter takes all the later ones.</summary>
    private static int ArgumentSlot(IReadOnlyList<ParameterInfo> parameters, int argumentIndex)
    {
        if (argumentIndex < parameters.Count) return argumentIndex;
        return parameters.Count > 0 && parameters[^1].Repeats ? parameters.Count - 1 : -1;
    }
}
