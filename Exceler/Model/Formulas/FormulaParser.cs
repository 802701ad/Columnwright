namespace Exceler;

/// <summary>The outcome of parsing one cell formula: a tree, or an error message (never both).</summary>
internal sealed class ParsedFormula
{
    private ParsedFormula(FormulaNode? root, string? error, IReadOnlyList<string> references, IReadOnlyList<CallNode> calls)
    {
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

    public static ParsedFormula Success(FormulaNode root)
    {
        var refs = new List<string>();
        var calls = new List<CallNode>();
        FormulaAnalysis.Collect(root, refs, calls);
        return new ParsedFormula(root, null, refs, calls);
    }

    public static ParsedFormula Failure(string error) =>
        new(null, error, Array.Empty<string>(), Array.Empty<CallNode>());
}

/// <summary>A parsed custom function definition: <c>price, cost =&gt; (price - cost) / price</c>.</summary>
internal sealed class ParsedDefinition
{
    private ParsedDefinition(IReadOnlyList<string> parameters, FormulaNode? body, string? error,
        IReadOnlyList<string> references, IReadOnlyList<CallNode> calls)
    {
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

    public static ParsedDefinition Success(IReadOnlyList<string> parameters, FormulaNode body)
    {
        var refs = new List<string>();
        var calls = new List<CallNode>();
        FormulaAnalysis.Collect(body, refs, calls);
        return new ParsedDefinition(parameters, body, null, refs, calls);
    }

    public static ParsedDefinition Failure(string error) =>
        new(Array.Empty<string>(), null, error, Array.Empty<string>(), Array.Empty<CallNode>());
}

internal static class FormulaAnalysis
{
    /// <summary>Collects the distinct names referenced and all calls made anywhere under <paramref name="node"/>.</summary>
    public static void Collect(FormulaNode node, List<string> references, List<CallNode> calls)
    {
        switch (node)
        {
            case ReferenceNode r:
                if (!references.Contains(r.Name, StringComparer.Ordinal)) references.Add(r.Name);
                break;
            case UnaryNode u:
                Collect(u.Operand, references, calls);
                break;
            case BinaryNode b:
                Collect(b.Left, references, calls);
                Collect(b.Right, references, calls);
                break;
            case CallNode c:
                calls.Add(c);
                foreach (var arg in c.Args) Collect(arg, references, calls);
                if (c.By != null) Collect(c.By, references, calls);
                break;
        }
    }
}

/// <summary>
/// Recursive-descent parser. From loosest to tightest binding:
/// <code>
/// comparison   =  &lt;&gt;  !=  &lt;  &lt;=  &gt;  &gt;=
/// concat       &amp;
/// additive     +  -
/// term         *  /
/// power        ^   (right-associative; binds looser than unary minus, so -2^2 is 4, as in Excel)
/// unary        -  +
/// primary      number, "text", column, [column name], f(args), (expression)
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
        var node = ParseComparison();
        _nesting--;
        return node;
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
        while (Peek.Kind == TokenKind.Amp)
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
                return Peek.Kind == TokenKind.LParen ? ParseCall(t) : new ReferenceNode(t.Text);

            case TokenKind.LParen:
            {
                _pos++;
                var inner = ParseExpression();
                if (Peek.Kind != TokenKind.RParen)
                    throw new FormulaSyntaxException($"Expected ')' but found {Describe(Peek)}", Peek.Start);
                _pos++;
                return inner;
            }

            case TokenKind.End:
                throw new FormulaSyntaxException("The formula ends unexpectedly", t.Start);

            default:
                throw new FormulaSyntaxException($"Unexpected {Describe(t)}", t.Start);
        }
    }

    private FormulaNode ParseCall(Token name)
    {
        _pos++; // '('
        var args = new List<FormulaNode>();
        FormulaNode? by = null;

        if (Peek.Kind == TokenKind.RParen)
        {
            _pos++;
            return Make(new CallNode(name.Text, args));
        }

        // f(BY key): no arguments, just a partition (ROW_NUMBER(BY Region))
        if (FormulaSyntax.IsByKeyword(_tokens, _pos))
        {
            by = ParseByClause();
            ExpectCloseParen();
            return Make(new CallNode(name.Text, args, by));
        }

        while (true)
        {
            args.Add(ParseExpression());
            if (FormulaSyntax.IsByKeyword(_tokens, _pos))
            {
                by = ParseByClause();
                ExpectCloseParen();
                break;
            }
            if (Peek.Kind == TokenKind.Comma) { _pos++; continue; }
            if (Peek.Kind == TokenKind.RParen) { _pos++; break; }
            throw new FormulaSyntaxException($"Expected ',' or ')' but found {Describe(Peek)}", Peek.Start);
        }
        return Make(new CallNode(name.Text, args, by));
    }

    /// <summary>Parses "BY key", with the current token on BY.</summary>
    private FormulaNode ParseByClause()
    {
        _pos++; // BY
        return ParseExpression();
    }

    private void ExpectCloseParen()
    {
        if (Peek.Kind != TokenKind.RParen)
            throw new FormulaSyntaxException($"Expected ')' but found {Describe(Peek)}", Peek.Start);
        _pos++;
    }

    private void ExpectEnd()
    {
        if (Peek.Kind != TokenKind.End)
            throw new FormulaSyntaxException($"Unexpected {Describe(Peek)}", Peek.Start);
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
