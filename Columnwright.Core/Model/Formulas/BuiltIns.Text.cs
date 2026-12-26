namespace Columnwright;

/// <summary>Finding, replacing and repeating text; character codes; TEXT; and joining a list.</summary>
internal static partial class BuiltIns
{
    private const int MaxTextLength = 32767;

    private static void AddMoreText()
    {
        Add("FIND", 2, 3, Find);
        Add("SUBSTITUTE", 3, 4, Substitute);
        Add("REPT", 2, 2, Rept);
        Add("PROPER", 1, 1, (ev, a) => ev.TryText(a[0], out string s, out var e) ? FormulaValue.FromText(Proper(s)) : e);
        Add("EXACT", 2, 2, (ev, a) =>
            !ev.TryText(a[0], out string x, out var e) ? e :
            !ev.TryText(a[1], out string y, out e) ? e :
            FormulaValue.FromBool(string.Equals(x, y, StringComparison.Ordinal)));
        Add("CHAR", 1, 1, Char);
        Add("CODE", 1, 1, Code);
        Add("TEXT", 2, 2, (ev, a) =>
        {
            var value = ev.Eval(a[0]);
            return ev.TryText(a[1], out string format, out var e) ? FormulaFormat.Text(value, format) : e;
        });
        Add("TEXTJOIN", 3, -1, TextJoin);
        Add("URLENCODE", 1, 1, (ev, a) => ev.TryText(a[0], out string s, out var e)
            ? FormulaValue.FromText(Uri.EscapeDataString(s))
            : e);
    }

    /// <summary>FIND(find, within, [start]): the position (the first character is 1) of find, matching case. #VALUE! if absent.</summary>
    private static FormulaValue Find(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        if (!ev.TryText(a[0], out string find, out var error)) return error;
        if (!ev.TryText(a[1], out string within, out error)) return error;
        double start = 1;
        if (a.Count > 2 && !ev.TryNumber(a[2], out start, out error)) return error;

        if (start < 1 || start > within.Length + 1)
            return FormulaValue.Error(FormulaErrors.Value, "The start position must be inside the text");

        int index = within.IndexOf(find, (int)start - 1, StringComparison.Ordinal);
        return index < 0
            ? FormulaValue.Error(FormulaErrors.Value, $"'{find}' was not found in the text")
            : FormulaValue.FromNumber(index + 1);
    }

    /// <summary>SUBSTITUTE(text, old, new, [instance]): replaces every occurrence of old, or only the nth when instance is given.</summary>
    private static FormulaValue Substitute(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        if (!ev.TryText(a[0], out string text, out var error)) return error;
        if (!ev.TryText(a[1], out string old, out error)) return error;
        if (!ev.TryText(a[2], out string replacement, out error)) return error;
        double instance = 0;
        if (a.Count > 3)
        {
            if (!ev.TryNumber(a[3], out instance, out error)) return error;
            if (instance < 1) return FormulaValue.Error(FormulaErrors.Value, "The instance must be 1 or more");
        }

        if (old.Length == 0) return FormulaValue.FromText(text);
        if (a.Count <= 3) return FormulaValue.FromText(text.Replace(old, replacement, StringComparison.Ordinal));

        int position = -1;
        for (int n = 0; n < (int)instance; n++)
        {
            position = text.IndexOf(old, position + 1, StringComparison.Ordinal);
            if (position < 0) return FormulaValue.FromText(text); // fewer occurrences than asked for: unchanged
        }
        return FormulaValue.FromText(text.Substring(0, position) + replacement + text.Substring(position + old.Length));
    }

    private static FormulaValue Rept(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        if (!ev.TryText(a[0], out string text, out var error)) return error;
        if (!ev.TryNumber(a[1], out double times, out error)) return error;
        if (times < 0) return FormulaValue.Error(FormulaErrors.Value, "The number of repeats cannot be negative");
        if (text.Length * Math.Truncate(times) > MaxTextLength)
            return FormulaValue.Error(FormulaErrors.Value, $"The result would be longer than {MaxTextLength:N0} characters");
        return FormulaValue.FromText(string.Concat(Enumerable.Repeat(text, (int)times)));
    }

    /// <summary>Capitalises the first letter of each word and lower-cases the rest; a word starts after anything that isn't a letter.</summary>
    private static string Proper(string text)
    {
        var chars = text.ToCharArray();
        bool inWord = false;
        for (int i = 0; i < chars.Length; i++)
        {
            if (char.IsLetter(chars[i]))
            {
                chars[i] = inWord ? char.ToLowerInvariant(chars[i]) : char.ToUpperInvariant(chars[i]);
                inWord = true;
            }
            else inWord = false;
        }
        return new string(chars);
    }

    private static FormulaValue Char(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        if (!ev.TryNumber(a[0], out double code, out var error)) return error;
        if (code < 1 || code > 65535) return FormulaValue.Error(FormulaErrors.Value, "The character code must be from 1 to 65535");
        return FormulaValue.FromText(((char)(int)code).ToString());
    }

    private static FormulaValue Code(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        if (!ev.TryText(a[0], out string text, out var error)) return error;
        return text.Length == 0
            ? FormulaValue.Error(FormulaErrors.Value, "There is no character to give the code of")
            : FormulaValue.FromNumber(text[0]);
    }

    /// <summary>TEXTJOIN(delimiter, ignoreEmpty, value1, value2, ...): joins the values with the delimiter between them.</summary>
    private static FormulaValue TextJoin(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        if (!ev.TryText(a[0], out string delimiter, out var error)) return error;
        if (!ev.TryNumber(a[1], out double ignoreEmpty, out error)) return error;

        var parts = new List<string>();
        for (int i = 2; i < a.Count; i++)
        {
            if (!ev.TryText(a[i], out string text, out error)) return error;
            if (ignoreEmpty != 0 && text.Length == 0) continue;
            parts.Add(text);
        }

        string joined = string.Join(delimiter, parts);
        return joined.Length > MaxTextLength
            ? FormulaValue.Error(FormulaErrors.Value, $"The result would be longer than {MaxTextLength:N0} characters")
            : FormulaValue.FromText(joined);
    }
}
