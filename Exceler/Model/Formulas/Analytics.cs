using System.Globalization;

namespace Exceler;

internal enum AnalyticKind { Lag, Lead, First, Last, RowNumber, RowCount, Rank, Running, Moving, Column }

internal enum AggregateKind { Sum, Avg, Min, Max, Count }

/// <summary>
/// A function that looks at other rows of the table. Unlike a built-in, its first argument is an expression that is
/// evaluated down the whole table (in row order), not just on the current row:
/// <code>
/// RUNNING_SUM(Qty * Price)             a running total of the expression
/// RUNNING_SUM(Amount BY Region)        ...restarting for each Region
/// LAG(Price, 1, Price)                 the previous row's Price (this row's Price for the first row)
/// Amount / COLUMN_SUM(Amount)          share of the column total
/// </code>
/// </summary>
/// <remarks>
/// Numbers that shape the calculation (a LAG offset, a MOVING window, a RANK order) must be written in the formula
/// itself, not computed, because one calculation serves every row. MinArgs/MaxArgs do not count the BY clause.
/// </remarks>
internal sealed record AnalyticFunction(string Name, AnalyticKind Kind, AggregateKind Aggregate, int MinArgs, int MaxArgs)
{
    public string ArgumentRange => MinArgs == MaxArgs ? MinArgs.ToString() : $"{MinArgs} to {MaxArgs}";
}

/// <summary>What one analytic call gives for one row. LAG/LEAD with nothing to look at ask for their default instead.</summary>
internal readonly struct AnalyticResult
{
    public AnalyticResult(FormulaValue value, bool useDefault)
    {
        Value = value;
        UseDefault = useDefault;
    }

    public FormulaValue Value { get; }
    public bool UseDefault { get; }
}

/// <summary>Supplies analytic results to a <see cref="FormulaEvaluator"/>; implemented by the row being evaluated.</summary>
internal interface IAnalyticHost
{
    AnalyticResult Lookup(CallNode call, AnalyticFunction function);
}

/// <summary>The answer of one analytic call for every row of the table, computed once.</summary>
internal sealed class AnalyticVector
{
    private readonly FormulaValue[]? _values;
    private readonly bool[]? _useDefault;
    private readonly FormulaValue _uniform;

    public AnalyticVector(FormulaValue[] values, bool[]? useDefault)
    {
        _values = values;
        _useDefault = useDefault;
    }

    private AnalyticVector(FormulaValue uniform) => _uniform = uniform;

    /// <summary>The same value (typically an error) for every row.</summary>
    public static AnalyticVector Uniform(FormulaValue value) => new(value);

    public AnalyticResult At(int row)
    {
        if (_values == null) return new AnalyticResult(_uniform, false);
        if ((uint)row >= (uint)_values.Length) return new AnalyticResult(default, false);
        return new AnalyticResult(_values[row], _useDefault != null && _useDefault[row]);
    }
}

internal static class AnalyticFunctions
{
    private static readonly Dictionary<string, AnalyticFunction> Table = new(StringComparer.OrdinalIgnoreCase);

    static AnalyticFunctions()
    {
        Add("LAG", AnalyticKind.Lag, 1, 3);
        Add("LEAD", AnalyticKind.Lead, 1, 3);
        Add("FIRST", AnalyticKind.First, 1, 1);
        Add("LAST", AnalyticKind.Last, 1, 1);
        Add("ROW_NUMBER", AnalyticKind.RowNumber, 0, 0);
        Add("ROW_COUNT", AnalyticKind.RowCount, 0, 0);
        Add("RANK", AnalyticKind.Rank, 1, 2);

        foreach (var (suffix, aggregate) in new[]
        {
            ("SUM", AggregateKind.Sum), ("AVG", AggregateKind.Avg), ("MIN", AggregateKind.Min),
            ("MAX", AggregateKind.Max), ("COUNT", AggregateKind.Count)
        })
        {
            Add("RUNNING_" + suffix, AnalyticKind.Running, 1, 1, aggregate);
            Add("COLUMN_" + suffix, AnalyticKind.Column, 1, 1, aggregate);
            Add("MOVING_" + suffix, AnalyticKind.Moving, 2, 2, aggregate);
        }
    }

    public static IEnumerable<AnalyticFunction> All => Table.Values;

    public static bool TryGet(string name, out AnalyticFunction function) => Table.TryGetValue(name, out function!);

    private static void Add(string name, AnalyticKind kind, int min, int max, AggregateKind aggregate = AggregateKind.Sum) =>
        Table.Add(name, new AnalyticFunction(name, kind, aggregate, min, max));
}

/// <summary>
/// Computes an analytic call for the whole table at once. Rows are processed in table order; with a BY clause they are
/// first split into partitions (rows whose key is equal), and each partition is processed on its own.
/// </summary>
internal static class AnalyticCompute
{
    /// <summary>Evaluates an expression as it stands on a given row.</summary>
    public delegate FormulaValue EvaluateAt(FormulaNode expression, int row);

    public static AnalyticVector Run(AnalyticFunction function, CallNode call, int rowCount, EvaluateAt evaluateAt)
    {
        string? problem = CheckArguments(function, call);
        if (problem != null)
            return AnalyticVector.Uniform(FormulaValue.Error(FormulaErrors.Value, problem));

        var result = new FormulaValue[rowCount];
        var groups = BuildGroups(call.By, rowCount, evaluateAt, result); // rows whose key is an error get that error

        if (function.Kind == AnalyticKind.RowNumber || function.Kind == AnalyticKind.RowCount)
        {
            foreach (var rows in groups)
                for (int pos = 0; pos < rows.Length; pos++)
                    result[rows[pos]] = FormulaValue.FromNumber(function.Kind == AnalyticKind.RowNumber ? pos + 1 : rows.Length);
            return new AnalyticVector(result, null);
        }

        var values = new FormulaValue[rowCount];
        for (int r = 0; r < rowCount; r++)
            values[r] = evaluateAt(call.Args[0], r);

        bool[]? useDefault = null;
        switch (function.Kind)
        {
            case AnalyticKind.Lag:
            case AnalyticKind.Lead:
                useDefault = new bool[rowCount];
                Offset(function, call, groups, values, result, useDefault);
                break;

            case AnalyticKind.First:
            case AnalyticKind.Last:
                foreach (var rows in groups)
                    foreach (int r in rows)
                        result[r] = values[function.Kind == AnalyticKind.First ? rows[0] : rows[^1]];
                break;

            case AnalyticKind.Rank:
                Rank(call, groups, Prepare(values, numeric: true), result);
                break;

            case AnalyticKind.Running:
                Running(function.Aggregate, groups, Prepare(values, function.Aggregate != AggregateKind.Count), result);
                break;

            case AnalyticKind.Column:
                Column(function.Aggregate, groups, Prepare(values, function.Aggregate != AggregateKind.Count), result);
                break;

            case AnalyticKind.Moving:
                Moving(function.Aggregate, (int)Math.Min(int.MaxValue, WholeNumber(call.Args[1])), groups,
                    Prepare(values, function.Aggregate != AggregateKind.Count), result);
                break;
        }

        return new AnalyticVector(result, useDefault);
    }

    // ── arguments ───────────────────────────────────────────────────────

    private static string? CheckArguments(AnalyticFunction function, CallNode call)
    {
        string usage = $" Usage: {FunctionCatalog.Usage(function.Name)}";
        int n = call.Args.Count;
        if (n < function.MinArgs || n > function.MaxArgs)
            return $"{function.Name} expects {function.ArgumentRange} argument(s) but got {n}.{usage}";

        switch (function.Kind)
        {
            case AnalyticKind.Lag:
            case AnalyticKind.Lead:
                if (n >= 2 && !(TryWhole(call.Args[1], out long offset) && offset >= 0))
                    return $"The offset of {function.Name} must be a whole number such as 1, written in the formula.{usage}";
                break;

            case AnalyticKind.Moving:
                if (!(TryWhole(call.Args[1], out long window) && window >= 1))
                    return $"The window size of {function.Name} must be a whole number of at least 1, written in the formula.{usage}";
                break;

            case AnalyticKind.Rank:
                if (n == 2 && !TryLiteral(call.Args[1], out _))
                    return $"The order of RANK must be 0 (largest first) or 1 (smallest first), written in the formula.{usage}";
                break;
        }
        return null;
    }

    private static bool TryLiteral(FormulaNode node, out double value)
    {
        switch (node)
        {
            case NumberNode n: value = n.Value; return true;
            case UnaryNode { Op: UnaryOp.Negate, Operand: NumberNode n }: value = -n.Value; return true;
            case UnaryNode { Op: UnaryOp.Plus, Operand: NumberNode n }: value = n.Value; return true;
            default: value = 0; return false;
        }
    }

    private static bool TryWhole(FormulaNode node, out long value)
    {
        value = 0;
        if (!TryLiteral(node, out double d) || d != Math.Floor(d) || Math.Abs(d) > int.MaxValue) return false;
        value = (long)d;
        return true;
    }

    private static long WholeNumber(FormulaNode node)
    {
        TryWhole(node, out long value);
        return value;
    }

    // ── partitions ──────────────────────────────────────────────────────

    /// <summary>
    /// The rows of each partition, in table order. Without BY there is one partition holding every row. A row whose
    /// key is an error belongs to no partition; its result is set to that error.
    /// </summary>
    private static List<int[]> BuildGroups(FormulaNode? by, int rowCount, EvaluateAt evaluateAt, FormulaValue[] result)
    {
        if (by == null)
        {
            var all = new int[rowCount];
            for (int i = 0; i < all.Length; i++) all[i] = i;
            return new List<int[]> { all };
        }

        var byKey = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var ordered = new List<List<int>>();
        for (int r = 0; r < rowCount; r++)
        {
            var key = evaluateAt(by, r);
            if (key.IsError) { result[r] = key; continue; }

            string k = KeyOf(key);
            if (!byKey.TryGetValue(k, out var members))
            {
                byKey[k] = members = new List<int>();
                ordered.Add(members);
            }
            members.Add(r);
        }
        return ordered.Select(m => m.ToArray()).ToList();
    }

    /// <summary>Equal keys go together: numbers by value, text ignoring case, blanks with blanks.</summary>
    private static string KeyOf(FormulaValue key)
    {
        switch (key.Kind)
        {
            case FormulaValue.Kinds.Blank:
                return "b";
            case FormulaValue.Kinds.Number:
                key.TryGetNumber(out double d);
                return "n" + (d == 0 ? 0.0 : d).ToString("R", CultureInfo.InvariantCulture);
            default:
                return "t" + key.ToDisplay().ToUpperInvariant();
        }
    }

    // ── numbers ─────────────────────────────────────────────────────────

    /// <summary>The expression's values sorted into blank (0), usable (1) and error (2) ones, with numbers extracted.</summary>
    private sealed class Prepared
    {
        public Prepared(int n)
        {
            Kind = new byte[n];
            Num = new double[n];
            Error = new FormulaValue[n];
        }

        public byte[] Kind { get; }
        public double[] Num { get; }
        public FormulaValue[] Error { get; }
    }

    /// <summary>
    /// With <paramref name="numeric"/>, text that isn't a number is an error; without it (for counting), any
    /// non-blank value is usable.
    /// </summary>
    private static Prepared Prepare(FormulaValue[] values, bool numeric)
    {
        var p = new Prepared(values.Length);
        for (int r = 0; r < values.Length; r++)
        {
            var v = values[r];
            if (v.IsError) { p.Kind[r] = 2; p.Error[r] = v; }
            else if (v.IsBlank) p.Kind[r] = 0;
            else if (!numeric) p.Kind[r] = 1;
            else if (v.TryGetNumber(out double d)) { p.Kind[r] = 1; p.Num[r] = d; }
            else { p.Kind[r] = 2; p.Error[r] = FormulaEvaluator.NotANumber(v); }
        }
        return p;
    }

    /// <summary>A sum that stays exact to far more than 15 digits however long it runs, adding and removing values.</summary>
    private struct Sliding
    {
        private double _sum, _compensation;
        public int Count;

        public void Add(double x)
        {
            Accumulate(x);
            Count++;
        }

        public void Remove(double x)
        {
            Accumulate(-x);
            Count--;
        }

        public readonly double Sum => _sum + _compensation;

        private void Accumulate(double x) // Neumaier's variant of Kahan summation
        {
            double t = _sum + x;
            _compensation += Math.Abs(_sum) >= Math.Abs(x) ? (_sum - t) + x : (x - t) + _sum;
            _sum = t;
        }
    }

    private static FormulaValue Output(AggregateKind aggregate, int count, double sum, double min, double max) => aggregate switch
    {
        AggregateKind.Sum => FormulaValue.FromNumber(sum),
        AggregateKind.Count => FormulaValue.FromNumber(count),
        // no numbers (yet) in the window: show nothing rather than 0 or an error
        AggregateKind.Avg => count == 0 ? default : FormulaValue.FromNumber(sum / count),
        AggregateKind.Min => count == 0 ? default : FormulaValue.FromNumber(min),
        _ => count == 0 ? default : FormulaValue.FromNumber(max)
    };

    // ── the functions ───────────────────────────────────────────────────

    private static void Offset(AnalyticFunction function, CallNode call, List<int[]> groups,
        FormulaValue[] values, FormulaValue[] result, bool[] useDefault)
    {
        long offset = 1;
        if (call.Args.Count >= 2) TryWhole(call.Args[1], out offset);
        if (function.Kind == AnalyticKind.Lag) offset = -offset;

        foreach (var rows in groups)
        {
            for (int pos = 0; pos < rows.Length; pos++)
            {
                long target = pos + offset;
                if (target >= 0 && target < rows.Length) result[rows[pos]] = values[rows[target]];
                else useDefault[rows[pos]] = true;
            }
        }
    }

    private static void Running(AggregateKind aggregate, List<int[]> groups, Prepared p, FormulaValue[] result)
    {
        foreach (var rows in groups)
        {
            var sum = new Sliding();
            double min = 0, max = 0;
            bool failed = false;
            FormulaValue error = default;

            foreach (int r in rows)
            {
                if (p.Kind[r] == 1)
                {
                    double x = p.Num[r];
                    min = sum.Count == 0 ? x : Math.Min(min, x);
                    max = sum.Count == 0 ? x : Math.Max(max, x);
                    sum.Add(x);
                }
                else if (p.Kind[r] == 2 && !failed)
                {
                    failed = true;
                    error = p.Error[r];
                }

                result[r] = failed ? error : Output(aggregate, sum.Count, sum.Sum, min, max);
            }
        }
    }

    private static void Column(AggregateKind aggregate, List<int[]> groups, Prepared p, FormulaValue[] result)
    {
        foreach (var rows in groups)
        {
            var sum = new Sliding();
            double min = 0, max = 0;
            bool failed = false;
            FormulaValue error = default;

            foreach (int r in rows)
            {
                if (p.Kind[r] == 1)
                {
                    double x = p.Num[r];
                    min = sum.Count == 0 ? x : Math.Min(min, x);
                    max = sum.Count == 0 ? x : Math.Max(max, x);
                    sum.Add(x);
                }
                else if (p.Kind[r] == 2 && !failed)
                {
                    failed = true;
                    error = p.Error[r];
                }
            }

            var value = failed ? error : Output(aggregate, sum.Count, sum.Sum, min, max);
            foreach (int r in rows) result[r] = value;
        }
    }

    /// <summary>
    /// A trailing window of <paramref name="window"/> rows ending at each row (fewer at the start of a partition).
    /// Sums slide in constant time; minimum and maximum use a monotonic queue, so the whole pass is linear.
    /// </summary>
    private static void Moving(AggregateKind aggregate, int window, List<int[]> groups, Prepared p, FormulaValue[] result)
    {
        bool wantMin = aggregate == AggregateKind.Min, wantMax = aggregate == AggregateKind.Max;

        foreach (var rows in groups)
        {
            int m = rows.Length;
            var sum = new Sliding();
            int errors = 0;
            var queue = new int[wantMin || wantMax ? m : 0]; // positions, best candidate first
            int head = 0, tail = 0;

            for (int pos = 0; pos < m; pos++)
            {
                int r = rows[pos];
                if (p.Kind[r] == 1)
                {
                    sum.Add(p.Num[r]);
                    if (wantMin || wantMax)
                    {
                        while (tail > head && (wantMin ? p.Num[rows[queue[tail - 1]]] >= p.Num[r] : p.Num[rows[queue[tail - 1]]] <= p.Num[r]))
                            tail--;
                        queue[tail++] = pos;
                    }
                }
                else if (p.Kind[r] == 2)
                {
                    errors++;
                }

                int leaving = pos - window; // position that just fell out of the window
                if (leaving >= 0)
                {
                    int old = rows[leaving];
                    if (p.Kind[old] == 1) sum.Remove(p.Num[old]);
                    else if (p.Kind[old] == 2) errors--;
                }
                while (tail > head && queue[head] <= leaving) head++;

                if (errors > 0)
                {
                    int start = Math.Max(0, pos - window + 1);
                    for (int q = start; q <= pos; q++)
                        if (p.Kind[rows[q]] == 2) { result[r] = p.Error[rows[q]]; break; }
                }
                else
                {
                    double best = tail > head ? p.Num[rows[queue[head]]] : 0;
                    result[r] = Output(aggregate, sum.Count, sum.Sum, best, best);
                }
            }
        }
    }

    /// <summary>
    /// Competition ranking: equal values share a rank and the next rank is skipped (1, 2, 2, 4). By default the
    /// largest value is rank 1; an order argument other than 0 ranks the smallest first. Blank values have no rank.
    /// </summary>
    private static void Rank(CallNode call, List<int[]> groups, Prepared p, FormulaValue[] result)
    {
        bool ascending = false;
        if (call.Args.Count == 2 && TryLiteral(call.Args[1], out double order)) ascending = order != 0;

        foreach (var rows in groups)
        {
            var numbers = new double[rows.Length];
            int count = 0;
            foreach (int r in rows)
            {
                if (p.Kind[r] == 1) numbers[count++] = p.Num[r];
                else if (p.Kind[r] == 2) result[r] = p.Error[r];
                // blank: stays blank
            }
            Array.Sort(numbers, 0, count);

            foreach (int r in rows)
            {
                if (p.Kind[r] != 1) continue;
                double v = p.Num[r];
                int rank = ascending
                    ? 1 + FirstIndexWhere(numbers, count, v, strictlyGreater: false)         // values below v
                    : 1 + count - FirstIndexWhere(numbers, count, v, strictlyGreater: true); // values above v
                result[r] = FormulaValue.FromNumber(rank);
            }
        }
    }

    /// <summary>Index of the first of the sorted values that is &gt;= v (or &gt; v when asked); count if there is none.</summary>
    private static int FirstIndexWhere(double[] sorted, int count, double v, bool strictlyGreater)
    {
        int lo = 0, hi = count;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            bool atOrAfter = strictlyGreater ? sorted[mid] > v : sorted[mid] >= v;
            if (atOrAfter) hi = mid; else lo = mid + 1;
        }
        return lo;
    }
}
