using System.Text;

namespace Columnwright;

/// <summary>
/// Escape-free value syntax for the grid's TOML files.
///
/// Writing picks the plainest form that can hold the value with no escape sequences:
/// <code>
/// name = "plain text"            no quote, backslash or control character
/// name = 'C:\dir "quoted"'       no apostrophe or control character
/// name = &lt;&lt;EOT                   anything else: newlines, both quote kinds, control characters
/// first line
/// second line
/// EOT
/// </code>
/// A heredoc value is its body lines joined with "\n". The body is stored verbatim; the terminator is
/// the first line that is exactly the tag (trailing spaces/tabs ignored). The writer picks a tag that
/// matches no body line, so any value can be stored. This is not real TOML, so
/// <see cref="ExpandHeredocs"/> must run before the text goes to a TOML parser.
///
/// Line breaks inside a value are canonicalized to "\n" (the file itself uses whatever the editor gives us).
/// The one place escapes can still appear is a column header that mixes ' and " or contains control
/// characters, because a TOML key must fit on one line.
/// </summary>
internal static class HeredocToml
{
    private const string DefaultTag = "EOT";

    // ------------------------------------------------------------------ writing

    /// <summary>Appends <c>key = value</c> (no trailing newline). Heredoc lines are separated by <paramref name="newline"/>.</summary>
    public static void AppendKeyValue(StringBuilder sb, string key, string value, string newline)
    {
        AppendKey(sb, key);
        sb.Append(" = ");

        if (!ContainsControl(value))
        {
            if (value.IndexOf('"') < 0 && value.IndexOf('\\') < 0)
            {
                sb.Append('"').Append(value).Append('"');
                return;
            }

            if (value.IndexOf('\'') < 0)
            {
                sb.Append('\'').Append(value).Append('\'');
                return;
            }
        }

        AppendHeredoc(sb, value, newline);
    }

    private static void AppendHeredoc(StringBuilder sb, string value, string newline)
    {
        List<string> lines = SplitLines(value);
        string tag = PickTag(lines);

        sb.Append("<<").Append(tag);
        foreach (string line in lines)
            sb.Append(newline).Append(line);
        sb.Append(newline).Append(tag);
    }

    /// <summary>
    /// Returns a tag that no body line matches (under the same rule the reader uses to find the terminator).
    /// This is checked against the actual content, not guessed, so a counter always terminates.
    /// Swap in Guid.NewGuid().ToString("N") here if you would rather not have readable tags.
    /// </summary>
    private static string PickTag(List<string> lines)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in lines)
            used.Add(line.TrimEnd(' ', '\t'));

        string tag = DefaultTag;
        for (int n = 1; used.Contains(tag); n++)
            tag = DefaultTag + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return tag;
    }

    /// <summary>A one-line TOML string, for places such as inline tables where a heredoc cannot go.</summary>
    internal static void AppendQuoted(StringBuilder sb, string value)
    {
        if (!ContainsControl(value) && value.IndexOf('"') < 0 && value.IndexOf('\\') < 0)
            sb.Append('"').Append(value).Append('"');
        else if (!ContainsControl(value) && value.IndexOf('\'') < 0)
            sb.Append('\'').Append(value).Append('\'');
        else
        {
            sb.Append('"');
            AppendEscaped(sb, value);
            sb.Append('"');
        }
    }

    internal static void AppendKey(StringBuilder sb, string key)
    {
        if (key.Length > 0 && key.All(IsBareKeyChar))
        {
            sb.Append(key);
        }
        else if (key.IndexOf('\'') < 0 && !ContainsControl(key))
        {
            sb.Append('\'').Append(key).Append('\'');
        }
        else
        {
            // Last resort for keys (see class remarks): a one-line key cannot hold a newline or both quote kinds.
            sb.Append('"');
            AppendEscaped(sb, key);
            sb.Append('"');
        }
    }

    // ------------------------------------------------------------------ reading

    private enum OpenerKind { None, Heredoc, Malformed }

    private enum StringState { None, MultilineBasic, MultilineLiteral }

    /// <summary>
    /// Rewrites every <c>key = &lt;&lt;TAG ... TAG</c> block into an equivalent TOML multiline string, keeping the
    /// line count identical so parser error line numbers still match the editor. Text without heredocs is returned unchanged.
    /// </summary>
    /// <exception cref="FormatException">A heredoc opener is malformed or never terminated (message starts with "Line N:").</exception>
    public static string ExpandHeredocs(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (!text.Contains("<<", StringComparison.Ordinal))
            return text;

        List<string> lines = SplitLines(text);
        var output = new List<string>(lines.Count);
        var state = StringState.None;
        bool expanded = false;

        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i];

            // "<<" can never start a TOML value, so an opener-shaped line is only ambiguous inside a
            // hand-written multiline string; tracking that state keeps those untouched.
            if (state == StringState.None)
            {
                OpenerKind kind = ParseOpener(line, out string prefix, out string tag);

                if (kind == OpenerKind.Malformed)
                    throw new FormatException(
                        $"Line {i + 1}: invalid heredoc opener. Expected 'key = <<TAG' with nothing after the tag; " +
                        "the tag may contain only letters, digits, '_' and '-'.");

                if (kind == OpenerKind.Heredoc)
                {
                    int end = i + 1;
                    while (end < lines.Count && !IsTerminator(lines[end], tag))
                        end++;

                    if (end == lines.Count)
                        throw new FormatException(
                            $"Line {i + 1}: heredoc '<<{tag}' is never closed. Expected a line containing only '{tag}'.");

                    EmitMultilineString(output, prefix, lines, i + 1, end);
                    output.Add(string.Empty); // the terminator line, kept blank so later line numbers don't shift
                    expanded = true;
                    i = end;
                    continue;
                }
            }

            state = ScanLine(line, state);
            output.Add(line);
        }

        return expanded ? string.Join("\n", output) : text;
    }

    /// <summary>Emits <c>prefix """</c>, the escaped body lines, and the closing <c>"""</c> on the last body line.</summary>
    private static void EmitMultilineString(List<string> output, string prefix, List<string> lines, int bodyStart, int bodyEnd)
    {
        if (bodyStart == bodyEnd)
        {
            output.Add(prefix + " \"\"\"\"\"\"");
            return;
        }

        // A newline directly after the opening """ is trimmed by TOML, so the value is exactly the body lines joined by "\n".
        output.Add(prefix + " \"\"\"");
        for (int k = bodyStart; k < bodyEnd; k++)
        {
            var sb = new StringBuilder(lines[k].Length + 8);
            AppendEscaped(sb, lines[k]);
            if (k == bodyEnd - 1)
                sb.Append("\"\"\"");
            output.Add(sb.ToString());
        }
    }

    /// <summary>Recognises <c>key = &lt;&lt;TAG</c>. On success, <paramref name="prefix"/> is the text through the '='.</summary>
    private static OpenerKind ParseOpener(string line, out string prefix, out string tag)
    {
        prefix = tag = string.Empty;

        int p = 0;
        while (true)
        {
            p = SkipBlanks(line, p);
            int next = SkipKeySegment(line, p);
            if (next < 0)
                return OpenerKind.None;

            p = SkipBlanks(line, next);
            if (p < line.Length && line[p] == '.')
            {
                p++;
                continue;
            }
            break;
        }

        if (p >= line.Length || line[p] != '=')
            return OpenerKind.None;

        p++;
        int prefixEnd = p;
        p = SkipBlanks(line, p);

        if (!line.AsSpan(p).StartsWith("<<", StringComparison.Ordinal))
            return OpenerKind.None;

        string rest = line.Substring(p + 2).Trim();
        if (rest.Length == 0 || !rest.All(IsTagChar))
            return OpenerKind.Malformed;

        prefix = line.Substring(0, prefixEnd);
        tag = rest;
        return OpenerKind.Heredoc;
    }

    /// <summary>Returns the index after one bare or quoted key segment starting at <paramref name="p"/>, or -1.</summary>
    private static int SkipKeySegment(string line, int p)
    {
        if (p >= line.Length)
            return -1;

        char ch = line[p];
        if (ch == '"')
            return SkipBasicString(line, p);

        if (ch == '\'')
        {
            int close = line.IndexOf('\'', p + 1);
            return close < 0 ? -1 : close + 1;
        }

        int start = p;
        while (p < line.Length && IsBareKeyChar(line[p]))
            p++;
        return p == start ? -1 : p;
    }

    /// <summary>Returns the index after the closing quote of the basic string starting at <paramref name="p"/>, or -1 if unterminated.</summary>
    private static int SkipBasicString(string line, int p)
    {
        for (int k = p + 1; k < line.Length;)
        {
            if (line[k] == '\\') k += 2;
            else if (line[k] == '"') return k + 1;
            else k++;
        }
        return -1;
    }

    /// <summary>Tracks whether a line leaves us inside a hand-written multiline string, ignoring comments and one-line strings.</summary>
    private static StringState ScanLine(string line, StringState state)
    {
        int i = 0;
        while (i < line.Length)
        {
            switch (state)
            {
                case StringState.MultilineBasic:
                    if (line[i] == '\\') i += 2;
                    else if (IsTriple(line, i, '"')) { state = StringState.None; i += 3; }
                    else i++;
                    break;

                case StringState.MultilineLiteral:
                    if (IsTriple(line, i, '\'')) { state = StringState.None; i += 3; }
                    else i++;
                    break;

                default:
                    char ch = line[i];
                    if (ch == '#') return state;
                    if (IsTriple(line, i, '"')) { state = StringState.MultilineBasic; i += 3; }
                    else if (IsTriple(line, i, '\'')) { state = StringState.MultilineLiteral; i += 3; }
                    else if (ch == '"')
                    {
                        int next = SkipBasicString(line, i);
                        i = next < 0 ? line.Length : next;
                    }
                    else if (ch == '\'')
                    {
                        int close = line.IndexOf('\'', i + 1);
                        i = close < 0 ? line.Length : close + 1;
                    }
                    else i++;
                    break;
            }
        }
        return state;
    }

    // ------------------------------------------------------------------ shared helpers

    /// <summary>The one rule for "this line closes the heredoc". The writer and reader must agree, so both use it.</summary>
    private static bool IsTerminator(string line, string tag)
    {
        int end = line.Length;
        while (end > 0 && (line[end - 1] == ' ' || line[end - 1] == '\t'))
            end--;
        return end == tag.Length && string.CompareOrdinal(line, 0, tag, 0, end) == 0;
    }

    /// <summary>Splits on "\r\n", "\n" or "\r". Always returns at least one line; a trailing break yields a final empty line.</summary>
    internal static List<string> SplitLines(string s)
    {
        var lines = new List<string>();
        int start = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char ch = s[i];
            if (ch != '\r' && ch != '\n')
                continue;

            lines.Add(s.Substring(start, i - start));
            if (ch == '\r' && i + 1 < s.Length && s[i + 1] == '\n')
                i++;
            start = i + 1;
        }
        lines.Add(s.Substring(start));
        return lines;
    }

    /// <summary>Control characters TOML strings can't hold raw: everything below U+0020 except tab, plus DEL. Includes CR and LF.</summary>
    private static bool ContainsControl(string s)
    {
        foreach (char ch in s)
            if ((ch < ' ' && ch != '\t') || ch == '\u007F')
                return true;
        return false;
    }

    /// <summary>TOML basic-string escaping. Internal use only (reader output) except for the rare key fallback.</summary>
    private static void AppendEscaped(StringBuilder sb, string s)
    {
        foreach (char ch in s)
        {
            if (ch == '\\') sb.Append("\\\\");
            else if (ch == '"') sb.Append("\\\"");
            else if ((ch < ' ' && ch != '\t') || ch == '\u007F')
                sb.Append("\\u").Append(((int)ch).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
            else sb.Append(ch);
        }
    }

    private static bool IsTriple(string s, int i, char quote) =>
        i + 2 < s.Length && s[i] == quote && s[i + 1] == quote && s[i + 2] == quote;

    private static int SkipBlanks(string s, int i)
    {
        while (i < s.Length && (s[i] == ' ' || s[i] == '\t'))
            i++;
        return i;
    }

    private static bool IsBareKeyChar(char ch) =>
        ch is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-';

    private static bool IsTagChar(char ch) => IsBareKeyChar(ch);
}