using System.Text.RegularExpressions;

namespace Columnwright;

public sealed partial class GridModel
{
    private static readonly Regex SqlCall = new(@"\b" + SqlStatement.FunctionName + @"\s*\(",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private bool _usesSql;
    private int _usesSqlGeneration = -1;

    /// <summary>
    /// Whether anything here is written to call <c>SQL()</c>: a cell, a column formula, a value, a validation or a function.
    /// It reads the text and runs nothing, so it can say yes for a mention inside a string.
    /// </summary>
    internal bool UsesSql
    {
        get
        {
            if (_usesSqlGeneration != _generation)
            {
                _usesSql = FindSql();
                _usesSqlGeneration = _generation;
            }
            return _usesSql;
        }
    }

    private bool FindSql()
    {
        static bool Calls(string? text) => text != null && SqlCall.IsMatch(text);

        if (_columns.Any(c => Calls(c.Formula))
            || _values.Any(v => Calls(v.Value))
            || _validations.Any(v => Calls(v.Value))
            || EffectiveFunctionDefinitions.Any(f => Calls(f.Value)))
            return true;

        for (int row = 0; row < _rows.Count; row++)
        {
            if (_formulaCounts[row] == 0) continue;
            if (_rows[row].Any(source => FormulaSyntax.IsFormula(source) && Calls(source)))
                return true;
        }
        return false;
    }
}
