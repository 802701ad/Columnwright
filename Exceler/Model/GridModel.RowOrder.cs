namespace Exceler;

// The order analytic functions go through the rows in: whether a column may build on its own results in other rows, and
// which functions go by the order the rows happen to be stored in.
public sealed partial class GridModel
{
    private Dictionary<CallNode, string>? _refusedOffsets; // why each such call can't be calculated; null = not worked out

    /// <summary>
    /// Why a LAG or LEAD with ORDER BY can't be calculated, or null if it can. A column may build on its own earlier rows
    /// when everything in the loop is a LAG (or everything a LEAD) with the same ORDER BY: then every row needs only rows
    /// that come before it.
    /// </summary>
    /// <remarks>
    /// Decided from the formulas alone, before anything is calculated. Finding out along the way would make what is shown
    /// depend on which cell was asked for first.
    /// </remarks>
    private string? RefusalOf(CallNode call) =>
        (_refusedOffsets ??= FindRefusedOffsets()).GetValueOrDefault(call);

    /// <summary>A column, a named value or an analytic call, and what its result is worked out from.</summary>
    private sealed class Dependent
    {
        public CallNode? Call;
        public string Column = string.Empty;           // for a call: the column whose formula it is in
        public readonly HashSet<Dependent> Uses = new();
        public readonly HashSet<Dependent> Keys = new(); // for a call: those of Uses that its BY and ORDER BY need
        public int Index = -1, Low;                    // for finding loops
        public bool Open;
    }

    private Dictionary<CallNode, string> FindRefusedOffsets()
    {
        var columns = new Dependent?[_columns.Count];
        var values = new Dictionary<string, Dependent>(StringComparer.OrdinalIgnoreCase);
        var calls = new Dictionary<CallNode, Dependent>(ReferenceEqualityComparer.Instance);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (int c = 0; c < _columns.Count; c++)
        {
            if (IsSharedList(c)) continue;
            seen.Clear();
            for (int r = 0; r < _rows.Count; r++)
            {
                if (_formulaCounts[r] == 0) continue;
                string source = GetEffectiveSource(r, c);
                if (FormulaSyntax.IsFormula(source) && seen.Add(source) && _engine.GetFormula(source).Root is { } root)
                    Collect(root, Column(c), null, _columns[c].Header);
            }
        }

        var refused = new Dictionary<CallNode, string>(ReferenceEqualityComparer.Instance);
        foreach (var loop in FindLoops(columns.OfType<Dependent>()))
        {
            var members = loop.Where(d => d.Call != null).ToList();
            if (WhyNot(members, loop) is not { } reason) continue;
            foreach (var member in members) refused[member.Call!] = reason;
        }
        return refused;

        Dependent Column(int c) => columns[c] ??= new Dependent();

        Dependent? Named(string name)
        {
            int c = ResolveColumn(name);
            if (c >= 0) return Column(c);
            if (!_valueFormulas.TryGetValue(name, out string? formula)) return null;
            if (!values.TryGetValue(name, out var value))
            {
                values[name] = value = new Dependent();
                if (_engine.GetFormula(AsFormula(formula)).Root is { } root) Collect(root, value, null, name);
            }
            return value;
        }

        // Adds what an expression needs to the thing it is part of. LookupByID is left out: which row (and table) it reads
        // is known only when calculating, which reports a loop through it.
        void Collect(FormulaNode node, Dependent user, HashSet<Dependent>? keys, string column)
        {
            void Use(Dependent used)
            {
                user.Uses.Add(used);
                keys?.Add(used);
            }

            switch (node)
            {
                case ReferenceNode r:
                    if (Named(r.Name) is { } named) Use(named);
                    break;
                case UnaryNode u:
                    Collect(u.Operand, user, keys, column);
                    break;
                case BinaryNode b:
                    Collect(b.Left, user, keys, column);
                    Collect(b.Right, user, keys, column);
                    break;
                case LookupNode l:
                    Collect(l.Id, user, keys, column);
                    break;
                case CallNode c when AnalyticFunctions.TryGet(c.Name, out _):
                    if (!calls.TryGetValue(c, out var call))
                    {
                        calls[c] = call = new Dependent { Call = c, Column = column };
                        if (c.Args.Count > 0) Collect(c.Args[0], call, null, column);
                        if (c.By != null) Collect(c.By, call, call.Keys, column);
                        foreach (var order in c.Order ?? Array.Empty<OrderKey>()) Collect(order.Key, call, call.Keys, column);
                    }
                    Use(call);
                    // A default is worked out on the row that shows it, not down the table.
                    foreach (var arg in c.Args.Skip(1)) Collect(arg, user, keys, column);
                    break;
                case CallNode c when _engine.Functions.TryGet(c.Name, out var custom) && custom.UsesAnalytics
                                     && custom.Parameters.Count == c.Args.Count:
                    if (_engine.Functions.Expand(c, custom) is { } expanded) Collect(expanded, user, keys, column);
                    break;
                case CallNode c:
                    foreach (var arg in c.Args) Collect(arg, user, keys, column);
                    break;
            }
        }
    }

    /// <summary>The sets of things that all depend on each other (Tarjan's algorithm).</summary>
    private static List<HashSet<Dependent>> FindLoops(IEnumerable<Dependent> all)
    {
        var loops = new List<HashSet<Dependent>>();
        var stack = new Stack<Dependent>();
        int next = 0;

        void Visit(Dependent d)
        {
            d.Index = d.Low = next++;
            d.Open = true;
            stack.Push(d);
            foreach (var used in d.Uses)
            {
                if (used.Index < 0)
                {
                    Visit(used);
                    d.Low = Math.Min(d.Low, used.Low);
                }
                else if (used.Open) d.Low = Math.Min(d.Low, used.Index);
            }
            if (d.Low != d.Index) return;

            var set = new HashSet<Dependent>();
            Dependent member;
            do
            {
                member = stack.Pop();
                member.Open = false;
                set.Add(member);
            } while (member != d);
            if (set.Count > 1) loops.Add(set);
        }

        foreach (var d in all)
            if (d.Index < 0) Visit(d);
        return loops;
    }

    /// <summary>Why the calls of a loop can't be calculated row by row, or null if they can.</summary>
    private string? WhyNot(List<Dependent> members, HashSet<Dependent> loop)
    {
        static bool IsOffset(CallNode c) => AnalyticFunctions.TryGet(c.Name, out var f) && f.Kind is AnalyticKind.Lag or AnalyticKind.Lead;

        if (members.Count == 0) return null; // columns of one row that use each other: not about other rows
        if (members.Find(m => !IsOffset(m.Call!)) is { } other) return DescribeLoop(other.Call!, other.Column);
        if (members.Find(m => m.Call!.Order == null) is { } unordered) return DescribeUnordered(unordered.Call!, unordered.Column);
        if (members.Find(m => m.Keys.Overlaps(loop)) is { } keyed)
            return $"The BY or ORDER BY of {NameOf(keyed.Call!, keyed.Column)} depends on its own result";
        if (members.Find(m => m.Call!.Args.Count > 1 && m.Call.Args[1] is NumberNode { Value: 0 }) is { } itself)
            return DescribeLoop(itself.Call!, itself.Column); // 0 rows back is the row itself

        var first = members[0].Call!;
        return members.All(m => m.Call!.Name.Equals(first.Name, StringComparison.OrdinalIgnoreCase) && SameOrder(m.Call.Order!, first.Order!))
            ? null
            : $"{NameOf(members[0].Call!, members[0].Column)} is part of a loop whose calls go through the rows differently. " +
              "Calls that build on each other must all be LAG or all be LEAD, with the same ORDER BY";
    }

    private static string NameOf(CallNode call, string? column) =>
        $"{call.Name.ToUpperInvariant()}(){(string.IsNullOrEmpty(column) ? string.Empty : $" in column '{column}'")}";

    private static string DescribeLoop(CallNode call, string? column) =>
        $"Circular reference through {NameOf(call, column)}: its argument depends on its own result";

    private static string DescribeUnordered(CallNode call, string? column) =>
        $"{NameOf(call, column)} builds on its own results in other rows, so it must say which order the rows go in: " +
        $"add ORDER BY and a column, as in {call.Name.ToUpperInvariant()}(... ORDER BY Date)";

    private bool SameOrder(IReadOnlyList<OrderKey> a, IReadOnlyList<OrderKey> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Descending == p.Second.Descending && SameTree(p.First.Key, p.Second.Key));

    /// <summary>True when two expressions are written the same, give or take spaces, capitals and brackets.</summary>
    private bool SameTree(FormulaNode a, FormulaNode b) => (a, b) switch
    {
        (ReferenceNode x, ReferenceNode y) => x.Name.Equals(y.Name, StringComparison.OrdinalIgnoreCase) && ResolveColumn(x.Name) == ResolveColumn(y.Name),
        (UnaryNode x, UnaryNode y) => x.Op == y.Op && SameTree(x.Operand, y.Operand),
        (BinaryNode x, BinaryNode y) => x.Op == y.Op && SameTree(x.Left, y.Left) && SameTree(x.Right, y.Right),
        (LookupNode x, LookupNode y) => x.Sum == y.Sum && x.Column.Equals(y.Column, StringComparison.OrdinalIgnoreCase) && SameTree(x.Id, y.Id),
        (CallNode x, CallNode y) => ReferenceEquals(x, y)
            || x.Name.Equals(y.Name, StringComparison.OrdinalIgnoreCase) && x.Args.Count == y.Args.Count
            && x.By == null && y.By == null && x.Step == null && y.Step == null && x.Order == null && y.Order == null
            && x.Args.Zip(y.Args).All(p => SameTree(p.First, p.Second)),
        _ => a.Equals(b)
    };

    /// <summary>
    /// The functions in this table's formulas and rules whose results follow the order the rows are stored in, because
    /// they have no ORDER BY. A custom function counts for what it uses.
    /// </summary>
    internal IReadOnlyList<string> FunctionsInTableOrder()
    {
        var found = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // custom functions looked into

        void Check(IEnumerable<CallNode> calls)
        {
            foreach (var call in calls)
            {
                if (AnalyticFunctions.TryGet(call.Name, out var analytic))
                {
                    if (analytic.FollowsOrder && call.Order == null) found.Add(analytic.Name);
                }
                else if (_engine.Functions.TryGet(call.Name, out var custom) && custom.UsesAnalytics && seen.Add(custom.Name))
                {
                    Check(custom.Calls);
                }
            }
        }

        var sources = new HashSet<string>(StringComparer.Ordinal);
        for (int r = 0; r < _rows.Count; r++)
        {
            if (_formulaCounts[r] == 0) continue;
            for (int c = 0; c < _columns.Count; c++)
            {
                string source = GetEffectiveSource(r, c);
                if (FormulaSyntax.IsFormula(source)) sources.Add(source);
            }
        }
        foreach (var (_, rule) in _validations) sources.Add(AsFormula(rule));
        foreach (string source in sources) Check(_engine.GetFormula(source).Calls);
        return found.ToList();
    }
}
