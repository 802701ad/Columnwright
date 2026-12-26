using System.Globalization;
using System.Text;

namespace Columnwright;

internal enum TokenKind
{
    End, Number, Text, Bracket, Ident,
    Plus, Minus, Star, Slash, Caret, Concat, Question, Colon, Dot,
    Eq, Ne, Lt, Le, Gt, Ge,
    LParen, RParen, Comma, Arrow,
    Case, When, Then, Else, EndCase
}

/// <summary>
/// One lexical token. <see cref="Start"/> and <see cref="End"/> delimit it in the source text, which lets
/// callers rewrite a formula without disturbing the user's spacing. <see cref="Text"/> is the decoded
/// content for Text, Bracket and Ident tokens; <see cref="Number"/> the value of a Number token.
/// </summary>
internal readonly record struct Token(TokenKind Kind, int Start, int End, string Text, double Number);

internal sealed class FormulaSyntaxException : Exception
{
    public FormulaSyntaxException(string message, int position) : base(message) => Position = position;

    /// <summary>Zero-based index into the source text, or -1 when no position applies.</summary>
    public int Position { get; }

    /// <summary>The message as shown to the user, with a one-based position.</summary>
    public string Describe() => Position < 0 ? Message : $"{Message} (at position {Position + 1})";
}

/// <summary>
/// Splits formula text into tokens. What a token <em>is</em> depends only on how it is written, never on
/// what columns exist, so a typo can't silently turn into a literal:
/// <list type="bullet">
/// <item>digits or a leading '.': a number (always '.' as the decimal point)</item>
/// <item>"...": text, with "" for a quote inside it</item>
/// <item>[...]: a column name, with ]] for a bracket inside it</item>
/// <item>letters, digits and '_': a function when followed by '(', otherwise a column name</item>
/// </list>
/// The one exception is made at the end: the words of a CASE get kinds of their own (<see cref="CaseWords"/>).
/// </summary>
internal static class FormulaLexer
{
    /// <summary>Tokenizes <paramref name="s"/> from <paramref name="startIndex"/>; the last token is always End.</summary>
    public static List<Token> Tokenize(string s, int startIndex)
    {
        var tokens = new List<Token>();
        int n = s.Length;
        int i = startIndex;

        while (true)
        {
            while (i < n && char.IsWhiteSpace(s[i])) i++;
            if (i >= n)
            {
                tokens.Add(new Token(TokenKind.End, n, n, string.Empty, 0));
                CaseWords.Mark(tokens);
                return tokens;
            }

            int start = i;
            char c = s[i];

            if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < n && char.IsAsciiDigit(s[i + 1])))
            {
                while (i < n && char.IsAsciiDigit(s[i])) i++;
                if (i < n && s[i] == '.')
                {
                    i++;
                    while (i < n && char.IsAsciiDigit(s[i])) i++;
                }
                if (i < n && (s[i] == 'e' || s[i] == 'E'))
                {
                    int j = i + 1;
                    if (j < n && (s[j] == '+' || s[j] == '-')) j++;
                    if (j < n && char.IsAsciiDigit(s[j]))
                    {
                        while (j < n && char.IsAsciiDigit(s[j])) j++;
                        i = j;
                    }
                }

                double value = double.Parse(s.AsSpan(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
                if (!double.IsFinite(value))
                    throw new FormulaSyntaxException("The number is too large", start);
                tokens.Add(new Token(TokenKind.Number, start, i, string.Empty, value));
                continue;
            }

            if (c == '"')
            {
                var sb = new StringBuilder();
                i++;
                while (true)
                {
                    if (i >= n)
                        throw new FormulaSyntaxException("The text is missing its closing quote", start);
                    if (s[i] == '"')
                    {
                        if (i + 1 < n && s[i + 1] == '"') { sb.Append('"'); i += 2; continue; }
                        i++;
                        break;
                    }
                    sb.Append(s[i++]);
                }
                tokens.Add(new Token(TokenKind.Text, start, i, sb.ToString(), 0));
                continue;
            }

            if (c == '[')
            {
                var sb = new StringBuilder();
                i++;
                while (true)
                {
                    if (i >= n)
                        throw new FormulaSyntaxException("The column name is missing its closing ']'", start);
                    if (s[i] == ']')
                    {
                        if (i + 1 < n && s[i + 1] == ']') { sb.Append(']'); i += 2; continue; }
                        i++;
                        break;
                    }
                    sb.Append(s[i++]);
                }
                if (sb.Length == 0)
                    throw new FormulaSyntaxException("The column name in [] is empty", start);
                tokens.Add(new Token(TokenKind.Bracket, start, i, sb.ToString(), 0));
                continue;
            }

            if (FormulaSyntax.IsIdentifierStart(c))
            {
                i++;
                while (i < n && FormulaSyntax.IsIdentifierPart(s[i])) i++;
                tokens.Add(new Token(TokenKind.Ident, start, i, s.Substring(start, i - start), 0));
                continue;
            }

            char next = i + 1 < n ? s[i + 1] : '\0';
            TokenKind kind;
            int length = 1;
            switch (c)
            {
                case '+': kind = TokenKind.Plus; break;
                case '-': kind = TokenKind.Minus; break;
                case '*': kind = TokenKind.Star; break;
                case '/': kind = TokenKind.Slash; break;
                case '^': kind = TokenKind.Caret; break;
                case '|':
                    if (next == '|') { kind = TokenKind.Concat; length = 2; break; }
                    throw new FormulaSyntaxException("Unexpected character '|' (text is joined with ||)", start);
                case '&':
                    throw new FormulaSyntaxException("'&' is not an operator: join text with ||", start);
                case '?': kind = TokenKind.Question; break;
                case ':': kind = TokenKind.Colon; break;
                case '.': kind = TokenKind.Dot; break; // ".5" was taken as a number above
                case '(': kind = TokenKind.LParen; break;
                case ')': kind = TokenKind.RParen; break;
                case ',': kind = TokenKind.Comma; break;
                case '=':
                    if (next == '>') { kind = TokenKind.Arrow; length = 2; }
                    else kind = TokenKind.Eq;
                    break;
                case '<':
                    if (next == '=') { kind = TokenKind.Le; length = 2; }
                    else if (next == '>') { kind = TokenKind.Ne; length = 2; }
                    else kind = TokenKind.Lt;
                    break;
                case '>':
                    if (next == '=') { kind = TokenKind.Ge; length = 2; }
                    else kind = TokenKind.Gt;
                    break;
                case '!':
                    if (next == '=') { kind = TokenKind.Ne; length = 2; break; }
                    throw new FormulaSyntaxException("Unexpected character '!'", start);
                case '\'':
                    throw new FormulaSyntaxException("Text goes in double quotes, as in \"yes\"", start);
                case '$':
                    throw new FormulaSyntaxException("Unexpected character '$'. Cells have no addresses here: use the column's name, as in =Amount", start);
                default:
                    throw new FormulaSyntaxException($"Unexpected character '{c}'", start);
            }

            i += length;
            tokens.Add(new Token(kind, start, i, string.Empty, 0));
        }
    }
}
