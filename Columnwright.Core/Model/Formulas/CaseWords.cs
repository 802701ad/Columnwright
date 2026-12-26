namespace Columnwright;

/// <summary>
/// Tells the words of <c>CASE WHEN ... THEN ... ELSE ... END</c> from columns that happen to be called that (End is a
/// common name for one). Only where a word stands decides, never which columns exist:
/// <list type="bullet">
/// <item>WHEN, THEN, ELSE and END are words of a CASE after a complete value inside one, where no column can stand</item>
/// <item>CASE is one where a value can start and another value, or WHEN, comes next, which a column can't have after it</item>
/// </list>
/// The words found get token kinds of their own, so the parser and the rename rewriter can never disagree about them.
/// </summary>
internal static class CaseWords
{
    public const string Start = "CASE";
    public const string Usage = "CASE [value] WHEN condition THEN result ... [ELSE result] END";
    public const string Summary = "The result of the first WHEN that is true. Blank if none is and there is no ELSE.";

    public const string Example = "=CASE WHEN 5 > 10 THEN \"big\" WHEN 5 > 3 THEN \"medium\" ELSE \"small\" END";

    public static void Mark(List<Token> tokens)
    {
        Stack<int>? open = null; // for each CASE not yet ended, how many parentheses were open where it started
        int depth = 0;
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Kind == TokenKind.LParen) depth++;
            else if (token.Kind == TokenKind.RParen)
            {
                depth--;
                while (open is { Count: > 0 } && open.Peek() > depth) open.Pop(); // it never got its END
            }
            if (token.Kind != TokenKind.Ident || (i > 0 && tokens[i - 1].Kind == TokenKind.Dot)) continue;

            bool inside = open is { Count: > 0 } && open.Peek() == depth;
            bool first = i > 0 && tokens[i - 1].Kind == TokenKind.Case && FormulaSyntax.IsWord(token, "WHEN"); // CASE WHEN ...
            if (first || (i > 0 && FormulaSyntax.EndsOperand(tokens, i - 1)))
            {
                if (!inside || WordOf(token) is not { } kind) continue;
                tokens[i] = token with { Kind = kind };
                if (kind == TokenKind.EndCase) open!.Pop();
            }
            else if (FormulaSyntax.IsWord(token, Start) && Starts(tokens, i, inside))
            {
                tokens[i] = token with { Kind = TokenKind.Case };
                (open ??= new Stack<int>()).Push(depth);
            }
        }
    }

    private static TokenKind? WordOf(Token token) =>
        FormulaSyntax.IsWord(token, "WHEN") ? TokenKind.When :
        FormulaSyntax.IsWord(token, "THEN") ? TokenKind.Then :
        FormulaSyntax.IsWord(token, "ELSE") ? TokenKind.Else :
        FormulaSyntax.IsWord(token, "END") ? TokenKind.EndCase : null;

    /// <summary>Does the word CASE here, where a value can start, start a CASE? If not, it is a column or a function.</summary>
    private static bool Starts(List<Token> tokens, int index, bool insideAnother)
    {
        int next = index + 1;
        switch (tokens[next].Kind)
        {
            case TokenKind.Number or TokenKind.Text or TokenKind.Bracket:
                return true;

            case TokenKind.Ident:
                if (FormulaSyntax.IsWord(tokens[next], "WHEN")) return true;
                if (insideAnother && WordOf(tokens[next]) != null) return false; // ... THEN Case ELSE ...
                return !FormulaSyntax.IsOperatorKeyword(tokens, next) && !FormulaSyntax.IsByKeyword(tokens, next)
                    && !FormulaSyntax.IsOrderKeyword(tokens, next) && !FormulaSyntax.IsDirectionKeyword(tokens, next)
                    && !FormulaSyntax.IsStepKeyword(tokens, next);

            case TokenKind.LParen: // CASE (a + b) WHEN ..., or a function called Case
                return WhenFollows(tokens, next);

            default:
                return false;
        }
    }

    private static bool WhenFollows(List<Token> tokens, int from)
    {
        int depth = 0;
        for (int i = from; i < tokens.Count; i++)
        {
            if (tokens[i].Kind == TokenKind.LParen) depth++;
            else if (tokens[i].Kind == TokenKind.RParen && --depth < 0) return false;
            else if (depth > 0) continue;
            else if (tokens[i].Kind == TokenKind.Comma) return false;
            else if (FormulaSyntax.IsWord(tokens[i], "WHEN") && FormulaSyntax.EndsOperand(tokens, i - 1)) return true;
        }
        return false;
    }
}