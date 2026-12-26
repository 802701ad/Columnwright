using System.Globalization;

namespace Columnwright;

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
/// LAG(Balance ORDER BY Date) + Amount  in Balance: each row builds on the one before it by date
/// </code>
/// </summary>
/// <remarks>
/// Numbers that shape the calculation (a LAG offset, a MOVING window, a RANK order) must be written in the formula
/// itself, not computed, because one calculation serves every row. MinArgs/MaxArgs do not count the BY clause.
/// </remarks>
internal sealed record AnalyticFunction(string Name, AnalyticKind Kind, AggregateKind Aggregate, int MinArgs, int MaxArgs)
{
    public string ArgumentRange => MinArgs == MaxArgs ? MinArgs.ToString() : $"{MinArgs} to {MaxArgs}";

    /// <summary>True when the answer depends on the order of the rows: the one the table declares, unless the call has ORDER BY.</summary>
    public bool FollowsOrder => Kind is not (AnalyticKind.RowCount or AnalyticKind.Rank or AnalyticKind.Column);

    public string OrderRefusal => $"{Name} gives the same answer whatever order the rows are in, so it can't take ORDER BY";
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
internal class AnalyticVector
{
    private readonly FormulaValue[]? _values;
    private readonly bool[]? _useDefault;
    private readonly FormulaValue _uniform;

    public AnalyticVector(FormulaValue[] values, bool[]? useDefault)
    {
        _values = values;
        _useDefault = useDefault;
    }

    protected AnalyticVector(FormulaValue uniform) => _uniform = uniform;

    /// <summary>For a function that shows the value of one other row: which one, for each row; -1 = none.</summary>
    protected int[]? Sources { get; init; }

    /// <summary>The row whose value a row is given, or -1 if there is none, or not just one.</summary>
    public int SourceOf(int row) => Sources != null && (uint)row < (uint)Sources.Length ? Sources[row] : -1;

    /// <summary>The answer, along with the rows it was taken from.</summary>
    public static AnalyticVector From(FormulaValue[] values, bool[]? useDefault, int[]? sources) => new(values, useDefault) { Sources = sources };

    /// <summary>The same value (typically an error) for every row.</summary>
    public static AnalyticVector Uniform(FormulaValue value) => new(value);

    public virtual AnalyticResult At(int row)
    {
        if (_values == null) return new AnalyticResult(_uniform, false);
        if ((uint)row >= (uint)_values.Length) return new AnalyticResult(default, false);
        return new AnalyticResult(_values[row], _useDefault != null && _useDefault[row]);
    }
}

/// <summary>
/// The answer of a LAG or LEAD with ORDER BY. Its argument is evaluated row by row in that order (backwards for LEAD),
/// as far as has been asked for, so a column can build on its own earlier rows: <c>LAG(Balance ORDER BY Date) + Amount</c>
/// in Balance.
/// </summary>
/// <remarks>
/// While the argument is evaluated for one row, all the rows before it are known, which is all that the same call can ask
/// for on that row (GridModel.RefusalOf rules out the loops where that is not so). Always going forward, not from a row
/// back to the one it needs, keeps the nesting shallow however long the table is.
/// </remarks>
internal sealed class OffsetVector : AnalyticVector
{
    private readonly int[] _sources;             // for each row, the row it looks at; -1 = none
    private readonly FormulaValue[] _keyErrors;  // rows whose BY or ORDER BY key is an error hold that error
    private readonly int[] _sequence;            // the rows in the order they are evaluated
    private readonly int[] _positions;           // row -> its place in the sequence
    private readonly Func<int, FormulaValue> _argumentAt;
    private readonly Func<FormulaValue> _loop;
    private readonly FormulaValue[] _values;     // the argument on each row, known for the first _known of the sequence
    private int _known;
    private bool _busy;

    public OffsetVector(int[] sources, FormulaValue[] keyErrors, int[] sequence, Func<int, FormulaValue> argumentAt, Func<FormulaValue> loop)
        : base(default(FormulaValue))
    {
        Sources = _sources = sources;
        _keyErrors = keyErrors;
        _sequence = sequence;
        _positions = new int[sources.Length];
        for (int i = 0; i < sequence.Length; i++) _positions[sequence[i]] = i;
        _argumentAt = argumentAt;
        _loop = loop;
        _values = new FormulaValue[sources.Length];
    }

    public override AnalyticResult At(int row)
    {
        if ((uint)row >= (uint)_sources.Length) return new AnalyticResult(default, false);
        if (_keyErrors[row].IsError) return new AnalyticResult(_keyErrors[row], false);

        int source = _sources[row];
        if (source < 0) return new AnalyticResult(default, true);
        if (_positions[source] >= _known)
        {
            if (_busy) return new AnalyticResult(_loop(), false); // a loop through LookupByID
            _busy = true;
            try
            {
                for (int last = _positions[source]; _known <= last; _known++)
                    _values[_sequence[_known]] = _argumentAt(_sequence[_known]);
            }
            finally { _busy = false; }
        }
        return new AnalyticResult(_values[source], false);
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
/// Computes an analytic call for the whole table at once. Rows are processed in table order, or that of the ORDER BY
/// clause; with a BY clause they are first split into partitions (rows whose key is equal), and each partition is
/// processed on its own.
/// </summary>
internal static class AnalyticCompute
{
    /// <summary>Evaluates an expression as it stands on a given row.</summary>
    public delegate FormulaValue EvaluateAt(FormulaNode expression, int row);

    /// <summary>True for the calls that <see cref="Prepare(AnalyticFunction, CallNode, int, EvaluateAt, Func{int, FormulaValue}, Func{FormulaValue})"/> handles.</summary>
    public static bool IsRowByRow(AnalyticFunction function, CallNode call) =>
        function.Kind is AnalyticKind.Lag or AnalyticKind.Lead && call.Order != null;

    /// <summary>
    /// Prepares a LAG or LEAD with ORDER BY: which row each row looks at. The argument is evaluated later, by
    /// <paramref name="argumentAt"/>; <paramref name="loop"/> gives the error for a row that turns out to need itself.
    /// </summary>
    public static AnalyticVector Prepare(AnalyticFunction function, CallNode call, int rowCount, EvaluateAt evaluateAt,
        Func<int, FormulaValue> argumentAt, Func<FormulaValue> loop)
    {
        string? problem = CheckArguments(function, call);
        if (problem != null)
            return AnalyticVector.Uniform(FormulaValue.Error(FormulaErrors.Value, problem));

        var keyErrors = new FormulaValue[rowCount];
        var sequence = Arrange(call.Order, rowCount, evaluateAt, keyErrors);
        var sources = Sources(function, call, BuildGroups(call.By, sequence, evaluateAt, keyErrors), rowCount);
        if (function.Kind == AnalyticKind.Lead) Array.Reverse(sequence);
        return new OffsetVector(sources, keyErrors, sequence, argumentAt, loop);
    }

    /// <summary>Computes a call for every row.</summary>
    public static AnalyticVector Run(AnalyticFunction function, CallNode call, int rowCount, EvaluateAt evaluateAt)
    {
        string? problem = CheckArguments(function, call);
        if (problem != null)
            return AnalyticVector.Uniform(FormulaValue.Error(FormulaErrors.Value, problem));

        var result = new FormulaValue[rowCount];
        // Rows whose key is an error get that error.
        var groups = BuildGroups(call.By, Arrange(call.Order, rowCount, evaluateAt, result), evaluateAt, result);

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
        int[]? sources = null;
        switch (function.Kind)
        {
            case AnalyticKind.Lag:
            case AnalyticKind.Lead:
                useDefault = new bool[rowCount];
                sources = Sources(function, call, groups, rowCount);
                for (int r = 0; r < rowCount; r++)
                {
                    if (sources[r] >= 0) result[r] = values[sources[r]];
                    else useDefault[r] = !result[r].IsError;
                }
                break;

            case AnalyticKind.First:
            case AnalyticKind.Last:
                sources = new int[rowCount];
                Array.Fill(sources, -1);
                foreach (var rows in groups)
                    foreach (int r in rows)
                        result[r] = values[sources[r] = function.Kind == AnalyticKind.First ? rows[0] : rows[^1]];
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

        return AnalyticVector.From(result, useDefault, sources);
    }

    // ── arguments ───────────────────────────────────────────────────────

    private static string? CheckArguments(AnalyticFunction function, CallNode call)
    {
        string usage = $" Usage: {FunctionCatalog.Usage(function.Name)}";
        int n = call.Args.Count;
        if (n < function.MinArgs || n > function.MaxArgs)
            return $"{function.Name} expects {function.ArgumentRange} argument(s) but got {n}.{usage}";
        if (call.Order != null && !function.FollowsOrder)
            return $"{function.OrderRefusal}.{usage}";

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

    // ── the order of the rows ───────────────────────────────────────────

    /// <summary>
    /// The rows in the order of the ORDER BY keys, or as they are without one: numbers and dates by value, months in the
    /// order of the year, then text the way people read it ("Year 2" before "Year 10"), and blanks last whichever way it
    /// goes, as when sorting the grid (see <see cref="SortKey"/>).
    /// Equal rows stay in table order. A row whose key is an error is left out; its result is set to that error.
    /// </summary>
    private static int[] Arrange(IReadOnlyList<OrderKey>? order, int rowCount, EvaluateAt evaluateAt, FormulaValue[] result)
    {
        var rows = new List<int>(rowCount);
        if (order == null)
        {
            for (int r = 0; r < rowCount; r++) rows.Add(r);
            return rows.ToArray();
        }

        int n = order.Count;
        var keys = new SortKey[rowCount * n];
        for (int r = 0; r < rowCount; r++)
        {
            for (int k = 0; k < n && !result[r].IsError; k++)
            {
                var value = evaluateAt(order[k].Key, r);
                if (value.IsError) result[r] = value;
                else keys[r * n + k] = ToSortKey(value);
            }
            if (!result[r].IsError) rows.Add(r);
            else for (int k = 0; k < n; k++) keys[r * n + k] = SortKey.Blank; // not to be counted among the names of months
        }
        for (int k = 0; k < n; k++) CalendarNames.Apply(keys, k, n, order[k].First);

        int CompareRows(int a, int b)
        {
            for (int k = 0; k < n; k++)
            {
                // Not the user's culture: results are the same on every computer.
                int cmp = SortKey.Compare(keys[a * n + k], keys[b * n + k], order[k].Descending, CultureInfo.InvariantCulture);
                if (cmp != 0) return cmp;
            }
            return a.CompareTo(b);
        }

        // Most tables are in order already, and comparing text is slow, so look before sorting.
        for (int i = 1; i < rows.Count; i++)
        {
            if (CompareRows(rows[i - 1], rows[i]) < 0) continue;
            rows.Sort(CompareRows);
            break;
        }
        return rows.ToArray();
    }

    private static SortKey ToSortKey(FormulaValue value)
    {
        string text = value.ToDisplay();
        if (string.IsNullOrWhiteSpace(text)) return SortKey.Blank;
        return value.TryGetNumber(out double number) ? SortKey.OfNumber(number) : SortKey.Of(text);
    }

    // ── partitions ──────────────────────────────────────────────────────

    /// <summary>
    /// The rows of each partition, in the order given. Without BY there is one partition holding every row. A row whose
    /// key is an error belongs to no partition; its result is set to that error.
    /// </summary>
    private static List<int[]> BuildGroups(FormulaNode? by, int[] sequence, EvaluateAt evaluateAt, FormulaValue[] result)
    {
        if (by == null) return new List<int[]> { sequence };

        var byKey = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var ordered = new List<List<int>>();
        foreach (int r in sequence)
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

    /// <summary>For LAG and LEAD: the row that each row looks at, or -1 if there is none.</summary>
    private static int[] Sources(AnalyticFunction function, CallNode call, List<int[]> groups, int rowCount)
    {
        long offset = call.Args.Count >= 2 ? WholeNumber(call.Args[1]) : 1;
        if (function.Kind == AnalyticKind.Lag) offset = -offset;

        var sources = new int[rowCount];
        Array.Fill(sources, -1);
        foreach (var rows in groups)
            for (int pos = 0; pos < rows.Length; pos++)
            {
                long target = pos + offset;
                if (target >= 0 && target < rows.Length) sources[rows[pos]] = rows[target];
            }
        return sources;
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
