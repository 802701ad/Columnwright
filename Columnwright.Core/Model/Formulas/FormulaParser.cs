namespace Columnwright;

/// <summary>The outcome of parsing one cell formula: a tree, or an error message (never both).</summary>
internal sealed class ParsedFormula
{
    private ParsedFormula(FormulaNode? root, string? error, IReadOnlyList<string> references, IReadOnlyList<CallNode> calls,
        IReadOnlyList<LookupNode>? lookups = null)
    {
        Lookups = lookups ?? Array.Empty<LookupNode>();
        Root = root;
        Error = error;
        References = references;
        Calls = calls;
    }

    public FormulaNode? Root { get; }
    public string? Error { get; }

    /// <summary>Distinct column names the formula mentions, in order of first use.</summary>
    public IReadOnlyList<string> References { get; }

    /// <summary>Every function call in the formula (for checking names and argument counts).</summary>
    public IReadOnlyList<CallNode> Calls { get; }

    /// <summary>Every LookupByID in the formula.</summary>
    public IReadOnlyList<LookupNode> Lookups { get; }

    public static ParsedFormula Success(FormulaNode root)
    {
        var refs = new List<string>();
        var calls = new List<CallNode>();
        var lookups = new List<LookupNode>();
        FormulaAnalysis.Collect(root, refs, calls, lookups);
        return new ParsedFormula(root, null, refs, calls, lookups);
    }

    public static ParsedFormula Failure(string error) =>
        new(null, error, Array.Empty<string>(), Array.Empty<CallNode>());
}

/// <summary>A parsed custom function definition: <c>price, cost =&gt; (price - cost) / price</c>.</summary>
internal sealed class ParsedDefinition
{
    private ParsedDefinition(IReadOnlyList<string> parameters, FormulaNode? body, string? error,
        IReadOnlyList<string> references, IReadOnlyList<CallNode> calls, IReadOnlyList<LookupNode> lookups)
    {
        Lookups = lookups;
        Parameters = parameters;
        Body = body;
        Error = error;
        References = references;
        Calls = calls;
    }

    public IReadOnlyList<string> Parameters { get; }
    public FormulaNode? Body { get; }
    public string? Error { get; }
    public IReadOnlyList<string> References { get; }
    public IReadOnlyList<CallNode> Calls { get; }
    public IReadOnlyList<LookupNode> Lookups { get; }

    public static ParsedDefinition Success(IReadOnlyList<string> parameters, FormulaNode body)
    {
        var refs = new List<string>();
        var calls = new List<CallNode>();
        var lookups = new List<LookupNode>();
        FormulaAnalysis.Collect(body, refs, calls, lookups);
        return new ParsedDefinition(parameters, body, null, refs, calls, lookups);
    }

    public static ParsedDefinition Failure(string error) =>
        new(Array.Empty<string>(), null, error, Array.Empty<string>(), Array.Empty<CallNode>(), Array.Empty<LookupNode>());
}

internal static class FormulaAnalysis
{
    /// <summary>Collects the distinct names referenced and all calls made anywhere under <paramref name="node"/>.</summary>
    public static void Collect(FormulaNode node, List<string> references, List<CallNode> calls, List<LookupNode>? lookups = null)
    {
        switch (node)
        {
            case ReferenceNode r:
                if (!references.Contains(r.Name, StringComparer.Ordinal)) references.Add(r.Name);
                break;
            case UnaryNode u:
                Collect(u.Operand, references, calls, lookups);
                break;
            case BinaryNode b:
                Collect(b.Left, references, calls, lookups);
                Collect(b.Right, references, calls, lookups);
                break;
            case CallNode c:
                calls.Add(c);
                foreach (var arg in c.Args) Collect(arg, references, calls, lookups);
                if (c.By != null) Collect(c.By, references, calls, lookups);
                if (c.Step != null) Collect(c.Step, references, calls, lookups);
                if (c.Order != null)
                    foreach (var order in c.Order) Collect(order.Key, references, calls, lookups);
                break;
            case LookupNode l:
                lookups?.Add(l);
                Collect(l.Id, references, calls, lookups);
                break;
        }
    }
}

/// <summary>
/// Recursive-descent parser. From loosest to tightest binding:
/// <code>
/// conditional  c ? a : b   (right-associative; the same as IF(c, a, b))
/// or           OR
/// and          AND
/// comparison   =  &lt;&gt;  !=  &lt;  &lt;=  &gt;  &gt;=
/// concat       ||
/// additive     +  -
/// term         *  /
/// power        ^   (right-associative; binds looser than unary minus, so -2^2 is 4, as in Excel)
/// unary        -  +
/// primary      number, "text", column, [column name], f(args), LookupByID(id).column, (expression),
///              CASE [a] WHEN b THEN c ... [ELSE d] END   (the same as IFS, or SWITCH when a is given)
/// </code>
/// </summary>
internal sealed class FormulaParser
{
    /// <summary>Deepest allowed nesting, so evaluation recursion stays shallow.</summary>
    public const int MaxDepth = 128;

    private readonly string _source;
    private readonly List<Token> _tokens;
    private int _pos;
    private int _nesting;

    private FormulaParser(string source, List<Token> tokens, int position)
    {
        _source = source;
        _tokens = tokens;
        _pos = position;
    }

    /// <summary>Parses a cell formula. <paramref name="source"/> includes its leading '='.</summary>
    public static ParsedFormula ParseCell(string source)
    {
        try
        {
            var tokens = FormulaLexer.Tokenize(source, 1);
            if (tokens[0].Kind == TokenKind.End)
                throw new FormulaSyntaxException("The formula is empty", -1);

            var parser = new FormulaParser(source, tokens, 0);
            var root = parser.ParseExpression();
            parser.ExpectEnd();
            return ParsedFormula.Success(root);
        }
        catch (FormulaSyntaxException ex)
        {
            return ParsedFormula.Failure(ex.Describe());
        }
    }

    /// <summary>
    /// Parses a custom function definition: <c>params =&gt; expression</c>, where params is a comma-separated
    /// list of names, optionally in parentheses, and may be empty.
    /// </summary>
    public static ParsedDefinition ParseDefinition(string text)
    {
        try
        {
            var tokens = FormulaLexer.Tokenize(text, 0);
            int arrow = tokens.FindIndex(t => t.Kind == TokenKind.Arrow);
            if (arrow < 0)
                throw new FormulaSyntaxException("Expected 'parameters => expression'", -1);

            var parameters = ParseParameters(tokens, arrow);
            if (tokens[arrow + 1].Kind == TokenKind.End)
                throw new FormulaSyntaxException("The function body is empty", -1);

            var parser = new FormulaParser(text, tokens, arrow + 1);
            var body = parser.ParseExpression();
            parser.ExpectEnd();
            return ParsedDefinition.Success(parameters, body);
        }
        catch (FormulaSyntaxException ex)
        {
            return ParsedDefinition.Failure(ex.Describe());
        }
    }

    private static List<string> ParseParameters(List<Token> tokens, int arrow)
    {
        int i = 0, end = arrow;
        if (arrow > 0 && tokens[0].Kind == TokenKind.LParen)
        {
            if (arrow < 2 || tokens[arrow - 1].Kind != TokenKind.RParen)
                throw new FormulaSyntaxException("Expected ')' before '=>'", tokens[arrow].Start);
            i = 1;
            end = arrow - 1;
        }

        var names = new List<string>();
        while (i < end)
        {
            if (tokens[i].Kind != TokenKind.Ident)
                throw new FormulaSyntaxException("Expected a parameter name", tokens[i].Start);

            string name = tokens[i].Text;
            if (names.Contains(name, StringComparer.OrdinalIgnoreCase))
                throw new FormulaSyntaxException($"The parameter '{name}' is listed twice", tokens[i].Start);
            names.Add(name);
            i++;

            if (i == end) break;
            if (tokens[i].Kind != TokenKind.Comma)
                throw new FormulaSyntaxException("Expected ',' between parameters", tokens[i].Start);
            i++;
            if (i == end)
                throw new FormulaSyntaxException("Expected a parameter name after ','", tokens[i].Start);
        }
        return names;
    }

    // ── grammar ─────────────────────────────────────────────────────────

    private Token Peek => _tokens[_pos];

    private FormulaNode ParseExpression()
    {
        Enter();
        var node = ParseOr();
        if (Peek.Kind == TokenKind.Question)
        {
            _pos++;
            var whenTrue = ParseExpression();
            if (Peek.Kind != TokenKind.Colon)
                throw new FormulaSyntaxException($"Expected ':' but found {Describe(Peek)}", Peek.Start);
            _pos++;
            var whenFalse = ParseExpression();
            node = Make(new CallNode("IF", new[] { node, whenTrue, whenFalse }));
        }
        _nesting--;
        return node;
    }

    // Infix AND and OR are the functions of the same names, so both forms always agree.
    private FormulaNode ParseOr()
    {
        var left = ParseAnd();
        while (FormulaSyntax.IsWord(Peek, "OR"))
        {
            _pos++;
            left = Make(new CallNode("OR", new[] { left, ParseAnd() }));
        }
        return left;
    }

    private FormulaNode ParseAnd()
    {
        var left = ParseComparison();
        while (FormulaSyntax.IsWord(Peek, "AND"))
        {
            _pos++;
            left = Make(new CallNode("AND", new[] { left, ParseComparison() }));
        }
        return left;
    }

    private FormulaNode ParseComparison()
    {
        var left = ParseConcat();
        while (true)
        {
            BinaryOp op;
            switch (Peek.Kind)
            {
                case TokenKind.Eq: op = BinaryOp.Equal; break;
                case TokenKind.Ne: op = BinaryOp.NotEqual; break;
                case TokenKind.Lt: op = BinaryOp.Less; break;
                case TokenKind.Le: op = BinaryOp.LessOrEqual; break;
                case TokenKind.Gt: op = BinaryOp.Greater; break;
                case TokenKind.Ge: op = BinaryOp.GreaterOrEqual; break;
                default: return left;
            }
            _pos++;
            left = Make(new BinaryNode(op, left, ParseConcat()));
        }
    }

    private FormulaNode ParseConcat()
    {
        var left = ParseAdditive();
        while (Peek.Kind == TokenKind.Concat)
        {
            _pos++;
            left = Make(new BinaryNode(BinaryOp.Concat, left, ParseAdditive()));
        }
        return left;
    }

    private FormulaNode ParseAdditive()
    {
        var left = ParseTerm();
        while (Peek.Kind is TokenKind.Plus or TokenKind.Minus)
        {
            var op = Peek.Kind == TokenKind.Plus ? BinaryOp.Add : BinaryOp.Subtract;
            _pos++;
            left = Make(new BinaryNode(op, left, ParseTerm()));
        }
        return left;
    }

    private FormulaNode ParseTerm()
    {
        var left = ParsePower();
        while (Peek.Kind is TokenKind.Star or TokenKind.Slash)
        {
            var op = Peek.Kind == TokenKind.Star ? BinaryOp.Multiply : BinaryOp.Divide;
            _pos++;
            left = Make(new BinaryNode(op, left, ParsePower()));
        }
        return left;
    }

    private FormulaNode ParsePower()
    {
        var left = ParseUnary();
        if (Peek.Kind != TokenKind.Caret) return left;

        _pos++;
        Enter();
        var right = ParsePower();
        _nesting--;
        return Make(new BinaryNode(BinaryOp.Power, left, right));
    }

    private FormulaNode ParseUnary()
    {
        if (Peek.Kind is TokenKind.Minus or TokenKind.Plus)
        {
            var op = Peek.Kind == TokenKind.Minus ? UnaryOp.Negate : UnaryOp.Plus;
            _pos++;
            Enter();
            var operand = ParseUnary();
            _nesting--;
            return Make(new UnaryNode(op, operand));
        }
        return ParsePrimary();
    }

    private FormulaNode ParsePrimary()
    {
        var t = Peek;
        switch (t.Kind)
        {
            case TokenKind.Number:
                _pos++;
                return new NumberNode(t.Number);

            case TokenKind.Text:
                _pos++;
                return new TextNode(t.Text);

            case TokenKind.Bracket:
                _pos++;
                return new ReferenceNode(t.Text);

            case TokenKind.Ident:
                _pos++;
                if (Peek.Kind != TokenKind.LParen) return new ReferenceNode(t.Text);
                if (FormulaSyntax.IsWord(t, LookupNode.Keyword)) return ParseLookup(sum: false);
                return FormulaSyntax.IsWord(t, LookupNode.SumKeyword) ? ParseLookup(sum: true) : ParseCall(t);

            case TokenKind.Case:
                return ParseCase();

            case TokenKind.LParen:
            {
                _pos++;
                var inner = ParseExpression();
                if (Peek.Kind != TokenKind.RParen)
                    throw Unexpected($"Expected ')' but found {Describe(Peek)}");
                _pos++;
                return inner;
            }

            case TokenKind.End:
                throw new FormulaSyntaxException("The formula ends unexpectedly", t.Start);

            default:
                throw new FormulaSyntaxException($"Unexpected {Describe(t)}", t.Start);
        }
    }

    /// <summary>
    /// Parses <c>CASE WHEN condition THEN result ... [ELSE result] END</c>, or <c>CASE value WHEN match THEN ...</c>. These
    /// are IFS and SWITCH, except that without an ELSE the result is blank, as in SQL, and not #N/A.
    /// </summary>
    private FormulaNode ParseCase()
    {
        Enter();
        _pos++; // CASE
        var args = new List<FormulaNode>();
        bool matches = Peek.Kind != TokenKind.When;
        if (matches)
        {
            args.Add(ParseExpression());
            if (Peek.Kind != TokenKind.When) throw Unexpected($"Expected WHEN but found {Describe(Peek)}");
        }
        while (Peek.Kind == TokenKind.When)
        {
            _pos++;
            args.Add(ParseExpression());
            if (Peek.Kind != TokenKind.Then) throw Unexpected($"Expected THEN but found {Describe(Peek)}");
            _pos++;
            args.Add(ParseExpression());
        }

        FormulaNode otherwise = new CallNode("IF", new FormulaNode[] { new NumberNode(0), new NumberNode(0) }); // gives a blank
        bool hasElse = Peek.Kind == TokenKind.Else;
        if (hasElse)
        {
            _pos++;
            otherwise = ParseExpression();
        }
        if (Peek.Kind != TokenKind.EndCase)
            throw Unexpected($"Expected {(hasElse ? "END" : "WHEN, ELSE or END")} but found {Describe(Peek)}");
        _pos++;
        _nesting--;

        if (!matches) args.Add(new NumberNode(1)); // the last condition of an IFS, always true
        args.Add(otherwise);
        return Make(new CallNode(matches ? "SWITCH" : "IFS", args));
    }

    private FormulaNode ParseCall(Token name)
    {
        _pos++; // '('
        var args = new List<FormulaNode>();
        FormulaNode? by = null;
        FormulaNode? step = null;
        List<OrderKey>? order = null;
        bool isSql = FormulaSyntax.IsWord(name, SqlStatement.FunctionName);

        if (Peek.Kind == TokenKind.RParen)
        {
            _pos++;
            return Make(new CallNode(name.Text, args));
        }

        // f(BY key ORDER BY key): no arguments, just the clauses (ROW_NUMBER(BY Region))
        if (ParseRowClauses(ref by, ref order))
            return Make(new CallNode(name.Text, args, by, Order: order));

        while (true)
        {
            args.Add(ParseExpression());
            if (ParseRowClauses(ref by, ref order)) break;
            if (isSql && FormulaSyntax.IsStepKeyword(_tokens, _pos))
            {
                _pos++; // STEP
                step = ParseExpression();
                ExpectCloseParen();
                break;
            }
            if (Peek.Kind == TokenKind.Comma) { _pos++; continue; }
            if (Peek.Kind == TokenKind.RParen) { _pos++; break; }
            throw Unexpected($"Expected ',' or ')' but found {Describe(Peek)}");
        }
        return Make(new CallNode(name.Text, args, by, step, order));
    }

    /// <summary>Parses "(id).column" after LookupByID, with the current token on '('.</summary>
    private FormulaNode ParseLookup(bool sum)
    {
        _pos++; // '('
        var id = ParseExpression();
        ExpectCloseParen();

        if (Peek.Kind != TokenKind.Dot || _tokens[_pos + 1].Kind is not (TokenKind.Ident or TokenKind.Bracket))
            throw new FormulaSyntaxException(sum ? "SumByID needs a column, as in SumByID(Orders).Amount" : "LookupByID needs a column, as in LookupByID(id).Name", Peek.Start);
        var column = _tokens[_pos + 1];
        _pos += 2;
        return Make(new LookupNode(id, column.Text, column.Start, column.End, sum));
    }

    /// <summary>
    /// Parses "[BY key] [ORDER BY key [DESC], ...])" to the end of the call. Returns false, having read nothing, when the
    /// current token starts neither.
    /// </summary>
    private bool ParseRowClauses(ref FormulaNode? by, ref List<OrderKey>? order)
    {
        // The BY of ORDER BY also looks like a keyword, but the current token is never that one here.
        if (FormulaSyntax.IsByKeyword(_tokens, _pos))
        {
            _pos++; // BY
            by = ParseExpression();
        }
        if (FormulaSyntax.IsOrderKeyword(_tokens, _pos))
        {
            _pos += 2; // ORDER BY
            order = new List<OrderKey>();
            while (true)
            {
                var key = ParseExpression();
                bool directed = FormulaSyntax.IsDirectionKeyword(_tokens, _pos);
                order.Add(new OrderKey(key, directed && FormulaSyntax.IsWord(Peek, "DESC")));
                if (directed) _pos++;
                if (Peek.Kind != TokenKind.Comma) break;
                _pos++;
            }
            if (FormulaSyntax.IsWord(Peek, "BY"))
                throw new FormulaSyntaxException("BY goes before ORDER BY", Peek.Start);
        }
        if (by == null && order == null) return false;
        ExpectCloseParen();
        return true;
    }

    private void ExpectCloseParen()
    {
        if (Peek.Kind != TokenKind.RParen)
            throw Unexpected($"Expected ')' but found {Describe(Peek)}");
        _pos++;
    }

    private void ExpectEnd()
    {
        if (Peek.Kind != TokenKind.End)
            throw Unexpected($"Unexpected {Describe(Peek)}");
    }

    /// <summary>The error for the current token. For a range, as in a spreadsheet, it says what to write instead.</summary>
    private FormulaSyntaxException Unexpected(string message)
    {
        if (Peek.Kind != TokenKind.Colon || _pos == 0) return new FormulaSyntaxException(message, Peek.Start);
        Token from = _tokens[_pos - 1], to = _tokens[_pos + 1];
        return from.Kind == TokenKind.Ident && to.Kind == TokenKind.Ident
            ? new FormulaSyntaxException(
                $"There are no ranges such as {from.Text}:{to.Text} here: use the column's name, as in COLUMN_SUM(Amount)", from.Start)
            : new FormulaSyntaxException(message, Peek.Start);
    }

    private void Enter()
    {
        if (++_nesting > MaxDepth)
            throw new FormulaSyntaxException("The formula is nested too deeply", Peek.Start);
    }

    private T Make<T>(T node) where T : FormulaNode
    {
        if (node.Depth > MaxDepth)
            throw new FormulaSyntaxException("The formula is too complex", Peek.Start);
        return node;
    }

    private string Describe(Token t) =>
        t.Kind == TokenKind.End ? "the end of the formula" : $"'{_source.Substring(t.Start, t.End - t.Start)}'";
}
