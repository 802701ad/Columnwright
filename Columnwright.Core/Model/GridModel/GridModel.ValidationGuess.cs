namespace Columnwright;

/// <summary>A validation that a table already seems to follow, to be put to the user as a question.</summary>
/// <param name="Column">The column it is about.</param>
/// <param name="Kind">Which of the kinds of guess it is; remembered with the column when the answer is no.</param>
/// <param name="Name">What it says, which is also the message shown when it is not met.</param>
/// <param name="Exceptions">The few rows that don't follow it, which may be mistakes.</param>
internal sealed record SuggestedValidation(int Column, string Kind, string Name, string Formula, IReadOnlyList<int> Exceptions);

// Guessing validations. One is only put forward when the name of a column and what is in it say the same: a coincidence
// in the data alone, or a name alone, is not worth interrupting anyone for.
public sealed partial class GridModel
{
    internal const string UniqueKind = "unique", NotNegativeKind = "not negative", ChoicesKind = "choices";

    private const int FewestToJudge = 20, MostChoices = 6, FewestPerChoice = 3, MostExceptions = 5;

    private static readonly HashSet<string> UniqueWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "sku", "code", "key", "barcode", "isbn", "ean", "upc", "gtin", "vin", "iban", "serial", "email", "mail", "username", "login",
        "ref", "reference", "no", "nr", "num", "number", "#"
    };
    /// <summary>Words that make a number after them one that may well recur: a phone number, a house number.</summary>
    private static readonly HashSet<string> SharedNumberWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "phone", "telephone", "mobile", "cell", "fax", "house", "street", "room", "floor", "line", "page", "week", "table", "seat"
    };
    private static readonly HashSet<string> AmountWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "qty", "quantity", "count", "price", "cost", "stock", "hand", "units", "items", "pieces", "pcs", "hours", "minutes", "days", "age",
        "weight", "height", "width", "length", "distance", "salary", "wage", "fee"
    };
    private static readonly HashSet<string> ChoiceWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "status", "state", "stage", "phase", "type", "kind", "category", "class", "grade", "level", "priority", "severity", "size", "gender",
        "currency", "unit", "method", "terms", "active", "approved", "paid", "done", "shipped"
    };

    private (int Generation, SuggestedValidation? Guess)? _suggested;

    /// <summary>
    /// The validation to ask about next, or null. Those that a few rows break come first, as they may have found a mistake.
    /// </summary>
    internal SuggestedValidation? SuggestValidation()
    {
        SyncLookups();
        if (_suggested is not { } known || known.Generation != _generation)
            _suggested = known = (_generation, GuessValidation());
        return known.Guess;
    }

    /// <summary>Remembers that the user doesn't want this validation, so that it isn't suggested again.</summary>
    internal void DeclineValidation(SuggestedValidation suggested)
    {
        var kinds = DeclinedKinds(suggested.Column);
        if (!kinds.Contains(suggested.Kind))
            SetDeclinedValidations(suggested.Column, string.Join(", ", kinds.Append(suggested.Kind)));
    }

    internal void SetDeclinedValidations(int column, string? kinds)
    {
        _columns[column] = _columns[column] with { Declined = string.IsNullOrWhiteSpace(kinds) ? null : kinds };
        RaiseStructureChanged(true, int.MaxValue);
    }

    private string[] DeclinedKinds(int column) =>
        _columns[column].Declined?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();

    private SuggestedValidation? GuessValidation()
    {
        var candidates = Enumerable.Range(0, _columns.Count).Where(MayBeAskedAbout).ToList();
        if (candidates.Count == 0) return null;

        var rows = Enumerable.Range(0, _rows.Count).Where(HasData).ToList();
        if (rows.Count < FewestToJudge || !WantsMoreValidations(rows)) return null;

        var guesses = new List<(int Column, int Few, Guess Guess)>();
        foreach (int column in candidates)
        {
            var filled = rows.Select(r => GetCell(r, column)).Where(text => !string.IsNullOrWhiteSpace(text)).ToList();
            if (filled.Count < FewestToJudge) continue;
            int few = Math.Clamp(filled.Count / 50, 1, MostExceptions);
            guesses.AddRange(GuessesFor(column, filled, few).Select(guess => (column, few, guess)));
        }

        foreach (var (column, few, guess) in guesses.OrderByDescending(g => g.Guess.Broken))
        {
            if (DeclinedKinds(column).Contains(guess.Kind) || CheckValidation(guess.Name, guess.Formula, null) != null) continue;
            // Asked of the formula itself, so that what is shown now is what the validation will say. It is the slow part,
            // so only for the one that is about to be put forward.
            var exceptions = RowsBreaking(guess.Formula, rows);
            if (exceptions.Count <= (guess.Kind == UniqueKind ? 2 * few : few)) // the same value twice makes two rows
                return new SuggestedValidation(column, guess.Kind, guess.Name, guess.Formula, exceptions);
        }
        return null;
    }

    /// <param name="Broken">True if some rows don't seem to follow it.</param>
    private readonly record struct Guess(string Kind, string Name, string Formula, bool Broken);

    /// <summary>Only what is typed in can be wrong, and a column that has a validation has been thought about.</summary>
    private bool MayBeAskedAbout(int column) =>
        column != IdColumn && column != RowNumberColumn && _columns[column].Formula == null && _columnFormulaCounts[column] == 0 &&
        !IsSharedList(column) && !IsLink(column) && !IsMultiLink(column) && CountValidationsReferencing(column) == 0;

    /// <summary>
    /// How many questions a table is worth grows slowly with what is in it: the natural logarithm of the number of filled
    /// cells. Refusals count too, so there is an end to them.
    /// </summary>
    private bool WantsMoreValidations(List<int> rows)
    {
        int id = IdColumn, answered = _validations.Count + Enumerable.Range(0, _columns.Count).Sum(c => DeclinedKinds(c).Length);
        long cells = rows.Sum(r => (long)_rows[r].Where((text, c) => c != id && text.Length > 0).Count());
        return answered < Math.Round(Math.Log(cells));
    }

    private IEnumerable<Guess> GuessesFor(int column, List<string> filled, int few)
    {
        string header = _columns[column].Header, name = FormulaSyntax.QuoteColumnName(header);
        var words = WordsOf(header);
        if (words.Count == 0) yield break;
        string last = words[^1];

        bool identifies = column == NameColumn || UniqueWords.Contains(last) && !words.SkipLast(1).Any(SharedNumberWords.Contains);
        // An order by this column alone already says which rows are the same.
        bool isOrder = _rowOrder is { By.Count: 1 } order && ResolveColumn(order.By[0]) == column;
        if (identifies && !isOrder && filled.Count - filled.Distinct(StringComparer.OrdinalIgnoreCase).Count() is var repeats && repeats <= few)
            yield return new Guess(UniqueKind, $"Each {header} appears once",
                $"{name} = \"\" OR COLUMN_COUNT({name} BY {name}) = 1", repeats > 0);

        if (AmountWords.Contains(last) || words[0].ToLowerInvariant() is "qty" or "quantity" or "number")
        {
            var numbers = filled.Select(FormulaValue.ParseLiteral).Where(v => v.Kind == FormulaValue.Kinds.Number)
                .Select(v => v.TryGetNumber(out double n) ? n : 0).ToList();
            int below = numbers.Count(n => n < 0);
            if (filled.Count - numbers.Count <= few && below <= few && numbers.Any(n => n > 0))
                yield return new Guess(NotNegativeKind, $"{header} is 0 or more", $"{name} >= 0", below > 0);
        }

        if (ChoiceWords.Contains(last) && _columns[column].Format == null && Choices(filled, few) is var (choices, mistyped))
        {
            string list = string.Join(", ", choices.SkipLast(1)) + " or " + choices[^1];
            bool numeric = choices.All(c => FormulaValue.ParseLiteral(c).Kind == FormulaValue.Kinds.Number);
            yield return new Guess(ChoicesKind, $"{header} is {list}", string.Join(" OR ", choices.Prepend(string.Empty)
                .Select(c => $"{name} = {(numeric && c.Length > 0 ? c : "\"" + c.Replace("\"", "\"\"") + "\"")}")), mistyped);
        }
    }

    /// <summary>
    /// The few values that a column holds, or null if there is no such list. Others may turn up only where they look like
    /// one of the few mistyped; anything else may as well be a value that is rarely used.
    /// </summary>
    private static (List<string> Choices, bool Mistyped)? Choices(List<string> filled, int few)
    {
        var groups = filled.GroupBy(text => text, StringComparer.OrdinalIgnoreCase).Take(MostChoices + few + 1).ToList();
        if (groups.Count > MostChoices + few) return null;

        var usual = groups.Where(g => g.Count() >= FewestPerChoice).Select(g => g.Key).ToList();
        var others = groups.Where(g => g.Count() < FewestPerChoice).ToList();
        if (usual.Count is < 2 or > MostChoices || usual.Any(text => text.Contains('\n') || text.Length > 30)) return null;
        if (others.Sum(g => g.Count()) > few || others.Any(g => FunctionCatalog.Suggest(g.Key, usual).Count == 0)) return null;
        if (usual.All(text => FormulaValue.ParseLiteral(text).Kind == FormulaValue.Kinds.Number))
            usual = usual.OrderBy(text => FormulaValue.ParseLiteral(text).TryGetNumber(out double n) ? n : 0).ToList();
        return (usual, others.Count > 0);
    }

    private List<int> RowsBreaking(string formula, List<int> rows)
    {
        if (_engine.GetFormula(AsFormula(formula)).Root is not { } root) return rows;
        var scope = new RowScope(this);
        return rows.Where(row =>
        {
            scope.Reset(row);
            return !scope.Evaluate(root).TryGetNumber(out double met) || met == 0;
        }).ToList();
    }
}
