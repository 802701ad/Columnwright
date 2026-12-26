namespace Columnwright;

/// <summary>Supplies the value of a name: a column in the current row, or a parameter of a custom function.</summary>
internal interface IReferenceResolver
{
    FormulaValue Resolve(string name);
}

/// <summary>Answers LookupByID: the value of a column in the row that has the given ID.</summary>
internal interface ILookupHost
{
    FormulaValue Lookup(string id, string column);
}

/// <summary>Answers SQL(...), if the query has been run.</summary>
internal interface ISqlHost
{
    FormulaValue Query(SqlStatement statement);
}

/// <summary>
/// Evaluates a formula tree against a resolver for names, a table of custom functions and, when the formula belongs
/// to a table cell, a host that answers analytic functions.
/// </summary>
internal sealed class FormulaEvaluator
{
    private const int MaxCallDepth = 32;

    private readonly FunctionTable _functions;
    private readonly IReferenceResolver _references;
    private readonly IAnalyticHost? _analytics;
    private readonly int _callDepth;
    private readonly ILookupHost? _lookups;

    private readonly ISqlHost? _sql;

    public FormulaEvaluator(FunctionTable functions, IReferenceResolver references, IAnalyticHost? analytics = null, int callDepth = 0,
        ILookupHost? lookups = null, ISqlHost? sql = null)
    {
        _sql = sql ?? references as ISqlHost;
        _lookups = lookups ?? references as ILookupHost;
        _functions = functions;
        _references = references;
        _analytics = analytics;
        _callDepth = callDepth;
    }

    // Two guards that keep any formula, however it is written, from freezing or crashing the program. Both are per thread and
    // shared by every evaluator, because evaluators nest (an analytic function evaluates its argument with a fresh one).
    [ThreadStatic] private static int s_depth;
    [ThreadStatic] private static int s_steps;
    private const int MaxEvalDepth = 250;       // nested evaluations: keeps the stack safe
    private const int MaxEvalSteps = 200_000;   // nodes evaluated per top-level evaluation: keeps run-away work short

    /// <summary>Starts a fresh allowance of work. Called when a top-level evaluation begins: a cell, or an expression fed to an analytic function.</summary>
    public static void BeginWork() => s_steps = 0;

    public FormulaValue Eval(FormulaNode node)
    {
        if (++s_steps > MaxEvalSteps)
            return FormulaValue.Error(FormulaErrors.Value, "The formula needs too much work to calculate");
        if (s_depth >= MaxEvalDepth)
            return FormulaValue.Error(FormulaErrors.Value, "The formula is nested too deeply");

        s_depth++;
        try { return EvalNode(node); }
        finally { s_depth--; }
    }

    private FormulaValue EvalNode(FormulaNode node) => node switch
    {
        NumberNode n => FormulaValue.FromNumber(n.Value),
        TextNode t => FormulaValue.FromText(t.Value),
        ReferenceNode r => _references.Resolve(r.Name),
        UnaryNode u => EvalUnary(u),
        BinaryNode b => EvalBinary(b),
        CallNode c => EvalCall(c),
        LookupNode l => EvalLookup(l),
        _ => FormulaValue.Error(FormulaErrors.Parse, "Unsupported expression")
    };

    // ── helpers for built-in functions ──────────────────────────────────

    /// <summary>Evaluates an argument as a number. On failure returns false and the error value to hand back.</summary>
    public bool TryNumber(FormulaNode node, out double number, out FormulaValue error)
    {
        var value = Eval(node);
        if (value.IsError) { number = 0; error = value; return false; }
        if (value.TryGetNumber(out number)) { error = default; return true; }
        error = NotANumber(value);
        return false;
    }

    /// <summary>Evaluates an argument as text (numbers and blanks are converted). On failure returns the error to hand back.</summary>
    public bool TryText(FormulaNode node, out string text, out FormulaValue error)
    {
        var value = Eval(node);
        if (value.IsError) { text = string.Empty; error = value; return false; }
        text = value.ToDisplay();
        error = default;
        return true;
    }

    public static FormulaValue NotANumber(FormulaValue value) =>
        FormulaValue.Error(FormulaErrors.Value, $"'{value.ToDisplay()}' is not a number");

    // ── operators ───────────────────────────────────────────────────────

    private FormulaValue EvalUnary(UnaryNode u)
    {
        var v = Eval(u.Operand);
        if (v.IsError) return v;
        if (!TryOperand(v, out double x)) return NotANumber(v);
        return FormulaValue.FromNumber(u.Op == UnaryOp.Negate ? -x : x);
    }

    private FormulaValue EvalBinary(BinaryNode b)
    {
        var left = Eval(b.Left);
        var right = Eval(b.Right);
        if (left.IsError) return left;
        if (right.IsError) return right;

        switch (b.Op)
        {
            case BinaryOp.Concat:
                return FormulaValue.FromText(left.ToDisplay() + right.ToDisplay());

            case BinaryOp.Equal:
            case BinaryOp.NotEqual:
            case BinaryOp.Less:
            case BinaryOp.LessOrEqual:
            case BinaryOp.Greater:
            case BinaryOp.GreaterOrEqual:
                return Compare(b.Op, left, right);
        }

        if (!TryOperand(left, out double x)) return NotANumber(left);
        if (!TryOperand(right, out double y)) return NotANumber(right);

        switch (b.Op)
        {
            case BinaryOp.Add: return FormulaValue.FromNumber(x + y);
            case BinaryOp.Subtract: return FormulaValue.FromNumber(x - y);
            case BinaryOp.Multiply: return FormulaValue.FromNumber(x * y);
            case BinaryOp.Divide:
                return y == 0
                    ? FormulaValue.Error(FormulaErrors.DivZero, "Division by zero")
                    : FormulaValue.FromNumber(x / y);
            case BinaryOp.Power: return FormulaValue.FromNumber(Math.Pow(x, y));
            default: return FormulaValue.Error(FormulaErrors.Parse, "Unsupported operator");
        }
    }

    /// <summary>A number for an arithmetic operator: as <see cref="FormulaValue.TryGetNumber"/>, or an ISO date's serial number.</summary>
    private static bool TryOperand(FormulaValue value, out double number) =>
        value.TryGetNumber(out number) || TryDate(value, out number);

    private static bool TryDate(FormulaValue value, out double serial)
    {
        serial = 0;
        return value.Kind == FormulaValue.Kinds.Text && FormulaDates.TryParseIso(value.ToDisplay(), out serial);
    }

    /// <summary>
    /// Numbers (and blanks) compare numerically, and so does an ISO date against a number or another date. Otherwise, if
    /// either side is text, both compare as text, ignoring case. Comparisons produce 1 or 0.
    /// </summary>
    private static FormulaValue Compare(BinaryOp op, FormulaValue a, FormulaValue b)
    {
        int cmp = CompareValues(a, b);
        return FormulaValue.FromBool(op switch
        {
            BinaryOp.Equal => cmp == 0,
            BinaryOp.NotEqual => cmp != 0,
            BinaryOp.Less => cmp < 0,
            BinaryOp.LessOrEqual => cmp <= 0,
            BinaryOp.Greater => cmp > 0,
            _ => cmp >= 0
        });
    }

    private static int CompareValues(FormulaValue a, FormulaValue b)
    {
        bool numeric = (a.Kind is FormulaValue.Kinds.Number or FormulaValue.Kinds.Blank)
                    && (b.Kind is FormulaValue.Kinds.Number or FormulaValue.Kinds.Blank);
        if (numeric)
        {
            a.TryGetNumber(out double x);
            b.TryGetNumber(out double y);
            return x.CompareTo(y);
        }

        // A date written as text, against a number (such as TODAY()) or another such date.
        bool aDate = TryDate(a, out double first), bDate = TryDate(b, out double second);
        if (aDate && (bDate || b.Kind == FormulaValue.Kinds.Number))
        {
            if (!bDate) b.TryGetNumber(out second);
            return first.CompareTo(second);
        }
        if (bDate && a.Kind == FormulaValue.Kinds.Number)
        {
            a.TryGetNumber(out first);
            return first.CompareTo(second);
        }

        return string.Compare(a.ToDisplay(), b.ToDisplay(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Equality as the = operator sees it: numbers by value, text ignoring case.</summary>
    public static bool AreEqual(FormulaValue a, FormulaValue b) => CompareValues(a, b) == 0;

    private FormulaValue EvalLookup(LookupNode node)
    {
        var id = Eval(node.Id);
        if (id.IsError) return id;
        if (_lookups == null)
            return FormulaValue.Error(FormulaErrors.Name, "LookupByID needs a table to look in");
        if (!node.Sum) return _lookups.Lookup(id.ToDisplay(), node.Column);

        double total = 0;
        foreach (string one in GridModel.SplitLinks(id.ToDisplay()))
        {
            var value = _lookups.Lookup(one, node.Column);
            if (value.IsError) return value;
            if (value.IsBlank) continue;
            if (!value.TryGetNumber(out double number))
                return FormulaValue.Error(FormulaErrors.Value, $"SumByID found '{value.ToDisplay()}' in {node.Column}, which is not a number");
            total += number;
        }
        return FormulaValue.FromNumber(total);
    }

    // ── function calls ──────────────────────────────────────────────────

    private FormulaValue EvalCall(CallNode call)
    {
        if (AnalyticFunctions.TryGet(call.Name, out var analytic))
            return EvalAnalytic(call, analytic);

        if (call.By != null)
            return FormulaValue.Error(FormulaErrors.Value,
                $"BY can only be used with analytic functions such as RUNNING_SUM, not with {call.Name}");

        if (call.Order != null)
            return FormulaValue.Error(FormulaErrors.Value,
                $"ORDER BY can only be used with analytic functions such as LAG, not with {call.Name}");

        if (call.Name.Equals(SqlStatement.FunctionName, StringComparison.OrdinalIgnoreCase))
            return EvalSql(call);

        if (BuiltIns.TryGet(call.Name, out var builtIn))
        {
            int n = call.Args.Count;
            if (n < builtIn.MinArgs || (builtIn.MaxArgs >= 0 && n > builtIn.MaxArgs))
                return FormulaValue.Error(FormulaErrors.Value,
                    $"{builtIn.Name} expects {builtIn.ArgumentRange} argument(s) but got {n}. Usage: {FunctionCatalog.Usage(builtIn.Name)}");
            return builtIn.Impl(this, call.Args);
        }

        if (_functions.TryGet(call.Name, out var custom))
            return CallCustom(call, custom);

        string hint = FunctionCatalog.DidYouMean(call.Name, FunctionCatalog.AllNames(_functions));
        return FormulaValue.Error(FormulaErrors.Name,
            hint.Length == 0 ? $"Unknown function '{call.Name}'" : $"Unknown function '{call.Name}'.{hint}");
    }

    private FormulaValue EvalAnalytic(CallNode call, AnalyticFunction function)
    {
        if (_analytics == null)
            return FormulaValue.Error(FormulaErrors.Name,
                $"{function.Name} looks at other rows, so it needs a table to look at");

        var result = _analytics.Lookup(call, function);
        if (result.UseDefault)
            return call.Args.Count > 2 ? Eval(call.Args[2]) : default; // LAG/LEAD with nothing to look at
        return result.Value;
    }

    /// <summary>SQL(query [, value...] [STEP n]): the query's answer, once it has been run. Nothing is run here.</summary>
    private FormulaValue EvalSql(CallNode call)
    {
        if (call.Args.Count == 0)
            return FormulaValue.Error(FormulaErrors.Value, $"SQL needs a statement. Usage: {FunctionCatalog.Usage(SqlStatement.FunctionName)}");
        if (!TryText(call.Args[0], out string sql, out var error)) return error;

        if (SqlStatement.Check(sql, out int placeholders) is { } problem)
            return FormulaValue.Error(FormulaErrors.Value, problem);
        if (placeholders != call.Args.Count - 1)
            return FormulaValue.Error(FormulaErrors.Value,
                $"The statement has {placeholders} ? parameter(s) but {call.Args.Count - 1} value(s) were given");

        var parameters = new object?[placeholders];
        for (int i = 0; i < placeholders; i++)
        {
            var value = Eval(call.Args[i + 1]);
            if (value.IsError) return value;
            parameters[i] = value.ToSqlParameter();
        }

        double step = 1;
        if (call.Step != null)
        {
            if (!TryNumber(call.Step, out step, out error)) return error;
            if (step != Math.Floor(step) || step < 0 || step > int.MaxValue)
                return FormulaValue.Error(FormulaErrors.Value, "STEP must be a whole number, 0 or more");
        }

        return _sql == null
            ? FormulaValue.Error(FormulaErrors.Name, "SQL needs tables to ask")
            : _sql.Query(new SqlStatement(sql, parameters, (int)step));
    }

    private FormulaValue CallCustom(CallNode call, CustomFunction function)
    {
        var args = call.Args;
        if (function.Error != null || function.Body == null)
            return FormulaValue.Error(FormulaErrors.Name, $"Function '{function.Name}' is invalid: {function.Error}");

        if (args.Count != function.Parameters.Count)
            return FormulaValue.Error(FormulaErrors.Value,
                $"{function.Name} expects {function.Parameters.Count} argument(s) but got {args.Count}. Usage: {function.Usage}");

        if (_callDepth >= MaxCallDepth)
            return FormulaValue.Error(FormulaErrors.Value, "Function calls are nested too deeply");

        // A function that uses an analytic function takes its arguments as expressions: the body, with the arguments written
        // in, is evaluated right here, in the caller's row, so the analytic functions inside can evaluate them for every row.
        if (function.UsesAnalytics)
        {
            var expanded = _functions.Expand(call, function);
            return expanded == null
                ? FormulaValue.Error(FormulaErrors.Value, $"{function.Name} is too complex when its arguments are written in")
                : Eval(expanded);
        }

        // Arguments are evaluated here, in the caller's scope. An error argument is passed in as a value,
        // so the body can handle it (for example with IFERROR).
        var values = new FormulaValue[args.Count];
        for (int i = 0; i < values.Length; i++)
            values[i] = Eval(args[i]);

        var scope = new ParameterScope(function.Parameters, values);
        return new FormulaEvaluator(_functions, scope, analytics: null, _callDepth + 1, _lookups, _sql).Eval(function.Body);
    }

    private sealed class ParameterScope : IReferenceResolver
    {
        private readonly IReadOnlyList<string> _names;
        private readonly FormulaValue[] _values;

        public ParameterScope(IReadOnlyList<string> names, FormulaValue[] values)
        {
            _names = names;
            _values = values;
        }

        public FormulaValue Resolve(string name)
        {
            for (int i = 0; i < _names.Count; i++)
                if (string.Equals(_names[i], name, StringComparison.OrdinalIgnoreCase))
                    return _values[i];
            return FormulaValue.Error(FormulaErrors.Name, $"Unknown parameter '{name}'");
        }
    }
}
