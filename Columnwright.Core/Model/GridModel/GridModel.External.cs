namespace Columnwright;

// What a table pulled from outside needs from the model.
public sealed partial class GridModel
{
    /// <summary>Where the table's rows are pulled from, or null for an ordinary table.</summary>
    internal ExternalSource? External { get; set; }

    /// <summary>
    /// What an expression gives on each row of the table (on an empty table, once, with no columns to refer to).
    /// </summary>
    /// <exception cref="FormatException">The expression is not a formula.</exception>
    internal IReadOnlyList<FormulaValue> EvaluateOnRows(string formula)
    {
        string text = formula.Trim();
        var parsed = _engine.GetFormula(text.StartsWith('=') ? text : "=" + text);
        if (parsed.Root is not { } root)
            throw new FormatException($"'{text}' is not a formula: {parsed.Error}");

        var scope = new RowScope(this);
        var values = new FormulaValue[Math.Max(1, _rows.Count)];
        for (int r = 0; r < values.Length; r++)
        {
            scope.Reset(r);
            values[r] = scope.Evaluate(root);
        }
        return values;
    }
}
