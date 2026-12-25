namespace Exceler;

// Adding, changing and removing one custom function or validation at a time, for the panel on the right.
// (The Text view replaces whole sections; see SetFunctionDefinitions and SetValidationDefinitions.)
public sealed partial class GridModel
{
    /// <summary>
    /// Why <paramref name="definition"/> can't be a function called <paramref name="name"/>, or null if it can.
    /// <paramref name="others"/> are the functions it may call; <paramref name="existing"/> is the one it replaces.
    /// </summary>
    internal static string? CheckFunction(string name, string definition,
        IEnumerable<KeyValuePair<string, string>> others, string? existing)
    {
        if (string.IsNullOrWhiteSpace(name)) return "The name cannot be empty.";
        if (!FormulaSyntax.IsBareIdentifier(name)) return "The name may use only letters, digits and '_', and cannot start with a digit.";
        if (BuiltIns.TryGet(name, out _) || AnalyticFunctions.TryGet(name, out _)
            || name.Equals(LookupNode.Keyword, StringComparison.OrdinalIgnoreCase)
            || name.Equals(LookupNode.SumKeyword, StringComparison.OrdinalIgnoreCase))
            return $"{name} is already a built-in function.";

        bool Same(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        var rest = others.Where(d => !Same(d.Key, existing)).ToList();
        if (rest.Any(d => Same(d.Key, name))) return $"A function named \"{name}\" already exists.";

        if (definition.Trim().Length == 0) return "The definition cannot be empty.";
        if (definition.TrimStart().StartsWith('=')) return "Start with the parameters, as in x, y => x + y, or () => 42.";

        var table = FunctionTable.Build(rest.Append(new KeyValuePair<string, string>(name, definition)), new List<string>());
        return table.TryGet(name, out var function) ? function.Error : "The definition is not valid.";
    }

    /// <summary>Why the table can't call the function it knows by this name, or null if it can.</summary>
    internal string? FunctionProblem(string name) =>
        _engine.Functions.TryGet(name, out var function) ? function.Error : "The name can't be used for a function.";

    /// <summary>Adds one of the table's own functions, or replaces the one called <paramref name="existing"/>.</summary>
    internal void DefineFunction(string name, string definition, string? existing = null) =>
        SetFunctionDefinitions(_functionDefinitions
            .Where(d => !string.Equals(d.Key, existing ?? name, StringComparison.OrdinalIgnoreCase))
            .Append(new KeyValuePair<string, string>(name, definition))
            .ToList());

    internal void RemoveFunction(string name) =>
        SetFunctionDefinitions(_functionDefinitions
            .Where(d => !string.Equals(d.Key, name, StringComparison.OrdinalIgnoreCase))
            .ToList());

    /// <summary>How many formula cells, column rules, values, validations and own functions call the function.</summary>
    internal int CountCallsTo(string name)
    {
        bool Same(CallNode call) => string.Equals(call.Name, name, StringComparison.OrdinalIgnoreCase);
        bool Calls(string text) => _engine.GetFormula(AsFormula(text)).Calls.Any(Same);

        return _rows.Sum(cells => cells.Count(s => FormulaSyntax.IsFormula(s) && Calls(s)))
            + _columns.Count(c => (c.Formula != null && Calls(c.Formula))
                || (c.Default is { } d && FormulaSyntax.IsFormula(d) && Calls(d)))
            + _values.Count(v => Calls(v.Value))
            + _validations.Count(v => Calls(v.Value))
            + _functionDefinitions.Count(f => FormulaParser.ParseDefinition(f.Value).Calls.Any(Same));
    }

    /// <summary>Why <paramref name="name"/> and <paramref name="formula"/> can't make a validation, or null if they can.</summary>
    internal string? CheckValidation(string name, string formula, string? existing)
    {
        if (string.IsNullOrWhiteSpace(name)) return "The message cannot be empty.";
        if (name.Contains('\n') || name.Contains('\r')) return "The message must be on one line.";
        if (!string.Equals(name, existing, StringComparison.OrdinalIgnoreCase)
            && _validations.Any(v => string.Equals(v.Key, name, StringComparison.OrdinalIgnoreCase)))
            return $"A validation called \"{name}\" already exists.";
        if (formula.Trim().Length == 0) return "The formula cannot be empty.";
        return _engine.GetFormula(AsFormula(formula)).Error;
    }

    /// <summary>Adds a validation, or replaces the one called <paramref name="existing"/>.</summary>
    internal void DefineValidation(string name, string formula, string? existing = null) =>
        SetValidationDefinitions(_validations
            .Where(v => v.Key != (existing ?? name))
            .Append(new KeyValuePair<string, string>(name, formula))
            .ToList());

    internal void RemoveValidation(string name) =>
        SetValidationDefinitions(_validations.Where(v => v.Key != name).ToList());
}
