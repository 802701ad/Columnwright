namespace Columnwright;

/// <summary>
/// How the text stored in a cell is interpreted. The stored text is always the source, verbatim:
/// <code>
/// =Qty * [Unit price]     formula (a single leading '=')
/// ==needs review          the literal text "=needs review" (a doubled leading '=' escapes one '=')
/// anything else           literal text
/// </code>
/// Nothing is re-encoded on save or load, so SQLite and TOML hold exactly what the user typed, and a
/// column can freely mix formula cells and literal cells.
/// </summary>
internal static class FormulaSyntax
{
    /// <summary>True for a single leading '=' (including a lone "=", which then fails to parse).</summary>
    public static bool IsFormula(string source) =>
        source.Length > 0 && source[0] == '=' && (source.Length == 1 || source[1] != '=');

    /// <summary>True for text starting with "==": a literal that displays with one '=' removed.</summary>
    public static bool IsEscapedLiteral(string source) =>
        source.Length > 1 && source[0] == '=' && source[1] == '=';

    /// <summary>What a literal cell shows: the source, minus the escaping '=' if there is one.</summary>
    public static string LiteralDisplay(string source) =>
        IsEscapedLiteral(source) ? source.Substring(1) : source;

    /// <summary>
    /// True when the token at <paramref name="index"/> is the BY of an analytic call's partition clause rather than a
    /// column that happens to be called BY. BY is a keyword only inside a call's parentheses: straight after an
    /// argument (<c>f(x BY y)</c>), or first in the list when a key follows (<c>f(BY y)</c>). Elsewhere, such as
    /// <c>f(BY)</c> or <c>f(a, BY)</c>, it is an ordinary column name. The parser and the rename rewriter both use this,
    /// so they can never disagree.
    /// </summary>
    public static bool IsByKeyword(IReadOnlyList<Token> tokens, int index)
    {
        if (index < 1 || index + 1 >= tokens.Count) return false;
        if (tokens[index].Kind != TokenKind.Ident || !tokens[index].Text.Equals("BY", StringComparison.OrdinalIgnoreCase))
            return false;

        switch (tokens[index - 1].Kind)
        {
            case TokenKind.Ident:
                // "f(x BY BY)": the first BY is the keyword, so the second one is a column that happens to be called BY
                return !IsByKeyword(tokens, index - 1) && !IsOperatorKeyword(tokens, index - 1);

            case TokenKind.Number:
            case TokenKind.Text:
            case TokenKind.Bracket:
            case TokenKind.RParen:
            case TokenKind.EndCase:
                return true; // follows a complete argument

            case TokenKind.LParen:
                // first thing in a call's argument list, followed by the start of a key
                return index >= 2 && tokens[index - 2].Kind == TokenKind.Ident
                    && tokens[index + 1].Kind is TokenKind.Number or TokenKind.Text or TokenKind.Bracket or TokenKind.Ident or TokenKind.Case;

            default:
                return false;
        }
    }

    /// <summary>
    /// True when the token at <paramref name="index"/> is the ORDER of an analytic call's ORDER BY rather than a column
    /// called Order. It is followed by BY and comes straight after an argument or a BY key. First in the list it is a
    /// column, as in <c>RUNNING_SUM(Order BY Region)</c>, unless the function takes no arguments: <c>ROW_NUMBER(ORDER BY Date)</c>.
    /// </summary>
    public static bool IsOrderKeyword(IReadOnlyList<Token> tokens, int index)
    {
        if (index < 1 || index + 1 >= tokens.Count || !IsWord(tokens[index], "ORDER") || !IsWord(tokens[index + 1], "BY"))
            return false;

        return tokens[index - 1].Kind == TokenKind.LParen
            ? index >= 2 && tokens[index - 2].Kind == TokenKind.Ident
                && AnalyticFunctions.TryGet(tokens[index - 2].Text, out var function) && function.MaxArgs == 0
            : EndsOperand(tokens, index - 1);
    }

    /// <summary>
    /// True when the token at <paramref name="index"/> is the ASC or DESC after an ORDER BY key rather than a column of
    /// that name. Nothing else can stand between a complete operand and the ',' or ')' after it.
    /// </summary>
    public static bool IsDirectionKeyword(IReadOnlyList<Token> tokens, int index) =>
        index >= 1 && index + 1 < tokens.Count
        && (IsWord(tokens[index], "ASC") || IsWord(tokens[index], "DESC"))
        && tokens[index + 1].Kind is TokenKind.Comma or TokenKind.RParen
        && EndsOperand(tokens, index - 1) && !IsStepKeyword(tokens, index - 1);

    /// <summary>True when the token can be the last one of an operand: a value, a closing ')' or a name that is not a keyword.</summary>
    public static bool EndsOperand(IReadOnlyList<Token> tokens, int index) => tokens[index].Kind switch
    {
        TokenKind.Number or TokenKind.Text or TokenKind.Bracket or TokenKind.RParen or TokenKind.EndCase => true,
        TokenKind.Ident => !IsByKeyword(tokens, index) && !IsOperatorKeyword(tokens, index),
        _ => false
    };

    /// <summary>
    /// True when the token at <paramref name="index"/> is written like the STEP of <c>SQL(... STEP n)</c>: the word STEP
    /// straight after a complete argument, with something following it. Whether the call is SQL is for the caller to check.
    /// </summary>
    public static bool IsStepKeyword(IReadOnlyList<Token> tokens, int index)
    {
        if (index < 1 || index + 1 >= tokens.Count || !IsWord(tokens[index], SqlStatement.StepKeyword)) return false;
        if (tokens[index + 1].Kind is not (TokenKind.Number or TokenKind.Text or TokenKind.Bracket or TokenKind.Ident
            or TokenKind.LParen or TokenKind.Minus or TokenKind.Case))
            return false;

        return tokens[index - 1].Kind switch
        {
            TokenKind.Number or TokenKind.Text or TokenKind.Bracket or TokenKind.RParen or TokenKind.EndCase => true,
            TokenKind.Ident => !IsOperatorKeyword(tokens, index - 1),
            _ => false
        };
    }

    /// <summary>
    /// True when the token at <paramref name="index"/> is the infix AND or OR rather than a column of that name: it is one
    /// of those words and it follows a complete operand.
    /// </summary>
    public static bool IsOperatorKeyword(IReadOnlyList<Token> tokens, int index)
    {
        if (index < 1 || tokens[index].Kind != TokenKind.Ident) return false;
        if (!IsWord(tokens[index], "AND") && !IsWord(tokens[index], "OR")) return false;

        return tokens[index - 1].Kind switch
        {
            TokenKind.Number or TokenKind.Text or TokenKind.Bracket or TokenKind.RParen or TokenKind.EndCase => true,
            TokenKind.Ident => !IsOperatorKeyword(tokens, index - 1) && !IsByKeyword(tokens, index - 1),
            _ => false
        };
    }

    public static bool IsWord(Token token, string word) =>
        token.Kind == TokenKind.Ident && token.Text.Equals(word, StringComparison.OrdinalIgnoreCase);

    public static bool IsIdentifierStart(char c) => c == '_' || char.IsLetter(c);

    public static bool IsIdentifierPart(char c) => c == '_' || char.IsLetterOrDigit(c);

    /// <summary>True when the name can be written without brackets: letters, digits and '_', not starting with a digit.</summary>
    public static bool IsBareIdentifier(string name)
    {
        if (name.Length == 0 || !IsIdentifierStart(name[0])) return false;
        for (int i = 1; i < name.Length; i++)
            if (!IsIdentifierPart(name[i])) return false;
        return true;
    }

    /// <summary>
    /// A column name as it is written inside a formula: bare when possible, otherwise [bracketed]. So is a column called
    /// Case, which can be written bare but could be taken for the start of a CASE where a WHEN follows.
    /// </summary>
    public static string QuoteColumnName(string name) =>
        IsBareIdentifier(name) && !name.Equals(CaseWords.Start, StringComparison.OrdinalIgnoreCase) ? name : "[" + name.Replace("]", "]]") + "]";

    /// <summary>True for what a spreadsheet would take as the address of a cell: A1, bc20.</summary>
    public static bool LooksLikeAddress(string name)
    {
        int letters = name.TakeWhile(char.IsAsciiLetter).Count();
        return letters is >= 1 and <= 3 && letters < name.Length && name.Skip(letters).All(char.IsAsciiDigit);
    }
}
