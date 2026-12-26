namespace Columnwright;

/// <summary>
/// Owns what is shared by every formula of one table: a cache of parsed formulas (so thousands of identical
/// cells are parsed once) and the table's custom functions.
/// </summary>
internal sealed class FormulaEngine
{
    private const int MaxCachedFormulas = 50_000;

    private readonly Dictionary<string, ParsedFormula> _parsed = new(StringComparer.Ordinal);

    public FunctionTable Functions { get; set; } = FunctionTable.Empty;

    /// <summary>Parses (or fetches from the cache) a cell's source text, which starts with '='.</summary>
    public ParsedFormula GetFormula(string source)
    {
        if (_parsed.TryGetValue(source, out var cached)) return cached;

        if (_parsed.Count >= MaxCachedFormulas) _parsed.Clear();
        var parsed = FormulaParser.ParseCell(source);
        _parsed.Add(source, parsed);
        return parsed;
    }

    public FormulaEvaluator CreateEvaluator(IReferenceResolver references, IAnalyticHost? analytics = null) =>
        new(Functions, references, analytics);
}
