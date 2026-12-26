using System.Text;

namespace Columnwright;

/// <summary>Edits formula text in place, leaving everything the user typed (spacing, casing) untouched.</summary>
internal static class FormulaRewriter
{
    /// <summary>
    /// Rewrites each reference that currently resolves to column <paramref name="targetIndex"/> so it names the column
    /// <paramref name="newName"/>. <paramref name="resolve"/> must answer using the column names as they were before
    /// the rename. Returns <paramref name="source"/> itself when nothing changed (or it can't be tokenized).
    /// </summary>
    public static string RenameColumn(string source, Func<string, int> resolve, int targetIndex, string newName)
    {
        List<Token> tokens;
        try { tokens = FormulaLexer.Tokenize(source, 1); }
        catch (FormulaSyntaxException) { return source; }

        StringBuilder? sb = null;
        int copied = 0;
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];

            // A bracketed name is always a column; a bare name is a column unless a '(' follows it.
            bool isReference = (token.Kind == TokenKind.Bracket
                    || (token.Kind == TokenKind.Ident && tokens[i + 1].Kind != TokenKind.LParen
                        && !FormulaSyntax.IsByKeyword(tokens, i) && !FormulaSyntax.IsOperatorKeyword(tokens, i)
                        && !FormulaSyntax.IsOrderKeyword(tokens, i) && !FormulaSyntax.IsDirectionKeyword(tokens, i)
                        && !(FormulaSyntax.IsStepKeyword(tokens, i) && IsInSqlCall(tokens, i))))
                && !(i > 0 && tokens[i - 1].Kind == TokenKind.Dot);
            if (!isReference || resolve(token.Text) != targetIndex) continue;

            sb ??= new StringBuilder(source.Length + 16);
            sb.Append(source, copied, token.Start - copied).Append(FormulaSyntax.QuoteColumnName(newName));
            copied = token.End;
        }

        if (sb == null) return source;
        sb.Append(source, copied, source.Length - copied);
        return sb.ToString();
    }

    /// <summary>Is the innermost parenthesis around this token the argument list of SQL(...)?</summary>
    private static bool IsInSqlCall(List<Token> tokens, int index)
    {
        int depth = 0;
        for (int i = index - 1; i >= 0; i--)
        {
            if (tokens[i].Kind == TokenKind.RParen) depth++;
            else if (tokens[i].Kind == TokenKind.LParen && depth-- == 0)
                return i > 0 && FormulaSyntax.IsWord(tokens[i - 1], SqlStatement.FunctionName);
        }
        return false;
    }
}
