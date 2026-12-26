namespace Columnwright;

internal delegate FormulaValue BuiltInImpl(FormulaEvaluator ev, IReadOnlyList<FormulaNode> args);

/// <summary>
/// A function that ships with the app. Arguments arrive unevaluated so a function can choose which to
/// evaluate (IF only evaluates the branch it takes).
/// </summary>
internal sealed record BuiltInFunction(string Name, int MinArgs, int MaxArgs, BuiltInImpl Impl)
{
    /// <summary>MaxArgs of -1 means "any number".</summary>
    public string ArgumentRange =>
        MaxArgs < 0 ? $"at least {MinArgs}" :
        MinArgs == MaxArgs ? MinArgs.ToString() :
        $"{MinArgs} to {MaxArgs}";
}

/// <summary>
/// The built-in function library. Everything here works on the values it is handed (from the current row); functions
/// that look at other rows (running totals, lag/lead, ranking) are the analytic functions in <see cref="AnalyticFunctions"/>.
/// </summary>
internal static partial class BuiltIns
{
    private static readonly Dictionary<string, BuiltInFunction> Table = new(StringComparer.OrdinalIgnoreCase);

    static BuiltIns()
    {
        // logic
        Add("IF", 2, 3, If);
        Add("IFERROR", 2, 2, IfError);
        Add("AND", 1, -1, (ev, a) => Logical(ev, a, all: true));
        Add("OR", 1, -1, (ev, a) => Logical(ev, a, all: false));
        Add("NOT", 1, 1, (ev, a) => ev.TryNumber(a[0], out double x, out var e) ? FormulaValue.FromBool(x == 0) : e);
        Add("ISBLANK", 1, 1, (ev, a) => FormulaValue.FromBool(ev.Eval(a[0]).IsBlank));
        Add("ISNUMBER", 1, 1, (ev, a) => FormulaValue.FromBool(ev.Eval(a[0]).Kind == FormulaValue.Kinds.Number));
        Add("ISERROR", 1, 1, (ev, a) => FormulaValue.FromBool(ev.Eval(a[0]).IsError));

        // math
        Add("ABS", 1, 1, (ev, a) => ev.TryNumber(a[0], out double x, out var e) ? FormulaValue.FromNumber(Math.Abs(x)) : e);
        Add("ROUND", 1, 2, Round);
        Add("FLOOR", 1, 1, (ev, a) => ev.TryNumber(a[0], out double x, out var e) ? FormulaValue.FromNumber(Math.Floor(x)) : e);
        Add("CEILING", 1, 1, (ev, a) => ev.TryNumber(a[0], out double x, out var e) ? FormulaValue.FromNumber(Math.Ceiling(x)) : e);
        Add("SQRT", 1, 1, Sqrt);
        Add("POWER", 2, 2, (ev, a) =>
            !ev.TryNumber(a[0], out double x, out var e) ? e :
            !ev.TryNumber(a[1], out double y, out e) ? e :
            FormulaValue.FromNumber(Math.Pow(x, y)));
        Add("MOD", 2, 2, Mod);
        Add("SUM", 1, -1, (ev, a) => Aggregate(ev, a, Aggregation.Sum));
        Add("AVERAGE", 1, -1, (ev, a) => Aggregate(ev, a, Aggregation.Average));
        Add("MIN", 1, -1, (ev, a) => Aggregate(ev, a, Aggregation.Min));
        Add("MAX", 1, -1, (ev, a) => Aggregate(ev, a, Aggregation.Max));

        // text
        Add("LEN", 1, 1, (ev, a) => ev.TryText(a[0], out string s, out var e) ? FormulaValue.FromNumber(s.Length) : e);
        Add("UPPER", 1, 1, (ev, a) => ev.TryText(a[0], out string s, out var e) ? FormulaValue.FromText(s.ToUpperInvariant()) : e);
        Add("LOWER", 1, 1, (ev, a) => ev.TryText(a[0], out string s, out var e) ? FormulaValue.FromText(s.ToLowerInvariant()) : e);
        Add("TRIM", 1, 1, (ev, a) => ev.TryText(a[0], out string s, out var e)
            ? FormulaValue.FromText(string.Join(" ", s.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            : e);
        Add("LEFT", 1, 2, (ev, a) => Edge(ev, a, fromLeft: true));
        Add("RIGHT", 1, 2, (ev, a) => Edge(ev, a, fromLeft: false));
        Add("MID", 3, 3, Mid);
        Add("CONCAT", 1, -1, Concat);
        Add("VALUE", 1, 1, Value);

        // Listed so the name is reserved and checked like any other; the evaluator handles it itself, for its STEP clause.
        Add(SqlStatement.FunctionName, 1, -1, (ev, a) => FormulaValue.Error(FormulaErrors.Value, "SQL() cannot be used here"));

        // the rest of the library, grouped by theme in BuiltIns.*.cs
        AddMoreLogic();
        AddMoreNumbers();
        AddMoreText();
        AddDates();
    }

    public static IEnumerable<BuiltInFunction> All => Table.Values;

    public static bool TryGet(string name, out BuiltInFunction function) => Table.TryGetValue(name, out function!);

    private static void Add(string name, int min, int max, BuiltInImpl impl) =>
        Table.Add(name, new BuiltInFunction(name, min, max, impl));

    // ── logic ───────────────────────────────────────────────────────────

    private static FormulaValue If(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        if (!ev.TryNumber(a[0], out double condition, out var error)) return error;
        if (condition != 0) return ev.Eval(a[1]);
        return a.Count > 2 ? ev.Eval(a[2]) : default;
    }

    private static FormulaValue IfError(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        var value = ev.Eval(a[0]);
        return value.IsError ? ev.Eval(a[1]) : value;
    }

    private static FormulaValue Logical(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a, bool all)
    {
        bool result = all;
        foreach (var arg in a) // every argument is evaluated, so an error is never hidden by an earlier answer
        {
            if (!ev.TryNumber(arg, out double x, out var error)) return error;
            if (all) result &= x != 0;
            else result |= x != 0;
        }
        return FormulaValue.FromBool(result);
    }

    // ── math ────────────────────────────────────────────────────────────

    private static FormulaValue Round(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        if (!ev.TryNumber(a[0], out double x, out var error)) return error;
        double digits = 0;
        if (a.Count > 1 && !ev.TryNumber(a[1], out digits, out error)) return error;
        return FormulaValue.FromNumber(RoundTo(x, (int)Math.Clamp(Math.Truncate(digits), -100, 100)));
    }

    /// <summary>Rounds half away from zero, going through decimal so 1.005 rounds to 1.01 as people expect.</summary>
    private static double RoundTo(double x, int digits)
    {
        if (digits > 15) return x;

        if (Math.Abs(x) < 7.9e27 && digits >= -27)
        {
            decimal m = (decimal)x;
            if (digits >= 0)
                return (double)Math.Round(m, digits, MidpointRounding.AwayFromZero);

            decimal scale = 1m;
            for (int i = 0; i < -digits; i++) scale *= 10m;
            return (double)(Math.Round(m / scale, 0, MidpointRounding.AwayFromZero) * scale);
        }

        double factor = Math.Pow(10, digits);
        return Math.Round(x * factor, MidpointRounding.AwayFromZero) / factor;
    }

    private static FormulaValue Sqrt(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        if (!ev.TryNumber(a[0], out double x, out var error)) return error;
        return x < 0
            ? FormulaValue.Error(FormulaErrors.Num, "Cannot take the square root of a negative number")
            : FormulaValue.FromNumber(Math.Sqrt(x));
    }

    /// <summary>The remainder takes the sign of the divisor, as in a spreadsheet.</summary>
    private static FormulaValue Mod(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        if (!ev.TryNumber(a[0], out double x, out var error)) return error;
        if (!ev.TryNumber(a[1], out double y, out error)) return error;
        if (y == 0) return FormulaValue.Error(FormulaErrors.DivZero, "Division by zero");
        return FormulaValue.FromNumber(x - y * Math.Floor(x / y));
    }

    private enum Aggregation { Sum, Average, Min, Max }

    /// <summary>Blank arguments are skipped; an argument that is text but not a number is an error.</summary>
    private static FormulaValue Aggregate(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a, Aggregation kind)
    {
        int count = 0;
        double sum = 0, min = double.PositiveInfinity, max = double.NegativeInfinity;

        foreach (var arg in a)
        {
            var value = ev.Eval(arg);
            if (value.IsError) return value;
            if (value.IsBlank) continue;
            if (!value.TryGetNumber(out double x)) return FormulaEvaluator.NotANumber(value);

            count++;
            sum += x;
            min = Math.Min(min, x);
            max = Math.Max(max, x);
        }

        return kind switch
        {
            Aggregation.Sum => FormulaValue.FromNumber(sum),
            Aggregation.Average => count == 0
                ? FormulaValue.Error(FormulaErrors.DivZero, "There are no numbers to average")
                : FormulaValue.FromNumber(sum / count),
            Aggregation.Min => FormulaValue.FromNumber(count == 0 ? 0 : min),
            _ => FormulaValue.FromNumber(count == 0 ? 0 : max)
        };
    }

    // ── text ────────────────────────────────────────────────────────────

    private static bool TryCount(FormulaEvaluator ev, FormulaNode node, out int count, out FormulaValue error)
    {
        count = 0;
        if (!ev.TryNumber(node, out double d, out error)) return false;
        if (d < 0)
        {
            error = FormulaValue.Error(FormulaErrors.Value, "The count cannot be negative");
            return false;
        }
        count = d >= int.MaxValue ? int.MaxValue : (int)Math.Truncate(d);
        return true;
    }

    private static FormulaValue Edge(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a, bool fromLeft)
    {
        if (!ev.TryText(a[0], out string s, out var error)) return error;
        int n = 1;
        if (a.Count > 1 && !TryCount(ev, a[1], out n, out error)) return error;
        if (n >= s.Length) return FormulaValue.FromText(s);
        return FormulaValue.FromText(fromLeft ? s.Substring(0, n) : s.Substring(s.Length - n));
    }

    private static FormulaValue Mid(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        if (!ev.TryText(a[0], out string s, out var error)) return error;
        if (!TryCount(ev, a[1], out int start, out error)) return error;
        if (!TryCount(ev, a[2], out int length, out error)) return error;
        if (start < 1) return FormulaValue.Error(FormulaErrors.Value, "The start position must be at least 1");
        if (start > s.Length) return FormulaValue.FromText(string.Empty);

        int index = start - 1;
        return FormulaValue.FromText(s.Substring(index, Math.Min(length, s.Length - index)));
    }

    private static FormulaValue Concat(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        var parts = new string[a.Count];
        for (int i = 0; i < parts.Length; i++)
            if (!ev.TryText(a[i], out parts[i], out var error)) return error;
        return FormulaValue.FromText(string.Concat(parts));
    }

    private static FormulaValue Value(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        var value = ev.Eval(a[0]);
        if (value.IsError) return value;
        return value.TryGetNumber(out double d) ? FormulaValue.FromNumber(d) : FormulaEvaluator.NotANumber(value);
    }
}
