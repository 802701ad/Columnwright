namespace Columnwright;

/// <summary>Rounding in a chosen direction, exponentials and trigonometry, and statistics over a list of numbers.</summary>
internal static partial class BuiltIns
{
    private static void AddMoreNumbers()
    {
        Add("ROUNDUP", 1, 2, (ev, a) => RoundDirected(ev, a, awayFromZero: true));
        Add("ROUNDDOWN", 1, 2, (ev, a) => RoundDirected(ev, a, awayFromZero: false));
        Add("EXP", 1, 1, (ev, a) => ev.TryNumber(a[0], out double x, out var e) ? FormulaValue.FromNumber(Math.Exp(x)) : e);
        Add("LN", 1, 1, Ln);
        Add("SIN", 1, 1, (ev, a) => ev.TryNumber(a[0], out double x, out var e) ? FormulaValue.FromNumber(Math.Sin(x)) : e);
        Add("COS", 1, 1, (ev, a) => ev.TryNumber(a[0], out double x, out var e) ? FormulaValue.FromNumber(Math.Cos(x)) : e);
        Add("ATAN2", 2, 2, (ev, a) =>
            !ev.TryNumber(a[0], out double x, out var e) ? e :
            !ev.TryNumber(a[1], out double y, out e) ? e :
            x == 0 && y == 0 ? FormulaValue.Error(FormulaErrors.DivZero, "ATAN2 of 0 and 0 is undefined") :
            FormulaValue.FromNumber(Math.Atan2(y, x)));

        Add("COUNT", 1, -1, (ev, a) => Count(ev, a, nonBlank: false));
        Add("COUNTA", 1, -1, (ev, a) => Count(ev, a, nonBlank: true));
        Add("PRODUCT", 1, -1, Product);
        Add("MEDIAN", 1, -1, Median);
        Add("STDEV", 1, -1, (ev, a) => Spread(ev, a, root: true));
        Add("VAR", 1, -1, (ev, a) => Spread(ev, a, root: false));
    }

    // ── rounding in a direction ─────────────────────────────────────────

    private static FormulaValue RoundDirected(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a, bool awayFromZero)
    {
        if (!ev.TryNumber(a[0], out double x, out var error)) return error;
        double digits = 0;
        if (a.Count > 1 && !ev.TryNumber(a[1], out digits, out error)) return error;
        return FormulaValue.FromNumber(RoundDirectedTo(x, (int)Math.Clamp(Math.Truncate(digits), -100, 100), awayFromZero));
    }

    /// <summary>
    /// Rounds up (away from zero) or down (towards zero). Goes through decimal so 2.3 rounded up to one place is 2.3,
    /// not 2.4 because 2.3 * 10 happens to be 23.000000000000004.
    /// </summary>
    private static double RoundDirectedTo(double x, int digits, bool awayFromZero)
    {
        if (digits > 15) return x;

        if (Math.Abs(x) < 7.9e27 && digits >= -27)
        {
            try
            {
                decimal scale = 1m;
                for (int i = 0; i < Math.Abs(digits); i++) scale *= 10m;

                decimal m = (decimal)x;
                decimal scaled = digits >= 0 ? m * scale : m / scale;
                decimal whole = Math.Truncate(scaled);
                if (awayFromZero && scaled != whole) whole += Math.Sign(scaled);
                return (double)(digits >= 0 ? whole / scale : whole * scale);
            }
            catch (OverflowException) { /* too big for decimal: fall through */ }
        }

        double factor = Math.Pow(10, digits);
        double value = x * factor;
        return (awayFromZero ? (value < 0 ? Math.Floor(value) : Math.Ceiling(value)) : Math.Truncate(value)) / factor;
    }

    private static FormulaValue Ln(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        if (!ev.TryNumber(a[0], out double x, out var error)) return error;
        return x <= 0
            ? FormulaValue.Error(FormulaErrors.Num, "The logarithm needs a number above 0")
            : FormulaValue.FromNumber(Math.Log(x));
    }

    // ── statistics ──────────────────────────────────────────────────────

    /// <summary>COUNT counts numbers; COUNTA counts anything that isn't blank. Errors are not counted either way.</summary>
    private static FormulaValue Count(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a, bool nonBlank)
    {
        int count = 0;
        foreach (var arg in a)
        {
            var value = ev.Eval(arg);
            if (value.IsError) continue;
            if (nonBlank ? !value.IsBlank : value.Kind == FormulaValue.Kinds.Number) count++;
        }
        return FormulaValue.FromNumber(count);
    }

    /// <summary>The numbers among the arguments: blanks are skipped, other text is an error, and an error is returned as is.</summary>
    private static bool CollectNumbers(FormulaEvaluator ev, IReadOnlyList<FormulaNode> args, List<double> numbers, out FormulaValue error)
    {
        foreach (var arg in args)
        {
            var value = ev.Eval(arg);
            if (value.IsError) { error = value; return false; }
            if (value.IsBlank) continue;
            if (!value.TryGetNumber(out double d)) { error = FormulaEvaluator.NotANumber(value); return false; }
            numbers.Add(d);
        }
        error = default;
        return true;
    }

    private static FormulaValue Product(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        var numbers = new List<double>();
        if (!CollectNumbers(ev, a, numbers, out var error)) return error;
        if (numbers.Count == 0) return FormulaValue.FromNumber(0);

        double product = 1;
        foreach (double n in numbers) product *= n;
        return FormulaValue.FromNumber(product);
    }

    private static FormulaValue Median(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a)
    {
        var numbers = new List<double>();
        if (!CollectNumbers(ev, a, numbers, out var error)) return error;
        if (numbers.Count == 0) return FormulaValue.Error(FormulaErrors.Num, "There are no numbers to find the median of");

        numbers.Sort();
        int mid = numbers.Count / 2;
        return FormulaValue.FromNumber(numbers.Count % 2 == 1 ? numbers[mid] : (numbers[mid - 1] + numbers[mid]) / 2);
    }

    /// <summary>The sample variance (dividing by n - 1), or its square root, the sample standard deviation.</summary>
    private static FormulaValue Spread(FormulaEvaluator ev, IReadOnlyList<FormulaNode> a, bool root)
    {
        var numbers = new List<double>();
        if (!CollectNumbers(ev, a, numbers, out var error)) return error;
        if (numbers.Count < 2) return FormulaValue.Error(FormulaErrors.DivZero, "At least two numbers are needed");

        double mean = numbers.Sum() / numbers.Count;
        double variance = numbers.Sum(n => (n - mean) * (n - mean)) / (numbers.Count - 1);
        return FormulaValue.FromNumber(root ? Math.Sqrt(variance) : variance);
    }
}
