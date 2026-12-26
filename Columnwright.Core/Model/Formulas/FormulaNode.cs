namespace Columnwright;

internal enum UnaryOp { Negate, Plus }

internal enum BinaryOp
{
    Add, Subtract, Multiply, Divide, Power, Concat,
    Equal, NotEqual, Less, LessOrEqual, Greater, GreaterOrEqual
}

/// <summary>
/// A parsed formula expression. <see cref="Depth"/> is the height of the tree below (and including) the node;
/// the parser caps it so evaluating a hostile or runaway formula can't exhaust the stack.
/// </summary>
internal abstract record FormulaNode(int Depth);

internal sealed record NumberNode(double Value) : FormulaNode(1);

internal sealed record TextNode(string Value) : FormulaNode(1);

/// <summary>A column name (in a cell formula) or a parameter name (in a custom function body).</summary>
internal sealed record ReferenceNode(string Name) : FormulaNode(1);

internal sealed record UnaryNode(UnaryOp Op, FormulaNode Operand) : FormulaNode(1 + Operand.Depth);

internal sealed record BinaryNode(BinaryOp Op, FormulaNode Left, FormulaNode Right)
    : FormulaNode(1 + Math.Max(Left.Depth, Right.Depth));

/// <summary>
/// <c>LookupByID(id).Column</c>: the named column of the row, in any table, whose ID is <see cref="Id"/>.
/// <see cref="ColumnStart"/> and <see cref="ColumnEnd"/> delimit the column name in the source, so a rename can rewrite it.
/// </summary>
internal sealed record LookupNode(FormulaNode Id, string Column, int ColumnStart, int ColumnEnd, bool Sum = false)
    : FormulaNode(1 + Id.Depth)
{
    public const string Keyword = "LookupByID";

    /// <summary><c>SumByID(ids).Column</c>: the total of that column over every row in a list of IDs.</summary>
    public const string SumKeyword = "SumByID";
}

/// <summary>
/// A function call. <see cref="By"/> is the optional partition clause of an analytic call,
/// as in <c>RUNNING_SUM(Amount BY Region)</c>; it is null for every other call. <see cref="Step"/> is the optional
/// order clause of <c>SQL(... STEP n)</c>. <see cref="Order"/> is the optional row order of an analytic call, as in
/// <c>LAG(Balance BY Account ORDER BY Date DESC, Entry)</c>; null means the order of the table.
/// </summary>
internal sealed record CallNode(string Name, IReadOnlyList<FormulaNode> Args, FormulaNode? By = null, FormulaNode? Step = null,
    IReadOnlyList<OrderKey>? Order = null)
    : FormulaNode(1 + Math.Max(Math.Max(Args.Count == 0 ? 0 : Args.Max(a => a.Depth), Order?.Max(o => o.Key.Depth) ?? 0),
        Math.Max(By?.Depth ?? 0, Step?.Depth ?? 0)));

/// <summary>
/// One of the expressions after ORDER BY. <see cref="First"/> comes only from the declared order of the table: the month
/// or weekday that its column of such names starts with.
/// </summary>
internal readonly record struct OrderKey(FormulaNode Key, bool Descending, string? First = null);
