namespace Exceler;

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
/// A function call. <see cref="By"/> is the optional partition clause of an analytic call,
/// as in <c>RUNNING_SUM(Amount BY Region)</c>; it is null for every other call.
/// </summary>
internal sealed record CallNode(string Name, IReadOnlyList<FormulaNode> Args, FormulaNode? By = null)
    : FormulaNode(1 + Math.Max(Args.Count == 0 ? 0 : Args.Max(a => a.Depth), By?.Depth ?? 0));
