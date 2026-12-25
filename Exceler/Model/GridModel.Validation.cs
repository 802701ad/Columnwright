namespace Exceler;

/// <summary>A validation that the table does not meet.</summary>
/// <param name="Name">The validation's name, which is what the user is shown.</param>
/// <param name="Formula">The validation's formula, as written.</param>
/// <param name="Rows">The rows that break it; empty when it is about the table as a whole or could not be checked.</param>
/// <param name="Problem">The explanation of an error met while checking, if there was one.</param>
/// <param name="CannotCheck">True when the validation itself is wrong (not a formula, or it names something unknown).</param>
internal sealed record ValidationFailure(string Name, string Formula, IReadOnlyList<int> Rows, string? Problem, bool CannotCheck)
{
    private const int MaxRowsListed = 10;

    /// <summary>One line saying what is wrong, with 1-based row numbers.</summary>
    public string Describe()
    {
        if (CannotCheck) return $"{Name}: cannot be checked. {Problem}";

        string where = "not met by the table as a whole";
        if (Rows.Count > 0)
        {
            where = (Rows.Count == 1 ? "row " : "rows ") + string.Join(", ", Rows.Take(MaxRowsListed).Select(r => r + 1));
            if (Rows.Count > MaxRowsListed) where += $" and {Rows.Count - MaxRowsListed:N0} more";
        }
        return Problem == null ? $"{Name}: {where}" : $"{Name}: {where} ({Problem})";
    }
}

/// <summary>The outcome of checking every validation of a table.</summary>
internal sealed record ValidationReport(IReadOnlyList<ValidationFailure> Failures, IReadOnlySet<int> FailingRows)
{
    public static readonly ValidationReport Passed = new(Array.Empty<ValidationFailure>(), new HashSet<int>());
}

// Validations: named formulas that must be true. A validation is checked on every row that has something in it; one that
// only looks at whole columns (COLUMN_SUM(Debit) = COLUMN_SUM(Credit)) is checked once, for the table.
public sealed partial class GridModel
{
    private IReadOnlyList<KeyValuePair<string, string>> _validations = Array.Empty<KeyValuePair<string, string>>();
    private ValidationReport? _report;
    private int _reportGeneration;

    /// <summary>The table's validations as (name, formula) pairs, sorted by name. The leading '=' is optional.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> ValidationDefinitions => _validations;

    /// <summary>
    /// Replaces the validations. Every validation is kept as given; the returned list describes those that are not
    /// formulas. Unknown columns and functions show up when the validations are checked instead, since a table's columns can
    /// change under a validation.
    /// </summary>
    public IReadOnlyList<string> SetValidationDefinitions(IEnumerable<KeyValuePair<string, string>> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);

        _validations = definitions
            .Select(d => new KeyValuePair<string, string>(d.Key, TextLines.NormalizeNewlines(d.Value ?? string.Empty)))
            .OrderBy(d => d.Key, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Key, StringComparer.Ordinal)
            .ToList();
        _report = null;
        _goingByRows = null;
        RaiseStructureChanged(false, 0);

        var problems = new List<string>();
        foreach (var (name, validation) in _validations)
            if (_engine.GetFormula(AsFormula(validation)).Error is { } error)
                problems.Add($"Validation '{name}': {error}");
        return problems;
    }

    /// <summary>Checks the validations, or returns the last answer if nothing it could depend on has changed.</summary>
    internal ValidationReport GetValidationReport()
    {
        if (_validations.Count == 0) return ValidationReport.Passed;

        SyncLookups();
        if (_report != null && _reportGeneration == _generation) return _report;

        var rows = Enumerable.Range(0, _rows.Count).Where(HasData).ToList();
        var scope = new RowScope(this);
        var failures = new List<ValidationFailure>();
        var failingRows = new HashSet<int>();

        foreach (var (name, validation) in _validations)
        {
            var parsed = _engine.GetFormula(AsFormula(validation));
            if (parsed.Root is not { } root)
            {
                failures.Add(new ValidationFailure(name, validation, Array.Empty<int>(), parsed.Error, CannotCheck: true));
                continue;
            }

            bool wholeTable = IsWholeTable(root);
            var failed = new List<int>();
            string? problem = null;
            bool cannotCheck = false;

            foreach (int row in wholeTable ? rows.Take(1) : rows)
            {
                scope.Reset(row);
                var value = scope.Evaluate(root);
                if (value.TryGetNumber(out double number) && number != 0) continue;

                failed.Add(row);
                if (value.IsError)
                {
                    problem ??= value.Detail;
                    if (value.ToDisplay() == FormulaErrors.Name) { cannotCheck = true; problem = value.Detail; break; }
                }
                else if (!value.TryGetNumber(out _))
                {
                    problem ??= $"the validation gives '{value.ToDisplay()}', not true or false";
                }
            }

            if (failed.Count == 0) continue;
            if (wholeTable || cannotCheck) failed.Clear();
            failingRows.UnionWith(failed);
            failures.Add(new ValidationFailure(name, validation, failed, problem, cannotCheck));
        }

        _reportGeneration = _generation;
        return _report = new ValidationReport(failures, failingRows);
    }

    /// <summary>How many validations refer to the column; used to warn before dropping it.</summary>
    internal int CountValidationsReferencing(int column) =>
        _validations.Count(v => _engine.GetFormula(AsFormula(v.Value)).References.Any(name => ResolveColumn(name) == column));

    /// <summary>Rewrites the validations that name a column about to be renamed. Call while the old name is still in place.</summary>
    private void RenameInValidations(int column, string header)
    {
        if (_validations.Count == 0) return;

        _validations = _validations.Select(v =>
        {
            string formula = AsFormula(v.Value);
            string updated = FormulaRewriter.RenameColumn(formula, ResolveColumn, column, header);
            if (updated == formula) return v;
            // Keep the validation the way it was written: without the '=' if it had none.
            return new KeyValuePair<string, string>(v.Key, formula == v.Value ? updated : updated[1..]);
        }).ToList();
        _report = null;
    }

    private static string AsFormula(string validation)
    {
        string text = validation.Trim();
        return text.StartsWith('=') ? text : "=" + text;
    }

    /// <summary>True when the row holds anything besides its ID, so that the blank rows of a sheet are not checked.</summary>
    private bool HasData(int row)
    {
        int id = IdColumn;
        var cells = _rows[row];
        for (int c = 0; c < cells.Count; c++)
            if (c != id && !string.IsNullOrWhiteSpace(cells[c]))
                return true;
        return false;
    }

    /// <summary>True when the expression gives the same answer on every row: columns appear only inside whole-column totals.</summary>
    private bool IsWholeTable(FormulaNode node)
    {
        switch (node)
        {
            case NumberNode or TextNode:
                return true;
            case ReferenceNode r:
                return ResolveColumn(r.Name) < 0 && HasValue(r.Name);
            case UnaryNode u:
                return IsWholeTable(u.Operand);
            case BinaryNode b:
                return IsWholeTable(b.Left) && IsWholeTable(b.Right);
            case LookupNode l:
                return IsWholeTable(l.Id);
            case CallNode c:
                if (AnalyticFunctions.TryGet(c.Name, out var analytic))
                    return c.By == null
                        && (analytic.Name.StartsWith("COLUMN_", StringComparison.Ordinal) || analytic.Name == "ROW_COUNT");
                if (_engine.Functions.TryGet(c.Name, out var custom) && custom.UsesAnalytics
                    && custom.Parameters.Count == c.Args.Count)
                    return _engine.Functions.Expand(c, custom) is { } expanded && IsWholeTable(expanded);
                return c.Args.All(IsWholeTable);
            default:
                return false;
        }
    }
}
