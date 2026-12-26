namespace Columnwright;

/// <summary>
/// A user-defined function: <c>name = "price, cost =&gt; (price - cost) / price"</c>. The body may use only its own
/// parameters (and other functions), never columns, so a cell's column dependencies are always visible in the
/// cell's own formula. A function with an <see cref="Error"/> stays in the table so its text round-trips, but
/// calling it yields #NAME?.
/// <para>
/// Most functions receive the <em>values</em> of their arguments. A function whose body uses an analytic function
/// (<see cref="UsesAnalytics"/>, directly or through another custom function) receives the argument
/// <em>expressions</em> instead and is expanded in place, because <c>COLUMN_SUM(x)</c> needs to evaluate x for every row,
/// not just this one. That is what lets <c>PctOfTotal(x) =&gt; x / COLUMN_SUM(x)</c> work.
/// </para>
/// </summary>
internal sealed class CustomFunction
{
    public CustomFunction(string name, string source)
    {
        Name = name;
        Source = source;
    }

    public string Name { get; }
    public string Source { get; }
    public IReadOnlyList<string> Parameters { get; internal set; } = Array.Empty<string>();
    public FormulaNode? Body { get; internal set; }
    public IReadOnlyList<CallNode> Calls { get; internal set; } = Array.Empty<CallNode>();
    public string? Error { get; internal set; }

    /// <summary>True when the body (or a function it calls) uses an analytic function; such a function is expanded, not called.</summary>
    public bool UsesAnalytics { get; internal set; }

    /// <summary>The usage line, for example <c>Margin(price, cost)</c>.</summary>
    public string Usage => $"{Name}({string.Join(", ", Parameters)})";
}

/// <summary>The custom functions of one table, validated as a set.</summary>
internal sealed class FunctionTable
{
    public static readonly FunctionTable Empty = new();

    private readonly Dictionary<string, CustomFunction> _byName = new(StringComparer.OrdinalIgnoreCase);

    // The expansion of each call site, so every row (and every identical formula) shares one tree. That sharing matters:
    // an analytic call is cached by the identity of its node, so a fresh tree per cell would recompute it per cell.
    private readonly Dictionary<CallNode, FormulaNode?> _expansions = new(ReferenceEqualityComparer.Instance);

    private const int MaxExpandedNodes = 20_000;
    private const int MaxExpandedDepth = 200;

    public bool TryGet(string name, out CustomFunction function) => _byName.TryGetValue(name, out function!);

    /// <summary>The names of the table's own functions.</summary>
    public IEnumerable<string> Names => _byName.Keys;

    /// <summary>
    /// Parses and checks every definition. Problems are described in <paramref name="problems"/>; a function with a
    /// problem is still kept (so its text is not lost) but cannot be called successfully.
    /// </summary>
    public static FunctionTable Build(IEnumerable<KeyValuePair<string, string>> definitions, List<string> problems)
    {
        var table = new FunctionTable();
        var all = new List<CustomFunction>();

        foreach (var (name, source) in definitions)
        {
            string? nameProblem =
                !FormulaSyntax.IsBareIdentifier(name) ? "the name may use only letters, digits and '_', and cannot start with a digit" :
                BuiltIns.TryGet(name, out _) || AnalyticFunctions.TryGet(name, out _) ? "the name is already a built-in function" :
                name.Equals(LookupNode.Keyword, StringComparison.OrdinalIgnoreCase) || name.Equals(LookupNode.SumKeyword, StringComparison.OrdinalIgnoreCase) ? "the name is already a built-in function" :
                table._byName.ContainsKey(name) ? "a function with this name is already defined" :
                null;
            if (nameProblem != null)
            {
                problems.Add($"Function '{name}': {nameProblem}");
                continue;
            }

            var function = new CustomFunction(name, source);
            var parsed = FormulaParser.ParseDefinition(source);
            if (parsed.Error != null)
            {
                function.Error = parsed.Error;
                problems.Add($"Function '{name}': {parsed.Error}");
            }
            else
            {
                function.Parameters = parsed.Parameters;
                function.Body = parsed.Body;
                function.Calls = parsed.Calls;
                function.Error = CheckBody(parsed);
                if (function.Error != null) problems.Add($"Function '{name}': {function.Error}");
            }

            table._byName.Add(name, function);
            all.Add(function);
        }

        // Calls need every function to be registered first, so they are checked in a second pass.
        foreach (var function in all)
        {
            if (function.Error != null) continue;
            function.Error = CheckCalls(function, table);
            if (function.Error != null) problems.Add($"Function '{function.Name}': {function.Error}");
        }

        MarkRecursion(all, table, problems);
        MarkAnalytic(all, table);
        return table;
    }

    private static string? CheckBody(ParsedDefinition parsed)
    {
        foreach (string reference in parsed.References)
            if (!parsed.Parameters.Contains(reference, StringComparer.OrdinalIgnoreCase))
                return $"'{reference}' is not a parameter (a function body can only use its own parameters)";
        return null;
    }

    private static string? CheckCalls(CustomFunction function, FunctionTable table)
    {
        foreach (var call in function.Calls)
        {
            int n = call.Args.Count;
            if (AnalyticFunctions.TryGet(call.Name, out var analytic))
            {
                if (n < analytic.MinArgs || n > analytic.MaxArgs)
                    return $"{analytic.Name} expects {analytic.ArgumentRange} argument(s) but is given {n}. Usage: {FunctionCatalog.Usage(analytic.Name)}";
                if (call.Order != null && !analytic.FollowsOrder) return analytic.OrderRefusal;
                continue; // the offset / window / order rules are checked when the call is expanded and its numbers are known
            }
            if (call.By != null)
                return $"BY can only be used with analytic functions, not with {call.Name}";
            if (call.Order != null)
                return $"ORDER BY can only be used with analytic functions, not with {call.Name}";

            if (BuiltIns.TryGet(call.Name, out var builtIn))
            {
                if (n < builtIn.MinArgs || (builtIn.MaxArgs >= 0 && n > builtIn.MaxArgs))
                    return $"{builtIn.Name} expects {builtIn.ArgumentRange} argument(s) but is given {n}. Usage: {FunctionCatalog.Usage(builtIn.Name)}";
            }
            else if (table._byName.TryGetValue(call.Name, out var callee))
            {
                if (callee.Body != null && callee.Parameters.Count != n)
                    return $"{callee.Name} expects {callee.Parameters.Count} argument(s) but is given {n}. Usage: {callee.Usage}";
            }
            else
            {
                string hint = FunctionCatalog.DidYouMean(call.Name, FunctionCatalog.AllNames(table));
                return hint.Length == 0
                    ? $"it calls the unknown function '{call.Name}'"
                    : $"it calls the unknown function '{call.Name}'.{hint}";
            }
        }
        return null;
    }

    /// <summary>Flags the functions that use an analytic function, directly or through another custom function.</summary>
    private static void MarkAnalytic(List<CustomFunction> all, FunctionTable table)
    {
        var state = new Dictionary<CustomFunction, bool>();

        bool Uses(CustomFunction function)
        {
            if (function.Error != null || function.Body == null) return false;
            if (state.TryGetValue(function, out bool known)) return known;
            state[function] = false; // recursion is already ruled out, this only guards against surprises

            bool result = function.Calls.Any(call =>
                AnalyticFunctions.TryGet(call.Name, out _)
                || (table._byName.TryGetValue(call.Name, out var callee) && Uses(callee)));
            state[function] = result;
            return result;
        }

        foreach (var function in all)
            function.UsesAnalytics = Uses(function);
    }

    /// <summary>
    /// The body of an analytic-using function with each parameter replaced by the argument expression of this call, or null
    /// if that would be unreasonably large. The result is cached per call site.
    /// </summary>
    public FormulaNode? Expand(CallNode call, CustomFunction function)
    {
        if (_expansions.TryGetValue(call, out var cached)) return cached;

        var arguments = new Dictionary<string, FormulaNode>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < function.Parameters.Count; i++)
            arguments[function.Parameters[i]] = call.Args[i];

        FormulaNode? expanded = Substitute(function.Body!, arguments);
        // Depth first: the size count below recurses, so it must only see trees that are not absurdly deep.
        if (expanded.Depth > MaxExpandedDepth
            || TreeSize(expanded, new Dictionary<FormulaNode, int>(ReferenceEqualityComparer.Instance)) > MaxExpandedNodes)
            expanded = null;

        _expansions[call] = expanded;
        return expanded;
    }

    /// <summary>Rebuilds only the parts of the tree that contain a parameter; everything else is shared.</summary>
    private static FormulaNode Substitute(FormulaNode node, Dictionary<string, FormulaNode> arguments)
    {
        switch (node)
        {
            case ReferenceNode r:
                return arguments.TryGetValue(r.Name, out var argument) ? argument : r;

            case UnaryNode u:
            {
                var operand = Substitute(u.Operand, arguments);
                return ReferenceEquals(operand, u.Operand) ? u : new UnaryNode(u.Op, operand);
            }

            case BinaryNode b:
            {
                var left = Substitute(b.Left, arguments);
                var right = Substitute(b.Right, arguments);
                return ReferenceEquals(left, b.Left) && ReferenceEquals(right, b.Right) ? b : new BinaryNode(b.Op, left, right);
            }

            case CallNode c:
            {
                bool changed = false;
                var args = new List<FormulaNode>(c.Args.Count);
                foreach (var arg in c.Args)
                {
                    var replaced = Substitute(arg, arguments);
                    changed |= !ReferenceEquals(replaced, arg);
                    args.Add(replaced);
                }
                var by = c.By == null ? null : Substitute(c.By, arguments);
                changed |= !ReferenceEquals(by, c.By);
                var step = c.Step == null ? null : Substitute(c.Step, arguments);
                changed |= !ReferenceEquals(step, c.Step);
                var order = c.Order?.Select(o => o with { Key = Substitute(o.Key, arguments) }).ToList();
                changed |= order != null && order.Where((o, i) => !ReferenceEquals(o.Key, c.Order![i].Key)).Any();
                return changed ? new CallNode(c.Name, args, by, step, order) : c;
            }

            case LookupNode l:
            {
                var id = Substitute(l.Id, arguments);
                return ReferenceEquals(id, l.Id) ? l : l with { Id = id };
            }

            default:
                return node;
        }
    }

    /// <summary>The number of nodes if shared subtrees were written out in full (what evaluation will actually visit).</summary>
    private static int TreeSize(FormulaNode node, Dictionary<FormulaNode, int> memo)
    {
        if (memo.TryGetValue(node, out int known)) return known;

        long size = 1;
        switch (node)
        {
            case UnaryNode u: size += TreeSize(u.Operand, memo); break;
            case LookupNode l: size += TreeSize(l.Id, memo); break;
            case BinaryNode b: size += TreeSize(b.Left, memo) + TreeSize(b.Right, memo); break;
            case CallNode c:
                foreach (var arg in c.Args) size += TreeSize(arg, memo);
                if (c.By != null) size += TreeSize(c.By, memo);
                if (c.Step != null) size += TreeSize(c.Step, memo);
                if (c.Order != null)
                    foreach (var order in c.Order) size += TreeSize(order.Key, memo);
                break;
        }

        int result = (int)Math.Min(size, int.MaxValue);
        memo[node] = result;
        return result;
    }

    /// <summary>Recursion is not allowed: the functions that call each other in a loop are all marked invalid.</summary>
    private static void MarkRecursion(List<CustomFunction> all, FunctionTable table, List<string> problems)
    {
        var state = new Dictionary<CustomFunction, int>(); // 1 = being visited, 2 = finished
        var stack = new List<CustomFunction>();

        void Visit(CustomFunction function)
        {
            state[function] = 1;
            stack.Add(function);

            foreach (var call in function.Calls)
            {
                if (!table._byName.TryGetValue(call.Name, out var callee) || callee.Error != null) continue;

                if (!state.TryGetValue(callee, out int s))
                {
                    Visit(callee);
                }
                else if (s == 1)
                {
                    var loop = stack.Skip(stack.IndexOf(callee)).ToList();
                    string path = string.Join(" -> ", loop.Select(f => f.Name).Append(callee.Name));
                    string message = $"it is part of a recursive call chain ({path})";
                    foreach (var member in loop) member.Error = message;
                    problems.Add($"Function '{callee.Name}': {message}");
                }
            }

            stack.RemoveAt(stack.Count - 1);
            state[function] = 2;
        }

        foreach (var function in all)
            if (function.Error == null && !state.ContainsKey(function))
                Visit(function);
    }
}
