namespace Columnwright;

/// <summary>A cell of another row that a formula takes a value from.</summary>
internal readonly record struct SourceCell(int Row, int Column);

// Which other row a formula looks at. The grid may show the rows in another order than the formulas go through them, so
// this is shown rather than left to be worked out.
public sealed partial class GridModel
{
    /// <summary>
    /// The cells of other rows that LAG, LEAD, FIRST and LAST take their values from in a formula. Functions that go through many
    /// rows, such as RUNNING_SUM, have no such cell.
    /// </summary>
    internal IReadOnlyList<SourceCell> SourcesOf(int row, int column)
    {
        var found = new List<SourceCell>();
        if (row < 0 || row >= _rows.Count || column < 0 || column >= _columns.Count) return found;
        string source = GetEffectiveSource(row, column);
        if (!FormulaSyntax.IsFormula(source) || _engine.GetFormula(source).Root is not { } root) return found;

        GetCell(row, column); // so that everything it needs has been calculated in the usual way
        Look(root, row);
        return found;

        // "at" is the row that this part of the formula is worked out on.
        void Look(FormulaNode node, int at)
        {
            switch (node)
            {
                case ReferenceNode r:
                    if (at != row && ResolveColumn(r.Name) is var c && c >= 0 && !found.Contains(new SourceCell(at, c)))
                        found.Add(new SourceCell(at, c));
                    break;
                case UnaryNode u:
                    Look(u.Operand, at);
                    break;
                case BinaryNode b:
                    Look(b.Left, at);
                    Look(b.Right, at);
                    break;
                case LookupNode l:
                    Look(l.Id, at);
                    break;
                case CallNode call when AnalyticFunctions.TryGet(call.Name, out var function):
                    if (function.Kind is not (AnalyticKind.Lag or AnalyticKind.Lead or AnalyticKind.First or AnalyticKind.Last)) break;
                    int from = GetAnalyticVector(call, function, _columns[column].Header).SourceOf(at);
                    if (from >= 0) Look(call.Args[0], from);
                    else if (call.Args.Count > 2) Look(call.Args[2], at); // the default, worked out where it is shown
                    break;
                case CallNode own when _engine.Functions.TryGet(own.Name, out var custom) && custom.UsesAnalytics
                                       && custom.Parameters.Count == own.Args.Count:
                    if (_engine.Functions.Expand(own, custom) is { } expanded) Look(expanded, at);
                    break;
                case CallNode other:
                    foreach (var arg in other.Args) Look(arg, at);
                    break;
            }
        }
    }

    /// <summary>
    /// What the formula of a cell takes from other rows, as a sentence: "Reads Value and Depreciation of Year 1." Null when it
    /// takes nothing, or the order of the rows makes no difference to it.
    /// </summary>
    internal string? DescribeSources(int row, int column)
    {
        var sources = SourcesOf(row, column);
        if (sources.Count > 0)
            return "Reads " + string.Join(", ", sources.GroupBy(s => s.Row).Take(3).Select(g =>
                       $"{string.Join(" and ", g.Select(s => _columns[s.Column].Header))} of {DescribeRow(g.Key)}" +
                       (View.ViewRow(g.Key) < 0 ? " (hidden by the filter)" : string.Empty))) + ".";

        if (!View.IsSorted || _rowOrder == null || GetCellError(row, column) != null) return null;
        var functions = FunctionsGoingByRows(GetEffectiveSource(row, column));
        return functions.Count == 0 ? null
            : $"{string.Join(", ", functions)} {(functions.Count == 1 ? "goes" : "go")} through the rows by {string.Join(" and ", _rowOrder.By)}, not as sorted here.";
    }

    /// <summary>What to call a row: what it holds in the columns the table goes by, or its number if that doesn't tell it apart.</summary>
    internal string DescribeRow(int row)
    {
        string number = $"row {row + 1:N0}";
        if (_rowOrder is not { Numbered: false } order) return number;
        var columns = order.By.Select(ResolveColumn).ToArray();
        var values = columns.Select(c => GetDisplay(row, c).Replace('\n', ' ')).ToArray();
        if (values.Any(v => v.Length == 0)) return number;
        for (int r = 0; r < _rows.Count; r++)
            if (r != row && columns.Select(c => GetDisplay(r, c)).SequenceEqual(values, StringComparer.OrdinalIgnoreCase))
                return $"{string.Join(" ", values)} ({number})";
        return string.Join(" ", values);
    }
}