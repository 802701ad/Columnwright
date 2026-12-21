namespace Exceler;

/// <summary>Supplies the value of a name: a column in the current row, or a parameter of a custom function.</summary>
internal interface IReferenceResolver
{
    FormulaValue Resolve(string name);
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

    public FormulaEvaluator(FunctionTable functions, IReferenceResolver references, IAnalyticHost? analytics = null, int callDepth = 0)
    {
        _functions = functions;
        _references = references;
        _analytics = analytics;
        _callDepth = callDepth;
    }

    public FormulaValue Eval(FormulaNode node) => node switch
    {
        NumberNode n => FormulaValue.FromNumber(n.Value),
        TextNode t => FormulaValue.FromText(t.Value),
        ReferenceNode r => _references.Resolve(r.Name),
        UnaryNode u => EvalUnary(u),
        BinaryNode b => EvalBinary(b),
        CallNode c => EvalCall(c),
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
        if (!v.TryGetNumber(out double x)) return NotANumber(v);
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

        if (!left.TryGetNumber(out double x)) return NotANumber(left);
        if (!right.TryGetNumber(out double y)) return NotANumber(right);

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

    /// <summary>
    /// Numbers (and blanks) compare numerically; if either side is text, both compare as text, ignoring case.
    /// Comparisons produce 1 or 0.
    /// </summary>
    private static FormulaValue Compare(BinaryOp op, FormulaValue a, FormulaValue b)
    {
        bool numeric = (a.Kind is FormulaValue.Kinds.Number or FormulaValue.Kinds.Blank)
                    && (b.Kind is FormulaValue.Kinds.Number or FormulaValue.Kinds.Blank);
        int cmp;
        if (numeric)
        {
            a.TryGetNumber(out double x);
            b.TryGetNumber(out double y);
            cmp = x.CompareTo(y);
        }
        else
        {
            cmp = string.Compare(a.ToDisplay(), b.ToDisplay(), StringComparison.OrdinalIgnoreCase);
        }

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

    // ── function calls ──────────────────────────────────────────────────

    private FormulaValue EvalCall(CallNode call)
    {
        if (AnalyticFunctions.TryGet(call.Name, out var analytic))
            return EvalAnalytic(call, analytic);

        if (call.By != null)
            return FormulaValue.Error(FormulaErrors.Value,
                $"BY can only be used with analytic functions such as RUNNING_SUM, not with {call.Name}");

        if (BuiltIns.TryGet(call.Name, out var builtIn))
        {
            int n = call.Args.Count;
            if (n < builtIn.MinArgs || (builtIn.MaxArgs >= 0 && n > builtIn.MaxArgs))
                return FormulaValue.Error(FormulaErrors.Value,
                    $"{builtIn.Name} expects {builtIn.ArgumentRange} argument(s) but got {n}. Usage: {FunctionCatalog.Usage(builtIn.Name)}");
            return builtIn.Impl(this, call.Args);
        }

        if (_functions.TryGet(call.Name, out var custom))
            return CallCustom(custom, call.Args);

        string hint = FunctionCatalog.DidYouMean(call.Name, FunctionCatalog.AllNames(_functions));
        return FormulaValue.Error(FormulaErrors.Name,
            hint.Length == 0 ? $"Unknown function '{call.Name}'" : $"Unknown function '{call.Name}'.{hint}");
    }

    private FormulaValue EvalAnalytic(CallNode call, AnalyticFunction function)
    {
        if (_analytics == null)
            return FormulaValue.Error(FormulaErrors.Name,
                $"{function.Name} looks at other rows, so it can only be used in a table cell, not inside a custom function");

        var result = _analytics.Lookup(call, function);
        if (result.UseDefault)
            return call.Args.Count > 2 ? Eval(call.Args[2]) : default; // LAG/LEAD with nothing to look at
        return result.Value;
    }

    private FormulaValue CallCustom(CustomFunction function, IReadOnlyList<FormulaNode> args)
    {
        if (function.Error != null || function.Body == null)
            return FormulaValue.Error(FormulaErrors.Name, $"Function '{function.Name}' is invalid: {function.Error}");

        if (args.Count != function.Parameters.Count)
            return FormulaValue.Error(FormulaErrors.Value,
                $"{function.Name} expects {function.Parameters.Count} argument(s) but got {args.Count}. Usage: {function.Usage}");

        if (_callDepth >= MaxCallDepth)
            return FormulaValue.Error(FormulaErrors.Value, "Function calls are nested too deeply");

        // Arguments are evaluated here, in the caller's scope. An error argument is passed in as a value,
        // so the body can handle it (for example with IFERROR).
        var values = new FormulaValue[args.Count];
        for (int i = 0; i < values.Length; i++)
            values[i] = Eval(args[i]);

        var scope = new ParameterScope(function.Parameters, values);
        return new FormulaEvaluator(_functions, scope, analytics: null, _callDepth + 1).Eval(function.Body);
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
